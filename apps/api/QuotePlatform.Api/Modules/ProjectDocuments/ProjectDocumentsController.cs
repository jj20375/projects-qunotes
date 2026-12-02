using Microsoft.AspNetCore.Mvc;
using QuotePlatform.Api.Modules.Common;

namespace QuotePlatform.Api.Modules.ProjectDocuments;

/// <summary>
/// 從定案報價產生訂單之輸入契約；其餘內容（客戶、明細、金額、付款條件）一律由報價複製。
/// </summary>
/// <param name="OrderDate">訂單日期。</param>
/// <param name="CustomerPoNo">客戶採購單（PO）號碼，選填。</param>
/// <param name="Note">內部備註說明。</param>
public sealed record CreateOrderInput(DateOnly? OrderDate, string? CustomerPoNo, string? Note);

/// <summary>
/// 訂單表頭修改之輸入契約；明細與付款條件鎖定，不能從這裡修改。
/// </summary>
/// <param name="OrderDate">訂單日期。</param>
/// <param name="CustomerPoNo">客戶採購單（PO）號碼，選填。</param>
/// <param name="Status">訂單狀態（received 已接單、in_progress 處理中、delivered 已交貨、cancelled 已取消）。</param>
/// <param name="Note">內部備註說明。</param>
public sealed record OrderInput(DateOnly? OrderDate, string? CustomerPoNo, string? Status, string? Note);

/// <summary>
/// 出貨單對一期付款條件的分配金額輸入。
/// </summary>
/// <param name="OrderPaymentTermId">訂單付款條件識別碼（必須屬於出貨單對應的訂單）。</param>
/// <param name="Amount">分配金額（大於 0，不可超過該期餘額）。</param>
public sealed record ShipmentAllocationInput(Guid? OrderPaymentTermId, decimal? Amount);

/// <summary>
/// 專案出貨單建立與修改之資料輸入契約。
/// </summary>
/// <param name="OrderId">所屬訂單識別碼。</param>
/// <param name="ShipmentNo">出貨單號。</param>
/// <param name="ShipDate">出貨日期。</param>
/// <param name="Status">出貨狀態（shipped 已出貨、delivered 已送達、cancelled 已取消）。</param>
/// <param name="ReceiverName">收件人姓名。</param>
/// <param name="DeliveryAddress">送貨詳細地址。</param>
/// <param name="TrackingNo">物流追蹤碼或貨運單號。</param>
/// <param name="Note">備註說明。</param>
/// <param name="Allocations">對訂單付款條件的金額分配（至少一期；一張出貨單可對應多期）。</param>
public sealed record ShipmentInput(
    Guid? OrderId,
    string? ShipmentNo,
    DateOnly? ShipDate,
    string? Status,
    string? ReceiverName,
    string? DeliveryAddress,
    string? TrackingNo,
    string? Note,
    ShipmentAllocationInput[]? Allocations = null);

/// <summary>
/// 專案保固書建立與修改之資料輸入契約；編號由系統產生，不對應訂單。
/// </summary>
/// <param name="Subject">保固書名稱（保固標的或設備名稱）。</param>
/// <param name="StartDate">保固起始日期。</param>
/// <param name="EndDate">保固截止日期。</param>
/// <param name="Terms">保固服務約定條款。</param>
/// <param name="Note">備註說明。</param>
/// <param name="HasPromissoryNote">是否附銀行本票。</param>
/// <param name="PromissoryNoteAmount">本票金額（選填，須附本票）。</param>
/// <param name="PromissoryNoteReturnedOn">本票取回日期；null 表示尚未取回，可由有值改回 null（回溯為未取回）。</param>
public sealed record WarrantyInput(
    string? Subject,
    DateOnly? StartDate,
    DateOnly? EndDate,
    string? Terms,
    string? Note,
    bool? HasPromissoryNote,
    decimal? PromissoryNoteAmount,
    DateOnly? PromissoryNoteReturnedOn);

/// <summary>
/// 專案發票開立與修改之資料輸入契約。
/// </summary>
/// <param name="OrderId">所屬訂單識別碼。</param>
/// <param name="InvoiceNo">發票號碼（如 AB-12345678）。</param>
/// <param name="InvoiceDate">開立日期。</param>
/// <param name="InvoiceType">發票聯式（duplicate 二聯、triplicate 三聯、e_invoice 電子發票）。</param>
/// <param name="BuyerName">買受人公司抬頭。</param>
/// <param name="BuyerTaxId">買受人統一編號。</param>
/// <param name="SalesAmount">銷售額（未稅）。</param>
/// <param name="TaxAmount">營業稅額。</param>
/// <param name="DueDate">預計應收日期。</param>
/// <param name="Note">備註說明。</param>
public sealed record InvoiceInput(Guid? OrderId, string? InvoiceNo, DateOnly? InvoiceDate, string? InvoiceType, string? BuyerName, string? BuyerTaxId, decimal? SalesAmount, decimal? TaxAmount, DateOnly? DueDate, string? Note);

/// <summary>
/// 發票收款登記資料輸入契約。
/// </summary>
/// <param name="PaidAmount">本次實收金額。</param>
/// <param name="PaidAt">收款入帳日期。</param>
public sealed record PaymentInput(decimal PaidAmount, DateOnly? PaidAt);

/// <summary>
/// 發票作廢請求契約。
/// </summary>
/// <param name="Reason">發票作廢原因說明。</param>
public sealed record VoidInput(string? Reason);

/// <summary>
/// 專案下游業務單據管理控制器（公司租戶範圍）。
/// 包含訂單、出貨單、保固書與發票。單據可見性嚴格繼承所屬專案之資料範圍。
/// </summary>
/// <param name="service">專案單據整合業務服務實體。</param>
/// <param name="orders">訂單業務服務實體（由定案報價產生）。</param>
/// <param name="shipments">出貨單專屬業務服務實體。</param>
[Route("api")]
public sealed class ProjectDocumentsController(ProjectDocumentService service, OrderService orders, ShipmentService shipments) : ScopedControllerBase
{
    // ---------- 訂單 ----------

    /// <summary>
    /// 查詢指定專案之訂單列表。
    /// </summary>
    /// <param name="projectId">專案唯一識別碼。</param>
    /// <param name="activeOnly">是否排除已取消之訂單。</param>
    /// <param name="query">分頁與關鍵字查詢條件。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回分頁訂單列表與有效合計金額。</returns>
    [HttpGet("projects/{projectId:guid}/orders")]
    public async Task<ActionResult> ListOrders(Guid projectId, [FromQuery] bool? activeOnly, [FromQuery] ListQuery query, CancellationToken cancellationToken) =>
        TryCompany("orders", "read", out var scope) ? ToResult(await orders.ListAsync(scope, projectId, activeOnly ?? false, query, cancellationToken)) : Forbidden();

    /// <summary>
    /// 取得單筆訂單之完整內容：報價快照、明細、付款條件（含已分配與餘額）與底下單據統計。
    /// </summary>
    /// <param name="orderId">訂單唯一識別碼。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回訂單詳細物件。</returns>
    [HttpGet("orders/{orderId:guid}")]
    public async Task<ActionResult> GetOrder(Guid orderId, CancellationToken cancellationToken) =>
        TryCompany("orders", "read", out var scope) ? ToResult(await orders.GetAsync(scope, orderId, cancellationToken)) : Forbidden();

    /// <summary>
    /// 從定案報價產生訂單：完整複製報價的客戶資料、明細、金額與付款條件；一份報價同時只能有一張有效訂單。
    /// </summary>
    /// <param name="quoteId">來源報價唯一識別碼（須為客戶已接受）。</param>
    /// <param name="input">訂單日期、客戶 PO 號與備註。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回新訂單的識別碼與系統編號；已有有效訂單時回 409。</returns>
    [HttpPost("quotes/{quoteId:guid}/order")]
    public async Task<ActionResult> CreateOrderFromQuote(Guid quoteId, CreateOrderInput input, CancellationToken cancellationToken) =>
        TryCompany("orders", "create", out var scope) ? ToResult(await orders.CreateFromQuoteAsync(scope, quoteId, input, cancellationToken)) : Forbidden();

    /// <summary>
    /// 修改訂單表頭（訂單日期、客戶 PO 號、狀態、備註）；明細與付款條件鎖定。
    /// </summary>
    /// <param name="orderId">訂單唯一識別碼。</param>
    /// <param name="input">訂單表頭更新內容。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回更新結果。</returns>
    [HttpPut("orders/{orderId:guid}")]
    public async Task<ActionResult> UpdateOrder(Guid orderId, OrderInput input, CancellationToken cancellationToken) =>
        TryCompany("orders", "update", out var scope) ? ToResult(await orders.UpdateAsync(scope, orderId, input, cancellationToken)) : Forbidden();

    /// <summary>
    /// 刪除指定訂單（底下還有出貨單或開立中的發票時拒絕）；刪除後這份報價可重新產生訂單。
    /// </summary>
    /// <param name="orderId">訂單唯一識別碼。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回刪除結果。</returns>
    [HttpDelete("orders/{orderId:guid}")]
    public async Task<ActionResult> DeleteOrder(Guid orderId, CancellationToken cancellationToken) =>
        TryCompany("orders", "delete", out var scope) ? ToResult(await orders.DeleteAsync(scope, orderId, cancellationToken)) : Forbidden();

    // ---------- 出貨（權限沿用訂單） ----------

    /// <summary>
    /// 查詢指定專案之出貨單列表（支援依對應訂單或付款條件期別後端過濾）。
    /// </summary>
    /// <param name="projectId">專案唯一識別碼。</param>
    /// <param name="orderId">選填：對應訂單識別碼。</param>
    /// <param name="orderPaymentTermId">選填：訂單付款條件分期識別碼。</param>
    /// <param name="query">分頁與關鍵字查詢條件。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回分頁出貨單清單。</returns>
    [HttpGet("projects/{projectId:guid}/shipments")]
    public async Task<ActionResult> ListShipments(
        Guid projectId,
        [FromQuery] Guid? orderId,
        [FromQuery] Guid? orderPaymentTermId,
        [FromQuery] ListQuery query,
        CancellationToken cancellationToken) =>
        TryCompany("orders", "read", out var scope) ? ToResult(await shipments.ListAsync(scope, projectId, orderId, orderPaymentTermId, query, cancellationToken)) : Forbidden();

    /// <summary>
    /// 取得單張出貨單之完整內容：表頭、所屬訂單與專案、對訂單各期付款條件的分配金額。
    /// </summary>
    /// <param name="shipmentId">出貨單唯一識別碼。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回出貨單詳細物件；看不到所屬專案時回 404。</returns>
    [HttpGet("shipments/{shipmentId:guid}")]
    public async Task<ActionResult> GetShipment(Guid shipmentId, CancellationToken cancellationToken) =>
        TryCompany("orders", "read", out var scope) ? ToResult(await shipments.GetAsync(scope, shipmentId, cancellationToken)) : Forbidden();

    /// <summary>
    /// 於指定專案建立新出貨單。
    /// </summary>
    /// <param name="projectId">專案唯一識別碼。</param>
    /// <param name="input">出貨單輸入資料。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回建立結果。</returns>
    [HttpPost("projects/{projectId:guid}/shipments")]
    public async Task<ActionResult> CreateShipment(Guid projectId, ShipmentInput input, CancellationToken cancellationToken) =>
        TryCompany("orders", "create", out var scope) ? ToResult(await shipments.SaveAsync(scope, projectId, null, input, cancellationToken)) : Forbidden();

    /// <summary>
    /// 更新既有出貨單資料。
    /// </summary>
    /// <param name="shipmentId">出貨單唯一識別碼。</param>
    /// <param name="input">出貨單更新內容。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回更新結果。</returns>
    [HttpPut("shipments/{shipmentId:guid}")]
    public async Task<ActionResult> UpdateShipment(Guid shipmentId, ShipmentInput input, CancellationToken cancellationToken) =>
        TryCompany("orders", "update", out var scope) ? ToResult(await shipments.SaveAsync(scope, null, shipmentId, input, cancellationToken)) : Forbidden();

    /// <summary>
    /// 刪除指定出貨單。
    /// </summary>
    /// <param name="shipmentId">出貨單唯一識別碼。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回刪除結果。</returns>
    [HttpDelete("shipments/{shipmentId:guid}")]
    public async Task<ActionResult> DeleteShipment(Guid shipmentId, CancellationToken cancellationToken) =>
        TryCompany("orders", "delete", out var scope) ? ToResult(await shipments.DeleteAsync(scope, shipmentId, cancellationToken)) : Forbidden();

    // ---------- 保固書 ----------

    /// <summary>
    /// 查詢指定專案之保固書列表（含本票狀態與保固剩餘天數）。
    /// </summary>
    /// <param name="projectId">專案唯一識別碼。</param>
    /// <param name="query">分頁與關鍵字條件。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回保固書清單。</returns>
    [HttpGet("projects/{projectId:guid}/warranties")]
    public async Task<ActionResult> ListWarranties(Guid projectId, [FromQuery] ListQuery query, CancellationToken cancellationToken) =>
        TryCompany("warranties", "read", out var scope) ? ToResult(await service.ListWarrantiesAsync(scope, projectId, query, cancellationToken)) : Forbidden();

    /// <summary>
    /// 建立新保固書；編號由系統產生，存檔後依保固書重算專案狀態。
    /// </summary>
    /// <param name="projectId">專案唯一識別碼。</param>
    /// <param name="input">保固書輸入資料。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回建立結果（含系統編號與專案自動變更後的狀態）。</returns>
    [HttpPost("projects/{projectId:guid}/warranties")]
    public async Task<ActionResult> CreateWarranty(Guid projectId, WarrantyInput input, CancellationToken cancellationToken) =>
        TryCompany("warranties", "create", out var scope) ? ToResult(await service.SaveWarrantyAsync(scope, projectId, null, input, cancellationToken)) : Forbidden();

    /// <summary>
    /// 更新既有保固書內容（含登記或撤銷本票取回）；存檔後依保固書重算專案狀態。
    /// </summary>
    /// <param name="warrantyId">保固書唯一識別碼。</param>
    /// <param name="input">保固書更新內容。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回更新結果（含專案自動變更後的狀態）。</returns>
    [HttpPut("warranties/{warrantyId:guid}")]
    public async Task<ActionResult> UpdateWarranty(Guid warrantyId, WarrantyInput input, CancellationToken cancellationToken) =>
        TryCompany("warranties", "update", out var scope) ? ToResult(await service.SaveWarrantyAsync(scope, null, warrantyId, input, cancellationToken)) : Forbidden();

    /// <summary>
    /// 刪除指定保固書；刪除後依剩餘保固書重算專案狀態。
    /// </summary>
    /// <param name="warrantyId">保固書唯一識別碼。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回刪除結果（含專案自動變更後的狀態）。</returns>
    [HttpDelete("warranties/{warrantyId:guid}")]
    public async Task<ActionResult> DeleteWarranty(Guid warrantyId, CancellationToken cancellationToken) =>
        TryCompany("warranties", "delete", out var scope) ? ToResult(await service.DeleteWarrantyAsync(scope, warrantyId, cancellationToken)) : Forbidden();

    // ---------- 發票 ----------

    /// <summary>
    /// 查詢指定專案之發票列表與開立收款統計金額（支援依對應訂單或未綁定訂單過濾）。
    /// </summary>
    /// <param name="projectId">專案唯一識別碼。</param>
    /// <param name="orderId">選填：對應訂單識別碼。</param>
    /// <param name="unlinkedOnly">選填：是否只查詢未指定對應訂單的舊資料發票。</param>
    /// <param name="query">分頁與關鍵字條件。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回分頁發票列表與統計數據。</returns>
    [HttpGet("projects/{projectId:guid}/invoices")]
    public async Task<ActionResult> ListInvoices(
        Guid projectId,
        [FromQuery] Guid? orderId,
        [FromQuery] bool? unlinkedOnly,
        [FromQuery] ListQuery query,
        CancellationToken cancellationToken) =>
        TryCompany("invoices", "read", out var scope) ? ToResult(await service.ListInvoicesAsync(scope, projectId, orderId, unlinkedOnly ?? false, query, cancellationToken)) : Forbidden();

    /// <summary>
    /// 即時檢查發票號碼是否已被使用（重複防呆查詢）。
    /// </summary>
    /// <param name="invoiceNo">發票號碼字串。</param>
    /// <param name="excludeId">排除檢查之本筆發票識別碼（修改時傳入）。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回發票查重結果物件。</returns>
    [HttpGet("invoices/lookup")]
    public async Task<ActionResult> LookupInvoiceNo([FromQuery] string? invoiceNo, [FromQuery] Guid? excludeId, CancellationToken cancellationToken) =>
        TryCompany("invoices", "read", out var scope) ? ToResult(await service.LookupInvoiceNoAsync(scope, invoiceNo, excludeId, cancellationToken)) : Forbidden();

    /// <summary>
    /// 建立專案發票。
    /// </summary>
    /// <param name="projectId">專案唯一識別碼。</param>
    /// <param name="input">發票輸入資料。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回建立結果。</returns>
    [HttpPost("projects/{projectId:guid}/invoices")]
    public async Task<ActionResult> CreateInvoice(Guid projectId, InvoiceInput input, CancellationToken cancellationToken) =>
        TryCompany("invoices", "create", out var scope) ? ToResult(await service.SaveInvoiceAsync(scope, projectId, null, input, cancellationToken)) : Forbidden();

    /// <summary>
    /// 更新既有發票資料。
    /// </summary>
    /// <param name="invoiceId">發票唯一識別碼。</param>
    /// <param name="input">發票更新內容。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回更新結果。</returns>
    [HttpPut("invoices/{invoiceId:guid}")]
    public async Task<ActionResult> UpdateInvoice(Guid invoiceId, InvoiceInput input, CancellationToken cancellationToken) =>
        TryCompany("invoices", "update", out var scope) ? ToResult(await service.SaveInvoiceAsync(scope, null, invoiceId, input, cancellationToken)) : Forbidden();

    /// <summary>
    /// 登記發票收款紀錄。
    /// </summary>
    /// <param name="invoiceId">發票唯一識別碼。</param>
    /// <param name="input">收款金額與入帳日期。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回收款更新結果。</returns>
    [HttpPost("invoices/{invoiceId:guid}/payment")]
    public async Task<ActionResult> RecordPayment(Guid invoiceId, PaymentInput input, CancellationToken cancellationToken) =>
        TryCompany("invoices", "update", out var scope, "mark_paid") ? ToResult(await service.RecordPaymentAsync(scope, invoiceId, input, cancellationToken)) : Forbidden();

    /// <summary>
    /// 將指定發票標記為作廢。
    /// </summary>
    /// <param name="invoiceId">發票唯一識別碼。</param>
    /// <param name="input">作廢原因備註。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回作廢結果。</returns>
    [HttpPost("invoices/{invoiceId:guid}/void")]
    public async Task<ActionResult> VoidInvoice(Guid invoiceId, VoidInput input, CancellationToken cancellationToken) =>
        TryCompany("invoices", "update", out var scope, "void") ? ToResult(await service.VoidInvoiceAsync(scope, invoiceId, input, cancellationToken)) : Forbidden();

    /// <summary>
    /// 刪除指定發票。
    /// </summary>
    /// <param name="invoiceId">發票唯一識別碼。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回刪除結果。</returns>
    [HttpDelete("invoices/{invoiceId:guid}")]
    public async Task<ActionResult> DeleteInvoice(Guid invoiceId, CancellationToken cancellationToken) =>
        TryCompany("invoices", "delete", out var scope) ? ToResult(await service.DeleteInvoiceAsync(scope, invoiceId, cancellationToken)) : Forbidden();
}
