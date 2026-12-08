using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QuotePlatform.Api.Infrastructure;
using QuotePlatform.Api.Modules.Common;

namespace QuotePlatform.Api.Modules.Administration;

/// <summary>
/// 稽核日誌查詢參數契約。
/// </summary>
/// <param name="RiskPreset">內控風險快篩：<c>all</c>（全部）／<c>export</c>（匯出與下載）／<c>security</c>（權限與安全）／<c>destructive</c>（刪除與作廢）。</param>
/// <param name="EntityType">異動對象類型篩選（例如 client、quote、role、membership）。</param>
/// <param name="Action">操作動作篩選（例如 create、update、delete、export）。</param>
/// <param name="ActorUserId">操作人員識別碼篩選。</param>
/// <param name="FromDate">起日（台灣時間切日，含當日）。</param>
/// <param name="ToDate">迄日（台灣時間切日，含當日）。</param>
/// <param name="Keyword">關鍵字搜尋（比對 IP、動作、對象類型、操作人帳號／姓名與前後 JSON 內容）。</param>
/// <param name="Sort">排序欄位（預設 createdAt）。</param>
/// <param name="Desc">是否降冪排序（預設 true）。</param>
/// <param name="Page">頁碼（從 1 開始）。</param>
/// <param name="PageSize">每頁筆數（1–200）。</param>
public sealed record AuditLogQuery(
    string? RiskPreset,
    string? EntityType,
    string? Action,
    Guid? ActorUserId,
    DateOnly? FromDate,
    DateOnly? ToDate,
    string? Keyword,
    string? Sort,
    bool? Desc,
    int? Page,
    int? PageSize)
{
    /// <summary>正規化關鍵字。</summary>
    public string? KeywordText => string.IsNullOrWhiteSpace(Keyword) ? null : Keyword.Trim();

    /// <summary>正規化頁碼。</summary>
    public int PageValue => Math.Max(Page ?? 1, 1);

    /// <summary>正規化每頁筆數。</summary>
    public int PageSizeValue => Math.Clamp(PageSize ?? 20, 1, 200);

    /// <summary>略過筆數。</summary>
    public int Skip => (PageValue - 1) * PageSizeValue;
}

/// <summary>
/// 稽核日誌風險分類與內控快篩規則（供查詢端點與 <c>--self-test</c> 共用）。
/// </summary>
public static class AuditLogRules
{
    // 這幾份清單要放進 EF 查詢的 Contains。宣告成 string[] 時，C# 14 會把 array.Contains 綁到
    // MemoryExtensions.Contains(ReadOnlySpan)，EF Core 9 無法翻譯而讓整個列表 500；
    // 宣告成 IReadOnlyList 就一律走 Enumerable.Contains。
    /// <summary>合法的內控風險快篩代碼。</summary>
    public static readonly IReadOnlyList<string> RiskPresets = ["all", "export", "security", "destructive"];

    /// <summary>歸類為資料匯出／下載防外洩監控的動作清單。</summary>
    public static readonly IReadOnlyList<string> ExportActions = ["export", "export_pdf", "export_excel", "download", "public_export_pdf"];

    /// <summary>歸類為權限與安全敏感異動的對象類型清單。</summary>
    public static readonly IReadOnlyList<string> SecurityEntityTypes = ["role", "membership", "user", "company_setting", "user_permission"];

    /// <summary>歸類為權限與安全敏感異動的動作清單。</summary>
    public static readonly IReadOnlyList<string> SecurityActions =
    [
        "replace_permissions",
        "reset_password",
        "change_password",
        "refresh_token_reuse_detected",
        "impersonate",
        "grant_permission",
        "revoke_permission",
    ];

    /// <summary>歸類為刪除、作廢或停用的高破壞性動作清單。</summary>
    public static readonly IReadOnlyList<string> DestructiveActions = ["delete", "void", "deactivate"];

    /// <summary>
    /// 依據對象類型與動作判斷稽核事件風險等級（<c>high</c>／<c>medium</c>／<c>normal</c>）。
    /// </summary>
    /// <param name="entityType">異動對象類型。</param>
    /// <param name="action">操作動作代碼。</param>
    /// <returns>風險等級代碼：<c>high</c>、<c>medium</c> 或 <c>normal</c>。</returns>
    public static string ClassifyRisk(string entityType, string action)
    {
        if (action is "refresh_token_reuse_detected" or "impersonate" or "replace_permissions" or "reset_password"
            || DestructiveActions.Contains(action, StringComparer.Ordinal))
            return "high";

        if (ExportActions.Contains(action, StringComparer.Ordinal)
            || SecurityActions.Contains(action, StringComparer.Ordinal)
            || (SecurityEntityTypes.Contains(entityType, StringComparer.Ordinal) && action != "login"))
            return "medium";

        return "normal";
    }

    /// <summary>
    /// 供 <c>--self-test</c> 驗證風險等級分級邏輯。
    /// </summary>
    public static void AssertExamples()
    {
        if (ClassifyRisk("invoice", "void") != "high") throw new InvalidOperationException("發票作廢應為高風險。");
        if (ClassifyRisk("role", "replace_permissions") != "high") throw new InvalidOperationException("角色權限異動應為高風險。");
        if (ClassifyRisk("client", "export") != "medium") throw new InvalidOperationException("客戶匯出應為中風險。");
        if (ClassifyRisk("quote", "export_pdf") != "medium") throw new InvalidOperationException("報價 PDF 匯出應為中風險。");
        if (ClassifyRisk("user", "login") != "normal") throw new InvalidOperationException("一般登入應為一般風險。");
        if (ClassifyRisk("quote", "create") != "normal") throw new InvalidOperationException("一般建立報價應為一般風險。");
    }
}

/// <summary>
/// 公司稽核日誌查詢與防外洩內控控制器（需 <c>company.audit_logs:read</c> 權限，嚴格限定本公司紀錄）。
/// </summary>
/// <param name="db">資料庫上下文。</param>
[Route("api/admin/audit-logs")]
public sealed class AuditLogsController(QuoteDbContext db) : ScopedControllerBase
{
    /// <summary>
    /// 分頁查詢本公司稽核日誌，支援內控風險快篩、對象類型、操作人、台灣時間日期區間與關鍵字檢索。
    /// </summary>
    /// <param name="query">複合篩選、排序與分頁條件。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>包含總筆數、近 7 日內控摘要統計與稽核日誌列之回應物件。</returns>
    [HttpGet]
    public async Task<ActionResult> List([FromQuery] AuditLogQuery query, CancellationToken cancellationToken)
    {
        if (!TryCompany("company.audit_logs", "read", out var scope)) return Forbidden();
        var companyId = scope.CompanyId!.Value;

        var riskPreset = string.IsNullOrWhiteSpace(query.RiskPreset) ? "all" : query.RiskPreset.Trim();
        if (!AuditLogRules.RiskPresets.Contains(riskPreset, StringComparer.Ordinal))
            return BadRequest(new { message = "風險快篩條件只能是 all、export、security 或 destructive。" });
        if (query.FromDate is DateOnly fromCheck && query.ToDate is DateOnly toCheck && fromCheck > toCheck)
            return BadRequest(new { message = "起日不可晚於迄日。" });

        // AuditLog 未實作 ICompanyOwned（平台層紀錄 CompanyId 為 null），查詢端必須明確鎖定 JWT 的 companyId 防止跨公司讀取。
        var companyLogs = db.AuditLogs.AsNoTracking().Where(value => value.CompanyId == companyId);

        var sevenDaysAgo = BusinessTime.StartOfDay(BusinessTime.Today.AddDays(-6)).ToUniversalTime();
        var recent = companyLogs.Where(value => value.CreatedAt >= sevenDaysAgo);
        var exportCount7d = await recent.CountAsync(value => AuditLogRules.ExportActions.Contains(value.Action), cancellationToken);
        var securityCount7d = await recent.CountAsync(value =>
            (AuditLogRules.SecurityEntityTypes.Contains(value.EntityType) && value.Action != "login")
            || AuditLogRules.SecurityActions.Contains(value.Action), cancellationToken);
        var destructiveCount7d = await recent.CountAsync(value => AuditLogRules.DestructiveActions.Contains(value.Action), cancellationToken);

        var filtered = companyLogs;
        filtered = riskPreset switch
        {
            "export" => filtered.Where(value => AuditLogRules.ExportActions.Contains(value.Action)),
            "security" => filtered.Where(value =>
                (AuditLogRules.SecurityEntityTypes.Contains(value.EntityType) && value.Action != "login")
                || AuditLogRules.SecurityActions.Contains(value.Action)),
            "destructive" => filtered.Where(value => AuditLogRules.DestructiveActions.Contains(value.Action)),
            _ => filtered,
        };

        if (!string.IsNullOrWhiteSpace(query.EntityType))
        {
            var entityType = query.EntityType.Trim();
            filtered = filtered.Where(value => value.EntityType == entityType);
        }

        if (!string.IsNullOrWhiteSpace(query.Action))
        {
            var action = query.Action.Trim();
            filtered = filtered.Where(value => value.Action == action);
        }

        if (query.ActorUserId is Guid actorUserId)
            filtered = filtered.Where(value => value.ActorUserId == actorUserId);

        if (query.FromDate is DateOnly fromDate)
        {
            var fromUtc = BusinessTime.StartOfDay(fromDate).ToUniversalTime();
            filtered = filtered.Where(value => value.CreatedAt >= fromUtc);
        }

        if (query.ToDate is DateOnly toDate)
        {
            var toExclusiveUtc = BusinessTime.StartOfDay(toDate.AddDays(1)).ToUniversalTime();
            filtered = filtered.Where(value => value.CreatedAt < toExclusiveUtc);
        }

        if (query.KeywordText is string keyword)
        {
            var matchedUserIds = await db.CompanyMemberships.AsNoTracking()
                .Where(value => value.User.DisplayName.Contains(keyword) || value.User.Account.Contains(keyword))
                .Select(value => value.UserId)
                .ToListAsync(cancellationToken);

            filtered = filtered.Where(value =>
                value.EntityType.Contains(keyword)
                || value.Action.Contains(keyword)
                || (value.Ip != null && value.Ip.Contains(keyword))
                || (value.BeforeJson != null && value.BeforeJson.Contains(keyword))
                || (value.AfterJson != null && value.AfterJson.Contains(keyword))
                || (value.ActorUserId != null && matchedUserIds.Contains(value.ActorUserId.Value)));
        }

        var desc = query.Desc ?? true;
        filtered = query.Sort switch
        {
            "entityType" => desc ? filtered.OrderByDescending(value => value.EntityType).ThenByDescending(value => value.CreatedAt) : filtered.OrderBy(value => value.EntityType).ThenByDescending(value => value.CreatedAt),
            "action" => desc ? filtered.OrderByDescending(value => value.Action).ThenByDescending(value => value.CreatedAt) : filtered.OrderBy(value => value.Action).ThenByDescending(value => value.CreatedAt),
            _ => desc ? filtered.OrderByDescending(value => value.CreatedAt) : filtered.OrderBy(value => value.CreatedAt),
        };

        var total = await filtered.CountAsync(cancellationToken);
        var rows = await filtered
            .Skip(query.Skip)
            .Take(query.PageSizeValue)
            .Select(value => new
            {
                value.Id,
                value.CreatedAt,
                value.ActorUserId,
                value.EntityType,
                value.EntityId,
                value.Action,
                value.Ip,
                value.BeforeJson,
                value.AfterJson,
            })
            .ToListAsync(cancellationToken);

        var actorIds = rows.Where(value => value.ActorUserId is not null).Select(value => value.ActorUserId!.Value).Distinct().ToList();
        var actors = actorIds.Count == 0
            ? new Dictionary<Guid, (string Name, string Account)>()
            : (await db.Users.AsNoTracking()
                .Where(value => actorIds.Contains(value.Id))
                .Select(value => new { value.Id, value.DisplayName, value.Account })
                .ToListAsync(cancellationToken))
                .ToDictionary(value => value.Id, value => (Name: value.DisplayName, value.Account));

        return Ok(new
        {
            total,
            page = query.PageValue,
            pageSize = query.PageSizeValue,
            stats = new
            {
                exportCount7d,
                securityCount7d,
                destructiveCount7d,
            },
            items = rows.Select(value =>
            {
                (string Name, string Account) actor = default;
                var hasActor = value.ActorUserId is Guid actorId && actors.TryGetValue(actorId, out actor);
                return new
                {
                    value.Id,
                    value.CreatedAt,
                    value.ActorUserId,
                    actorName = hasActor ? actor.Name : value.ActorUserId is null ? "系統" : "已移除帳號",
                    actorAccount = hasActor ? actor.Account : null,
                    value.EntityType,
                    value.EntityId,
                    value.Action,
                    riskLevel = AuditLogRules.ClassifyRisk(value.EntityType, value.Action),
                    value.Ip,
                    value.BeforeJson,
                    value.AfterJson,
                };
            }),
        });
    }
}
