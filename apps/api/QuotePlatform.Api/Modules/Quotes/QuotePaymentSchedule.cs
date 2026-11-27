using QuotePlatform.Api.Infrastructure;

namespace QuotePlatform.Api.Modules.Quotes;

/// <summary>
/// 報價付款條件分期的驗證、金額換算與輸出文字。
/// </summary>
/// <remarks>
/// 加總基準跟隨報價的單價模式：單價含稅時對「含稅總計」，未稅（外加）時對「未稅金額」；
/// 這與之後依訂單出貨單開立發票時以未稅銷售額計算的口徑一致。
/// 草稿允許暫存不平衡的分期，送審時才用 <see cref="BalanceError"/> 擋下；完全沒有分期列的報價不受限制。
/// </remarks>
public static class QuotePaymentSchedule
{
    /// <summary>單張報價最多可設定的分期數。</summary>
    public const int MaxRows = 20;

    /// <summary>分期金額加總應等於的報價金額。</summary>
    /// <param name="quote">報價單（金額須已由 <see cref="QuoteCalculator.Apply"/> 算過）。</param>
    /// <returns>含稅報價回傳含稅總計，其餘回傳未稅金額。</returns>
    public static decimal Base(Quote quote) => quote.TaxIncluded ? quote.Total : quote.NetAmount;

    /// <summary>驗證分期輸入。</summary>
    /// <param name="inputs">前端送來的分期清單。</param>
    /// <returns>錯誤訊息；沒有問題時為 null。</returns>
    public static string? Validate(QuotePaymentTermInput[] inputs)
    {
        if (inputs.Length > MaxRows) return $"付款條件最多 {MaxRows} 期。";
        for (var index = 0; index < inputs.Length; index++)
        {
            var row = inputs[index];
            var label = $"付款條件第 {index + 1} 期";
            if (string.IsNullOrWhiteSpace(row.Description)) return $"{label}缺少說明。";
            if (row.Description.Trim().Length > 200) return $"{label}的說明不可超過 200 字。";
            if (row.DeliveryTerms?.Trim().Length > 500) return $"{label}的交貨條件不可超過 500 字。";
            switch (row.InputMode)
            {
                case QuotePaymentInputModes.Percent:
                    if (row.Percent is null or < 0 or > 100) return $"{label}的比例必須介於 0 到 100。";
                    break;
                case QuotePaymentInputModes.Amount:
                    if (row.Amount is null or < 0) return $"{label}的金額不可為負數。";
                    break;
                default:
                    return $"{label}的輸入方式不正確。";
            }
        }
        return null;
    }

    /// <summary>把輸入轉成分期列；金額於 <see cref="Recalculate"/> 才換算。</summary>
    /// <param name="inputs">已通過 <see cref="Validate"/> 的分期清單。</param>
    /// <returns>依輸入順序編號的分期列。</returns>
    public static List<QuotePaymentTerm> Build(QuotePaymentTermInput[] inputs) =>
        inputs.Select((row, index) => new QuotePaymentTerm
        {
            SortOrder = index,
            Description = row.Description!.Trim(),
            InputMode = row.InputMode!,
            Percent = row.InputMode == QuotePaymentInputModes.Percent ? row.Percent : null,
            Amount = row.InputMode == QuotePaymentInputModes.Amount ? row.Amount!.Value : 0,
            DeliveryTerms = string.IsNullOrWhiteSpace(row.DeliveryTerms) ? null : row.DeliveryTerms.Trim(),
        }).ToList();

    /// <summary>
    /// 依目前報價總價重算各期金額；明細或折扣改變時，比例列的金額會跟著變。
    /// </summary>
    /// <param name="quote">報價單（金額須已算過）。</param>
    public static void Recalculate(Quote quote)
    {
        var digits = QuoteCalculator.Digits(quote.Currency);
        var baseAmount = Base(quote);
        var rows = quote.PaymentSchedule.OrderBy(row => row.SortOrder).ToList();
        foreach (var row in rows)
        {
            row.Amount = row.InputMode == QuotePaymentInputModes.Percent
                ? QuoteCalculator.Round(baseAmount * (row.Percent ?? 0) / 100m, digits)
                : QuoteCalculator.Round(row.Amount, digits);
        }

        // 33.33% × 3 這類比例各自四捨五入後會差幾元；全部以比例輸入且合計剛好 100% 時，
        // 把尾差補在最後一期，讓加總恰好等於報價總價。混合金額輸入時不調整，交由送審驗證。
        if (rows.Count > 0 && rows.All(row => row.InputMode == QuotePaymentInputModes.Percent) && rows.Sum(row => row.Percent ?? 0) == 100m)
        {
            rows[^1].Amount = baseAmount - rows[..^1].Sum(row => row.Amount);
        }
    }

    /// <summary>檢查分期加總是否等於報價總價（送審用）。</summary>
    /// <param name="quote">報價單。</param>
    /// <returns>不平衡時回傳說明訊息；沒有分期列或已平衡時為 null。</returns>
    public static string? BalanceError(Quote quote)
    {
        if (quote.PaymentSchedule.Count == 0) return null;
        var baseAmount = Base(quote);
        var sum = quote.PaymentSchedule.Sum(row => row.Amount);
        if (sum == baseAmount) return null;
        var basis = quote.TaxIncluded ? "含稅總計" : "未稅金額";
        var diff = baseAmount - sum;
        var digits = QuoteCalculator.Digits(quote.Currency);
        string Money(decimal value) => value.ToString(digits == 0 ? "#,##0" : "#,##0.00");
        return $"付款條件合計 {Money(sum)} 與報價{basis} {Money(baseAmount)} 不符（{(diff > 0 ? "尚差" : "超出")} {Money(Math.Abs(diff))}），請調整後再送審。";
    }

    /// <summary>
    /// 輸出用的條列文字（PDF、Excel 匯出共用）：每期一行，該期有交貨條件時接在後面並縮排。
    /// </summary>
    /// <param name="quote">報價單。</param>
    /// <returns>例如「訂金 30%：TWD 30,000」與「　交貨：簽約後 7 天內」；沒有分期列時為空清單。</returns>
    public static List<string> Lines(Quote quote)
    {
        var digits = QuoteCalculator.Digits(quote.Currency);
        string Money(decimal value) => value.ToString(digits == 0 ? "#,##0" : "#,##0.00");
        var lines = new List<string>();
        foreach (var row in quote.PaymentSchedule.OrderBy(row => row.SortOrder))
        {
            lines.Add(row.InputMode == QuotePaymentInputModes.Percent && row.Percent is decimal percent
                ? $"{row.Description} {percent:0.##}%：{quote.Currency} {Money(row.Amount)}"
                : $"{row.Description}：{quote.Currency} {Money(row.Amount)}");
            if (!string.IsNullOrWhiteSpace(row.DeliveryTerms)) lines.Add($"　交貨：{row.DeliveryTerms.Replace("\n", "\n　　")}");
        }
        return lines;
    }
}
