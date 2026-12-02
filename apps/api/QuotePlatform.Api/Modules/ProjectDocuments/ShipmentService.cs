using Microsoft.EntityFrameworkCore;
using QuotePlatform.Api.Infrastructure;
using QuotePlatform.Api.Modules.Common;

namespace QuotePlatform.Api.Modules.ProjectDocuments;

/// <summary>
/// 出貨單：掛在訂單下（一張訂單可分批出貨），出貨金額由對訂單付款條件的分配決定。
/// 一張出貨單可分配多期、一期也可分給多張出貨單，但每期分配合計不可超過該期金額（規則見 <see cref="OrderRules"/>）。
/// 可見性跟著專案的資料範圍；權限沿用 <c>orders</c>（出貨是訂單履約的一部分）。
/// </summary>
public sealed class ShipmentService(QuoteDbContext db, ProjectAccessService access, ProjectDocumentService documents, OrderService orders, AuditService audit)
{
    private static readonly string[] Statuses = ["shipped", "delivered", "cancelled"];

    /// <summary>
    /// 查詢指定專案之出貨單列表（可依對應訂單與付款條件期別後端過濾），回傳各期分配、未稅／含稅金額換算與附件摘要。
    /// </summary>
    /// <param name="scope">目前請求的權限範圍。</param>
    /// <param name="projectId">專案唯一識別碼。</param>
    /// <param name="orderId">選填：限定查詢指定訂單底下的出貨單。</param>
    /// <param name="orderPaymentTermId">選填：限定查詢有分配到指定付款條件期別的出貨單。</param>
    /// <param name="query">分頁與關鍵字條件。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>分頁出貨單清單與權限資訊。</returns>
    public async Task<ServiceResult<object>> ListAsync(
        RequestScope scope,
        Guid projectId,
        Guid? orderId,
        Guid? orderPaymentTermId,
        ListQuery query,
        CancellationToken cancellationToken)
    {
        var project = await access.GetAsync(scope, projectId, track: false, cancellationToken);
        if (project is null) return ServiceResult<object>.NotFound("找不到專案。");
        var shipments = db.ProjectShipments.AsNoTracking().Where(value => value.ProjectId == projectId);
        if (orderId is Guid targetOrderId) shipments = shipments.Where(value => value.OrderId == targetOrderId);
        if (orderPaymentTermId is Guid termId) shipments = shipments.Where(value => value.Allocations.Any(allocation => allocation.OrderPaymentTermId == termId));
        if (query.KeywordText is string keyword)
        {
            shipments = shipments.Where(value =>
                value.ShipmentNo.Contains(keyword)
                || (value.ReceiverName != null && value.ReceiverName.Contains(keyword))
                || (value.TrackingNo != null && value.TrackingNo.Contains(keyword)));
        }
        var total = await shipments.CountAsync(cancellationToken);
        var rows = await shipments.Include(value => value.Allocations)
            .OrderByDescending(value => value.ShipDate).ThenByDescending(value => value.ShipmentNo)
            .Skip(query.Skip).Take(query.PageSizeValue).ToListAsync(cancellationToken);

        var rowOrderIds = rows.Select(value => value.OrderId).Distinct().ToList();
        var orderMap = rowOrderIds.Count == 0
            ? []
            : await db.ProjectOrders.AsNoTracking()
                .Where(value => rowOrderIds.Contains(value.Id))
                .Select(value => new { value.Id, value.OrderNo, value.TaxIncluded, value.TaxType, value.TaxRate, value.Amount, value.Total, value.Currency })
                .ToDictionaryAsync(value => value.Id, cancellationToken);

        // 依每張訂單全部付款條件計算 1-based 期別序號，確保列表顯示的「第 N 期」與訂單內容一致。
        var terms = rowOrderIds.Count == 0
            ? []
            : (await db.OrderPaymentTerms.AsNoTracking()
                    .Where(value => rowOrderIds.Contains(value.OrderId))
                    .OrderBy(value => value.OrderId).ThenBy(value => value.SortOrder)
                    .Select(value => new { value.Id, value.OrderId, value.SortOrder, value.Description })
                    .ToListAsync(cancellationToken))
                .GroupBy(value => value.OrderId)
                .SelectMany(group => group.Select((term, index) => new { term.Id, Number = index + 1, term.SortOrder, term.Description }))
                .ToDictionary(value => value.Id);

        var files = await documents.AttachmentSummariesAsync("shipment", rows.Select(value => value.Id), cancellationToken);
        return ServiceResult<object>.Ok(new
        {
            canCreate = project.CanWriteChild(scope, "orders", "create"),
            canUpdate = project.CanWriteChild(scope, "orders"),
            canDelete = project.CanWriteChild(scope, "orders", "delete"),
            canDownloadAttachment = scope.HasOption("orders", "download"),
            total,
            page = query.PageValue,
            pageSize = query.PageSizeValue,
            items = rows.Select(value =>
            {
                var amount = value.Allocations.Sum(allocation => allocation.Amount);
                var orderInfo = orderMap.GetValueOrDefault(value.OrderId);
                var (netAmount, totalAmount) = orderInfo is null
                    ? (amount, amount)
                    : OrderRules.ShipmentAmounts(amount, orderInfo.TaxIncluded, orderInfo.TaxType, orderInfo.TaxRate, orderInfo.Amount, orderInfo.Total, orderInfo.Currency);
                return new
                {
                    value.Id,
                    value.OrderId,
                    orderNo = orderInfo?.OrderNo,
                    value.ShipmentNo,
                    value.ShipDate,
                    value.Status,
                    value.ReceiverName,
                    value.DeliveryAddress,
                    value.TrackingNo,
                    value.Note,
                    amount,
                    netAmount,
                    totalAmount,
                    allocations = value.Allocations
                        .OrderBy(allocation => terms.GetValueOrDefault(allocation.OrderPaymentTermId)?.Number ?? 0)
                        .Select(allocation => new
                        {
                            allocation.OrderPaymentTermId,
                            number = terms.GetValueOrDefault(allocation.OrderPaymentTermId)?.Number ?? 0,
                            description = terms.GetValueOrDefault(allocation.OrderPaymentTermId)?.Description,
                            allocation.Amount,
                        }),
                    attachmentCount = files[value.Id].Count(),
                    attachments = files[value.Id],
                };
            }),
        });
    }

    /// <summary>
    /// 單張出貨單的完整內容：表頭、所屬訂單與專案、對訂單各期付款條件的分配；供訂單內容與出貨單表單點開查看。
    /// </summary>
    /// <param name="scope">目前請求的權限範圍。</param>
    /// <param name="shipmentId">出貨單識別碼。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>出貨單內容；看不到所屬專案時一律回找不到，不透露是否存在。</returns>
    public async Task<ServiceResult<object>> GetAsync(RequestScope scope, Guid shipmentId, CancellationToken cancellationToken)
    {
        var shipment = await db.ProjectShipments.AsNoTracking().Include(value => value.Allocations)
            .SingleOrDefaultAsync(value => value.Id == shipmentId, cancellationToken);
        if (shipment is null) return ServiceResult<object>.NotFound("找不到出貨單。");
        var project = await access.GetAsync(scope, shipment.ProjectId, track: false, cancellationToken);
        if (project is null) return ServiceResult<object>.NotFound("找不到出貨單。");
        var orderNos = await documents.OrderNosAsync([shipment.OrderId], cancellationToken);
        // 期別序號以訂單全部付款條件的排列順序為準，與訂單內容、出貨單表單的編號一致。
        var terms = (await db.OrderPaymentTerms.AsNoTracking().Where(value => value.OrderId == shipment.OrderId)
                .OrderBy(value => value.SortOrder).ToListAsync(cancellationToken))
            .Select((value, index) => new { value.Id, Number = index + 1, value.Description, value.Amount, value.DeliveryTerms })
            .ToDictionary(value => value.Id);
        return ServiceResult<object>.Ok(new
        {
            shipment.Id,
            shipment.OrderId,
            orderNo = orderNos.GetValueOrDefault(shipment.OrderId),
            shipment.ShipmentNo,
            shipment.ShipDate,
            shipment.Status,
            shipment.ReceiverName,
            shipment.DeliveryAddress,
            shipment.TrackingNo,
            shipment.Note,
            amount = shipment.Allocations.Sum(allocation => allocation.Amount),
            canUpdate = project.CanWriteChild(scope, "orders"),
            allocations = shipment.Allocations
                .Where(allocation => terms.ContainsKey(allocation.OrderPaymentTermId))
                .OrderBy(allocation => terms[allocation.OrderPaymentTermId].Number)
                .Select(allocation => new
                {
                    allocation.OrderPaymentTermId,
                    number = terms[allocation.OrderPaymentTermId].Number,
                    terms[allocation.OrderPaymentTermId].Description,
                    termAmount = terms[allocation.OrderPaymentTermId].Amount,
                    terms[allocation.OrderPaymentTermId].DeliveryTerms,
                    allocation.Amount,
                }),
            project = new { project.Project.Id, project.Project.ProjectNo, project.Project.Name },
        });
    }

    public async Task<ServiceResult<object>> SaveAsync(RequestScope scope, Guid? projectId, Guid? shipmentId, ShipmentInput input, CancellationToken cancellationToken)
    {
        var shipment = shipmentId is Guid id ? await db.ProjectShipments.Include(value => value.Allocations).SingleOrDefaultAsync(value => value.Id == id, cancellationToken) : null;
        if (shipmentId is not null && shipment is null) return ServiceResult<object>.NotFound("找不到出貨單。");
        var project = await access.GetAsync(scope, shipment?.ProjectId ?? projectId!.Value, track: false, cancellationToken);
        if (project is null) return ServiceResult<object>.NotFound("找不到專案。");
        if (!project.CanWriteChild(scope, "orders", shipment is null ? "create" : "update")) return ServiceResult<object>.Forbidden("您對此專案的出貨單只有檢視權限。");

        if (string.IsNullOrWhiteSpace(input.ShipmentNo) || input.ShipDate is null) return ServiceResult<object>.BadRequest("請輸入出貨單號與出貨日期。");
        if (input.Status is not null && !Statuses.Contains(input.Status)) return ServiceResult<object>.BadRequest("出貨狀態不正確。");
        // 出貨單一定要有訂單，沒有舊資料的寬容規則。
        if (input.OrderId is not Guid orderId) return ServiceResult<object>.BadRequest("請選擇對應的訂單。");
        if (shipment is not null && shipment.OrderId != orderId) return ServiceResult<object>.BadRequest("出貨單建立後不能改對應的訂單；請刪除後重新建立。");
        if (await documents.CheckOrderAsync(project.Project.Id, orderId, shipment?.OrderId, shipment is null, cancellationToken) is string orderError) return ServiceResult<object>.BadRequest(orderError);

        var status = input.Status ?? shipment?.Status ?? "shipped";
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // 先更新訂單取得列鎖：同一張訂單的出貨單存檔依序執行，計算餘額時不會被並行的另一張出貨單搶用。
        var now = DateTimeOffset.UtcNow;
        await db.ProjectOrders.Where(value => value.Id == orderId).ExecuteUpdateAsync(setters => setters.SetProperty(value => value.UpdatedAt, now), cancellationToken);
        var orderInfo = await db.ProjectOrders.AsNoTracking().Where(value => value.Id == orderId).Select(value => new { value.Currency, value.Status }).SingleAsync(cancellationToken);
        // 訂單已取消時禁止將底下原本已取消的出貨單改回有效狀態，避免已取消訂單重新出現有效出貨單。
        if (orderInfo.Status == "cancelled" && status != "cancelled")
        {
            return ServiceResult<object>.BadRequest("所屬訂單已取消，出貨單不能設為有效狀態。");
        }
        var currency = orderInfo.Currency;
        var orderTerms = await db.OrderPaymentTerms.AsNoTracking().Where(value => value.OrderId == orderId).OrderBy(value => value.SortOrder).ToListAsync(cancellationToken);
        // 已取消的出貨單不佔用分配額，所以只有有效的出貨單才需要檢查各期餘額。
        var allocated = status == "cancelled"
            ? []
            : await orders.AllocatedByTermAsync(orderTerms.Select(value => value.Id).ToList(), shipment?.Id, cancellationToken);
        var balances = orderTerms.Select((value, index) => new TermBalance(value.Id, index + 1, value.Description, value.Amount, allocated.GetValueOrDefault(value.Id))).ToList();
        var digits = QuoteCalculator.Digits(currency);
        var requested = (input.Allocations ?? [])
            .Select(value => new AllocationRequest(value.OrderPaymentTermId ?? Guid.Empty, QuoteCalculator.Round(value.Amount ?? 0, digits)))
            .ToList();
        if (OrderRules.ValidateAllocations(requested, balances, currency) is string allocationError) return ServiceResult<object>.BadRequest(allocationError);

        var isNew = shipment is null;
        if (shipment is null)
        {
            shipment = new ProjectShipment { ProjectId = project.Project.Id, CreatedBy = scope.UserId };
            db.ProjectShipments.Add(shipment);
        }
        else
        {
            db.ShipmentPaymentAllocations.RemoveRange(shipment.Allocations);
            shipment.Allocations.Clear();
        }
        shipment.OrderId = orderId;
        shipment.ShipmentNo = input.ShipmentNo.Trim();
        shipment.ShipDate = input.ShipDate.Value;
        shipment.Status = status;
        shipment.ReceiverName = ProjectDocumentService.Clean(input.ReceiverName);
        shipment.DeliveryAddress = ProjectDocumentService.Clean(input.DeliveryAddress);
        shipment.TrackingNo = ProjectDocumentService.Clean(input.TrackingNo);
        shipment.Note = ProjectDocumentService.Clean(input.Note);
        shipment.UpdatedBy = scope.UserId;
        shipment.UpdatedAt = now;
        var newAllocations = requested.Select(value => new ShipmentPaymentAllocation { ShipmentId = shipment.Id, OrderPaymentTermId = value.OrderPaymentTermId, Amount = value.Amount }).ToList();
        // 新分配列的 Id 由程式產生，只靠導覽屬性會被 EF 當成既有資料；必須明確標為新增。
        db.ShipmentPaymentAllocations.AddRange(newAllocations);
        audit.Add(scope.CompanyId, scope.UserId, "shipment", shipment.Id, isNew ? "create" : "update", after: new
        {
            shipment.ShipmentNo,
            shipment.OrderId,
            shipment.ShipDate,
            shipment.Status,
            amount = newAllocations.Sum(value => value.Amount),
            allocations = newAllocations.Select(value => new { value.OrderPaymentTermId, value.Amount }),
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return isNew ? ServiceResult<object>.Created(new { shipment.Id }) : ServiceResult<object>.Ok(new { shipment.Id });
    }

    public async Task<ServiceResult<Empty>> DeleteAsync(RequestScope scope, Guid shipmentId, CancellationToken cancellationToken)
    {
        var shipment = await db.ProjectShipments.SingleOrDefaultAsync(value => value.Id == shipmentId, cancellationToken);
        if (shipment is null) return ServiceResult<Empty>.NotFound("找不到出貨單。");
        var project = await access.GetAsync(scope, shipment.ProjectId, track: false, cancellationToken);
        if (project is null) return ServiceResult<Empty>.NotFound("找不到出貨單。");
        if (!project.CanWriteChild(scope, "orders", "delete")) return ServiceResult<Empty>.Forbidden("沒有刪除出貨單的權限。");
        // 軟刪除後，Global Query Filter 讓這張出貨單的分配不再計入各期餘額。
        shipment.IsDeleted = true;
        shipment.DeletedAt = DateTimeOffset.UtcNow;
        audit.Add(scope.CompanyId, scope.UserId, "shipment", shipmentId, "delete", new { shipment.ShipmentNo, shipment.OrderId });
        await db.SaveChangesAsync(cancellationToken);
        return ServiceResult<Empty>.Ok(Empty.Value);
    }
}
