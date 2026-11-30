using QuotePlatform.Api.Infrastructure;
using QuotePlatform.Api.Modules.Quotes;

namespace QuotePlatform.Api.Modules.ProjectDocuments;

/// <summary>
/// 訂單付款條件一期的分配狀況（已分配金額不含正在編輯的出貨單）。
/// </summary>
/// <param name="Id">訂單付款條件識別碼。</param>
/// <param name="Number">期別序號（從 1 起算，用於錯誤訊息）。</param>
/// <param name="Description">款項說明。</param>
/// <param name="Amount">該期金額。</param>
/// <param name="Allocated">其他未取消出貨單已分配的金額合計。</param>
public sealed record TermBalance(Guid Id, int Number, string Description, decimal Amount, decimal Allocated)
{
    /// <summary>尚可分配的餘額。</summary>
    public decimal Remaining => Amount - Allocated;
}

/// <summary>
/// 出貨單要分配到某期付款條件的金額。
/// </summary>
/// <param name="OrderPaymentTermId">訂單付款條件識別碼。</param>
/// <param name="Amount">分配金額。</param>
public sealed record AllocationRequest(Guid OrderPaymentTermId, decimal Amount);

/// <summary>
/// 訂單的純規則：由定案報價複製產生訂單、出貨單對付款條件的分配檢查（供服務、種子資料與 <c>--self-test</c> 共用）。
/// </summary>
public static class OrderRules
{
    /// <summary>訂單編號流水號位數：O{西元年月}-{4 碼}，每月重新起算。</summary>
    public const int NumberDigits = 4;

    /// <summary>
    /// 以定案報價建立訂單：完整複製客戶快照、明細、金額與付款條件（含每期交貨條件）。
    /// </summary>
    /// <param name="quote">來源報價（須已載入明細與付款條件）。</param>
    /// <param name="orderNo">系統取得的訂單編號。</param>
    /// <param name="orderDate">訂單日期。</param>
    /// <param name="createdBy">建立者。</param>
    /// <returns>尚未加入資料庫的訂單實體（含明細與付款條件）。</returns>
    public static ProjectOrder FromQuote(Quote quote, string orderNo, DateOnly orderDate, Guid createdBy)
    {
        var order = new ProjectOrder
        {
            ProjectId = quote.ProjectId,
            QuoteId = quote.Id,
            ActiveQuoteId = quote.Id,
            OrderNo = orderNo,
            QuoteNo = quote.QuoteNo,
            QuoteRevisionNo = quote.RevisionNo,
            OrderDate = orderDate,
            Title = quote.Title,
            ClientName = quote.ClientName,
            ClientTaxId = quote.ClientTaxId,
            ClientAddress = quote.ClientAddress,
            ContactName = quote.ContactName,
            ContactPhone = quote.ContactPhone,
            ContactEmail = quote.ContactEmail,
            Currency = quote.Currency,
            TaxType = quote.TaxType,
            TaxIncluded = quote.TaxIncluded,
            TaxRate = quote.TaxRate,
            Subtotal = quote.Subtotal,
            DiscountType = quote.DiscountType,
            DiscountValue = quote.DiscountValue,
            DiscountAmount = quote.DiscountAmount,
            Amount = quote.NetAmount,
            TaxAmount = quote.TaxAmount,
            Total = quote.Total,
            PaymentBase = QuotePaymentSchedule.Base(quote),
            Terms = quote.Terms,
            CreatedBy = createdBy,
        };
        order.Items = quote.Items.OrderBy(item => item.SortOrder).Select(item => new OrderItem
        {
            OrderId = order.Id,
            SortOrder = item.SortOrder,
            LineType = item.LineType,
            ProductId = item.ProductId,
            ItemCode = item.ItemCode,
            Name = item.Name,
            Spec = item.Spec,
            Unit = item.Unit,
            Quantity = item.Quantity,
            UnitPrice = item.UnitPrice,
            DiscountRate = item.DiscountRate,
            Amount = item.Amount,
            UnitCost = item.UnitCost,
            Remark = item.Remark,
        }).ToList();
        order.PaymentSchedule = quote.PaymentSchedule.OrderBy(row => row.SortOrder).Select(row => new OrderPaymentTerm
        {
            OrderId = order.Id,
            SortOrder = row.SortOrder,
            Description = row.Description,
            InputMode = row.InputMode,
            Percent = row.Percent,
            Amount = row.Amount,
            DeliveryTerms = row.DeliveryTerms,
        }).ToList();
        // 舊報價沒有付款條件分期：補一期「全額」，出貨單才有可分配的對象。
        if (order.PaymentSchedule.Count == 0)
        {
            order.PaymentSchedule.Add(new OrderPaymentTerm
            {
                OrderId = order.Id,
                Description = "全額",
                InputMode = QuotePaymentInputModes.Percent,
                Percent = 100m,
                Amount = order.PaymentBase,
            });
        }
        return order;
    }

    /// <summary>
    /// 檢查出貨單要分配的金額：至少一期、金額大於 0、期別屬於同一張訂單且不重複、不超過各期餘額。
    /// </summary>
    /// <param name="requested">要分配的金額（已四捨五入到幣別位數）。</param>
    /// <param name="terms">這張訂單各期的分配狀況（已分配金額不含正在編輯的出貨單）。</param>
    /// <param name="currency">幣別，用於錯誤訊息的金額格式。</param>
    /// <returns>錯誤訊息；沒有問題時為 null。</returns>
    public static string? ValidateAllocations(IReadOnlyCollection<AllocationRequest> requested, IReadOnlyCollection<TermBalance> terms, string currency)
    {
        if (requested.Count == 0) return "請至少分配一期付款條件的金額。";
        if (requested.Select(value => value.OrderPaymentTermId).Distinct().Count() != requested.Count) return "同一期付款條件不能重複分配。";
        var byId = terms.ToDictionary(value => value.Id);
        var digits = QuoteCalculator.Digits(currency);
        string Money(decimal value) => value.ToString(digits == 0 ? "#,##0" : "#,##0.00");
        foreach (var request in requested)
        {
            if (!byId.TryGetValue(request.OrderPaymentTermId, out var term)) return "分配的付款條件不屬於這張訂單。";
            if (request.Amount <= 0) return $"第 {term.Number} 期「{term.Description}」的分配金額必須大於 0。";
            if (request.Amount > term.Remaining) return $"第 {term.Number} 期「{term.Description}」餘額只剩 {Money(Math.Max(0, term.Remaining))}，不能分配 {Money(request.Amount)}。";
        }
        return null;
    }

    /// <summary>供 <c>--self-test</c> 驗證訂單複製與出貨分配規則。</summary>
    public static void AssertExamples()
    {
        var deposit = new TermBalance(Guid.NewGuid(), 1, "訂金", 30000m, 10000m);
        var arrival = new TermBalance(Guid.NewGuid(), 2, "到貨", 70000m, 0m);
        TermBalance[] terms = [deposit, arrival];
        Expect("餘額", deposit.Remaining == 20000m);
        Expect("一張出貨單對應多期", ValidateAllocations([new(deposit.Id, 20000m), new(arrival.Id, 5000m)], terms, "TWD") is null);
        Expect("剛好用完餘額", ValidateAllocations([new(deposit.Id, 20000m)], terms, "TWD") is null);
        Expect("超過餘額", ValidateAllocations([new(deposit.Id, 20001m)], terms, "TWD")?.Contains("餘額只剩 20,000") == true);
        Expect("至少一期", ValidateAllocations([], terms, "TWD") is not null);
        Expect("金額需大於 0", ValidateAllocations([new(arrival.Id, 0m)], terms, "TWD") is not null);
        Expect("重複期別", ValidateAllocations([new(arrival.Id, 1m), new(arrival.Id, 1m)], terms, "TWD") is not null);
        Expect("別張訂單的期別", ValidateAllocations([new(Guid.NewGuid(), 1m)], terms, "TWD") is not null);

        var quote = new Quote { QuoteNo = "Q202611-0001", RevisionNo = 1, ClientName = "客戶", Currency = "TWD", TaxRate = 5, NetAmount = 1000m, TaxAmount = 50m, Total = 1050m };
        quote.Items.Add(new QuoteItem { SortOrder = 0, Name = "設備", Quantity = 1, UnitPrice = 1000m, Amount = 1000m });
        var order = FromQuote(quote, "O202611-0001", new DateOnly(2026, 11, 30), Guid.NewGuid());
        Expect("複製明細", order.Items.Count == 1 && order.Items[0].Amount == 1000m);
        Expect("複製金額", order.Amount == 1000m && order.Total == 1050m && order.PaymentBase == 1000m);
        Expect("沒有分期時補一期全額", order.PaymentSchedule.Count == 1 && order.PaymentSchedule[0].Amount == 1000m);
        Expect("有效報價索引", order.ActiveQuoteId == quote.Id);
    }

    private static void Expect(string name, bool condition)
    {
        if (!condition) throw new InvalidOperationException($"訂單規則驗證失敗（{name}）");
    }
}
