using Microsoft.EntityFrameworkCore;
using QuotePlatform.Api.Infrastructure;
using QuotePlatform.Api.Modules.Common;

namespace QuotePlatform.Api.Modules.FollowUps;

/// <summary>專案跟進紀錄：專案內列表、聯絡人、新增修改刪除、標示完成與重新開啟，以及專案跟進狀態的重算。</summary>
/// <remarks>
/// 可見範圍一律經 <see cref="ProjectAccessService"/>，看不到專案回 404。
/// 專案的 LastFollowUpAt／NextFollowUpOn 只由 <see cref="SaveAndRecalculateAsync"/> 寫入。
/// </remarks>
public sealed class FollowUpService(QuoteDbContext db, ProjectAccessService access, AuditService audit)
{
    /// <summary>
    /// 查詢專案內的跟進紀錄（最新一筆在前）。
    /// </summary>
    /// <param name="scope">目前使用者範圍。</param>
    /// <param name="projectId">專案識別碼。</param>
    /// <param name="type">類型篩選；null 表示全部。</param>
    /// <param name="status">處理狀態篩選（pending、done）；null 表示全部。</param>
    /// <param name="query">關鍵字（主旨、內容、對象）與分頁。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>
    /// 分頁結果、寫入旗標與專案目前的跟進狀態；<c>pending</c> 是這個專案全部的待處理紀錄（約定日期由近到遠，不受篩選與分頁影響），
    /// 畫面用它列出所有要處理的事。
    /// </returns>
    public async Task<ServiceResult<object>> ListByProjectAsync(RequestScope scope, Guid projectId, string? type, string? status, ListQuery query, CancellationToken cancellationToken)
    {
        var project = await access.GetAsync(scope, projectId, track: false, cancellationToken);
        if (project is null) return ServiceResult<object>.NotFound("找不到專案。");
        type = FollowUpRules.Clean(type);
        if (type is not null && !FollowUpTypes.All.Contains(type)) return ServiceResult<object>.BadRequest("跟進類型不正確。");
        status = FollowUpRules.Clean(status);
        if (status is not null && !FollowUpStatuses.All.Contains(status)) return ServiceResult<object>.BadRequest("處理狀態不正確。");

        var rows = db.ProjectFollowUps.AsNoTracking().Where(value => value.ProjectId == projectId);
        if (type is not null) rows = rows.Where(value => value.Type == type);
        if (status is not null) rows = rows.Where(value => value.Status == status);
        if (query.KeywordText is string keyword)
        {
            rows = rows.Where(value => value.Summary.Contains(keyword)
                || (value.Content != null && value.Content.Contains(keyword))
                || (value.ContactName != null && value.ContactName.Contains(keyword)));
        }
        var total = await rows.CountAsync(cancellationToken);
        var items = await ToItems(rows.LatestFirst().Skip(query.Skip).Take(query.PageSizeValue)).ToListAsync(cancellationToken);
        var writable = project.Project.Status != ProjectStatuses.Closed;
        return ServiceResult<object>.Ok(new
        {
            canCreate = writable && project.CanWriteChild(scope, "followups", "create"),
            canUpdate = writable && project.CanWriteChild(scope, "followups"),
            canDelete = writable && project.CanWriteChild(scope, "followups", "delete"),
            total,
            page = query.PageValue,
            pageSize = query.PageSizeValue,
            items,
            pending = await ToItems(db.ProjectFollowUps.AsNoTracking()
                .Where(value => value.ProjectId == projectId && value.Status == FollowUpStatuses.Pending)
                .OrderBy(value => value.NextFollowUpOn).ThenBy(value => value.NextFollowUpTime).ThenBy(value => value.CreatedAt).ThenBy(value => value.Id)).ToListAsync(cancellationToken),
            project = await StateAsync(projectId, cancellationToken),
        });
    }

    /// <summary>
    /// 跨專案跟進紀錄總表：目前使用者看得到的專案內的所有紀錄。
    /// </summary>
    /// <param name="scope">目前使用者範圍。</param>
    /// <param name="query">篩選、排序與分頁條件。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns><c>{ total, page, pageSize, items }</c>；每筆附專案摘要與客戶名稱。</returns>
    /// <remarks>部門篩選含下層部門，且仍在資料範圍內（先套 VisibleProjects 再篩部門），與 Dashboard 相同。</remarks>
    public async Task<ServiceResult<object>> SearchAsync(RequestScope scope, FollowUpSearchQuery query, CancellationToken cancellationToken)
    {
        if (query.From is DateOnly from && query.To is DateOnly to && from > to) return ServiceResult<object>.BadRequest("起始日期不可晚於結束日期。");
        var type = FollowUpRules.Clean(query.Type);
        if (type is not null && !FollowUpTypes.All.Contains(type)) return ServiceResult<object>.BadRequest("跟進類型不正確。");
        var status = FollowUpRules.Clean(query.Status);
        if (status is not null && !FollowUpStatuses.All.Contains(status)) return ServiceResult<object>.BadRequest("處理狀態不正確。");

        var projects = access.VisibleProjects(scope);
        if (query.DepartmentId is Guid departmentId)
        {
            projects = projects.Where(project => db.DepartmentClosures.Any(path => path.AncestorId == departmentId && path.DescendantId == project.DepartmentId));
        }
        if (query.ProjectId is Guid projectId) projects = projects.Where(project => project.Id == projectId);

        var rows = db.ProjectFollowUps.AsNoTracking().Where(value => projects.Any(project => project.Id == value.ProjectId));
        if (type is not null) rows = rows.Where(value => value.Type == type);
        if (status is not null) rows = rows.Where(value => value.Status == status);
        if (query.CreatedBy is Guid createdBy) rows = rows.Where(value => value.CreatedBy == createdBy);
        if (query.From is DateOnly fromDate)
        {
            var fromAt = BusinessTime.StartOfDay(fromDate);
            rows = rows.Where(value => value.CreatedAt >= fromAt);
        }
        if (query.To is DateOnly toDate)
        {
            var toAt = BusinessTime.StartOfDay(toDate.AddDays(1));
            rows = rows.Where(value => value.CreatedAt < toAt);
        }
        if (FollowUpRules.Clean(query.Keyword) is string keyword)
        {
            rows = rows.Where(value => value.Summary.Contains(keyword)
                || (value.Content != null && value.Content.Contains(keyword))
                || (value.ContactName != null && value.ContactName.Contains(keyword))
                || db.Projects.Any(project => project.Id == value.ProjectId
                    && (project.ProjectNo.Contains(keyword) || project.Name.Contains(keyword) || project.Client.Name.Contains(keyword)
                        || (project.Client.ShortName != null && project.Client.ShortName.Contains(keyword)))));
        }

        var pageSize = Math.Clamp(query.PageSize ?? 20, 1, 200);
        var page = Math.Max(query.Page ?? 1, 1);
        var total = await rows.CountAsync(cancellationToken);
        // 依約定日期排序時，沒有約定日期的不論升降冪都排最後，同一天再依記錄時間新到舊。
        var sorted = (query.Sort == "nextFollowUpOn", query.Desc ?? true) switch
        {
            (true, true) => rows.OrderBy(value => value.NextFollowUpOn == null).ThenByDescending(value => value.NextFollowUpOn).ThenByDescending(value => value.NextFollowUpTime).ThenByDescending(value => value.CreatedAt).ThenByDescending(value => value.Id),
            (true, false) => rows.OrderBy(value => value.NextFollowUpOn == null).ThenBy(value => value.NextFollowUpOn).ThenBy(value => value.NextFollowUpTime).ThenByDescending(value => value.CreatedAt).ThenByDescending(value => value.Id),
            (false, false) => rows.OrderBy(value => value.CreatedAt).ThenBy(value => value.Id),
            _ => rows.LatestFirst(),
        };
        var items = await ToItems(sorted.Skip((page - 1) * pageSize).Take(pageSize)).ToListAsync(cancellationToken);

        var projectIds = items.Select(value => value.ProjectId).Distinct().ToList();
        var info = await db.Projects.AsNoTracking()
            .Where(project => projectIds.Contains(project.Id))
            .Select(project => new { project.Id, project.ProjectNo, project.Name, project.Status, project.NextFollowUpOn, ClientName = project.Client.Name })
            .ToDictionaryAsync(value => value.Id, cancellationToken);

        return ServiceResult<object>.Ok(new
        {
            total,
            page,
            pageSize,
            items = items.Select(item =>
            {
                var project = info.GetValueOrDefault(item.ProjectId);
                return new
                {
                    item.Id,
                    item.ProjectId,
                    item.Type,
                    item.ContactId,
                    item.ContactName,
                    item.Summary,
                    item.Content,
                    item.NextFollowUpOn,
                    item.NextFollowUpTime,
                    item.Status,
                    item.CompletedAt,
                    item.CompletedBy,
                    item.CreatedBy,
                    item.CreatedAt,
                    item.UpdatedBy,
                    item.UpdatedAt,
                    project = project is null ? null : new { project.Id, project.ProjectNo, project.Name, project.Status, project.NextFollowUpOn },
                    clientName = project?.ClientName,
                };
            }),
        });
    }

    /// <summary>
    /// 專案客戶的聯絡人，供表單下拉選單遠端查詢。
    /// </summary>
    /// <param name="scope">目前使用者範圍。</param>
    /// <param name="projectId">專案識別碼。</param>
    /// <param name="keyword">比對姓名與職稱；null 表示不篩選。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>最多 20 筆聯絡人（id、name、title）。</returns>
    /// <remarks>不呼叫客戶 API：客戶依客戶部門判斷可見範圍，專案成員可能看得到專案卻看不到客戶。</remarks>
    public async Task<ServiceResult<object>> ContactsAsync(RequestScope scope, Guid projectId, string? keyword, CancellationToken cancellationToken)
    {
        var project = await access.GetAsync(scope, projectId, track: false, cancellationToken);
        if (project is null) return ServiceResult<object>.NotFound("找不到專案。");
        var contacts = db.ClientContacts.AsNoTracking().Where(value => value.ClientId == project.Project.ClientId);
        if (FollowUpRules.Clean(keyword) is string text) contacts = contacts.Where(value => value.Name.Contains(text) || (value.Title != null && value.Title.Contains(text)));
        return ServiceResult<object>.Ok(await contacts
            .OrderByDescending(value => value.IsPrimary).ThenBy(value => value.SortOrder).ThenBy(value => value.Name)
            .Take(20)
            .Select(value => new { value.Id, value.Name, value.Title })
            .ToListAsync(cancellationToken));
    }

    /// <summary>
    /// 新增跟進紀錄並重算專案的跟進狀態；可同時把同專案的其他待處理紀錄標為已完成。
    /// </summary>
    /// <param name="scope">目前使用者範圍。</param>
    /// <param name="projectId">專案識別碼。</param>
    /// <param name="input">紀錄內容。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>201 與 <c>{ item, project }</c>。</returns>
    /// <remarks>
    /// 有約定日期的新紀錄是待處理；沒有約定日期的只是單純記錄（已完成、不提醒）。
    /// <see cref="FollowUpInput.CompleteIds"/> 與新紀錄在同一個交易內寫入，需要同時具備修改權限。
    /// </remarks>
    public async Task<ServiceResult<object>> CreateAsync(RequestScope scope, Guid projectId, FollowUpInput input, CancellationToken cancellationToken)
    {
        var project = await access.GetAsync(scope, projectId, track: false, cancellationToken);
        if (project is null) return ServiceResult<object>.NotFound("找不到專案。");
        if (Denied(scope, project, "create") is { } denied) return denied;
        if (await ValidateAsync(project.Project, input, cancellationToken) is string error) return ServiceResult<object>.BadRequest(error);

        var row = new ProjectFollowUp { ProjectId = projectId, CreatedBy = scope.UserId };
        await ApplyAsync(row, input, isNew: true, cancellationToken);
        db.ProjectFollowUps.Add(row);
        audit.Add(scope.CompanyId, scope.UserId, "project_followup", row.Id, "create", after: Snapshot(row));

        // 用 List 而不是陣列：.NET 10 對陣列的 Contains 會改走 ReadOnlySpan 的擴充方法，EF Core 無法翻譯。
        var completeIds = (input.CompleteIds ?? []).Distinct().ToList();
        if (completeIds.Count > 0)
        {
            if (!project.CanWriteChild(scope, "followups", "update")) return ServiceResult<object>.Forbidden("您沒有修改跟進紀錄的權限，無法同時標為已完成。");
            var targets = await db.ProjectFollowUps.Where(value => value.ProjectId == projectId && completeIds.Contains(value.Id)).ToListAsync(cancellationToken);
            if (targets.Count != completeIds.Count || targets.Any(value => value.Status != FollowUpStatuses.Pending))
            {
                return ServiceResult<object>.BadRequest("要標為已完成的待處理紀錄不存在，或已經完成。");
            }
            var now = DateTimeOffset.UtcNow;
            foreach (var target in targets)
            {
                MarkDone(target, scope.UserId, now);
                audit.Add(scope.CompanyId, scope.UserId, "project_followup", target.Id, "complete", after: new { viaNewRecord = row.Id });
            }
        }

        var state = await SaveAndRecalculateAsync(projectId, cancellationToken);
        return ServiceResult<object>.Created(new { item = await ItemAsync(row.Id, cancellationToken), project = state });
    }

    /// <summary>
    /// 修改跟進紀錄並重算專案的跟進狀態；改了約定日期會重新回到待處理，清掉日期則變成單純記錄。
    /// </summary>
    /// <param name="scope">目前使用者範圍。</param>
    /// <param name="id">跟進紀錄識別碼。</param>
    /// <param name="input">紀錄內容。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns><c>{ item, project }</c>。</returns>
    public async Task<ServiceResult<object>> UpdateAsync(RequestScope scope, Guid id, FollowUpInput input, CancellationToken cancellationToken)
    {
        var row = await db.ProjectFollowUps.SingleOrDefaultAsync(value => value.Id == id, cancellationToken);
        if (row is null) return ServiceResult<object>.NotFound("找不到跟進紀錄。");
        var project = await access.GetAsync(scope, row.ProjectId, track: false, cancellationToken);
        if (project is null) return ServiceResult<object>.NotFound("找不到跟進紀錄。");
        if (Denied(scope, project, "update") is { } denied) return denied;
        if (await ValidateAsync(project.Project, input, cancellationToken) is string error) return ServiceResult<object>.BadRequest(error);

        var before = Snapshot(row);
        await ApplyAsync(row, input, isNew: false, cancellationToken);
        row.UpdatedBy = scope.UserId;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        audit.Add(scope.CompanyId, scope.UserId, "project_followup", row.Id, "update", before, Snapshot(row));
        var state = await SaveAndRecalculateAsync(row.ProjectId, cancellationToken);
        return ServiceResult<object>.Ok(new { item = await ItemAsync(row.Id, cancellationToken), project = state });
    }

    /// <summary>
    /// 標示一筆待處理紀錄已完成；到期通知與待辦隨之消失。
    /// </summary>
    /// <param name="scope">目前使用者範圍。</param>
    /// <param name="id">跟進紀錄識別碼。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns><c>{ item, project }</c>；這筆本來就不是待處理時回 400。</returns>
    public async Task<ServiceResult<object>> CompleteAsync(RequestScope scope, Guid id, CancellationToken cancellationToken)
    {
        var row = await db.ProjectFollowUps.SingleOrDefaultAsync(value => value.Id == id, cancellationToken);
        if (row is null) return ServiceResult<object>.NotFound("找不到跟進紀錄。");
        var project = await access.GetAsync(scope, row.ProjectId, track: false, cancellationToken);
        if (project is null) return ServiceResult<object>.NotFound("找不到跟進紀錄。");
        if (Denied(scope, project, "update") is { } denied) return denied;
        if (row.Status != FollowUpStatuses.Pending) return ServiceResult<object>.BadRequest("這筆待辦已經完成。");

        MarkDone(row, scope.UserId, DateTimeOffset.UtcNow);
        audit.Add(scope.CompanyId, scope.UserId, "project_followup", row.Id, "complete", after: new { row.NextFollowUpOn });
        var state = await SaveAndRecalculateAsync(row.ProjectId, cancellationToken);
        return ServiceResult<object>.Ok(new { item = await ItemAsync(row.Id, cancellationToken), project = state });
    }

    /// <summary>
    /// 把已完成的紀錄重新開啟為待處理；沒有約定日期的單純記錄不能開啟。
    /// </summary>
    /// <param name="scope">目前使用者範圍。</param>
    /// <param name="id">跟進紀錄識別碼。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns><c>{ item, project }</c>。</returns>
    public async Task<ServiceResult<object>> ReopenAsync(RequestScope scope, Guid id, CancellationToken cancellationToken)
    {
        var row = await db.ProjectFollowUps.SingleOrDefaultAsync(value => value.Id == id, cancellationToken);
        if (row is null) return ServiceResult<object>.NotFound("找不到跟進紀錄。");
        var project = await access.GetAsync(scope, row.ProjectId, track: false, cancellationToken);
        if (project is null) return ServiceResult<object>.NotFound("找不到跟進紀錄。");
        if (Denied(scope, project, "update") is { } denied) return denied;
        if (row.Status != FollowUpStatuses.Done) return ServiceResult<object>.BadRequest("這筆待辦還沒有完成。");
        if (row.NextFollowUpOn is null) return ServiceResult<object>.BadRequest("沒有約定日期的紀錄只是單純記錄；請先編輯並填入約定日期。");

        row.Status = FollowUpStatuses.Pending;
        row.CompletedAt = null;
        row.CompletedBy = null;
        audit.Add(scope.CompanyId, scope.UserId, "project_followup", row.Id, "reopen", after: new { row.NextFollowUpOn });
        var state = await SaveAndRecalculateAsync(row.ProjectId, cancellationToken);
        return ServiceResult<object>.Ok(new { item = await ItemAsync(row.Id, cancellationToken), project = state });
    }

    /// <summary>
    /// 刪除（軟刪除）跟進紀錄；它的待辦與通知一併消失。
    /// </summary>
    /// <param name="scope">目前使用者範圍。</param>
    /// <param name="id">跟進紀錄識別碼。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns><c>{ project }</c>。</returns>
    public async Task<ServiceResult<object>> DeleteAsync(RequestScope scope, Guid id, CancellationToken cancellationToken)
    {
        var row = await db.ProjectFollowUps.SingleOrDefaultAsync(value => value.Id == id, cancellationToken);
        if (row is null) return ServiceResult<object>.NotFound("找不到跟進紀錄。");
        var project = await access.GetAsync(scope, row.ProjectId, track: false, cancellationToken);
        if (project is null) return ServiceResult<object>.NotFound("找不到跟進紀錄。");
        if (Denied(scope, project, "delete") is { } denied) return denied;

        row.IsDeleted = true;
        row.DeletedAt = DateTimeOffset.UtcNow;
        audit.Add(scope.CompanyId, scope.UserId, "project_followup", row.Id, "delete", Snapshot(row));
        return ServiceResult<object>.Ok(new { project = await SaveAndRecalculateAsync(row.ProjectId, cancellationToken) });
    }

    /// <summary>
    /// 取得專案目前要做的事：約定日期最早的那筆待處理紀錄的主旨。
    /// </summary>
    /// <param name="projectId">專案識別碼。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>主旨；沒有待處理紀錄時為 null。</returns>
    public Task<string?> NextActionAsync(Guid projectId, CancellationToken cancellationToken) =>
        db.ProjectFollowUps.AsNoTracking()
            .Where(value => value.ProjectId == projectId && value.Status == FollowUpStatuses.Pending && value.NextFollowUpOn != null)
            .OrderBy(value => value.NextFollowUpOn).ThenBy(value => value.NextFollowUpTime).ThenBy(value => value.CreatedAt).ThenBy(value => value.Id)
            .Select(value => (string?)value.Summary).FirstOrDefaultAsync(cancellationToken);

    private static ServiceResult<object>? Denied(RequestScope scope, ProjectAccess project, string action)
    {
        if (!project.CanWriteChild(scope, "followups", action)) return ServiceResult<object>.Forbidden("您對此專案的跟進紀錄只有檢視權限。");
        return project.Project.Status == ProjectStatuses.Closed ? ServiceResult<object>.BadRequest("已結案的專案不可修改。") : null;
    }

    private static void MarkDone(ProjectFollowUp row, Guid userId, DateTimeOffset now)
    {
        row.Status = FollowUpStatuses.Done;
        row.CompletedAt = now;
        row.CompletedBy = userId;
    }

    private async Task<string?> ValidateAsync(Project project, FollowUpInput input, CancellationToken cancellationToken)
    {
        if (FollowUpRules.Validate(input) is string error) return error;
        if (input.ContactId is Guid contactId && !await db.ClientContacts.AnyAsync(value => value.Id == contactId && value.ClientId == project.ClientId, cancellationToken))
        {
            return "聯絡人不屬於此專案的客戶。";
        }
        return null;
    }

    private async Task ApplyAsync(ProjectFollowUp row, FollowUpInput input, bool isNew, CancellationToken cancellationToken)
    {
        row.Type = input.Type!;
        row.ContactId = input.ContactId;
        // 選了聯絡人就存它當下的姓名：聯絡人日後改名或刪除，紀錄仍保留當時的對象。
        row.ContactName = input.ContactId is Guid contactId
            ? await db.ClientContacts.Where(value => value.Id == contactId).Select(value => value.Name).SingleAsync(cancellationToken)
            : FollowUpRules.Clean(input.ContactName);
        row.Summary = input.Summary!.Trim();
        row.Content = FollowUpRules.Clean(input.Content);

        // 狀態跟著約定日期走：沒有日期只是單純記錄（已完成）；新增或改了日期代表重新排定，回到待處理。
        // 只改主旨等其他欄位時狀態不變，已完成的紀錄不會被改回待處理。
        var time = input.NextFollowUpOn is null || input.NextFollowUpTime is not TimeOnly value ? (TimeOnly?)null : new TimeOnly(value.Hour, value.Minute);
        var dateChanged = row.NextFollowUpOn != input.NextFollowUpOn || row.NextFollowUpTime != time;
        row.NextFollowUpOn = input.NextFollowUpOn;
        row.NextFollowUpTime = time;
        if (input.NextFollowUpOn is null)
        {
            row.Status = FollowUpStatuses.Done;
        }
        else if (isNew || dateChanged)
        {
            row.Status = FollowUpStatuses.Pending;
            row.CompletedAt = null;
            row.CompletedBy = null;
        }
    }

    /// <summary>寫入紀錄後在同一個交易內重算專案的跟進狀態。</summary>
    /// <remarks>
    /// 先以不改值的 UPDATE 鎖住專案列，同一專案的並行寫入會在這裡排隊；否則兩邊各自插入紀錄後，
    /// 又互等對方未提交的列與專案列鎖，在 REPEATABLE READ 下會死結（MariaDB 1213）。
    /// 重算是單一 UPDATE 加子查詢：最後跟進時間取最新建立的一筆，下次聯絡日取所有待處理紀錄中最早的約定日期。
    /// </remarks>
    private async Task<FollowUpProjectState> SaveAndRecalculateAsync(Guid projectId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Projects.Where(value => value.Id == projectId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(value => value.LastFollowUpAt, value => value.LastFollowUpAt), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        var latest = db.ProjectFollowUps.Where(value => value.ProjectId == projectId).LatestFirst();
        var pending = db.ProjectFollowUps.Where(value => value.ProjectId == projectId && value.Status == FollowUpStatuses.Pending && value.NextFollowUpOn != null);
        await db.Projects.Where(value => value.Id == projectId).ExecuteUpdateAsync(setters => setters
            .SetProperty(value => value.LastFollowUpAt, value => latest.Select(row => (DateTimeOffset?)row.CreatedAt).FirstOrDefault())
            .SetProperty(value => value.NextFollowUpOn, value => pending.OrderBy(row => row.NextFollowUpOn).Select(row => row.NextFollowUpOn).FirstOrDefault()),
            cancellationToken);
        await RemoveStaleNotificationsAsync(projectId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await StateAsync(projectId, cancellationToken);
    }

    /// <summary>
    /// 刪掉這個專案已經不需要處理的到期通知：來源待辦已完成、已刪除，或約定日期已改成別天。
    /// </summary>
    /// <remarks>
    /// 完成、改期、刪除之後舊通知已經沒有意義；在同一交易裡直接刪除，
    /// 之後重新開啟或改回同一個日期時才會重新通知，而不是沿用舊的（可能已讀的）通知。
    /// </remarks>
    private async Task RemoveStaleNotificationsAsync(Guid projectId, CancellationToken cancellationToken)
    {
        await db.Notifications
            .Where(value => value.ProjectId == projectId && value.Type == NotificationTypes.FollowUpDue
                && !db.ProjectFollowUps.Any(row => row.Id == value.SourceId && row.Status == FollowUpStatuses.Pending && row.NextFollowUpOn == value.DueOn))
            .ExecuteDeleteAsync(cancellationToken);
    }

    private async Task<FollowUpProjectState> StateAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var project = await db.Projects.AsNoTracking().Where(value => value.Id == projectId).Select(value => new { value.LastFollowUpAt, value.NextFollowUpOn }).SingleAsync(cancellationToken);
        var pendingCount = await db.ProjectFollowUps.AsNoTracking().CountAsync(value => value.ProjectId == projectId && value.Status == FollowUpStatuses.Pending, cancellationToken);
        var nextAction = pendingCount == 0 ? null : await NextActionAsync(projectId, cancellationToken);
        return new FollowUpProjectState(project.LastFollowUpAt, project.NextFollowUpOn, nextAction, pendingCount);
    }

    private Task<FollowUpItem> ItemAsync(Guid id, CancellationToken cancellationToken) =>
        ToItems(db.ProjectFollowUps.AsNoTracking().Where(value => value.Id == id)).SingleAsync(cancellationToken);

    /// <summary>轉成回傳格式；撰寫人、完成者與修改人的姓名以子查詢取得（users 不受公司過濾）。</summary>
    internal IQueryable<FollowUpItem> ToItems(IQueryable<ProjectFollowUp> rows) => rows.Select(value => new FollowUpItem(
        value.Id,
        value.ProjectId,
        value.Type,
        value.ContactId,
        value.ContactName,
        value.Summary,
        value.Content,
        value.NextFollowUpOn,
        value.NextFollowUpTime,
        value.Status,
        value.CompletedAt,
        value.CompletedBy == null ? null : new FollowUpUser(value.CompletedBy.Value, db.Users.Where(user => user.Id == value.CompletedBy).Select(user => user.DisplayName).FirstOrDefault()),
        new FollowUpUser(value.CreatedBy, db.Users.Where(user => user.Id == value.CreatedBy).Select(user => user.DisplayName).FirstOrDefault()),
        value.CreatedAt,
        value.UpdatedBy == null ? null : new FollowUpUser(value.UpdatedBy.Value, db.Users.Where(user => user.Id == value.UpdatedBy).Select(user => user.DisplayName).FirstOrDefault()),
        value.UpdatedAt));

    private static object Snapshot(ProjectFollowUp row) => new
    {
        row.Type,
        row.ContactId,
        row.ContactName,
        row.Summary,
        row.Content,
        row.NextFollowUpOn,
        row.NextFollowUpTime,
        row.Status,
    };
}
