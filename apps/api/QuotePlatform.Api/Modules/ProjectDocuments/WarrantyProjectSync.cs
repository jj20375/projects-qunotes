using Microsoft.EntityFrameworkCore;
using QuotePlatform.Api.Infrastructure;

namespace QuotePlatform.Api.Modules.ProjectDocuments;

/// <summary>
/// 依保固書自動推進專案狀態：執行中／已完成 → 保固中（到了保固開始日）→ 已過保（保固到期、本票未取回）→ 已結案（保固書全部完成）。
/// 規則見 <see cref="WarrantyRules"/>；保固書存檔、刪除時立即重算，日期跨過到期日則由 <see cref="WarrantyStatusSweeper"/> 定時重算。
/// </summary>
/// <remarks>
/// 這是系統代為變更狀態，不檢查 <c>projects:close</c>：有保固書編輯權限的人登記本票取回，就能讓專案結案（業務決策）。
/// 每次變更都寫入專案狀態紀錄與稽核日誌，原因以「系統：」開頭以便和人工變更區分。
/// </remarks>
public sealed class WarrantyProjectSync(QuoteDbContext db, CompanyContext companyContext, AuditService audit)
{
    /// <summary>
    /// 重算單一專案的狀態並寫入追蹤中的實體（不呼叫 SaveChanges，由呼叫端在同一交易內存檔）。
    /// </summary>
    /// <param name="projectId">專案識別碼。</param>
    /// <param name="actorUserId">觸發的使用者；背景工作傳 null，狀態紀錄改記在專案負責人名下。</param>
    /// <param name="allowReopen">是否允許把已結案的專案退回（只有本票改回未取回時為 true）。</param>
    /// <param name="today">今天（台灣日期）。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>變更後的狀態；沒有變更時為 null。</returns>
    public async Task<string?> SyncAsync(Guid projectId, Guid? actorUserId, bool allowReopen, DateOnly today, CancellationToken cancellationToken)
    {
        var project = await db.Projects.SingleOrDefaultAsync(value => value.Id == projectId, cancellationToken);
        if (project is null) return null;
        var warranties = await db.ProjectWarranties.AsNoTracking()
            .Where(value => value.ProjectId == projectId)
            .Select(value => new { value.StartDate, value.EndDate, value.HasPromissoryNote, value.PromissoryNoteReturnedOn })
            .ToListAsync(cancellationToken);
        var states = warranties.Select(value => WarrantyRules.StateOf(value.StartDate, value.EndDate, value.HasPromissoryNote, value.PromissoryNoteReturnedOn, today)).ToList();
        var next = WarrantyRules.NextProjectStatus(project.Status, WarrantyRules.TargetProjectStatus(states), allowReopen);
        if (next is null) return null;

        var reason = next switch
        {
            ProjectStatuses.Closed => "系統：保固書皆已完成（本票已取回或保固已到期），自動結案",
            ProjectStatuses.WarrantyExpired when project.Status == ProjectStatuses.Closed => "系統：本票改回未取回，取消結案並改為已過保",
            ProjectStatuses.WarrantyExpired => "系統：保固已到期，本票尚未取回",
            ProjectStatuses.UnderWarranty when project.Status == ProjectStatuses.Closed => "系統：本票改回未取回，取消結案並回到保固中",
            ProjectStatuses.UnderWarranty => "系統：已到保固開始日，改為保固中",
            _ when project.Status == ProjectStatuses.Closed => "系統：本票改回未取回，取消結案並回到已完成",
            _ => "系統：沒有保固期內的保固書，回到已完成",
        };
        var now = DateTimeOffset.UtcNow;
        db.ProjectStatusHistories.Add(new ProjectStatusHistory
        {
            ProjectId = project.Id,
            FromStatus = project.Status,
            ToStatus = next,
            Reason = reason,
            ChangedBy = actorUserId ?? project.OwnerUserId,
            ChangedAt = now,
        });
        audit.Add(project.CompanyId, actorUserId, "project", project.Id, "change_status", new { project.Status }, new { target = next, reason });
        project.Status = next;
        project.ClosedAt = next == ProjectStatuses.Closed ? now : null;
        project.UpdatedBy = actorUserId ?? project.UpdatedBy;
        project.UpdatedAt = now;
        return next;
    }

    /// <summary>
    /// 背景工作用：重算一家公司所有「執行中、已完成、保固中、已過保」的專案並存檔（保固中、已過保即使保固書刪光也要重算，才能退回已完成）。
    /// </summary>
    /// <param name="companyId">公司識別碼。</param>
    /// <param name="today">今天（台灣日期）。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>有變更狀態的專案數。</returns>
    public async Task<int> SweepCompanyAsync(Guid companyId, DateOnly today, CancellationToken cancellationToken)
    {
        // 背景工作沒有 JWT，明確切換到這家公司，Global Query Filter 才會限制在它的資料。
        companyContext.UseCompany(companyId);
        // 用在 EF 查詢內必須是 List（陣列在 C# 14 會綁到 ReadOnlySpan 多載而無法轉譯）。
        var statuses = WarrantyRules.AutoManagedStatuses.ToList();
        var projectIds = await db.Projects.AsNoTracking()
            .Where(value => statuses.Contains(value.Status)
                && (db.ProjectWarranties.Any(warranty => warranty.ProjectId == value.Id)
                    || value.Status == ProjectStatuses.UnderWarranty || value.Status == ProjectStatuses.WarrantyExpired))
            .Select(value => value.Id)
            .ToListAsync(cancellationToken);
        var changed = 0;
        foreach (var projectId in projectIds)
        {
            if (await SyncAsync(projectId, null, allowReopen: false, today, cancellationToken) is not null) changed++;
        }
        if (changed > 0) await db.SaveChangesAsync(cancellationToken);
        return changed;
    }
}

/// <summary>
/// 定時依保固到期日推進專案狀態：啟動後立刻掃一次（補上停機期間跨過的到期日），之後每
/// <see cref="QuoteOptions.WarrantySweepSeconds"/> 秒一次。
/// </summary>
/// <remarks>每家公司各用一個 DI scope，公司範圍由 <see cref="WarrantyProjectSync.SweepCompanyAsync"/> 明確指定。</remarks>
public sealed class WarrantyStatusSweeper(IServiceScopeFactory scopes, Microsoft.Extensions.Options.IOptions<QuoteOptions> options, ILogger<WarrantyStatusSweeper> logger) : BackgroundService
{
    /// <summary>啟動後先掃一次，之後依設定的間隔重複；單次失敗只記錄不中止。</summary>
    /// <param name="stoppingToken">主機關閉時取消。</param>
    /// <returns>掃描迴圈的工作。</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(5, options.Value.WarrantySweepSeconds)));
        do
        {
            try
            {
                await SweepAsync(stoppingToken);
            }
            // 只有主機關閉才讓取消例外往外傳；其他來源的取消若中止迴圈，BackgroundService 預設會停掉整個 API。
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(error, "保固到期狀態掃描失敗。");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task SweepAsync(CancellationToken cancellationToken)
    {
        var today = BusinessTime.Today;
        List<Guid> companyIds;
        using (var scope = scopes.CreateScope())
        {
            companyIds = await scope.ServiceProvider.GetRequiredService<QuoteDbContext>().Companies.AsNoTracking()
                .Where(value => value.Status == "active").Select(value => value.Id).ToListAsync(cancellationToken);
        }
        foreach (var companyId in companyIds)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var changed = await scope.ServiceProvider.GetRequiredService<WarrantyProjectSync>().SweepCompanyAsync(companyId, today, cancellationToken);
                if (changed > 0) logger.LogInformation("公司 {CompanyId} 依保固到期日更新了 {Count} 個專案的狀態。", companyId, changed);
            }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(error, "公司 {CompanyId} 的保固到期狀態掃描失敗。", companyId);
            }
        }
    }
}
