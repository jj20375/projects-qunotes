using Microsoft.EntityFrameworkCore;
using QuotePlatform.Api.Infrastructure;
using QuotePlatform.Api.Modules.Common;

namespace QuotePlatform.Api.Modules.ProjectDocuments;

/// <summary>
/// 訂單：一律由定案報價產生（完整複製報價），一份報價同時只能有一張有效訂單。
/// 建立後明細與付款條件鎖定，只能改訂單日期、自訂單號、狀態、備註；可見性與寫入權跟著所屬專案。
/// </summary>
public sealed class OrderService(QuoteDbContext db, ProjectAccessService access, ProjectDocumentService documents, NumberSequenceService numbers, AuditService audit)
{
    /// <summary>合法的訂單狀態。</summary>
    public static readonly string[] Statuses = ["received", "in_progress", "delivered", "cancelled"];

    private sealed record OrderInvoiceRollup(decimal Total, int Count, decimal Net);

    /// <summary>
    /// 專案底下的訂單（後端分頁與關鍵字），含專案級請款進度彙總與單張訂單的已出貨／已開票／待補開發票統計。
    /// </summary>
    /// <param name="scope">目前請求的權限範圍。</param>
    /// <param name="projectId">專案識別碼。</param>
    /// <param name="activeOnly">是否排除已取消的訂單（例如開發票選訂單時）。</param>
    /// <param name="query">分頁與關鍵字。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>訂單分頁清單、有效訂單合計與專案請款進度彙總。</returns>
    public async Task<ServiceResult<object>> ListAsync(RequestScope scope, Guid projectId, bool activeOnly, ListQuery query, CancellationToken cancellationToken)
    {
        var project = await access.GetAsync(scope, projectId, track: false, cancellationToken);
        if (project is null) return ServiceResult<object>.NotFound("找不到專案。");
        var all = db.ProjectOrders.AsNoTracking().Where(value => value.ProjectId == projectId);
        // 合計涵蓋整個專案（不受分頁、關鍵字影響）。
        var activeMeta = await all.Where(value => value.Status != "cancelled")
            .Select(value => new { value.Id, value.TaxIncluded, value.TaxType, value.TaxRate, value.Amount, value.Total, value.Currency })
            .ToListAsync(cancellationToken);
        var shippedByOrder = await db.ProjectShipments.AsNoTracking()
            .Where(value => value.ProjectId == projectId && value.Status != "cancelled")
            .SelectMany(value => value.Allocations, (shipment, allocation) => new { shipment.OrderId, allocation.Amount })
            .GroupBy(value => value.OrderId)
            .Select(group => new { group.Key, Amount = group.Sum(value => value.Amount) })
            .ToDictionaryAsync(value => value.Key, value => value.Amount, cancellationToken);

        var canReadInvoices = scope.Has("invoices", "read");
        Dictionary<Guid, OrderInvoiceRollup> invoiceByOrder = [];
        decimal unlinkedIssuedTotal = 0m;
        decimal unlinkedIssuedNet = 0m;
        var unlinkedInvoiceCount = 0;
        if (canReadInvoices)
        {
            var invoiceGroups = await db.ProjectInvoices.AsNoTracking()
                .Where(value => value.ProjectId == projectId && value.Status == "issued")
                .GroupBy(value => value.OrderId)
                .Select(group => new { OrderId = group.Key, Total = group.Sum(value => value.TotalAmount), Net = group.Sum(value => value.SalesAmount), Count = group.Count() })
                .ToListAsync(cancellationToken);
            invoiceByOrder = invoiceGroups.Where(value => value.OrderId is not null)
                .ToDictionary(value => value.OrderId!.Value, value => new OrderInvoiceRollup(value.Total, value.Count, value.Net));
            unlinkedIssuedTotal = invoiceGroups.Where(value => value.OrderId is null).Sum(value => value.Total);
            unlinkedIssuedNet = invoiceGroups.Where(value => value.OrderId is null).Sum(value => value.Net);
            unlinkedInvoiceCount = invoiceGroups.Where(value => value.OrderId is null).Sum(value => value.Count);
        }

        var activeTotal = activeMeta.Sum(value => value.Total);
        var activeAmount = activeMeta.Sum(value => value.Amount);
        var shippedNetByOrder = new Dictionary<Guid, decimal>();
        var pairs = activeMeta.Select(order =>
        {
            var (shippedNet, shippedGross) = OrderRules.ShipmentAmounts(
                shippedByOrder.GetValueOrDefault(order.Id),
                order.TaxIncluded,
                order.TaxType,
                order.TaxRate,
                order.Amount,
                order.Total,
                order.Currency);
            shippedNetByOrder[order.Id] = shippedNet;
            return new OrderBillingPair(shippedGross, invoiceByOrder.GetValueOrDefault(order.Id)?.Total ?? 0m);
        }).ToList();

        var orders = activeOnly ? all.Where(value => value.Status != "cancelled") : all;
        if (query.KeywordText is string keyword)
        {
            orders = orders.Where(value =>
                value.OrderNo.Contains(keyword)
                || (value.CustomerPoNo != null && value.CustomerPoNo.Contains(keyword))
                || value.QuoteNo.Contains(keyword)
                || (value.Note != null && value.Note.Contains(keyword)));
        }
        var total = await orders.CountAsync(cancellationToken);
        var rows = await orders.OrderByDescending(value => value.OrderDate).ThenByDescending(value => value.OrderNo).Skip(query.Skip).Take(query.PageSizeValue).ToListAsync(cancellationToken);
        var counts = await documents.AttachmentCountsAsync("order", rows.Select(value => value.Id), cancellationToken);
        return ServiceResult<object>.Ok(new
        {
            canCreate = project.CanWriteChild(scope, "orders", "create"),
            canUpdate = project.CanWriteChild(scope, "orders"),
            canDelete = project.CanWriteChild(scope, "orders", "delete"),
            activeTotal,
            billingSummary = new
            {
                orderAmount = activeAmount,
                orderTotal = activeTotal,
                shippedTotal = pairs.Sum(value => value.ShippedTotal),
                // 未稅金額只供對照顯示；開票與出貨的比較一律用含稅金額，避免稅額四捨五入造成誤差。
                shippedNet = shippedNetByOrder.Values.Sum(),
                // 已取消訂單的發票不計入，和已出貨、待補開同一口徑，「已出貨 − 已開票」才對得上待補開。
                invoicedTotal = canReadInvoices ? (decimal?)(pairs.Sum(value => value.InvoicedTotal) + unlinkedIssuedTotal) : null,
                invoicedNet = canReadInvoices ? (decimal?)(activeMeta.Sum(order => invoiceByOrder.GetValueOrDefault(order.Id)?.Net ?? 0m) + unlinkedIssuedNet) : null,
                pendingInvoiceTotal = canReadInvoices ? (decimal?)OrderRules.PendingInvoiceTotal(pairs, unlinkedIssuedTotal) : null,
                // 開票應等於出貨：超過的部分是預開或多開，要追蹤後續出貨沖抵或作廢重開。
                overInvoicedTotal = canReadInvoices ? (decimal?)OrderRules.OverInvoicedTotal(pairs, unlinkedIssuedTotal) : null,
                unlinkedInvoiceCount = canReadInvoices ? unlinkedInvoiceCount : 0,
            },
            total,
            page = query.PageValue,
            pageSize = query.PageSizeValue,
            items = rows.Select(value =>
            {
                var alloc = value.Status == "cancelled" ? 0m : shippedByOrder.GetValueOrDefault(value.Id);
                var (rowShippedNet, rowShippedTotal) = OrderRules.ShipmentAmounts(alloc, value.TaxIncluded, value.TaxType, value.TaxRate, value.Amount, value.Total, value.Currency);
                var inv = invoiceByOrder.GetValueOrDefault(value.Id);
                return new
                {
                    value.Id,
                    value.QuoteId,
                    quoteNo = QuoteLabel(value),
                    value.OrderNo,
                    value.CustomerPoNo,
                    value.OrderDate,
                    value.Title,
                    value.Currency,
                    value.Amount,
                    value.TaxAmount,
                    value.Total,
                    value.TaxIncluded,
                    value.PaymentBase,
                    shippedAmount = alloc,
                    shippedTotal = rowShippedTotal,
                    shippedNet = rowShippedNet,
                    invoicedNet = canReadInvoices ? (decimal?)(inv?.Net ?? 0m) : null,
                    invoicedAmount = canReadInvoices ? (decimal?)(inv?.Total ?? 0m) : null,
                    pendingInvoiceAmount = canReadInvoices ? (decimal?)(value.Status == "cancelled" ? 0m : Math.Max(rowShippedTotal - (inv?.Total ?? 0m), 0m)) : null,
                    overInvoicedAmount = canReadInvoices ? (decimal?)(value.Status == "cancelled" ? 0m : Math.Max((inv?.Total ?? 0m) - rowShippedTotal, 0m)) : null,
                    activeInvoiceCount = canReadInvoices ? (int?)(inv?.Count ?? 0) : null,
                    value.Status,
                    value.Note,
                    attachmentCount = counts.GetValueOrDefault(value.Id),
                };
            }),
        });
    }

    /// <summary>
    /// 單張訂單的完整內容：報價快照、明細、付款條件（含已分配與餘額）、所屬專案與底下出貨單／發票統計。
    /// </summary>
    /// <param name="scope">目前請求的權限範圍。</param>
    /// <param name="orderId">訂單識別碼。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>訂單內容；看不到所屬專案時回 404。</returns>
    public async Task<ServiceResult<object>> GetAsync(RequestScope scope, Guid orderId, CancellationToken cancellationToken)
    {
        var order = await db.ProjectOrders.AsNoTracking()
            .Include(value => value.Items.OrderBy(item => item.SortOrder))
            .Include(value => value.PaymentSchedule.OrderBy(row => row.SortOrder))
            .SingleOrDefaultAsync(value => value.Id == orderId, cancellationToken);
        if (order is null) return ServiceResult<object>.NotFound("找不到訂單。");
        var project = await access.GetAsync(scope, order.ProjectId, track: false, cancellationToken);
        if (project is null) return ServiceResult<object>.NotFound("找不到訂單。");

        var termIds = order.PaymentSchedule.Select(value => value.Id).ToList();
        var allocated = await AllocatedByTermAsync(termIds, excludeShipmentId: null, cancellationToken);
        // 已取消的出貨單也列出來供對照，但不計入已分配與張數（counted = false）。
        var shipmentLines = (await db.ShipmentPaymentAllocations.AsNoTracking()
                .Where(value => termIds.Contains(value.OrderPaymentTermId))
                .Join(db.ProjectShipments.AsNoTracking(), allocation => allocation.ShipmentId, shipment => shipment.Id,
                    (allocation, shipment) => new { allocation.OrderPaymentTermId, ShipmentId = shipment.Id, shipment.ShipmentNo, shipment.ShipDate, shipment.Status, allocation.Amount })
                .OrderBy(value => value.ShipDate).ThenBy(value => value.ShipmentNo)
                .ToListAsync(cancellationToken))
            .ToLookup(value => value.OrderPaymentTermId);
        var canSeeCost = scope.HasOption("quotes", "view_cost");
        var invoices = db.ProjectInvoices.AsNoTracking().Where(value => value.OrderId == orderId && value.Status == "issued");
        return ServiceResult<object>.Ok(new
        {
            order.Id,
            order.QuoteId,
            quoteNo = QuoteLabel(order),
            order.OrderNo,
            order.CustomerPoNo,
            order.OrderDate,
            order.Title,
            order.ClientName,
            order.ClientTaxId,
            order.ClientAddress,
            order.ContactName,
            order.ContactPhone,
            order.ContactEmail,
            order.Currency,
            order.TaxType,
            order.TaxIncluded,
            order.TaxRate,
            order.Subtotal,
            order.DiscountType,
            order.DiscountValue,
            order.DiscountAmount,
            order.Amount,
            order.TaxAmount,
            order.Total,
            order.PaymentBase,
            order.Terms,
            order.Status,
            order.Note,
            canUpdate = project.CanWriteChild(scope, "orders"),
            canSeeCost,
            items = order.Items.Select(value => new
            {
                value.Id,
                value.LineType,
                value.ItemCode,
                value.Name,
                value.Spec,
                value.Unit,
                value.Quantity,
                value.UnitPrice,
                value.DiscountRate,
                value.Amount,
                unitCost = canSeeCost ? value.UnitCost : null,
                value.Remark,
            }),
            paymentSchedule = order.PaymentSchedule.Select((value, index) => new
            {
                value.Id,
                number = index + 1,
                value.Description,
                value.InputMode,
                value.Percent,
                value.Amount,
                value.DeliveryTerms,
                allocated = allocated.GetValueOrDefault(value.Id),
                remaining = value.Amount - allocated.GetValueOrDefault(value.Id),
                shipmentCount = shipmentLines[value.Id].Count(line => line.Status != "cancelled"),
                shipments = shipmentLines[value.Id].Select(line => new
                {
                    line.ShipmentId,
                    line.ShipmentNo,
                    line.ShipDate,
                    line.Status,
                    line.Amount,
                    counted = line.Status != "cancelled",
                }),
            }),
            project = new { project.Project.Id, project.Project.ProjectNo, project.Project.Name },
            shipmentCount = await db.ProjectShipments.CountAsync(value => value.OrderId == orderId, cancellationToken),
            invoiceCount = await invoices.CountAsync(cancellationToken),
            invoicedAmount = await invoices.SumAsync(value => (decimal?)value.TotalAmount, cancellationToken) ?? 0,
        });
    }

    /// <summary>
    /// 從定案報價產生訂單：完整複製報價快照、明細與付款條件；一份報價同時只能有一張有效訂單。
    /// </summary>
    /// <param name="scope">目前請求的權限範圍。</param>
    /// <param name="quoteId">來源報價識別碼。</param>
    /// <param name="input">訂單日期、自訂單號與備註。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>新訂單的識別碼與系統編號。</returns>
    public async Task<ServiceResult<object>> CreateFromQuoteAsync(RequestScope scope, Guid quoteId, CreateOrderInput input, CancellationToken cancellationToken)
    {
        var quote = await db.Quotes
            .Include(value => value.Items.OrderBy(item => item.SortOrder))
            .Include(value => value.PaymentSchedule.OrderBy(row => row.SortOrder))
            .AsNoTracking()
            .SingleOrDefaultAsync(value => value.Id == quoteId, cancellationToken);
        if (quote is null) return ServiceResult<object>.NotFound("找不到報價單。");
        var project = await access.GetAsync(scope, quote.ProjectId, track: false, cancellationToken);
        if (project is null) return ServiceResult<object>.NotFound("找不到報價單。");
        if (!project.CanWriteChild(scope, "orders", "create")) return ServiceResult<object>.Forbidden("您對此專案的訂單只有檢視權限。");
        if (quote.Status != QuoteStatuses.Accepted) return ServiceResult<object>.BadRequest("只有客戶已接受（定案）的報價可以產生訂單。");
        if (input.OrderDate is null) return ServiceResult<object>.BadRequest("請輸入訂單日期。");
        if (input.CustomerPoNo?.Trim().Length > 100) return ServiceResult<object>.BadRequest("自訂單號不可超過 100 字。");
        var existing = await db.ProjectOrders.AsNoTracking().Where(value => value.ActiveQuoteId == quoteId).Select(value => value.OrderNo).FirstOrDefaultAsync(cancellationToken);
        if (existing is not null) return ServiceResult<object>.Conflict($"這份報價已有有效訂單 {existing}；要重新產生請先取消原訂單。");

        var today = BusinessTime.Today;
        // 取號在交易外；失敗只會留下跳號（見 NumberSequenceService）。
        var orderNo = await numbers.NextAsync(scope.CompanyId!.Value, "order", $"O{today:yyyyMM}-", today.ToString("yyyyMM"), OrderRules.NumberDigits, cancellationToken);
        var order = OrderRules.FromQuote(quote, orderNo, input.OrderDate.Value, scope.UserId);
        order.CustomerPoNo = ProjectDocumentService.Clean(input.CustomerPoNo);
        order.Note = ProjectDocumentService.Clean(input.Note);
        db.ProjectOrders.Add(order);
        audit.Add(scope.CompanyId, scope.UserId, "order", order.Id, "create", after: new { order.OrderNo, quote.QuoteNo, quote.RevisionNo, order.Total, terms = order.PaymentSchedule.Count });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        // 兩人同時從同一份報價產生訂單：後到的撞到 (CompanyId, ActiveQuoteId) 唯一索引。
        catch (DbUpdateException)
        {
            return ServiceResult<object>.Conflict("這份報價剛剛已產生訂單，請重新整理。");
        }
        return ServiceResult<object>.Created(new { order.Id, order.OrderNo });
    }

    /// <summary>
    /// 修改訂單表頭：只接受訂單日期、自訂單號、狀態與備註（明細與付款條件鎖定）。
    /// </summary>
    /// <param name="scope">目前請求的權限範圍。</param>
    /// <param name="orderId">訂單識別碼。</param>
    /// <param name="input">可修改的欄位。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>訂單識別碼。</returns>
    public async Task<ServiceResult<object>> UpdateAsync(RequestScope scope, Guid orderId, OrderInput input, CancellationToken cancellationToken)
    {
        var order = await db.ProjectOrders.SingleOrDefaultAsync(value => value.Id == orderId, cancellationToken);
        if (order is null) return ServiceResult<object>.NotFound("找不到訂單。");
        var project = await access.GetAsync(scope, order.ProjectId, track: false, cancellationToken);
        if (project is null) return ServiceResult<object>.NotFound("找不到訂單。");
        if (!project.CanWriteChild(scope, "orders")) return ServiceResult<object>.Forbidden("您對此專案的訂單只有檢視權限。");
        if (input.OrderDate is null) return ServiceResult<object>.BadRequest("請輸入訂單日期。");
        if (input.Status is not null && !Statuses.Contains(input.Status)) return ServiceResult<object>.BadRequest("訂單狀態不正確。");
        if (input.CustomerPoNo?.Trim().Length > 100) return ServiceResult<object>.BadRequest("自訂單號不可超過 100 字。");

        var status = input.Status ?? order.Status;
        if (status == "cancelled" && order.Status != "cancelled"
            && await db.ProjectShipments.AnyAsync(value => value.OrderId == orderId && value.Status != "cancelled", cancellationToken))
        {
            return ServiceResult<object>.BadRequest("此訂單還有未取消的出貨單，請先取消或刪除出貨單。");
        }
        if (status != "cancelled" && order.Status == "cancelled" && order.QuoteId is Guid quoteId
            && await db.ProjectOrders.AnyAsync(value => value.ActiveQuoteId == quoteId && value.Id != orderId, cancellationToken))
        {
            return ServiceResult<object>.BadRequest("這份報價已經產生新的有效訂單，不能恢復這張已取消的訂單。");
        }

        var before = new { order.OrderDate, order.CustomerPoNo, order.Status, order.Note };
        order.OrderDate = input.OrderDate.Value;
        order.CustomerPoNo = ProjectDocumentService.Clean(input.CustomerPoNo);
        order.Status = status;
        order.ActiveQuoteId = status == "cancelled" ? null : order.QuoteId;
        order.Note = ProjectDocumentService.Clean(input.Note);
        order.UpdatedBy = scope.UserId;
        order.UpdatedAt = DateTimeOffset.UtcNow;
        audit.Add(scope.CompanyId, scope.UserId, "order", order.Id, "update", before, new { order.OrderDate, order.CustomerPoNo, order.Status, order.Note });
        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult<object>.Ok(new { order.Id });
    }

    /// <summary>刪除訂單（軟刪除）；底下還有出貨單或開立中的發票時擋下。刪除後這份報價可重新產生訂單。</summary>
    /// <param name="scope">目前請求的權限範圍。</param>
    /// <param name="orderId">訂單識別碼。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>空結果。</returns>
    public async Task<ServiceResult<Empty>> DeleteAsync(RequestScope scope, Guid orderId, CancellationToken cancellationToken)
    {
        var order = await db.ProjectOrders.SingleOrDefaultAsync(value => value.Id == orderId, cancellationToken);
        if (order is null) return ServiceResult<Empty>.NotFound("找不到訂單。");
        var project = await access.GetAsync(scope, order.ProjectId, track: false, cancellationToken);
        if (project is null) return ServiceResult<Empty>.NotFound("找不到訂單。");
        if (!project.CanWriteChild(scope, "orders", "delete")) return ServiceResult<Empty>.Forbidden("沒有刪除訂單的權限。");
        if (await db.ProjectInvoices.AnyAsync(value => value.OrderId == orderId && value.Status == "issued", cancellationToken)) return ServiceResult<Empty>.BadRequest("此訂單已有開立中的發票，請先處理發票。");
        if (await db.ProjectShipments.AnyAsync(value => value.OrderId == orderId, cancellationToken)) return ServiceResult<Empty>.BadRequest("此訂單底下還有出貨單，請先刪除。");
        order.IsDeleted = true;
        order.DeletedAt = DateTimeOffset.UtcNow;
        order.ActiveQuoteId = null;
        audit.Add(scope.CompanyId, scope.UserId, "order", orderId, "delete", new { order.OrderNo, order.Total });
        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult<Empty>.Ok(Empty.Value);
    }

    /// <summary>
    /// 各期付款條件已被「未取消、未刪除」出貨單分配的金額合計。
    /// </summary>
    /// <param name="termIds">訂單付款條件識別碼。</param>
    /// <param name="excludeShipmentId">要排除的出貨單（編輯時排除自己）。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>以付款條件識別碼為鍵的已分配金額。</returns>
    internal async Task<Dictionary<Guid, decimal>> AllocatedByTermAsync(List<Guid> termIds, Guid? excludeShipmentId, CancellationToken cancellationToken)
    {
        if (termIds.Count == 0) return [];
        // 出貨單的 Global Query Filter 會排除已刪除的；已取消的出貨單釋放分配額，不列入。
        return await db.ShipmentPaymentAllocations.AsNoTracking()
            .Where(value => termIds.Contains(value.OrderPaymentTermId)
                && value.ShipmentId != excludeShipmentId
                && db.ProjectShipments.Any(shipment => shipment.Id == value.ShipmentId && shipment.Status != "cancelled"))
            .GroupBy(value => value.OrderPaymentTermId)
            .Select(group => new { group.Key, Amount = group.Sum(value => value.Amount) })
            .ToDictionaryAsync(value => value.Key, value => value.Amount, cancellationToken);
    }

    private static string QuoteLabel(ProjectOrder order) =>
        order.QuoteRevisionNo > 0 ? $"{order.QuoteNo}-R{order.QuoteRevisionNo}" : order.QuoteNo;
}
