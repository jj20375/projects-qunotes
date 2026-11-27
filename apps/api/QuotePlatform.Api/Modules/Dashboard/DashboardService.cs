using Microsoft.EntityFrameworkCore;
using QuotePlatform.Api.Infrastructure;
using QuotePlatform.Api.Modules.Common;

namespace QuotePlatform.Api.Modules.Dashboard;

/// <summary>
/// Dashboard 戰情查詢條件契約；Year 為會計年度（以起始月所在的西元年命名）。
/// </summary>
/// <param name="Year">會計年度（西元年）。</param>
/// <param name="Metric">衡量口徑（accepted 成交報價、orders 訂單、invoiced 已開發票）。</param>
/// <param name="DepartmentId">鎖定部門 ID。</param>
/// <param name="OwnerUserId">鎖定特定負責業務 ID。</param>
public sealed record DashboardQuery(int? Year, string? Metric, Guid? DepartmentId, Guid? OwnerUserId);

/// <summary>單筆業績資料：日期（台灣時間）、未稅金額、專案負責人與所屬部門。</summary>
internal sealed record MetricRow(DateOnly Date, decimal Amount, Guid OwnerUserId, Guid? DepartmentId);

/// <summary>
/// 部門與個人業績目標達成總覽查詢參數契約。
/// </summary>
/// <param name="Dimension">檢視維度：<c>department</c>（依部門）或 <c>user</c>（依個人業務）。</param>
/// <param name="Keyword">搜尋部門名稱、人員姓名或帳號。</param>
/// <param name="Sort">排序欄位（annualRate／annualTarget／annualActual／currentQuarterRate／count／name）。</param>
/// <param name="Desc">是否降冪排序（預設 true）。</param>
/// <param name="Page">頁碼（從 1 開始）。</param>
/// <param name="PageSize">每頁筆數（1–100，預設 10）。</param>
public sealed record TargetPerformanceQuery(
    string? Dimension,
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
    public int PageSizeValue => Math.Clamp(PageSize ?? 10, 1, 100);

    /// <summary>略過筆數。</summary>
    public int Skip => (PageValue - 1) * PageSizeValue;
}

/// <summary>
/// 戰情 Dashboard。所有數字都先經 <see cref="ProjectAccessService.VisibleProjects"/> 套用資料範圍，
/// 業務只會看到自己的業績、主管看到部門、全公司範圍看到全部。
/// </summary>
/// <remarks>
/// 業績口徑（皆為未稅金額）：
/// - accepted：客戶接受的報價，依接受時間（台灣時間）歸月。
/// - orders：訂單（排除已取消），依訂單日期。
/// - invoiced：開立中的發票（排除作廢），依發票日期。
/// 會計年度依 company_settings.FiscalYearStartMonth；季度為會計年度的第 1～4 季。
/// 目前在記憶體彙總一年＋去年的資料列；資料量變大時改用 monthly_sales_snapshots（見 docs/database-planning.md）。
/// 沒有 dashboard:view_amount 時金額一律為 null，只回傳件數；業務排行另需 dashboard:view_all_staff。
/// </remarks>
public sealed class DashboardService(QuoteDbContext db, ProjectAccessService access)
{
    public static readonly string[] Metrics = ["accepted", "orders", "invoiced"];

    public async Task<ServiceResult<object>> SummaryAsync(RequestScope scope, DashboardQuery query, CancellationToken cancellationToken)
    {
        var metric = query.Metric ?? "accepted";
        if (!Metrics.Contains(metric)) return ServiceResult<object>.BadRequest("業績口徑只能是 accepted、orders 或 invoiced。");
        var startMonth = await db.CompanySettings.AsNoTracking().Select(value => (int?)value.FiscalYearStartMonth).SingleOrDefaultAsync(cancellationToken) ?? 1;
        var today = BusinessTime.Today;
        var currentFiscalYear = today.Month >= startMonth ? today.Year : today.Year - 1;
        var year = query.Year ?? currentFiscalYear;
        if (year < 2000 || year > today.Year + 1) return ServiceResult<object>.BadRequest("年度不正確。");

        var start = new DateOnly(year, startMonth, 1);
        var end = start.AddYears(1);
        var previousStart = start.AddYears(-1);
        var canAmount = scope.HasOption("dashboard", "view_amount");
        var projects = await FilteredProjectsAsync(scope, query, cancellationToken);
        if (projects is null) return ServiceResult<object>.BadRequest("部門不在您的資料範圍內。");

        var rows = new Dictionary<string, List<MetricRow>>
        {
            ["accepted"] = await AcceptedRowsAsync(projects, previousStart, end, cancellationToken),
            ["orders"] = await OrderRowsAsync(projects, previousStart, end, cancellationToken),
            ["invoiced"] = await InvoiceRowsAsync(projects, previousStart, end, cancellationToken),
        };
        // 會計月序：第 0 個月＝起始月。
        int FiscalIndex(DateOnly date) => (date.Year - start.Year) * 12 + date.Month - start.Month;
        decimal[] Monthly(IEnumerable<MetricRow> source, DateOnly from)
        {
            var values = new decimal[12];
            foreach (var row in source.Where(value => value.Date >= from && value.Date < from.AddYears(1)))
            {
                values[(row.Date.Year - from.Year) * 12 + row.Date.Month - from.Month] += row.Amount;
            }
            return values;
        }
        decimal[] Quarters(decimal[] months) => [.. Enumerable.Range(0, 4).Select(quarter => months.Skip(quarter * 3).Take(3).Sum())];
        decimal? Money(decimal value) => canAmount ? value : null;
        decimal?[] MoneyArray(decimal[] values) => [.. values.Select(Money)];

        var selected = rows[metric];
        var thisYear = Monthly(selected, start);
        var lastYear = Monthly(selected, previousStart);
        var isCurrentYear = year == currentFiscalYear;
        var monthIndex = isCurrentYear ? FiscalIndex(today) : 11;
        var quarterIndex = monthIndex / 3;
        // 去年同期：只比到今年目前的月份，避免拿未過完的今年和整年的去年比。
        var yearToDate = thisYear.Take(monthIndex + 1).Sum();
        var lastYearToDate = lastYear.Take(monthIndex + 1).Sum();

        var totals = Metrics.ToDictionary(key => key, key => Money(rows[key].Where(value => value.Date >= start && value.Date < end).Sum(value => value.Amount)));
        var projectStats = await ProjectStatsAsync(projects, start, end, cancellationToken);
        var quartersThisYear = Quarters(thisYear);
        var canApprove = scope.Has("quotes", "update") && scope.HasOption("quotes", "approve");

        return ServiceResult<object>.Ok(new
        {
            fiscalYear = year,
            fiscalYearStartMonth = startMonth,
            isCurrentYear,
            metric,
            canViewAmount = canAmount,
            monthLabels = Enumerable.Range(0, 12).Select(index => start.AddMonths(index).ToString("yyyy-MM")),
            currentMonthIndex = isCurrentYear ? monthIndex : (int?)null,
            trend = new { thisYear = MoneyArray(thisYear), lastYear = MoneyArray(lastYear) },
            quarters = new { thisYear = MoneyArray(quartersThisYear), lastYear = MoneyArray(Quarters(lastYear)) },
            kpi = new
            {
                yearTotal = Money(thisYear.Sum()),
                yearToDate = Money(yearToDate),
                lastYearToDate = Money(lastYearToDate),
                growthRate = canAmount && lastYearToDate != 0 ? Math.Round((yearToDate - lastYearToDate) / lastYearToDate * 100, 1) : (decimal?)null,
                currentQuarter = isCurrentYear ? Money(quartersThisYear[quarterIndex]) : null,
                currentQuarterNo = isCurrentYear ? quarterIndex + 1 : (int?)null,
                currentMonth = isCurrentYear ? Money(thisYear[monthIndex]) : null,
            },
            target = await ResolveTargetAsync(scope, query, year, metric, thisYear.Sum(), quartersThisYear[quarterIndex], quarterIndex, isCurrentYear, start, today, canAmount, cancellationToken),
            pendingApprovalsCount = canApprove ? await PendingApprovalQuery(projects).CountAsync(cancellationToken) : (int?)null,
            totals,
            projects = projectStats,
            ranking = scope.HasOption("dashboard", "view_all_staff") ? await RankingAsync(selected, start, end, canAmount, cancellationToken) : null,
            expiringWarranties = scope.Has("warranties", "read") ? await ExpiringWarrantiesAsync(projects, today, cancellationToken) : null,
            receivables = scope.Has("invoices", "read") ? await ReceivablesAsync(projects, today, canAmount, cancellationToken) : null,
        });
    }

    /// <summary>可見專案再套部門（含下層）與負責人篩選；指定的部門不在可見範圍時回傳 null。</summary>
    private async Task<IQueryable<Project>?> FilteredProjectsAsync(RequestScope scope, DashboardQuery query, CancellationToken cancellationToken)
    {
        var projects = access.VisibleProjects(scope).AsNoTracking();
        if (query.DepartmentId is Guid departmentId)
        {
            if (!await db.Departments.AnyAsync(value => value.Id == departmentId, cancellationToken)) return null;
            projects = projects.Where(value => db.DepartmentClosures.Any(path => path.AncestorId == departmentId && path.DescendantId == value.DepartmentId));
        }
        if (query.OwnerUserId is Guid ownerUserId) projects = projects.Where(value => value.OwnerUserId == ownerUserId);
        return projects;
    }

    private async Task<List<MetricRow>> AcceptedRowsAsync(IQueryable<Project> projects, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var fromAt = BusinessTime.StartOfDay(from);
        var toAt = BusinessTime.StartOfDay(to);
        var rows = await db.Quotes.AsNoTracking()
            .Where(value => value.Status == QuoteStatuses.Accepted && value.AcceptedAt >= fromAt && value.AcceptedAt < toAt)
            .Join(projects, quote => quote.ProjectId, project => project.Id, (quote, project) => new { quote.AcceptedAt, quote.NetAmount, project.OwnerUserId, project.DepartmentId })
            .ToListAsync(cancellationToken);
        return rows.Select(value => new MetricRow(DateOnly.FromDateTime(value.AcceptedAt!.Value.ToOffset(BusinessTime.Offset).DateTime), value.NetAmount, value.OwnerUserId, value.DepartmentId)).ToList();
    }

    private Task<List<MetricRow>> OrderRowsAsync(IQueryable<Project> projects, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        db.ProjectOrders.AsNoTracking()
            .Where(value => value.Status != "cancelled" && value.OrderDate >= from && value.OrderDate < to)
            .Join(projects, order => order.ProjectId, project => project.Id, (order, project) => new MetricRow(order.OrderDate, order.Amount, project.OwnerUserId, project.DepartmentId))
            .ToListAsync(cancellationToken);

    private Task<List<MetricRow>> InvoiceRowsAsync(IQueryable<Project> projects, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        db.ProjectInvoices.AsNoTracking()
            .Where(value => value.Status == "issued" && value.InvoiceDate >= from && value.InvoiceDate < to)
            .Join(projects, invoice => invoice.ProjectId, project => project.Id, (invoice, project) => new MetricRow(invoice.InvoiceDate, invoice.SalesAmount, project.OwnerUserId, project.DepartmentId))
            .ToListAsync(cancellationToken);

    /// <summary>案件數：目前各狀態（不分年度）、本年度新增、得標與未得標件數與成交率。</summary>
    private async Task<object> ProjectStatsAsync(IQueryable<Project> projects, DateOnly start, DateOnly end, CancellationToken cancellationToken)
    {
        var fromAt = BusinessTime.StartOfDay(start);
        var toAt = BusinessTime.StartOfDay(end);
        var statusCounts = await projects.GroupBy(value => value.Status).Select(group => new { Status = group.Key, Count = group.Count() }).ToDictionaryAsync(value => value.Status, value => value.Count, cancellationToken);
        var created = await projects.Where(value => value.CreatedAt >= fromAt && value.CreatedAt < toAt).Select(value => value.CreatedAt).ToListAsync(cancellationToken);
        var createdMonthly = new int[12];
        foreach (var createdAt in created)
        {
            var date = DateOnly.FromDateTime(createdAt.ToOffset(BusinessTime.Offset).DateTime);
            createdMonthly[(date.Year - start.Year) * 12 + date.Month - start.Month]++;
        }
        var projectIds = projects.Select(value => value.Id);
        var won = await projects.CountAsync(value => value.WonAt >= fromAt && value.WonAt < toAt, cancellationToken);
        // 未得標以狀態紀錄判斷（同一專案多次未得標只算一次）。
        var lost = await db.ProjectStatusHistories.AsNoTracking()
            .Where(value => value.ToStatus == ProjectStatuses.Lost && value.ChangedAt >= fromAt && value.ChangedAt < toAt && projectIds.Contains(value.ProjectId))
            .Select(value => value.ProjectId).Distinct().CountAsync(cancellationToken);
        return new
        {
            statusCounts,
            active = statusCounts.Where(value => value.Key is ProjectStatuses.Draft or ProjectStatuses.Quoting or ProjectStatuses.Won or ProjectStatuses.InProgress).Sum(value => value.Value),
            createdThisYear = created.Count,
            createdMonthly,
            won,
            lost,
            winRate = won + lost == 0 ? (decimal?)null : Math.Round((decimal)won / (won + lost) * 100, 1),
        };
    }

    private async Task<object> RankingAsync(List<MetricRow> rows, DateOnly start, DateOnly end, bool canAmount, CancellationToken cancellationToken)
    {
        var grouped = rows.Where(value => value.Date >= start && value.Date < end)
            .GroupBy(value => value.OwnerUserId)
            .Select(group => new { OwnerUserId = group.Key, Amount = group.Sum(value => value.Amount), Count = group.Count() })
            .OrderByDescending(value => value.Amount)
            .Take(10)
            .ToList();
        var ids = grouped.Select(value => value.OwnerUserId).ToList();
        var names = await db.Users.AsNoTracking().Where(value => ids.Contains(value.Id)).ToDictionaryAsync(value => value.Id, value => value.DisplayName, cancellationToken);
        return grouped.Select(value => new { value.OwnerUserId, name = names.GetValueOrDefault(value.OwnerUserId) ?? "—", amount = canAmount ? value.Amount : (decimal?)null, value.Count });
    }

    /// <summary>到期日在今天起 90 天內的保固，與可見專案相接；Summary 的件數和分頁清單共用同一個條件。</summary>
    private IQueryable<WarrantyProject> ExpiringWarrantyQuery(IQueryable<Project> projects, DateOnly today)
    {
        var until = today.AddDays(90);
        return db.ProjectWarranties.AsNoTracking()
            // 本票已取回的保固書已經完成，不再列入即將到期提醒。
            .Where(value => value.EndDate >= today && value.EndDate <= until && !(value.HasPromissoryNote && value.PromissoryNoteReturnedOn != null))
            .Join(projects, warranty => warranty.ProjectId, project => project.Id, (warranty, project) => new WarrantyProject { Warranty = warranty, Project = project });
    }

    /// <summary>已開立且尚未收齊的發票，與可見專案相接；Summary 的彙總和分頁清單共用同一個條件。</summary>
    private IQueryable<InvoiceProject> ReceivableQuery(IQueryable<Project> projects) =>
        db.ProjectInvoices.AsNoTracking()
            .Where(value => value.Status == "issued" && value.PaymentStatus != "paid")
            .Join(projects, invoice => invoice.ProjectId, project => project.Id, (invoice, project) => new InvoiceProject { Invoice = invoice, Project = project });

    /// <summary>待核准的最新版報價單，與可見專案相接；Summary 件數與工作台分頁共用同一個條件。</summary>
    private IQueryable<QuoteProject> PendingApprovalQuery(IQueryable<Project> projects) =>
        db.Quotes.AsNoTracking()
            .Where(value => value.IsLatest && value.Status == QuoteStatuses.PendingApproval)
            .Join(projects, quote => quote.ProjectId, project => project.Id, (quote, project) => new QuoteProject { Quote = quote, Project = project });

    private async Task<object?> ResolveTargetAsync(
        RequestScope scope,
        DashboardQuery query,
        int fiscalYear,
        string metric,
        decimal yearActual,
        decimal currentQuarterActual,
        int currentQuarterIndex,
        bool isCurrentYear,
        DateOnly fiscalStart,
        DateOnly today,
        bool canAmount,
        CancellationToken cancellationToken)
    {
        string scopeType;
        Guid targetId;
        string scopeLabel;

        if (query.OwnerUserId is Guid ownerId)
        {
            scopeType = "user";
            targetId = ownerId;
            scopeLabel = await db.Users.AsNoTracking().Where(value => value.Id == ownerId).Select(value => value.DisplayName).SingleOrDefaultAsync(cancellationToken) ?? "指定業務";
        }
        else if (query.DepartmentId is Guid deptId)
        {
            scopeType = "department";
            targetId = deptId;
            scopeLabel = await db.Departments.AsNoTracking().Where(value => value.Id == deptId).Select(value => value.Name).SingleOrDefaultAsync(cancellationToken) ?? "指定部門";
        }
        else if (scope.DataScope == DataScopes.Company)
        {
            scopeType = "company";
            targetId = Guid.Empty;
            scopeLabel = "全公司";
        }
        else if (scope.DataScope is DataScopes.Department or DataScopes.DepartmentTree && scope.DepartmentId is Guid myDeptId)
        {
            scopeType = "department";
            targetId = myDeptId;
            scopeLabel = await db.Departments.AsNoTracking().Where(value => value.Id == myDeptId).Select(value => value.Name).SingleOrDefaultAsync(cancellationToken) ?? "本部門";
        }
        else
        {
            scopeType = "user";
            targetId = scope.UserId;
            scopeLabel = "個人";
        }

        var row = await db.SalesTargets.AsNoTracking()
            .SingleOrDefaultAsync(value => value.FiscalYear == fiscalYear && value.Metric == metric && value.ScopeType == scopeType && value.TargetId == targetId, cancellationToken);
        if (row is null) return null;

        decimal[] quarters = [row.Q1, row.Q2, row.Q3, row.Q4];
        var progress = DashboardRules.ComputeTargetProgress(quarters, yearActual, currentQuarterActual, currentQuarterIndex, isCurrentYear, fiscalStart, today);
        if (progress is null) return null;

        return new
        {
            scopeType,
            scopeLabel,
            annualTarget = canAmount ? progress.AnnualTarget : (decimal?)null,
            annualRate = progress.AnnualRate,
            annualGap = canAmount ? progress.AnnualGap : (decimal?)null,
            quarterTargets = quarters.Select(value => canAmount ? value : (decimal?)null).ToArray(),
            currentQuarterTarget = canAmount ? progress.CurrentQuarterTarget : (decimal?)null,
            currentQuarterRate = progress.CurrentQuarterRate,
            projectedRate = progress.ProjectedRate,
        };
    }

    private async Task<object> ExpiringWarrantiesAsync(IQueryable<Project> projects, DateOnly today, CancellationToken cancellationToken) =>
        new { count = await ExpiringWarrantyQuery(projects, today).CountAsync(cancellationToken) };

    private async Task<object> ReceivablesAsync(IQueryable<Project> projects, DateOnly today, bool canAmount, CancellationToken cancellationToken)
    {
        var all = await ReceivableQuery(projects)
            .Select(value => new
            {
                Outstanding = value.Invoice.TotalAmount - value.Invoice.PaidAmount,
                value.Invoice.DueDate,
                ClientId = value.Project.ClientId,
                ClientName = value.Project.Client.Name,
            })
            .ToListAsync(cancellationToken);

        var agingMap = DashboardRules.AgingBuckets.ToDictionary(value => value.Key, _ => (Count: 0, Amount: 0m));
        foreach (var row in all)
        {
            var bucket = DashboardRules.ClassifyAgingBucket(row.DueDate, today);
            var current = agingMap[bucket];
            agingMap[bucket] = (current.Count + 1, current.Amount + row.Outstanding);
        }

        var aging = DashboardRules.AgingBuckets.Select(bucket => new
        {
            key = bucket.Key,
            label = bucket.Label,
            count = agingMap[bucket.Key].Count,
            amount = canAmount ? agingMap[bucket.Key].Amount : (decimal?)null,
        }).ToArray();

        var overdueClients = all
            .Where(value => value.DueDate < today)
            .GroupBy(value => new { value.ClientId, value.ClientName })
            .Select(group => new
            {
                clientId = group.Key.ClientId,
                clientName = group.Key.ClientName,
                overdueCount = group.Count(),
                overdueAmountRaw = group.Sum(item => item.Outstanding),
                maxOverdueDays = group.Max(item => DashboardRules.OverdueDays(item.DueDate, today)),
            });
        var topOverdueClients = (canAmount
                ? overdueClients.OrderByDescending(value => value.overdueAmountRaw).ThenByDescending(value => value.maxOverdueDays)
                : overdueClients.OrderByDescending(value => value.overdueCount).ThenByDescending(value => value.maxOverdueDays))
            .Take(5)
            .Select(value => new
            {
                value.clientId,
                value.clientName,
                value.overdueCount,
                overdueAmount = canAmount ? value.overdueAmountRaw : (decimal?)null,
                value.maxOverdueDays,
            })
            .ToArray();

        return new
        {
            count = all.Count,
            overdueCount = all.Count(value => value.DueDate < today),
            outstanding = canAmount ? all.Sum(value => value.Outstanding) : (decimal?)null,
            overdue = canAmount ? all.Where(value => value.DueDate < today).Sum(value => value.Outstanding) : (decimal?)null,
            aging,
            topOverdueClients,
        };
    }

    /// <summary>應收帳款清單（分頁）：依到期日由近到遠，沒有到期日的排最後；支援依帳齡區間篩選。</summary>
    public async Task<ServiceResult<object>> ReceivablesPageAsync(RequestScope scope, DashboardQuery filter, ListQuery list, string? agingBucket, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(agingBucket) && !DashboardRules.ValidAgingFilters.Contains(agingBucket))
        {
            return ServiceResult<object>.BadRequest("帳齡區間參數不正確。");
        }
        var projects = await FilteredProjectsAsync(scope, filter, cancellationToken);
        if (projects is null) return ServiceResult<object>.BadRequest("部門不在您的資料範圍內。");
        var canAmount = scope.HasOption("dashboard", "view_amount");
        var today = BusinessTime.Today;
        var query = ReceivableQuery(projects);
        if (!string.IsNullOrWhiteSpace(agingBucket))
        {
            var d30 = today.AddDays(-30);
            var d60 = today.AddDays(-60);
            var d90 = today.AddDays(-90);
            query = agingBucket switch
            {
                "current" => query.Where(value => value.Invoice.DueDate == null || value.Invoice.DueDate >= today),
                "overdue" => query.Where(value => value.Invoice.DueDate != null && value.Invoice.DueDate < today),
                "d1_30" => query.Where(value => value.Invoice.DueDate != null && value.Invoice.DueDate < today && value.Invoice.DueDate >= d30),
                "d31_60" => query.Where(value => value.Invoice.DueDate != null && value.Invoice.DueDate < d30 && value.Invoice.DueDate >= d60),
                "d61_90" => query.Where(value => value.Invoice.DueDate != null && value.Invoice.DueDate < d60 && value.Invoice.DueDate >= d90),
                "d90_plus" => query.Where(value => value.Invoice.DueDate != null && value.Invoice.DueDate < d90),
                _ => query,
            };
        }
        if (list.KeywordText is string keyword)
        {
            query = query.Where(value => value.Invoice.InvoiceNo.Contains(keyword) || value.Project.Name.Contains(keyword) || value.Project.Client.Name.Contains(keyword));
        }
        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderBy(value => value.Invoice.DueDate == null).ThenBy(value => value.Invoice.DueDate).ThenBy(value => value.Invoice.InvoiceNo)
            .Skip(list.Skip).Take(list.PageSizeValue)
            .Select(value => new { value.Invoice.Id, value.Invoice.InvoiceNo, value.Invoice.DueDate, value.Invoice.TotalAmount, value.Invoice.PaidAmount, projectId = value.Project.Id, value.Project.ProjectNo, projectName = value.Project.Name, clientName = value.Project.Client.Name })
            .ToListAsync(cancellationToken);
        var items = rows.Select(value => new
        {
            value.Id,
            value.InvoiceNo,
            value.DueDate,
            outstanding = canAmount ? value.TotalAmount - value.PaidAmount : (decimal?)null,
            isOverdue = value.DueDate < today,
            overdueDays = DashboardRules.OverdueDays(value.DueDate, today),
            agingBucket = DashboardRules.ClassifyAgingBucket(value.DueDate, today),
            value.projectId,
            value.ProjectNo,
            value.projectName,
            value.clientName,
        });
        return ServiceResult<object>.Ok(new { total, page = list.PageValue, pageSize = list.PageSizeValue, items });
    }

    /// <summary>待核准報價單清單（分頁）：依送審時間由舊到新排序，讓最久待簽核的案件排在最前面。</summary>
    public async Task<ServiceResult<object>> PendingApprovalsPageAsync(RequestScope scope, DashboardQuery filter, ListQuery list, CancellationToken cancellationToken)
    {
        var projects = await FilteredProjectsAsync(scope, filter, cancellationToken);
        if (projects is null) return ServiceResult<object>.BadRequest("部門不在您的資料範圍內。");
        var canViewCost = scope.HasOption("quotes", "view_cost");
        var query = PendingApprovalQuery(projects);
        if (list.KeywordText is string keyword)
        {
            query = query.Where(value => value.Quote.QuoteNo.Contains(keyword) || value.Project.Name.Contains(keyword) || value.Quote.ClientName.Contains(keyword));
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderBy(value => value.Quote.SubmittedAt ?? value.Quote.UpdatedAt).ThenBy(value => value.Quote.QuoteNo)
            .Skip(list.Skip).Take(list.PageSizeValue)
            .Select(value => new
            {
                value.Quote.Id,
                value.Quote.QuoteNo,
                value.Quote.RevisionNo,
                value.Quote.Title,
                value.Quote.ClientName,
                value.Quote.Currency,
                value.Quote.NetAmount,
                value.Quote.DiscountAmount,
                value.Quote.Total,
                value.Quote.GrossMargin,
                value.Quote.SubmittedBy,
                value.Quote.SubmittedAt,
                projectId = value.Project.Id,
                value.Project.ProjectNo,
                projectName = value.Project.Name,
            })
            .ToListAsync(cancellationToken);

        var submitterIds = rows.Select(value => value.SubmittedBy).OfType<Guid>().Distinct().ToList();
        var submitterNames = submitterIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Users.AsNoTracking().Where(value => submitterIds.Contains(value.Id)).ToDictionaryAsync(value => value.Id, value => value.DisplayName, cancellationToken);

        HashSet<Guid> belowCostQuoteIds = [];
        if (canViewCost && rows.Count > 0)
        {
            var quoteIds = rows.Select(value => value.Id).ToList();
            var costItems = await db.QuoteItems.AsNoTracking()
                .Where(value => quoteIds.Contains(value.QuoteId) && value.LineType == "item" && value.UnitCost != null)
                .Select(value => new { value.QuoteId, value.UnitPrice, value.DiscountRate, value.UnitCost })
                .ToListAsync(cancellationToken);
            belowCostQuoteIds = costItems
                .Where(item => item.UnitPrice * (1m - item.DiscountRate / 100m) < item.UnitCost!.Value)
                .Select(item => item.QuoteId)
                .ToHashSet();
        }

        var items = rows.Select(value => new
        {
            value.Id,
            value.QuoteNo,
            value.RevisionNo,
            value.Title,
            value.ClientName,
            value.Currency,
            value.NetAmount,
            value.DiscountAmount,
            value.Total,
            grossMargin = canViewCost ? value.GrossMargin : (decimal?)null,
            grossMarginRate = canViewCost && value.GrossMargin is decimal gm && value.NetAmount > 0 ? Math.Round(gm / value.NetAmount * 100m, 1, MidpointRounding.AwayFromZero) : (decimal?)null,
            hasBelowCostItem = canViewCost && belowCostQuoteIds.Contains(value.Id),
            submittedByName = value.SubmittedBy is Guid uid ? submitterNames.GetValueOrDefault(uid) : null,
            value.SubmittedAt,
            value.projectId,
            value.ProjectNo,
            value.projectName,
        });

        return ServiceResult<object>.Ok(new { total, page = list.PageValue, pageSize = list.PageSizeValue, canViewCost, items });
    }

    /// <summary>90 天內到期的保固清單（分頁）：依到期日由近到遠；篩選條件與 Summary 相同。</summary>
    public async Task<ServiceResult<object>> ExpiringWarrantiesPageAsync(RequestScope scope, DashboardQuery filter, ListQuery list, CancellationToken cancellationToken)
    {
        var projects = await FilteredProjectsAsync(scope, filter, cancellationToken);
        if (projects is null) return ServiceResult<object>.BadRequest("部門不在您的資料範圍內。");
        var query = ExpiringWarrantyQuery(projects, BusinessTime.Today);
        if (list.KeywordText is string keyword)
        {
            query = query.Where(value => value.Warranty.Subject.Contains(keyword) || value.Warranty.WarrantyNo.Contains(keyword) || value.Project.Name.Contains(keyword) || value.Project.Client.Name.Contains(keyword));
        }
        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderBy(value => value.Warranty.EndDate).ThenBy(value => value.Warranty.WarrantyNo)
            .Skip(list.Skip).Take(list.PageSizeValue)
            .Select(value => new { value.Warranty.Id, value.Warranty.WarrantyNo, value.Warranty.Subject, value.Warranty.EndDate, projectId = value.Project.Id, value.Project.ProjectNo, projectName = value.Project.Name, clientName = value.Project.Client.Name })
            .ToListAsync(cancellationToken);
        return ServiceResult<object>.Ok(new { total, page = list.PageValue, pageSize = list.PageSizeValue, items });
    }

    /// <summary>
    /// 查詢部門或個人業務之年度／本季業績目標達成總覽（分頁與排序皆由後端處理，嚴格遵循資料範圍與金額權限）。
    /// </summary>
    /// <param name="scope">目前使用者範圍。</param>
    /// <param name="filter">與 Summary 相同的年度、口徑、部門與業務篩選。</param>
    /// <param name="query">檢視維度、關鍵字、排序與分頁參數。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>包含目標達成統計清單之分頁回應。</returns>
    public async Task<ServiceResult<object>> TargetPerformancePageAsync(
        RequestScope scope,
        DashboardQuery filter,
        TargetPerformanceQuery query,
        CancellationToken cancellationToken)
    {
        var dimension = string.IsNullOrWhiteSpace(query.Dimension) ? "department" : query.Dimension.Trim();
        if (dimension is not ("department" or "user"))
            return ServiceResult<object>.BadRequest("檢視維度只能是 department 或 user。");

        var metric = filter.Metric ?? "accepted";
        if (!Metrics.Contains(metric)) return ServiceResult<object>.BadRequest("業績口徑只能是 accepted、orders 或 invoiced。");

        var startMonth = await db.CompanySettings.AsNoTracking().Select(value => (int?)value.FiscalYearStartMonth).SingleOrDefaultAsync(cancellationToken) ?? 1;
        var today = BusinessTime.Today;
        var currentFiscalYear = today.Month >= startMonth ? today.Year : today.Year - 1;
        var year = filter.Year ?? currentFiscalYear;
        if (year < 2000 || year > today.Year + 1) return ServiceResult<object>.BadRequest("年度不正確。");

        var start = new DateOnly(year, startMonth, 1);
        var end = start.AddYears(1);
        var isCurrentYear = year == currentFiscalYear;
        var monthIndex = isCurrentYear ? (today.Year - start.Year) * 12 + today.Month - start.Month : 11;
        var quarterIndex = monthIndex / 3;
        var quarterStart = start.AddMonths(quarterIndex * 3);
        var quarterEnd = quarterStart.AddMonths(3);
        var canAmount = scope.HasOption("dashboard", "view_amount");

        var projects = await FilteredProjectsAsync(scope, filter, cancellationToken);
        if (projects is null) return ServiceResult<object>.BadRequest("部門不在您的資料範圍內。");

        var metricRows = metric switch
        {
            "orders" => await OrderRowsAsync(projects, start, end, cancellationToken),
            "invoiced" => await InvoiceRowsAsync(projects, start, end, cancellationToken),
            _ => await AcceptedRowsAsync(projects, start, end, cancellationToken),
        };

        var targetMap = (await db.SalesTargets.AsNoTracking()
            .Where(value => value.FiscalYear == year && value.Metric == metric && value.ScopeType == dimension)
            .ToListAsync(cancellationToken))
            .ToDictionary(value => value.TargetId);

        var allowedDeptIds = await access.AllowedDepartmentIdsAsync(scope, cancellationToken);
        HashSet<Guid>? departmentScope = allowedDeptIds is null ? null : allowedDeptIds.ToHashSet();
        if (filter.DepartmentId is Guid filterDeptId)
        {
            var subtree = await db.DepartmentClosures.AsNoTracking()
                .Where(value => value.AncestorId == filterDeptId)
                .Select(value => value.DescendantId)
                .ToHashSetAsync(cancellationToken);
            departmentScope = departmentScope is null ? subtree : departmentScope.Intersect(subtree).ToHashSet();
        }

        var rows = new List<TargetPerformanceItem>();

        if (dimension == "department")
        {
            var departments = await db.Departments.AsNoTracking()
                .Where(value => value.IsActive)
                .OrderBy(value => value.SortOrder).ThenBy(value => value.Name)
                .Select(value => new { value.Id, value.ParentId, value.Name })
                .ToListAsync(cancellationToken);

            var visibleDepartments = departmentScope is null
                ? departments
                : departments.Where(value => departmentScope.Contains(value.Id)).ToList();

            var closures = await db.DepartmentClosures.AsNoTracking()
                .Select(value => new { value.AncestorId, value.DescendantId })
                .ToListAsync(cancellationToken);
            var descendantsByAncestor = closures
                .GroupBy(value => value.AncestorId)
                .ToDictionary(group => group.Key, group => group.Select(item => item.DescendantId).ToHashSet());

            foreach (var dept in visibleDepartments)
            {
                var subIds = descendantsByAncestor.GetValueOrDefault(dept.Id) ?? [dept.Id];
                var deptMetricRows = metricRows.Where(row => row.DepartmentId is Guid did && subIds.Contains(did)).ToList();
                var annualActual = deptMetricRows.Sum(row => row.Amount);
                var quarterActual = isCurrentYear
                    ? deptMetricRows.Where(row => row.Date >= quarterStart && row.Date < quarterEnd).Sum(row => row.Amount)
                    : 0m;
                targetMap.TryGetValue(dept.Id, out var targetRow);
                decimal[]? quarters = targetRow is null ? null : [targetRow.Q1, targetRow.Q2, targetRow.Q3, targetRow.Q4];
                var progress = quarters is null
                    ? null
                    : DashboardRules.ComputeTargetProgress(quarters, annualActual, quarterActual, quarterIndex, isCurrentYear, start, today);

                rows.Add(new TargetPerformanceItem(
                    dept.Id,
                    dept.Name,
                    null,
                    null,
                    progress?.AnnualTarget,
                    annualActual,
                    progress?.AnnualRate,
                    progress?.AnnualGap,
                    progress?.CurrentQuarterTarget,
                    isCurrentYear ? quarterActual : null,
                    progress?.CurrentQuarterRate,
                    progress?.ProjectedRate,
                    deptMetricRows.Count));
            }
        }
        else
        {
            var canViewAllStaff = scope.HasOption("dashboard", "view_all_staff") && scope.DataScope != DataScopes.Own;
            var membersQuery = db.CompanyMemberships.AsNoTracking()
                .Where(value => value.IsActive && value.User.Status == "active");

            if (!canViewAllStaff)
                membersQuery = membersQuery.Where(value => value.UserId == scope.UserId);
            else if (departmentScope is not null)
                membersQuery = membersQuery.Where(value => value.DepartmentId != null && departmentScope.Contains(value.DepartmentId.Value));

            if (filter.OwnerUserId is Guid filterOwnerId)
                membersQuery = membersQuery.Where(value => value.UserId == filterOwnerId);

            var members = await membersQuery
                .OrderBy(value => value.User.DisplayName)
                .Select(value => new { value.UserId, value.User.DisplayName, value.User.Account, value.DepartmentId })
                .ToListAsync(cancellationToken);

            var deptNames = await db.Departments.AsNoTracking()
                .ToDictionaryAsync(value => value.Id, value => value.Name, cancellationToken);

            var rowsByUser = metricRows
                .GroupBy(row => row.OwnerUserId)
                .ToDictionary(group => group.Key, group => group.ToList());

            foreach (var member in members)
            {
                var userRows = rowsByUser.GetValueOrDefault(member.UserId) ?? [];
                var annualActual = userRows.Sum(row => row.Amount);
                var quarterActual = isCurrentYear
                    ? userRows.Where(row => row.Date >= quarterStart && row.Date < quarterEnd).Sum(row => row.Amount)
                    : 0m;
                targetMap.TryGetValue(member.UserId, out var targetRow);
                decimal[]? quarters = targetRow is null ? null : [targetRow.Q1, targetRow.Q2, targetRow.Q3, targetRow.Q4];
                var progress = quarters is null
                    ? null
                    : DashboardRules.ComputeTargetProgress(quarters, annualActual, quarterActual, quarterIndex, isCurrentYear, start, today);

                rows.Add(new TargetPerformanceItem(
                    member.UserId,
                    member.DisplayName,
                    member.Account,
                    member.DepartmentId is Guid did ? deptNames.GetValueOrDefault(did) : null,
                    progress?.AnnualTarget,
                    annualActual,
                    progress?.AnnualRate,
                    progress?.AnnualGap,
                    progress?.CurrentQuarterTarget,
                    isCurrentYear ? quarterActual : null,
                    progress?.CurrentQuarterRate,
                    progress?.ProjectedRate,
                    userRows.Count));
            }
        }

        if (query.KeywordText is string keyword)
        {
            rows = rows.Where(item =>
                item.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || (item.Account is not null && item.Account.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                || (item.DepartmentName is not null && item.DepartmentName.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        var desc = query.Desc ?? true;
        IEnumerable<TargetPerformanceItem> ordered = query.Sort switch
        {
            "name" => desc ? rows.OrderByDescending(value => value.Name, StringComparer.Ordinal) : rows.OrderBy(value => value.Name, StringComparer.Ordinal),
            "annualTarget" => desc
                ? rows.OrderByDescending(value => value.AnnualTarget ?? -1m).ThenByDescending(value => value.AnnualActual)
                : rows.OrderBy(value => value.AnnualTarget ?? decimal.MaxValue).ThenBy(value => value.AnnualActual),
            "annualActual" => desc
                ? rows.OrderByDescending(value => value.AnnualActual).ThenByDescending(value => value.AnnualRate ?? -1m)
                : rows.OrderBy(value => value.AnnualActual).ThenBy(value => value.AnnualRate ?? decimal.MaxValue),
            "currentQuarterRate" => desc
                ? rows.OrderByDescending(value => value.CurrentQuarterRate ?? -1m).ThenByDescending(value => value.AnnualActual)
                : rows.OrderBy(value => value.CurrentQuarterRate ?? decimal.MaxValue).ThenBy(value => value.AnnualActual),
            "count" => desc
                ? rows.OrderByDescending(value => value.Count).ThenByDescending(value => value.AnnualActual)
                : rows.OrderBy(value => value.Count).ThenBy(value => value.AnnualActual),
            _ => desc
                ? rows.OrderByDescending(value => value.AnnualRate.HasValue).ThenByDescending(value => value.AnnualRate ?? -1m).ThenByDescending(value => value.AnnualActual)
                : rows.OrderByDescending(value => value.AnnualRate.HasValue).ThenBy(value => value.AnnualRate ?? decimal.MaxValue).ThenBy(value => value.AnnualActual),
        };

        var total = rows.Count;
        var withTargetCount = rows.Count(value => value.AnnualTarget is > 0);
        var achievedCount = rows.Count(value => value.AnnualRate is >= 100m);

        var items = ordered
            .Skip(query.Skip)
            .Take(query.PageSizeValue)
            .Select(value => new
            {
                value.TargetId,
                value.Name,
                value.Account,
                value.DepartmentName,
                annualTarget = canAmount ? value.AnnualTarget : null,
                annualActual = canAmount ? value.AnnualActual : (decimal?)null,
                value.AnnualRate,
                annualGap = canAmount ? value.AnnualGap : null,
                currentQuarterTarget = canAmount ? value.CurrentQuarterTarget : null,
                currentQuarterActual = canAmount ? value.CurrentQuarterActual : null,
                value.CurrentQuarterRate,
                value.ProjectedRate,
                value.Count,
            })
            .ToArray();

        return ServiceResult<object>.Ok(new
        {
            dimension,
            fiscalYear = year,
            metric,
            isCurrentYear,
            currentQuarterNo = isCurrentYear ? quarterIndex + 1 : (int?)null,
            canViewAmount = canAmount,
            total,
            withTargetCount,
            achievedCount,
            page = query.PageValue,
            pageSize = query.PageSizeValue,
            items,
        });
    }

    /// <summary>
    /// 獨立查詢案件狀態分布（供首頁「案件狀態」卡片單獨篩選部門或業務使用）。
    /// </summary>
    /// <param name="scope">目前使用者範圍。</param>
    /// <param name="filter">年度、部門與負責業務篩選。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>案件各狀態件數與成交統計。</returns>
    public async Task<ServiceResult<object>> ProjectStatusAsync(RequestScope scope, DashboardQuery filter, CancellationToken cancellationToken)
    {
        var startMonth = await db.CompanySettings.AsNoTracking().Select(value => (int?)value.FiscalYearStartMonth).SingleOrDefaultAsync(cancellationToken) ?? 1;
        var today = BusinessTime.Today;
        var currentFiscalYear = today.Month >= startMonth ? today.Year : today.Year - 1;
        var year = filter.Year ?? currentFiscalYear;
        if (year < 2000 || year > today.Year + 1) return ServiceResult<object>.BadRequest("年度不正確。");

        var start = new DateOnly(year, startMonth, 1);
        var end = start.AddYears(1);
        var projects = await FilteredProjectsAsync(scope, filter, cancellationToken);
        if (projects is null) return ServiceResult<object>.BadRequest("部門不在您的資料範圍內。");

        return ServiceResult<object>.Ok(await ProjectStatsAsync(projects, start, end, cancellationToken));
    }

    /// <summary>
    /// 獨立查詢業務業績排行（供首頁「業務排行」卡片單獨篩選部門或業務使用）。
    /// </summary>
    /// <param name="scope">目前使用者範圍。</param>
    /// <param name="filter">年度、口徑、部門與負責業務篩選。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>依實績排序之業務排行清單。</returns>
    public async Task<ServiceResult<object>> RankingOnlyAsync(RequestScope scope, DashboardQuery filter, CancellationToken cancellationToken)
    {
        var metric = filter.Metric ?? "accepted";
        if (!Metrics.Contains(metric)) return ServiceResult<object>.BadRequest("業績口徑只能是 accepted、orders 或 invoiced。");
        var startMonth = await db.CompanySettings.AsNoTracking().Select(value => (int?)value.FiscalYearStartMonth).SingleOrDefaultAsync(cancellationToken) ?? 1;
        var today = BusinessTime.Today;
        var currentFiscalYear = today.Month >= startMonth ? today.Year : today.Year - 1;
        var year = filter.Year ?? currentFiscalYear;
        if (year < 2000 || year > today.Year + 1) return ServiceResult<object>.BadRequest("年度不正確。");

        var start = new DateOnly(year, startMonth, 1);
        var end = start.AddYears(1);
        var canAmount = scope.HasOption("dashboard", "view_amount");
        var projects = await FilteredProjectsAsync(scope, filter, cancellationToken);
        if (projects is null) return ServiceResult<object>.BadRequest("部門不在您的資料範圍內。");

        var rows = metric switch
        {
            "orders" => await OrderRowsAsync(projects, start, end, cancellationToken),
            "invoiced" => await InvoiceRowsAsync(projects, start, end, cancellationToken),
            _ => await AcceptedRowsAsync(projects, start, end, cancellationToken),
        };
        var items = await RankingAsync(rows, start, end, canAmount, cancellationToken);
        return ServiceResult<object>.Ok(new { items });
    }
}

/// <summary>部門或個人目標達成總覽內部彙總列。</summary>
internal sealed record TargetPerformanceItem(
    Guid TargetId,
    string Name,
    string? Account,
    string? DepartmentName,
    decimal? AnnualTarget,
    decimal AnnualActual,
    decimal? AnnualRate,
    decimal? AnnualGap,
    decimal? CurrentQuarterTarget,
    decimal? CurrentQuarterActual,
    decimal? CurrentQuarterRate,
    decimal? ProjectedRate,
    int Count);

// 匿名型別無法跨方法傳遞，所以相接結果用具名類別；EF 只認得成員初始化，不能改成含建構子的 record。
/// <summary>保固與其所屬專案的相接結果。</summary>
internal sealed class WarrantyProject
{
    public required ProjectWarranty Warranty { get; init; }
    public required Project Project { get; init; }
}

/// <summary>發票與其所屬專案的相接結果。</summary>
internal sealed class InvoiceProject
{
    public required ProjectInvoice Invoice { get; init; }
    public required Project Project { get; init; }
}

/// <summary>待核准報價與其所屬專案的相接結果。</summary>
internal sealed class QuoteProject
{
    public required Quote Quote { get; init; }
    public required Project Project { get; init; }
}
