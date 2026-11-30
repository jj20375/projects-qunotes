using QuotePlatform.Api.Infrastructure;
using QuotePlatform.Api.Modules.Quotes;

namespace QuotePlatform.Api.Modules.ProjectDocuments;

/// <summary>
/// 訂單的純規則：由定案報價複製產生訂單（供服務、種子資料與 <c>--self-test</c> 共用）。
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
        // 舊報價沒有付款條件分期：補一期「全額」，訂單一律有付款條件。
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

    /// <summary>供 <c>--self-test</c> 驗證訂單複製規則。</summary>
    public static void AssertExamples()
    {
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
