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
/// 單張有效訂單的含稅已出貨與已開票金額，供專案待補開發票彙總計算。
/// </summary>
/// <param name="ShippedTotal">該訂單未取消出貨單換算後的含稅合計。</param>
/// <param name="InvoicedTotal">該訂單底下正常開立（未作廢）發票的含稅合計。</param>
public sealed record OrderBillingPair(decimal ShippedTotal, decimal InvoicedTotal)
{
    /// <summary>此訂單已出貨但尚未開立發票的含稅差額（預先開票高於已出貨時為 0）。</summary>
    public decimal PendingInvoice => Math.Max(ShippedTotal - InvoicedTotal, 0m);

    /// <summary>此訂單開票超過已出貨的含稅差額（預開或多開，需追蹤後續出貨沖抵或作廢）；沒有超過時為 0。</summary>
    public decimal OverInvoiced => Math.Max(InvoicedTotal - ShippedTotal, 0m);
}

/// <summary>
/// 訂單的純規則：由定案報價複製產生訂單、出貨單對付款條件的分配檢查與稅額口徑換算（供服務、種子資料與 <c>--self-test</c> 共用）。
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

    /// <summary>
    /// 將出貨分配金額（基準與訂單 <see cref="ProjectOrder.PaymentBase"/> 相同）換算為未稅金額與含稅金額。
    /// </summary>
    /// <param name="allocatedAmount">分配給付款條件的金額合計。</param>
    /// <param name="taxIncluded">訂單單價是否含稅（決定分配金額是含稅或未稅基準）。</param>
    /// <param name="taxType">訂單稅別（應稅、零稅率、免稅）。</param>
    /// <param name="taxRate">訂單營業稅率百分比。</param>
    /// <param name="orderNetAmount">訂單未稅總額。</param>
    /// <param name="orderTotal">訂單含稅總額。</param>
    /// <param name="currency">幣別代碼。</param>
    /// <returns>換算後的未稅金額與含稅金額。</returns>
    public static (decimal NetAmount, decimal TotalAmount) ShipmentAmounts(
        decimal allocatedAmount,
        bool taxIncluded,
        string taxType,
        decimal taxRate,
        decimal orderNetAmount,
        decimal orderTotal,
        string currency)
    {
        if (allocatedAmount == 0m) return (0m, 0m);
        if (taxType != QuoteTaxTypes.Taxable || taxRate == 0m) return (allocatedAmount, allocatedAmount);

        var digits = QuoteCalculator.Digits(currency);
        if (taxIncluded)
        {
            // 剛好等於整張訂單含稅總額時直接沿用訂單未稅金額，避免反推尾差。
            var net = allocatedAmount == orderTotal ? orderNetAmount : QuoteCalculator.Round(allocatedAmount / (1m + taxRate / 100m), digits);
            return (net, allocatedAmount);
        }

        // 外加稅訂單依訂單含稅／未稅比例換算，全額出貨時剛好等於訂單含稅總額。
        var total = orderNetAmount > 0m
            ? QuoteCalculator.Round(allocatedAmount * orderTotal / orderNetAmount, digits)
            : QuoteCalculator.Round(allocatedAmount * (1m + taxRate / 100m), digits);
        return (allocatedAmount, total);
    }

    /// <summary>
    /// 計算整個專案的待補開發票含稅總額：逐張有效訂單計算待補開後加總，再扣抵未綁定訂單的舊發票。
    /// </summary>
    /// <param name="activeOrders">各張未取消訂單的已出貨與已開票含稅金額。</param>
    /// <param name="unlinkedInvoicedTotal">未指定對應訂單（舊資料）的有效發票含稅合計。</param>
    /// <returns>待補開發票含稅總額（不小於 0）。</returns>
    public static decimal PendingInvoiceTotal(IEnumerable<OrderBillingPair> activeOrders, decimal unlinkedInvoicedTotal = 0m) =>
        Math.Max(activeOrders.Sum(value => value.PendingInvoice) - Math.Max(unlinkedInvoicedTotal, 0m), 0m);

    /// <summary>
    /// 計算整個專案多開的發票含稅總額：逐張有效訂單計算開票超過已出貨的部分後加總，
    /// 未綁定訂單的舊發票先扣抵待補開，扣不完的部分也算多開。
    /// </summary>
    /// <param name="activeOrders">各張未取消訂單的已出貨與已開票含稅金額。</param>
    /// <param name="unlinkedInvoicedTotal">未指定對應訂單（舊資料）的有效發票含稅合計。</param>
    /// <returns>多開發票含稅總額（不小於 0）；與 <see cref="PendingInvoiceTotal"/> 可同時大於 0（不同訂單各自多開與待補開）。</returns>
    public static decimal OverInvoicedTotal(IReadOnlyCollection<OrderBillingPair> activeOrders, decimal unlinkedInvoicedTotal = 0m) =>
        activeOrders.Sum(value => value.OverInvoiced) + Math.Max(Math.Max(unlinkedInvoicedTotal, 0m) - activeOrders.Sum(value => value.PendingInvoice), 0m);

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

        Expect("外加稅出貨換算含稅", ShipmentAmounts(60000m, false, QuoteTaxTypes.Taxable, 5m, 100000m, 105000m, "TWD") == (60000m, 63000m));
        Expect("內含稅出貨反推未稅", ShipmentAmounts(600000m, true, QuoteTaxTypes.Taxable, 5m, 1904762m, 2000000m, "TWD") == (571429m, 600000m));
        Expect("免稅出貨金額不變", ShipmentAmounts(50000m, false, QuoteTaxTypes.Exempt, 5m, 50000m, 50000m, "TWD") == (50000m, 50000m));
        // A 單預先開訂金發票 50 萬（尚未出貨），不可沖銷 B 單已出貨未開票的 30 萬。
        Expect("多訂單待補開不跨單互抵", PendingInvoiceTotal([new(0m, 500000m), new(1800000m, 1500000m)]) == 300000m);
        Expect("未綁定訂單舊發票可扣抵待補開", PendingInvoiceTotal([new(300000m, 0m)], 100000m) == 200000m);
        // 同一個專案：A 單預開 50 萬未出貨（多開）、B 單出貨 180 萬只開 150 萬（待補開 30 萬），兩者各自呈現。
        Expect("多開與待補開各自計算", OverInvoicedTotal([new(0m, 500000m), new(1800000m, 1500000m)]) == 500000m);
        Expect("開票等於出貨沒有多開", OverInvoicedTotal([new(300000m, 300000m)]) == 0m);
        Expect("舊發票扣抵待補開後的餘額算多開", OverInvoicedTotal([new(300000m, 0m)], 450000m) == 150000m);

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
