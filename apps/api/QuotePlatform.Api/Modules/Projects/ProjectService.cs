using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using QuotePlatform.Api.Infrastructure;
using QuotePlatform.Api.Modules.Common;
using QuotePlatform.Api.Modules.FollowUps;

namespace QuotePlatform.Api.Modules.Projects;

/// <summary>專案搜尋、CRUD、狀態流程與成員。</summary>
public sealed class ProjectService(QuoteDbContext db, ProjectAccessService access, ClientAccessService clientAccess, NumberSequenceService numbers, AuditService audit, FollowUpService followUps, ProjectOverviewService overviews)
{
    private static readonly string[] SortFields = ["createdAt", "projectNo", "name", "orderDate", "endDate", "expectedAmount", "contractAmount", "orderAmount", "status", "nextFollowUpOn", "lastFollowUpAt"];
    private async Task<bool> IsDeletableAsync(Project project, CancellationToken cancellationToken) =>
        project.Status == ProjectStatuses.Lost
        || (project.Status == ProjectStatuses.Evaluating && !await db.Quotes.AnyAsync(value => value.ProjectId == project.Id, cancellationToken));

    private static readonly string[] FollowUpSortFields = ["nextFollowUpOn", "lastFollowUpAt"];

    public async Task<ServiceResult<object>> SearchAsync(RequestScope scope, ProjectSearchQuery query, CancellationToken cancellationToken)
    {
        if (query.From is DateOnly from && query.To is DateOnly to && from > to) return ServiceResult<object>.BadRequest("起始日期不可晚於結束日期。");
        if (query.AmountMin > query.AmountMax) return ServiceResult<object>.BadRequest("金額下限不可大於上限。");
        // 用 List 而非陣列：C# 14 會把 array.Contains 綁到 ReadOnlySpan 多載，EF Core 9 無法轉成 SQL IN。
        var statuses = (query.Status ?? []).Where(value => !string.IsNullOrWhiteSpace(value)).Distinct().ToList();
        if (statuses.Any(value => !ProjectStatuses.All.Contains(value))) return ServiceResult<object>.BadRequest("專案狀態不正確。");
        // 沒有 followups:read 的人不能藉由篩選或排序推敲出跟進紀錄，所以直接忽略這些參數。
        var canReadFollowUps = scope.Has("followups", "read");
        var followUp = canReadFollowUps ? FollowUpRules.Clean(query.FollowUp) : null;
        if (followUp is not null && !FollowUpRules.FilterValues.Contains(followUp)) return ServiceResult<object>.BadRequest("跟進狀態不正確。");
        var sort = canReadFollowUps || !FollowUpSortFields.Contains(query.Sort) ? query.Sort : null;
        // 訂單合計與下單日同理：沒有 orders:read 的人不能靠排序推敲訂單金額或有沒有訂單。
        var canOrders = scope.Has("orders", "read");
        if (!canOrders && sort is "orderAmount" or "orderDate") sort = null;

        // 除了狀態以外的條件先套用，供狀態分頁籤計數；再套狀態取得列表。
        var filtered = ApplyFollowUpFilter(ApplyFilters(access.VisibleProjects(scope).AsNoTracking(), scope, query), followUp);
        var statusCounts = await filtered.GroupBy(value => value.Status).Select(group => new { Status = group.Key, Count = group.Count() }).ToDictionaryAsync(value => value.Status, value => value.Count, cancellationToken);
        if (statuses.Count > 0) filtered = filtered.Where(value => statuses.Contains(value.Status));

        var pageSize = Math.Clamp(query.PageSize ?? 20, 1, 200);
        var page = Math.Max(query.Page ?? 1, 1);
        var total = await filtered.CountAsync(cancellationToken);
        var sumExpected = await filtered.SumAsync(value => value.ExpectedAmount ?? 0, cancellationToken);
        var sumContract = await filtered.SumAsync(value => value.ContractAmount ?? 0, cancellationToken);
        decimal? sumOrder = canOrders
            ? await db.ProjectOrders.Where(ProjectScheduleRules.ActiveOrder).Where(order => filtered.Select(value => value.Id).Contains(order.ProjectId))
                .SumAsync(order => (decimal?)order.Amount, cancellationToken) ?? 0
            : null;

        // 下單日、訂單合計與完成時間以相關子查詢隨列表一次取回（單一 SQL，不逐筆查詢）；完成日要依狀態與台灣時間換算，所以最後在記憶體組裝。
        var rows = await Sort(filtered, sort, query.Desc ?? true)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(value => new
            {
                Item = new ProjectListItem
                {
                    Id = value.Id,
                    ProjectNo = value.ProjectNo,
                    Name = value.Name,
                    Status = value.Status,
                    Client = new ProjectListClient(value.Client.Id, value.Client.Code, value.Client.Name),
                    DepartmentId = value.DepartmentId,
                    DepartmentName = db.Departments.Where(department => department.Id == value.DepartmentId).Select(department => department.Name).FirstOrDefault(),
                    Owner = new ProjectListOwner(value.Owner.Id, value.Owner.DisplayName),
                    EndDate = value.EndDate,
                    OrderDate = canOrders
                        ? db.ProjectOrders.Where(order => order.ProjectId == value.Id).Where(ProjectScheduleRules.ActiveOrder).Min(order => (DateOnly?)order.OrderDate)
                        : null,
                    ExpectedAmount = value.ExpectedAmount,
                    ContractAmount = value.ContractAmount,
                    ContractTotal = value.ContractTotal,
                    // EF 會把空集合的 SUM 包成 COALESCE(…, 0)，所以要先判斷有沒有有效訂單，沒有時回 null（畫面顯示「—」而不是 0）。
                    OrderAmount = canOrders && db.ProjectOrders.Where(order => order.ProjectId == value.Id).Where(ProjectScheduleRules.ActiveOrder).Any()
                        ? db.ProjectOrders.Where(order => order.ProjectId == value.Id).Where(ProjectScheduleRules.ActiveOrder).Sum(order => (decimal?)order.Amount)
                        : null,
                    OrderTotal = canOrders && db.ProjectOrders.Where(order => order.ProjectId == value.Id).Where(ProjectScheduleRules.ActiveOrder).Any()
                        ? db.ProjectOrders.Where(order => order.ProjectId == value.Id).Where(ProjectScheduleRules.ActiveOrder).Sum(order => (decimal?)order.Total)
                        : null,
                    Currency = value.Currency,
                    CreatedAt = value.CreatedAt,
                    MemberCount = value.Members.Count,
                    LastFollowUpAt = canReadFollowUps ? value.LastFollowUpAt : null,
                    NextFollowUpOn = canReadFollowUps ? value.NextFollowUpOn : null,
                },
                CompletedAt = db.ProjectStatusHistories.Where(history => history.ProjectId == value.Id).Where(ProjectScheduleRules.EnteredCompleted).Max(history => (DateTimeOffset?)history.ChangedAt),
            })
            .ToListAsync(cancellationToken);
        var items = rows.Select(row => row.Item with { CompletedOn = ProjectScheduleRules.CompletedOn(row.Item.Status, row.CompletedAt) }).ToList();
        return ServiceResult<object>.Ok(new
        {
            total,
            page,
            pageSize,
            statusCounts,
            sumExpectedAmount = sumExpected,
            sumContractAmount = sumContract,
            sumOrderAmount = sumOrder,
            items,
        });
    }

    public async Task<ServiceResult<object>> GetAsync(RequestScope scope, Guid projectId, CancellationToken cancellationToken)
    {
        var projectAccess = await access.GetAsync(scope, projectId, track: false, cancellationToken);
        if (projectAccess is null) return ServiceResult<object>.NotFound("找不到專案。");
        var project = projectAccess.Project;
        var client = await db.Clients.IgnoreQueryFilters().AsNoTracking().Where(value => value.Id == project.ClientId).Select(value => new { value.Id, value.Code, value.Name, value.IsDeleted }).SingleAsync(cancellationToken);
        var owner = await db.Users.AsNoTracking().Where(value => value.Id == project.OwnerUserId).Select(value => new { value.Id, value.DisplayName }).SingleAsync(cancellationToken);
        var departmentName = project.DepartmentId is Guid departmentId ? await db.Departments.Where(value => value.Id == departmentId).Select(value => value.Name).SingleOrDefaultAsync(cancellationToken) : null;
        var members = await db.ProjectMembers.AsNoTracking()
            .Where(value => value.ProjectId == projectId)
            .OrderBy(value => value.AddedAt)
            .Select(value => new
            {
                value.UserId,
                value.User.DisplayName,
                // 成員目前在本公司的部門（成員清單顯示用）
                departmentName = db.CompanyMemberships.Where(membership => membership.UserId == value.UserId)
                    .Select(membership => db.Departments.Where(department => department.Id == membership.DepartmentId).Select(department => department.Name).FirstOrDefault())
                    .FirstOrDefault(),
                value.ProjectRole,
                value.AddedAt,
            })
            .ToListAsync(cancellationToken);
        var history = await db.ProjectStatusHistories.AsNoTracking()
            .Where(value => value.ProjectId == projectId)
            .OrderByDescending(value => value.ChangedAt)
            .Select(value => new { value.FromStatus, value.ToStatus, value.Reason, value.ChangedAt, changedBy = db.Users.Where(user => user.Id == value.ChangedBy).Select(user => user.DisplayName).FirstOrDefault() })
            .ToListAsync(cancellationToken);

        // 專案金額摘要：只回傳使用者有讀取權的資源，沒有權限的欄位為 null。
        var today = BusinessTime.Today;
        var summary = new
        {
            orderTotal = scope.Has("orders", "read") ? await db.ProjectOrders.Where(value => value.ProjectId == projectId && value.Status != "cancelled").SumAsync(value => (decimal?)value.Total, cancellationToken) ?? 0 : (decimal?)null,
            // 與 orderTotal 同口徑：已取消訂單底下的發票不計入。
            invoicedTotal = scope.Has("invoices", "read") ? await db.ProjectInvoices.Where(value => value.ProjectId == projectId && value.Status == "issued"
                && (value.OrderId == null || db.ProjectOrders.Any(order => order.Id == value.OrderId && order.Status != "cancelled"))).SumAsync(value => (decimal?)value.TotalAmount, cancellationToken) ?? 0 : (decimal?)null,
            activeWarranties = scope.Has("warranties", "read") ? await db.ProjectWarranties.CountAsync(value => value.ProjectId == projectId && value.StartDate <= today && value.EndDate >= today, cancellationToken) : (int?)null,
        };

        var canReadFollowUps = scope.Has("followups", "read");
        var nextAction = canReadFollowUps && project.NextFollowUpOn is not null ? await followUps.NextActionAsync(projectId, cancellationToken) : null;
        var pendingFollowUps = canReadFollowUps ? await db.ProjectFollowUps.CountAsync(value => value.ProjectId == projectId && value.Status == FollowUpStatuses.Pending, cancellationToken) : (int?)null;
        var nextStatuses = projectAccess.CanWrite
            ? ProjectStatuses.All.Where(value => ProjectStatuses.CanTransition(project.Status, value) && (value != ProjectStatuses.Closed || scope.HasOption("projects", "close"))).ToArray()
            : [];
        var canDelete = projectAccess.CanWrite && scope.Has("projects", "delete") && await IsDeletableAsync(project, cancellationToken);
        var overview = await overviews.BuildAsync(scope, project, cancellationToken);
        return ServiceResult<object>.Ok(new
        {
            project.Id,
            project.ProjectNo,
            project.Name,
            project.Status,
            client,
            project.DepartmentId,
            departmentName,
            owner,
            project.EndDate,
            project.ExpectedAmount,
            project.ContractAmount,
            project.ContractTotal,
            project.Currency,
            project.Description,
            project.WonAt,
            project.ClosedAt,
            lastFollowUpAt = canReadFollowUps ? project.LastFollowUpAt : null,
            nextFollowUpOn = canReadFollowUps ? project.NextFollowUpOn : null,
            nextAction,
            pendingFollowUps,
            project.CreatedAt,
            project.UpdatedAt,
            myRole = project.OwnerUserId == scope.UserId ? "owner" : projectAccess.MemberRole,
            canWrite = projectAccess.CanWrite,
            canManageMembers = projectAccess.CanManageMembers,
            canDelete,
            nextStatuses,
            summary,
            overview,
            members,
            history,
        });
    }

    public async Task<ServiceResult<object>> CreateAsync(RequestScope scope, ProjectInput input, CancellationToken cancellationToken)
    {
        var departmentId = input.DepartmentId ?? scope.DepartmentId;
        var ownerUserId = input.OwnerUserId ?? scope.UserId;
        if (await ValidateAsync(scope, input, departmentId, ownerUserId, null, cancellationToken) is string error) return ServiceResult<object>.BadRequest(error);
        var members = input.Members ?? [];
        if (members.Length > 0 && !scope.HasOption("projects", "assign_member")) return ServiceResult<object>.Forbidden("沒有指定專案成員的權限。");
        if (await ValidateMembersAsync(members, ownerUserId, cancellationToken) is string memberError) return ServiceResult<object>.BadRequest(memberError);

        var project = new Project
        {
            ProjectNo = await numbers.NextProjectNoAsync(scope.CompanyId!.Value, cancellationToken),
            CreatedBy = scope.UserId,
        };
        Apply(project, input, departmentId, ownerUserId);
        db.Projects.Add(project);
        db.ProjectMembers.AddRange(members.Select(value => new ProjectMember { ProjectId = project.Id, UserId = value.UserId, ProjectRole = value.ProjectRole ?? ProjectRoles.Member, AddedBy = scope.UserId }));
        db.ProjectStatusHistories.Add(new ProjectStatusHistory { ProjectId = project.Id, ToStatus = project.Status, ChangedBy = scope.UserId });
        audit.Add(scope.CompanyId, scope.UserId, "project", project.Id, "create", after: new { project.ProjectNo, project.Name, project.ClientId, project.DepartmentId, project.OwnerUserId, members });
        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult<object>.Created(new { project.Id, project.ProjectNo });
    }

    public async Task<ServiceResult<object>> UpdateAsync(RequestScope scope, Guid projectId, ProjectInput input, CancellationToken cancellationToken)
    {
        var projectAccess = await access.GetAsync(scope, projectId, track: true, cancellationToken);
        if (projectAccess is null) return ServiceResult<object>.NotFound("找不到專案。");
        if (!projectAccess.CanWrite) return ServiceResult<object>.Forbidden("您對此專案只有檢視權限。");
        var project = projectAccess.Project;
        if (project.Status == ProjectStatuses.Closed) return ServiceResult<object>.BadRequest("已結案的專案不可修改。");

        var departmentId = input.DepartmentId ?? project.DepartmentId;
        var ownerUserId = input.OwnerUserId ?? project.OwnerUserId;
        if (await ValidateAsync(scope, input, departmentId, ownerUserId, project, cancellationToken) is string error) return ServiceResult<object>.BadRequest(error);

        var before = Snapshot(project);
        Apply(project, input, departmentId, ownerUserId);
        project.UpdatedBy = scope.UserId;
        project.UpdatedAt = DateTimeOffset.UtcNow;
        // 負責人一定有完整權限，不需要同時是成員。
        db.ProjectMembers.RemoveRange(await db.ProjectMembers.Where(value => value.ProjectId == projectId && value.UserId == ownerUserId).ToListAsync(cancellationToken));
        audit.Add(scope.CompanyId, scope.UserId, "project", project.Id, "update", before, Snapshot(project));
        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult<object>.Ok(new { project.Id });
    }

    public async Task<ServiceResult<object>> ChangeStatusAsync(RequestScope scope, Guid projectId, ChangeStatusRequest request, CancellationToken cancellationToken)
    {
        var projectAccess = await access.GetAsync(scope, projectId, track: true, cancellationToken);
        if (projectAccess is null) return ServiceResult<object>.NotFound("找不到專案。");
        if (!projectAccess.CanWrite) return ServiceResult<object>.Forbidden("您對此專案只有檢視權限。");
        var project = projectAccess.Project;
        var target = request.Status ?? string.Empty;
        if (!ProjectStatuses.CanTransition(project.Status, target)) return ServiceResult<object>.BadRequest(target == project.Status ? "專案已經是這個狀態。" : "專案狀態不正確。");
        if (target == ProjectStatuses.Closed && !scope.HasOption("projects", "close")) return ServiceResult<object>.Forbidden("沒有結案的權限。");
        if (target == ProjectStatuses.Lost && string.IsNullOrWhiteSpace(request.Reason)) return ServiceResult<object>.BadRequest("請填寫未成案的原因。");

        var now = DateTimeOffset.UtcNow;
        db.ProjectStatusHistories.Add(new ProjectStatusHistory { ProjectId = projectId, FromStatus = project.Status, ToStatus = target, Reason = Clean(request.Reason), ChangedBy = scope.UserId, ChangedAt = now });
        project.Status = target;
        // 成交時間只記第一次進入執行中；之後來回切換不改寫，戰情室成交率才不會重複計算。
        if (target == ProjectStatuses.InProgress) project.WonAt ??= now;
        project.ClosedAt = target == ProjectStatuses.Closed ? now : null;
        project.UpdatedBy = scope.UserId;
        project.UpdatedAt = now;
        audit.Add(scope.CompanyId, scope.UserId, "project", projectId, "change_status", after: new { target, request.Reason });
        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult<object>.Ok(new { project.Id, project.Status });
    }

    /// <summary>只有「評估中且沒有任何報價」或「未成案」的專案可刪除（軟刪除）；有報價往來的進行中專案必須保留紀錄。</summary>
    public async Task<ServiceResult<Empty>> DeleteAsync(RequestScope scope, Guid projectId, CancellationToken cancellationToken)
    {
        var projectAccess = await access.GetAsync(scope, projectId, track: true, cancellationToken);
        if (projectAccess is null) return ServiceResult<Empty>.NotFound("找不到專案。");
        if (!projectAccess.CanWrite) return ServiceResult<Empty>.Forbidden("您對此專案只有檢視權限。");
        var project = projectAccess.Project;
        if (!await IsDeletableAsync(project, cancellationToken)) return ServiceResult<Empty>.BadRequest("只有評估中且還沒有報價、或未成案的專案可以刪除。");
        project.IsDeleted = true;
        project.DeletedAt = DateTimeOffset.UtcNow;
        project.UpdatedBy = scope.UserId;
        audit.Add(scope.CompanyId, scope.UserId, "project", projectId, "delete", Snapshot(project));
        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult<Empty>.Ok(Empty.Value);
    }

    public async Task<ServiceResult<object>> ReplaceMembersAsync(RequestScope scope, Guid projectId, ProjectMemberInput[] members, CancellationToken cancellationToken)
    {
        var projectAccess = await access.GetAsync(scope, projectId, track: false, cancellationToken);
        if (projectAccess is null) return ServiceResult<object>.NotFound("找不到專案。");
        if (!projectAccess.CanManageMembers) return ServiceResult<object>.Forbidden("沒有管理此專案成員的權限。");
        if (await ValidateMembersAsync(members, projectAccess.Project.OwnerUserId, cancellationToken) is string error) return ServiceResult<object>.BadRequest(error);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var existing = await db.ProjectMembers.Where(value => value.ProjectId == projectId).ToListAsync(cancellationToken);
        var before = existing.Select(value => new { value.UserId, value.ProjectRole }).ToList();
        var requested = members.ToDictionary(value => value.UserId, value => value.ProjectRole ?? ProjectRoles.Member);
        foreach (var member in existing)
        {
            if (requested.Remove(member.UserId, out var role)) member.ProjectRole = role;
            else db.ProjectMembers.Remove(member);
        }
        db.ProjectMembers.AddRange(requested.Select(value => new ProjectMember { ProjectId = projectId, UserId = value.Key, ProjectRole = value.Value, AddedBy = scope.UserId }));
        audit.Add(scope.CompanyId, scope.UserId, "project", projectId, "replace_members", before, members);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ServiceResult<object>.Ok(new { count = members.Length });
    }

    private IQueryable<Project> ApplyFilters(IQueryable<Project> projects, RequestScope scope, ProjectSearchQuery query)
    {
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var keyword = query.Keyword.Trim();
            // 訂單的自訂單號只在有訂單讀取權限時比對：否則沒有權限的人能靠搜尋猜出專案底下有沒有某個單號。
            var matchOrderNo = scope.Has("orders", "read");
            projects = projects.Where(value => value.Name.Contains(keyword) || value.ProjectNo.Contains(keyword) || value.Client.Name.Contains(keyword)
                || (value.Client.ShortName != null && value.Client.ShortName.Contains(keyword))
                || (matchOrderNo && db.ProjectOrders.Any(order => order.ProjectId == value.Id && order.CustomerPoNo != null && order.CustomerPoNo.Contains(keyword))));
        }
        if (query.ClientId is Guid clientId) projects = projects.Where(value => value.ClientId == clientId);
        if (query.OwnerUserId is Guid ownerUserId) projects = projects.Where(value => value.OwnerUserId == ownerUserId);
        if (query.DepartmentId is Guid departmentId) projects = projects.Where(value => value.DepartmentId == departmentId);
        if (query.Mine == true) projects = projects.Where(value => value.OwnerUserId == scope.UserId || value.Members.Any(member => member.UserId == scope.UserId));

        // 日期：created 以台灣時間切日換算成 UTC 區間；start 是下單日（最早有效訂單的下單日期），end 是預計完成日，皆為 DATE 直接比較。
        switch (query.DateField ?? "created")
        {
            case "start":
                // 沒有 orders:read 時忽略，避免藉由篩選推敲專案有沒有訂單。
                if (!scope.Has("orders", "read")) break;
                if (query.From is DateOnly startFrom)
                    projects = projects.Where(value => db.ProjectOrders.Where(order => order.ProjectId == value.Id).Where(ProjectScheduleRules.ActiveOrder).Min(order => (DateOnly?)order.OrderDate) >= startFrom);
                if (query.To is DateOnly startTo)
                    projects = projects.Where(value => db.ProjectOrders.Where(order => order.ProjectId == value.Id).Where(ProjectScheduleRules.ActiveOrder).Min(order => (DateOnly?)order.OrderDate) <= startTo);
                break;
            case "end":
                if (query.From is DateOnly endFrom) projects = projects.Where(value => value.EndDate >= endFrom);
                if (query.To is DateOnly endTo) projects = projects.Where(value => value.EndDate <= endTo);
                break;
            default:
                if (query.From is DateOnly createdFrom)
                {
                    var fromAt = BusinessTime.StartOfDay(createdFrom);
                    projects = projects.Where(value => value.CreatedAt >= fromAt);
                }
                if (query.To is DateOnly createdTo)
                {
                    var toAt = BusinessTime.StartOfDay(createdTo.AddDays(1));
                    projects = projects.Where(value => value.CreatedAt < toAt);
                }
                break;
        }

        if (query.AmountField == "order")
        {
            // 沒有 orders:read 時忽略，避免用區間篩選推敲訂單金額。沒有有效訂單的專案合計視為 0。
            if (scope.Has("orders", "read"))
            {
                if (query.AmountMin is decimal min) projects = projects.Where(value => (db.ProjectOrders.Where(order => order.ProjectId == value.Id).Where(ProjectScheduleRules.ActiveOrder).Sum(order => (decimal?)order.Amount) ?? 0) >= min);
                if (query.AmountMax is decimal max) projects = projects.Where(value => (db.ProjectOrders.Where(order => order.ProjectId == value.Id).Where(ProjectScheduleRules.ActiveOrder).Sum(order => (decimal?)order.Amount) ?? 0) <= max);
            }
        }
        else if (query.AmountField == "contract")
        {
            if (query.AmountMin is decimal min) projects = projects.Where(value => value.ContractAmount >= min);
            if (query.AmountMax is decimal max) projects = projects.Where(value => value.ContractAmount <= max);
        }
        else
        {
            if (query.AmountMin is decimal min) projects = projects.Where(value => value.ExpectedAmount >= min);
            if (query.AmountMax is decimal max) projects = projects.Where(value => value.ExpectedAmount <= max);
        }
        return projects;
    }

    private IQueryable<Project> Sort(IQueryable<Project> projects, string? sort, bool desc)
    {
        // 沒有有效訂單的專案（訂單合計、下單日都是空的）不論升降冪都排在最後。
        Expression<Func<Project, DateOnly?>> orderDate = value =>
            db.ProjectOrders.Where(order => order.ProjectId == value.Id).Where(ProjectScheduleRules.ActiveOrder).Min(order => (DateOnly?)order.OrderDate);
        Expression<Func<Project, decimal?>> orderAmount = value =>
            db.ProjectOrders.Where(order => order.ProjectId == value.Id).Where(ProjectScheduleRules.ActiveOrder).Sum(order => (decimal?)order.Amount);
        Expression<Func<Project, bool>> noOrder = value =>
            !db.ProjectOrders.Where(order => order.ProjectId == value.Id).Where(ProjectScheduleRules.ActiveOrder).Any();
        var field = SortFields.Contains(sort) ? sort : "createdAt";
        return (field, desc) switch
        {
            ("projectNo", false) => projects.OrderBy(value => value.ProjectNo),
            ("projectNo", true) => projects.OrderByDescending(value => value.ProjectNo),
            ("name", false) => projects.OrderBy(value => value.Name),
            ("name", true) => projects.OrderByDescending(value => value.Name),
            ("orderDate", false) => projects.OrderBy(noOrder).ThenBy(orderDate),
            ("orderDate", true) => projects.OrderBy(noOrder).ThenByDescending(orderDate),
            ("endDate", false) => projects.OrderBy(value => value.EndDate),
            ("endDate", true) => projects.OrderByDescending(value => value.EndDate),
            ("expectedAmount", false) => projects.OrderBy(value => value.ExpectedAmount),
            ("expectedAmount", true) => projects.OrderByDescending(value => value.ExpectedAmount),
            ("contractAmount", false) => projects.OrderBy(value => value.ContractAmount),
            ("contractAmount", true) => projects.OrderByDescending(value => value.ContractAmount),
            ("orderAmount", false) => projects.OrderBy(noOrder).ThenBy(orderAmount),
            ("orderAmount", true) => projects.OrderBy(noOrder).ThenByDescending(orderAmount),
            ("status", false) => projects.OrderBy(value => value.Status),
            ("status", true) => projects.OrderByDescending(value => value.Status),
            // 沒有排定的專案不論升降冪都排在最後。
            ("nextFollowUpOn", false) => projects.OrderBy(value => value.NextFollowUpOn == null).ThenBy(value => value.NextFollowUpOn),
            ("nextFollowUpOn", true) => projects.OrderBy(value => value.NextFollowUpOn == null).ThenByDescending(value => value.NextFollowUpOn),
            ("lastFollowUpAt", false) => projects.OrderBy(value => value.LastFollowUpAt == null).ThenBy(value => value.LastFollowUpAt),
            ("lastFollowUpAt", true) => projects.OrderBy(value => value.LastFollowUpAt == null).ThenByDescending(value => value.LastFollowUpAt),
            (_, false) => projects.OrderBy(value => value.CreatedAt),
            _ => projects.OrderByDescending(value => value.CreatedAt),
        };
    }

    /// <summary>跟進狀態篩選；待跟進不含未成案、已結案的專案，逾期以台灣時間的今天為準。</summary>
    private static IQueryable<Project> ApplyFollowUpFilter(IQueryable<Project> projects, string? followUp)
    {
        var inactive = FollowUpRules.InactiveProjectStatuses.ToList();
        var today = BusinessTime.Today;
        return followUp switch
        {
            "pending" => projects.Where(value => value.NextFollowUpOn != null && !inactive.Contains(value.Status)),
            "overdue" => projects.Where(value => value.NextFollowUpOn < today && !inactive.Contains(value.Status)),
            "none" => projects.Where(value => value.NextFollowUpOn == null),
            _ => projects,
        };
    }

    private async Task<string?> ValidateAsync(RequestScope scope, ProjectInput input, Guid? departmentId, Guid ownerUserId, Project? current, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) return "請輸入專案名稱。";
        if (input.ClientId is not Guid clientId) return "請選擇客戶。";
        // 停用的客戶不能開新專案，但既有專案仍可維持原客戶。
        // 只能選自己看得到的客戶（依資料範圍與客戶所屬部門）。
        if (clientId != current?.ClientId && !await clientAccess.VisibleClients(scope).AnyAsync(value => value.Id == clientId && value.Status == "active", cancellationToken)) return "客戶不存在、已停用，或不在您可見的範圍內。";
        if (input.ExpectedAmount < 0 || input.ContractAmount < 0 || input.ContractTotal < 0) return "金額不可為負數。";
        if (!await db.CompanyMemberships.AnyAsync(value => value.UserId == ownerUserId && value.IsActive, cancellationToken)) return "負責人必須是公司內啟用中的成員。";

        if (departmentId != current?.DepartmentId)
        {
            if (departmentId is not Guid id || !await db.Departments.AnyAsync(value => value.Id == id && value.IsActive, cancellationToken)) return "請選擇啟用中的部門。";
            // 不能把專案建立或移到自己資料範圍以外的部門，否則會產生自己看不到的資料。
            var allowed = await access.AllowedDepartmentIdsAsync(scope, cancellationToken);
            if (allowed is not null && !allowed.Contains(id)) return "只能選擇自己資料範圍內的部門。";
        }
        return null;
    }

    private async Task<string?> ValidateMembersAsync(IReadOnlyCollection<ProjectMemberInput> members, Guid ownerUserId, CancellationToken cancellationToken)
    {
        if (members.Select(value => value.UserId).Distinct().Count() != members.Count) return "成員不可重複。";
        if (members.Any(value => value.UserId == ownerUserId)) return "負責人不需要加入成員清單。";
        if (members.Any(value => value.ProjectRole is not null && !ProjectRoles.All.Contains(value.ProjectRole))) return "專案角色只能是 manager、member 或 viewer。";
        var ids = members.Select(value => value.UserId).ToList();
        var activeCount = await db.CompanyMemberships.CountAsync(value => ids.Contains(value.UserId) && value.IsActive, cancellationToken);
        return activeCount == ids.Count ? null : "專案成員必須是公司內啟用中的成員。";
    }

    private static void Apply(Project project, ProjectInput input, Guid? departmentId, Guid ownerUserId)
    {
        project.Name = input.Name!.Trim();
        project.ClientId = input.ClientId!.Value;
        project.DepartmentId = departmentId;
        project.OwnerUserId = ownerUserId;
        project.EndDate = input.EndDate;
        project.ExpectedAmount = input.ExpectedAmount;
        project.ContractAmount = input.ContractAmount;
        project.ContractTotal = input.ContractTotal;
        project.Description = Clean(input.Description);
    }

    private static object Snapshot(Project value) => new { value.Name, value.ClientId, value.DepartmentId, value.OwnerUserId, value.Status, value.EndDate, value.ExpectedAmount, value.ContractAmount, value.ContractTotal };

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
