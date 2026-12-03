using Microsoft.EntityFrameworkCore;
using QuotePlatform.Api.Infrastructure;
using QuotePlatform.Api.Modules.Common;
using QuotePlatform.Api.Modules.ProjectDocuments;

namespace QuotePlatform.Api.Modules.Projects;

/// <summary>
/// 專案明細上方資訊卡的整理資料：時程、保固彙總、金額、待開發票、報價進度與未成案原因。
/// 只回傳原始數字與日期，tag 文字與顏色由前端依狀態組合；每一塊依對應資源的讀取權限決定是否回傳（沒有權限為 null）。
/// </summary>
public sealed class ProjectOverviewService(QuoteDbContext db)
{
    /// <summary>彙總保固狀態：沒有保固書。</summary>
    public const string WarrantyNone = "none";

    /// <summary>彙總保固狀態：保固書全部完成（本票已取回，或沒附本票且已到期）。</summary>
    public const string WarrantyDone = "done";

    /// <summary>
    /// 整理單一專案的上方資訊卡資料；呼叫端必須已確認使用者看得到這個專案。
    /// </summary>
    /// <param name="scope">目前請求的權限範圍。</param>
    /// <param name="project">專案（已通過資料範圍檢查）。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>schedule、warranty、amounts、billing、quoteProgress、lostReason 六塊資料。</returns>
    public async Task<object> BuildAsync(RequestScope scope, Project project, CancellationToken cancellationToken)
    {
        var projectId = project.Id;
        var today = BusinessTime.Today;
        var canOrders = scope.Has("orders", "read");
        var canInvoices = scope.Has("invoices", "read");
        var digits = QuoteCalculator.Digits(project.Currency);
        var activeOrders = db.ProjectOrders.AsNoTracking().Where(value => value.ProjectId == projectId && value.Status != "cancelled");

        DateOnly? orderDate = canOrders ? await activeOrders.MinAsync(value => (DateOnly?)value.OrderDate, cancellationToken) : null;
        // 實際完成日只在專案目前處於完成之後的階段才顯示；重開回執行中時不沿用舊的完成日。取最後一次進入已完成的時間。
        DateOnly? completedOn = null;
        if (project.Status is ProjectStatuses.Completed or ProjectStatuses.UnderWarranty or ProjectStatuses.WarrantyExpired or ProjectStatuses.Closed)
        {
            var completedAt = await db.ProjectStatusHistories.AsNoTracking()
                .Where(value => value.ProjectId == projectId && value.ToStatus == ProjectStatuses.Completed)
                .MaxAsync(value => (DateTimeOffset?)value.ChangedAt, cancellationToken);
            if (completedAt is DateTimeOffset at) completedOn = DateOnly.FromDateTime(at.ToOffset(BusinessTime.Offset).DateTime);
        }

        var setting = await db.CompanySettings.AsNoTracking().SingleOrDefaultAsync(cancellationToken) ?? new CompanySetting();
        decimal? expectedTotal = project.ExpectedAmount is decimal expected
            ? QuoteCalculator.Round(expected * (1 + setting.DefaultTaxRate / 100m), digits)
            : null;

        return new
        {
            schedule = new { orderDate, plannedEndDate = project.EndDate, completedOn },
            warranty = scope.Has("warranties", "read") ? await WarrantyAsync(projectId, today, cancellationToken) : null,
            amounts = new
            {
                expectedTotal,
                orderAmount = canOrders ? await activeOrders.SumAsync(value => (decimal?)value.Amount, cancellationToken) ?? 0 : (decimal?)null,
                orderTotal = canOrders ? await activeOrders.SumAsync(value => (decimal?)value.Total, cancellationToken) ?? 0 : (decimal?)null,
            },
            billing = canOrders && canInvoices ? await BillingAsync(projectId, cancellationToken) : null,
            quoteProgress = project.Status == ProjectStatuses.Evaluating && scope.Has("quotes", "read")
                ? await db.Quotes.AsNoTracking()
                    .Where(value => value.ProjectId == projectId && value.IsLatest)
                    .OrderByDescending(value => value.UpdatedAt)
                    .Select(value => new { value.QuoteNo, value.RevisionNo, value.Status, value.SentAt })
                    .FirstOrDefaultAsync(cancellationToken)
                : null,
            lostReason = project.Status == ProjectStatuses.Lost
                ? await db.ProjectStatusHistories.AsNoTracking()
                    .Where(value => value.ProjectId == projectId && value.ToStatus == ProjectStatuses.Lost)
                    .OrderByDescending(value => value.ChangedAt)
                    .Select(value => new { value.Reason, value.ChangedAt })
                    .FirstOrDefaultAsync(cancellationToken)
                : null,
        };
    }

    /// <summary>
    /// 彙總專案底下的保固書：多張時取最需要處理的狀態，優先序為本票未取回 &gt; 保固期內 &gt; 尚未開始 &gt; 全部完成。
    /// </summary>
    /// <param name="projectId">專案識別碼。</param>
    /// <param name="today">今天（台灣日期）。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>張數、最早開始日、最晚到期日、彙總狀態、相關天數（剩餘、已過期或距開始的天數）與是否有本票已取回。</returns>
    private async Task<object> WarrantyAsync(Guid projectId, DateOnly today, CancellationToken cancellationToken)
    {
        var rows = await db.ProjectWarranties.AsNoTracking()
            .Where(value => value.ProjectId == projectId)
            .Select(value => new { value.StartDate, value.EndDate, value.HasPromissoryNote, value.PromissoryNoteReturnedOn })
            .ToListAsync(cancellationToken);
        if (rows.Count == 0) return new { count = 0, startDate = (DateOnly?)null, endDate = (DateOnly?)null, state = WarrantyNone, days = (int?)null, noteReturned = false };

        var items = rows.Select(value => new { value.StartDate, value.EndDate, State = WarrantyRules.StateOf(value.StartDate, value.EndDate, value.HasPromissoryNote, value.PromissoryNoteReturnedOn, today) }).ToList();
        string state;
        int? days;
        var outstanding = items.Where(value => value.State == WarrantyStates.NoteOutstanding).ToList();
        var running = items.Where(value => value.State is WarrantyStates.Active or WarrantyStates.Expiring).ToList();
        var notStarted = items.Where(value => value.State == WarrantyStates.NotStarted).ToList();
        if (outstanding.Count > 0)
        {
            state = WarrantyStates.NoteOutstanding;
            days = outstanding.Max(value => -WarrantyRules.RemainingDays(value.EndDate, today));
        }
        else if (running.Count > 0)
        {
            days = running.Min(value => WarrantyRules.RemainingDays(value.EndDate, today));
            state = days <= 90 ? WarrantyStates.Expiring : WarrantyStates.Active;
        }
        else if (notStarted.Count > 0)
        {
            state = WarrantyStates.NotStarted;
            days = notStarted.Min(value => value.StartDate.DayNumber - today.DayNumber);
        }
        else
        {
            state = WarrantyDone;
            days = null;
        }
        return new
        {
            count = rows.Count,
            startDate = (DateOnly?)rows.Min(value => value.StartDate),
            endDate = (DateOnly?)rows.Max(value => value.EndDate),
            state,
            days,
            noteReturned = items.Any(value => value.State == WarrantyStates.NoteReturned),
        };
    }

    /// <summary>
    /// 待開發票與多開發票：依各有效訂單計算含稅已出貨與已開票後彙總，統一以含稅口徑比較；開票應等於出貨。
    /// </summary>
    /// <param name="projectId">專案識別碼。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>已出貨、已開票、待開發票與多開發票（皆不小於 0）。</returns>
    private async Task<object> BillingAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var activeOrders = await db.ProjectOrders.AsNoTracking()
            .Where(value => value.ProjectId == projectId && value.Status != "cancelled")
            .Select(value => new { value.Id, value.TaxIncluded, value.TaxType, value.TaxRate, value.Amount, value.Total, value.Currency })
            .ToListAsync(cancellationToken);
        var activeOrderIds = activeOrders.Select(value => value.Id).ToList();
        var shippedByOrder = activeOrderIds.Count == 0
            ? []
            : await db.ShipmentPaymentAllocations.AsNoTracking()
                .Join(db.ProjectShipments.AsNoTracking().Where(value => activeOrderIds.Contains(value.OrderId) && value.Status != "cancelled"),
                    allocation => allocation.ShipmentId, shipment => shipment.Id,
                    (allocation, shipment) => new { shipment.OrderId, allocation.Amount })
                .GroupBy(value => value.OrderId)
                .Select(group => new { OrderId = group.Key, Amount = group.Sum(value => value.Amount) })
                .ToDictionaryAsync(value => value.OrderId, value => value.Amount, cancellationToken);

        var invoiceGroups = await db.ProjectInvoices.AsNoTracking()
            .Where(value => value.ProjectId == projectId && value.Status == "issued")
            .GroupBy(value => value.OrderId)
            .Select(group => new { OrderId = group.Key, Total = group.Sum(value => value.TotalAmount) })
            .ToListAsync(cancellationToken);
        var invoicedByOrder = invoiceGroups.Where(value => value.OrderId is not null).ToDictionary(value => value.OrderId!.Value, value => value.Total);
        var unlinkedInvoiced = invoiceGroups.Where(value => value.OrderId is null).Sum(value => value.Total);

        var pairs = activeOrders.Select(order =>
        {
            var (_, shippedTotal) = OrderRules.ShipmentAmounts(
                shippedByOrder.GetValueOrDefault(order.Id),
                order.TaxIncluded,
                order.TaxType,
                order.TaxRate,
                order.Amount,
                order.Total,
                order.Currency);
            return new OrderBillingPair(shippedTotal, invoicedByOrder.GetValueOrDefault(order.Id));
        }).ToList();

        var shipped = pairs.Sum(value => value.ShippedTotal);
        var invoiced = pairs.Sum(value => value.InvoicedTotal) + unlinkedInvoiced;
        return new { shipped, invoiced, pending = OrderRules.PendingInvoiceTotal(pairs, unlinkedInvoiced), overInvoiced = OrderRules.OverInvoicedTotal(pairs, unlinkedInvoiced) };
    }
}
