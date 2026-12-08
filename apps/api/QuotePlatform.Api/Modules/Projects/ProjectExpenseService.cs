using Microsoft.EntityFrameworkCore;
using QuotePlatform.Api.Infrastructure;
using QuotePlatform.Api.Modules.Common;
using QuotePlatform.Api.Modules.ProjectDocuments;
using QuotePlatform.Api.Modules.Quotes;

namespace QuotePlatform.Api.Modules.Projects;

/// <summary>
/// 專案實際成本支出列表查詢參數契約。
/// </summary>
/// <param name="Category">支出類別篩選（material／subcontract／travel／other）。</param>
/// <param name="Keyword">關鍵字搜尋（比對廠商、摘要、進項發票號碼與備註）。</param>
/// <param name="Sort">排序欄位（expenseDate／amount／totalAmount／category）。</param>
/// <param name="Desc">是否降冪排序；預設依支出日期降冪。</param>
/// <param name="Page">頁碼（從 1 開始）。</param>
/// <param name="PageSize">每頁筆數（1–200）。</param>
public sealed record ProjectExpenseQuery(
    string? Category,
    string? Keyword,
    string? Sort,
    bool? Desc,
    int? Page,
    int? PageSize)
{
    /// <summary>正規化關鍵字字串。</summary>
    public string? KeywordText => string.IsNullOrWhiteSpace(Keyword) ? null : Keyword.Trim();

    /// <summary>正規化頁碼。</summary>
    public int PageValue => Math.Max(Page ?? 1, 1);

    /// <summary>正規化每頁筆數。</summary>
    public int PageSizeValue => Math.Clamp(PageSize ?? 20, 1, 200);

    /// <summary>略過筆數。</summary>
    public int Skip => (PageValue - 1) * PageSizeValue;
}

/// <summary>
/// 新增或更新專案成本支出之輸入契約。
/// </summary>
/// <param name="Category">支出類別（material／subcontract／travel／other）。</param>
/// <param name="ExpenseDate">支出發生日期。</param>
/// <param name="VendorName">廠商或收款對象名稱。</param>
/// <param name="Description">支出項目摘要（必填）。</param>
/// <param name="Amount">未稅金額（>= 0）。</param>
/// <param name="TaxAmount">稅額（>= 0）。</param>
/// <param name="InvoiceNo">進項發票或憑證編號。</param>
/// <param name="Note">備註說明。</param>
public sealed record ProjectExpenseInput(
    string? Category,
    DateOnly ExpenseDate,
    string? VendorName,
    string? Description,
    decimal Amount,
    decimal TaxAmount,
    string? InvoiceNo,
    string? Note);

/// <summary>
/// 專案實際成本支出與預估／實際損益對比服務。
/// 所有讀寫皆先經由 <see cref="ProjectAccessService"/> 確認專案資料範圍與寫入權限。
/// </summary>
/// <param name="db">資料庫上下文。</param>
/// <param name="projectAccess">專案資料範圍服務。</param>
/// <param name="audit">稽核紀錄服務。</param>
public sealed class ProjectExpenseService(QuoteDbContext db, ProjectAccessService projectAccess, AuditService audit)
{
    /// <summary>
    /// 查詢指定專案之預估 vs. 實際毛利彙總、類別成本分布與分頁支出明細。
    /// </summary>
    /// <param name="scope">當前已驗證請求範圍。</param>
    /// <param name="projectId">專案唯一識別碼。</param>
    /// <param name="query">支出明細篩選與分頁條件。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>損益彙總、基準報價摘要、各類別支出統計與分頁支出明細。</returns>
    public async Task<ServiceResult<object>> GetProfitAsync(
        RequestScope scope,
        Guid projectId,
        ProjectExpenseQuery query,
        CancellationToken cancellationToken)
    {
        var access = await projectAccess.GetAsync(scope, projectId, track: false, cancellationToken);
        if (access is null) return ServiceResult<object>.NotFound("找不到專案。");

        if (!string.IsNullOrWhiteSpace(query.Category) && !ProjectProfitRules.IsValidCategory(query.Category))
            return ServiceResult<object>.BadRequest("支出類別只能是 material、subcontract、travel 或 other。");

        var projectQuotes = await db.Quotes.AsNoTracking()
            .Where(value => value.ProjectId == projectId && value.Status != QuoteStatuses.Superseded)
            .OrderByDescending(value => value.Status == QuoteStatuses.Accepted)
            .ThenByDescending(value => value.QuoteDate)
            .ThenByDescending(value => value.RevisionNo)
            .ThenByDescending(value => value.CreatedAt)
            .Select(value => new
            {
                value.Id,
                value.QuoteNo,
                value.RevisionNo,
                value.Status,
                value.NetAmount,
                value.CostTotal,
                value.Total,
            })
            .ToListAsync(cancellationToken);

        // 有定案時以「所有已接受報價」合計為基準；尚未定案時只取一份最新有效報價當參考，不把多份草稿相加。
        var baselineQuotes = projectQuotes.Where(value => value.Status == QuoteStatuses.Accepted).ToList();
        if (baselineQuotes.Count == 0)
        {
            var fallback = projectQuotes.FirstOrDefault(value => value.Status != QuoteStatuses.Rejected) ?? projectQuotes.FirstOrDefault();
            if (fallback is not null) baselineQuotes.Add(fallback);
        }
        var basis = baselineQuotes.Count == 0 ? "none" : baselineQuotes[0].Status == QuoteStatuses.Accepted ? "accepted" : "latest_quote";

        // 營收認列依未取消出貨單：逐張有效訂單將分配金額換算為未稅收入後加總；已開票未稅額另行彙總供核對。
        var activeOrders = await db.ProjectOrders.AsNoTracking()
            .Where(value => value.ProjectId == projectId && value.Status != "cancelled")
            .Select(value => new { value.Id, value.TaxIncluded, value.TaxType, value.TaxRate, value.Amount, value.Total, value.Currency })
            .ToListAsync(cancellationToken);
        var activeOrderIds = activeOrders.Select(value => value.Id).ToList();
        var shippedAllocatedByOrder = activeOrderIds.Count == 0
            ? []
            : await db.ShipmentPaymentAllocations.AsNoTracking()
                .Join(db.ProjectShipments.AsNoTracking().Where(value => activeOrderIds.Contains(value.OrderId) && value.Status != "cancelled"),
                    allocation => allocation.ShipmentId, shipment => shipment.Id,
                    (allocation, shipment) => new { shipment.OrderId, allocation.Amount })
                .GroupBy(value => value.OrderId)
                .Select(group => new { OrderId = group.Key, Amount = group.Sum(value => value.Amount) })
                .ToDictionaryAsync(value => value.OrderId, value => value.Amount, cancellationToken);
        var shippedRevenue = activeOrders.Sum(order => OrderRules.ShipmentAmounts(
            shippedAllocatedByOrder.GetValueOrDefault(order.Id),
            order.TaxIncluded,
            order.TaxType,
            order.TaxRate,
            order.Amount,
            order.Total,
            order.Currency).NetAmount);

        var invoicedSalesAmount = await db.ProjectInvoices.AsNoTracking()
            .Where(value => value.ProjectId == projectId && value.Status != "void")
            .SumAsync(value => (decimal?)value.SalesAmount, cancellationToken) ?? 0m;

        var allExpenses = db.ProjectExpenses.AsNoTracking().Where(value => value.ProjectId == projectId);
        var categoryBreakdownRaw = await allExpenses
            .GroupBy(value => value.Category)
            .Select(group => new
            {
                Category = group.Key,
                Amount = group.Sum(value => value.Amount),
                TotalAmount = group.Sum(value => value.TotalAmount),
                Count = group.Count(),
            })
            .ToListAsync(cancellationToken);

        var actualCost = categoryBreakdownRaw.Sum(value => value.Amount);
        var actualCostTaxIncluded = categoryBreakdownRaw.Sum(value => value.TotalAmount);
        var categoryMap = categoryBreakdownRaw.ToDictionary(value => value.Category, StringComparer.Ordinal);

        var summary = ProjectProfitRules.ComputeProfit(
            basis,
            baselineQuotes.Sum(value => value.NetAmount),
            activeOrders.Count == 0 ? null : activeOrders.Sum(value => value.Amount),
            baselineQuotes.Sum(value => value.CostTotal ?? 0m),
            shippedRevenue,
            invoicedSalesAmount,
            actualCost);

        var filtered = allExpenses;
        if (!string.IsNullOrWhiteSpace(query.Category))
            filtered = filtered.Where(value => value.Category == query.Category);
        if (query.KeywordText is string keyword)
        {
            filtered = filtered.Where(value =>
                value.Description.Contains(keyword)
                || (value.VendorName != null && value.VendorName.Contains(keyword))
                || (value.InvoiceNo != null && value.InvoiceNo.Contains(keyword))
                || (value.Note != null && value.Note.Contains(keyword)));
        }

        var desc = query.Desc ?? true;
        filtered = query.Sort switch
        {
            "amount" => desc ? filtered.OrderByDescending(value => value.Amount).ThenByDescending(value => value.ExpenseDate) : filtered.OrderBy(value => value.Amount).ThenBy(value => value.ExpenseDate),
            "totalAmount" => desc ? filtered.OrderByDescending(value => value.TotalAmount).ThenByDescending(value => value.ExpenseDate) : filtered.OrderBy(value => value.TotalAmount).ThenBy(value => value.ExpenseDate),
            "category" => desc ? filtered.OrderByDescending(value => value.Category).ThenByDescending(value => value.ExpenseDate) : filtered.OrderBy(value => value.Category).ThenBy(value => value.ExpenseDate),
            _ => desc ? filtered.OrderByDescending(value => value.ExpenseDate).ThenByDescending(value => value.CreatedAt) : filtered.OrderBy(value => value.ExpenseDate).ThenBy(value => value.CreatedAt),
        };

        var total = await filtered.CountAsync(cancellationToken);
        var rows = await filtered
            .Skip(query.Skip)
            .Take(query.PageSizeValue)
            .Select(value => new
            {
                value.Id,
                value.Category,
                value.ExpenseDate,
                value.VendorName,
                value.Description,
                value.Amount,
                value.TaxAmount,
                value.TotalAmount,
                value.InvoiceNo,
                value.Note,
                value.CreatedBy,
                value.CreatedAt,
                value.UpdatedAt,
            })
            .ToListAsync(cancellationToken);

        var creatorIds = rows.Select(value => value.CreatedBy).Distinct().ToList();
        var creatorNames = creatorIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Users.AsNoTracking()
                .Where(value => creatorIds.Contains(value.Id))
                .ToDictionaryAsync(value => value.Id, value => value.DisplayName, cancellationToken);

        return ServiceResult<object>.Ok(new
        {
            canWrite = access.CanWrite && access.Project.Status != ProjectStatuses.Closed,
            projectStatus = access.Project.Status,
            baselineQuotes = baselineQuotes.Select(value => new
            {
                value.Id,
                value.QuoteNo,
                value.RevisionNo,
                value.Status,
                value.NetAmount,
                costTotal = value.CostTotal ?? 0m,
                value.Total,
            }),
            summary = new
            {
                summary.Basis,
                summary.EstimatedRevenue,
                summary.OrderRevenue,
                summary.EstimatedCost,
                summary.EstimatedProfit,
                summary.EstimatedMarginRate,
                summary.ShippedRevenue,
                summary.InvoicedRevenue,
                summary.ActualCost,
                actualCostTaxIncluded,
                summary.ActualProfit,
                summary.ActualMarginRate,
                summary.ShippedProfit,
                summary.CostUtilizationRate,
                summary.IsOverBudget,
            },
            byCategory = ProjectProfitRules.Categories.Select(category =>
            {
                categoryMap.TryGetValue(category, out var stat);
                return new
                {
                    category,
                    amount = stat?.Amount ?? 0m,
                    totalAmount = stat?.TotalAmount ?? 0m,
                    count = stat?.Count ?? 0,
                };
            }),
            expenses = new
            {
                total,
                page = query.PageValue,
                pageSize = query.PageSizeValue,
                items = rows.Select(value => new
                {
                    value.Id,
                    value.Category,
                    value.ExpenseDate,
                    value.VendorName,
                    value.Description,
                    value.Amount,
                    value.TaxAmount,
                    value.TotalAmount,
                    value.InvoiceNo,
                    value.Note,
                    createdByName = creatorNames.GetValueOrDefault(value.CreatedBy, "系統"),
                    value.CreatedAt,
                    value.UpdatedAt,
                }),
            },
        });
    }

    /// <summary>
    /// 於指定專案新增一筆實際成本支出。
    /// </summary>
    /// <param name="scope">當前已驗證請求範圍。</param>
    /// <param name="projectId">專案唯一識別碼。</param>
    /// <param name="input">支出表單資料。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>建立完成之支出識別碼與重算後的含稅合計。</returns>
    public async Task<ServiceResult<object>> CreateAsync(
        RequestScope scope,
        Guid projectId,
        ProjectExpenseInput input,
        CancellationToken cancellationToken)
    {
        var access = await projectAccess.GetAsync(scope, projectId, track: false, cancellationToken);
        if (access is null) return ServiceResult<object>.NotFound("找不到專案。");
        if (!access.CanWrite) return ServiceResult<object>.Forbidden("沒有修改此專案成本支出的權限。");
        if (access.Project.Status == ProjectStatuses.Closed) return ServiceResult<object>.BadRequest("已結案專案不可新增成本支出。");

        if (ValidateInput(input) is string error) return ServiceResult<object>.BadRequest(error);

        var amount = Math.Round(input.Amount, 2, MidpointRounding.AwayFromZero);
        var taxAmount = Math.Round(input.TaxAmount, 2, MidpointRounding.AwayFromZero);
        var totalAmount = Math.Round(amount + taxAmount, 2, MidpointRounding.AwayFromZero);

        var expense = new ProjectExpense
        {
            ProjectId = projectId,
            Category = input.Category!.Trim(),
            ExpenseDate = input.ExpenseDate,
            VendorName = CleanOptional(input.VendorName, 200),
            Description = input.Description!.Trim(),
            Amount = amount,
            TaxAmount = taxAmount,
            TotalAmount = totalAmount,
            InvoiceNo = CleanOptional(input.InvoiceNo, 50),
            Note = CleanOptional(input.Note, 2000),
            CreatedBy = scope.UserId,
        };

        db.ProjectExpenses.Add(expense);
        audit.Add(scope.CompanyId, scope.UserId, "project_expense", expense.Id, "create",
            after: Snapshot(expense));
        await db.SaveChangesAsync(cancellationToken);

        return ServiceResult<object>.Created(new { id = expense.Id, expense.TotalAmount });
    }

    /// <summary>
    /// 更新既有專案成本支出紀錄。
    /// </summary>
    /// <param name="scope">當前已驗證請求範圍。</param>
    /// <param name="projectId">專案唯一識別碼。</param>
    /// <param name="expenseId">支出紀錄唯一識別碼。</param>
    /// <param name="input">更新後之支出資料。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>成功回傳 204 NoContent；查無紀錄或無權限時回傳對應狀態碼。</returns>
    public async Task<ServiceResult<Empty>> UpdateAsync(
        RequestScope scope,
        Guid projectId,
        Guid expenseId,
        ProjectExpenseInput input,
        CancellationToken cancellationToken)
    {
        var access = await projectAccess.GetAsync(scope, projectId, track: false, cancellationToken);
        if (access is null) return ServiceResult<Empty>.NotFound("找不到專案。");
        if (!access.CanWrite) return ServiceResult<Empty>.Forbidden("沒有修改此專案成本支出的權限。");
        if (access.Project.Status == ProjectStatuses.Closed) return ServiceResult<Empty>.BadRequest("已結案專案不可修改成本支出。");

        if (ValidateInput(input) is string error) return ServiceResult<Empty>.BadRequest(error);

        var expense = await db.ProjectExpenses
            .SingleOrDefaultAsync(value => value.Id == expenseId && value.ProjectId == projectId, cancellationToken);
        if (expense is null) return ServiceResult<Empty>.NotFound("找不到成本支出紀錄。");

        var before = Snapshot(expense);
        var amount = Math.Round(input.Amount, 2, MidpointRounding.AwayFromZero);
        var taxAmount = Math.Round(input.TaxAmount, 2, MidpointRounding.AwayFromZero);

        expense.Category = input.Category!.Trim();
        expense.ExpenseDate = input.ExpenseDate;
        expense.VendorName = CleanOptional(input.VendorName, 200);
        expense.Description = input.Description!.Trim();
        expense.Amount = amount;
        expense.TaxAmount = taxAmount;
        expense.TotalAmount = Math.Round(amount + taxAmount, 2, MidpointRounding.AwayFromZero);
        expense.InvoiceNo = CleanOptional(input.InvoiceNo, 50);
        expense.Note = CleanOptional(input.Note, 2000);
        expense.UpdatedBy = scope.UserId;
        expense.UpdatedAt = DateTimeOffset.UtcNow;

        audit.Add(scope.CompanyId, scope.UserId, "project_expense", expense.Id, "update",
            before: before, after: Snapshot(expense));
        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult<Empty>.Ok(Empty.Value);
    }

    /// <summary>
    /// 軟刪除專案成本支出紀錄。
    /// </summary>
    /// <param name="scope">當前已驗證請求範圍。</param>
    /// <param name="projectId">專案唯一識別碼。</param>
    /// <param name="expenseId">支出紀錄唯一識別碼。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>成功回傳 204 NoContent。</returns>
    public async Task<ServiceResult<Empty>> DeleteAsync(
        RequestScope scope,
        Guid projectId,
        Guid expenseId,
        CancellationToken cancellationToken)
    {
        var access = await projectAccess.GetAsync(scope, projectId, track: false, cancellationToken);
        if (access is null) return ServiceResult<Empty>.NotFound("找不到專案。");
        if (!access.CanWrite) return ServiceResult<Empty>.Forbidden("沒有刪除此專案成本支出的權限。");
        if (access.Project.Status == ProjectStatuses.Closed) return ServiceResult<Empty>.BadRequest("已結案專案不可刪除成本支出。");

        var expense = await db.ProjectExpenses
            .SingleOrDefaultAsync(value => value.Id == expenseId && value.ProjectId == projectId, cancellationToken);
        if (expense is null) return ServiceResult<Empty>.NotFound("找不到成本支出紀錄。");

        var before = Snapshot(expense);
        var now = DateTimeOffset.UtcNow;
        expense.IsDeleted = true;
        expense.DeletedAt = now;
        expense.UpdatedBy = scope.UserId;
        expense.UpdatedAt = now;

        audit.Add(scope.CompanyId, scope.UserId, "project_expense", expense.Id, "delete", before: before);
        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult<Empty>.Ok(Empty.Value);
    }

    private static string? ValidateInput(ProjectExpenseInput input)
    {
        if (!ProjectProfitRules.IsValidCategory(input.Category?.Trim()))
            return "支出類別只能是 material、subcontract、travel 或 other。";
        if (string.IsNullOrWhiteSpace(input.Description))
            return "請輸入支出項目摘要。";
        if (input.Description.Trim().Length > 300)
            return "支出項目摘要不可超過 300 字。";
        if (input.Amount < 0 || input.TaxAmount < 0)
            return "未稅金額與稅額不可小於 0。";
        if (input.Amount == 0 && input.TaxAmount == 0)
            return "未稅金額與稅額不可同時為 0。";
        return null;
    }

    private static string? CleanOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed;
    }

    private static object Snapshot(ProjectExpense expense) => new
    {
        expense.ProjectId,
        expense.Category,
        expense.ExpenseDate,
        expense.VendorName,
        expense.Description,
        expense.Amount,
        expense.TaxAmount,
        expense.TotalAmount,
        expense.InvoiceNo,
    };
}
