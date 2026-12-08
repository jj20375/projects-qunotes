namespace QuotePlatform.Api.Modules.Projects;

/// <summary>
/// 專案預估毛利與實際毛利計算結果。收入一律以「訂單收入」（未取消訂單的未稅合計）計算，沒有訂單時毛利為 null。
/// </summary>
/// <param name="Basis">預估成本基準：<c>accepted</c>（所有定案報價合計）／<c>latest_quote</c>（最新有效報價）／<c>none</c>（尚無報價）。</param>
/// <param name="EstimatedRevenue">基準報價的未稅金額合計（僅供參考，不參與毛利計算）。</param>
/// <param name="OrderRevenue">訂單收入：未取消訂單的未稅金額合計；沒有訂單時為 null。</param>
/// <param name="EstimatedCost">預估成本（基準報價 CostTotal 的合計）。</param>
/// <param name="EstimatedProfit">預估毛利額（訂單收入 − 預估成本）；沒有訂單時為 null。</param>
/// <param name="EstimatedMarginRate">預估毛利率（%）；沒有訂單或訂單收入為 0 時為 null。</param>
/// <param name="ShippedRevenue">有效訂單下未取消出貨單認列之未稅收入合計。</param>
/// <param name="InvoicedRevenue">已開立未作廢發票之未稅銷售額合計（供與出貨金額核對）。</param>
/// <param name="ActualCost">實際未稅成本支出合計。</param>
/// <param name="ActualProfit">實際毛利額（訂單收入 − 實際成本）；沒有訂單時為 null。</param>
/// <param name="ActualMarginRate">實際毛利率（%）；沒有訂單或訂單收入為 0 時為 null。</param>
/// <param name="ShippedProfit">已出貨入帳實質損益（已出貨未稅收入 − 實際成本）；畫面不再顯示，保留供 API 使用者參考。</param>
/// <param name="CostUtilizationRate">成本執行率（實際成本 ÷ 預估成本 × 100%）；預估成本為 0 時為 null。</param>
/// <param name="IsOverBudget">是否已超過預估成本（實際成本 &gt; 預估成本且預估成本 &gt; 0，或無預估成本卻已有支出）。</param>
public sealed record ProjectProfitSummary(
    string Basis,
    decimal EstimatedRevenue,
    decimal? OrderRevenue,
    decimal EstimatedCost,
    decimal? EstimatedProfit,
    decimal? EstimatedMarginRate,
    decimal ShippedRevenue,
    decimal InvoicedRevenue,
    decimal ActualCost,
    decimal? ActualProfit,
    decimal? ActualMarginRate,
    decimal ShippedProfit,
    decimal? CostUtilizationRate,
    bool IsOverBudget);

/// <summary>
/// 專案實際損益與成本支出純計算規則（供服務與 <c>--self-test</c> 共用）。
/// </summary>
public static class ProjectProfitRules
{
    /// <summary>合法的專案支出類別代碼清單。</summary>
    public static readonly string[] Categories = ["material", "subcontract", "travel", "other"];

    /// <summary>
    /// 檢核支出類別是否屬於允許清單。
    /// </summary>
    /// <param name="category">支出類別代碼。</param>
    /// <returns>若合法傳回 true；否則為 false。</returns>
    public static bool IsValidCategory(string? category) =>
        category is not null && Categories.Contains(category, StringComparer.Ordinal);

    /// <summary>
    /// 計算專案預估毛利、實際毛利、已出貨入帳實質損益與成本執行率。
    /// </summary>
    /// <param name="basis">預估成本基準代碼（accepted／latest_quote／none）。</param>
    /// <param name="estimatedRevenue">基準報價的未稅金額合計（僅供參考）。</param>
    /// <param name="orderRevenue">未取消訂單的未稅金額合計；沒有訂單時為 null。</param>
    /// <param name="estimatedCost">預估成本。</param>
    /// <param name="shippedRevenue">未取消出貨單認列之未稅收入合計。</param>
    /// <param name="invoicedRevenue">已開立未作廢發票未稅銷售額合計。</param>
    /// <param name="actualCost">實際未稅成本支出合計。</param>
    /// <returns>完整損益對比彙總結果。</returns>
    public static ProjectProfitSummary ComputeProfit(
        string basis,
        decimal estimatedRevenue,
        decimal? orderRevenue,
        decimal estimatedCost,
        decimal shippedRevenue,
        decimal invoicedRevenue,
        decimal actualCost)
    {
        var estRev = Round2(estimatedRevenue);
        decimal? orderRev = orderRevenue is decimal value ? Round2(value) : null;
        var estCost = Round2(estimatedCost);
        var shipRev = Round2(shippedRevenue);
        var invRev = Round2(invoicedRevenue);
        var actCost = Round2(actualCost);

        // 毛利只認訂單收入：報價可能還沒成交或只成交一部分，拿報價金額算會高估；沒有訂單就不算毛利。
        decimal? estimatedProfit = orderRev is decimal rev1 ? Round2(rev1 - estCost) : null;
        decimal? actualProfit = orderRev is decimal rev2 ? Round2(rev2 - actCost) : null;

        var shippedProfit = Round2(shipRev - actCost);
        decimal? costUtilizationRate = estCost > 0
            ? Math.Round(actCost / estCost * 100m, 1, MidpointRounding.AwayFromZero)
            : null;
        var isOverBudget = estCost > 0 ? actCost > estCost : actCost > 0 && basis == "accepted";

        return new ProjectProfitSummary(
            basis,
            estRev,
            orderRev,
            estCost,
            estimatedProfit,
            Rate(estimatedProfit, orderRev),
            shipRev,
            invRev,
            actCost,
            actualProfit,
            Rate(actualProfit, orderRev),
            shippedProfit,
            costUtilizationRate,
            isOverBudget);
    }

    private static decimal? Rate(decimal? profit, decimal? revenue) =>
        profit is decimal p && revenue is decimal r && r > 0 ? Math.Round(p / r * 100m, 1, MidpointRounding.AwayFromZero) : null;

    private static decimal Round2(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// 供 <c>--self-test</c> 驗證損益與成本超支計算規則。
    /// </summary>
    public static void AssertExamples()
    {
        if (!IsValidCategory("material") || !IsValidCategory("subcontract") || IsValidCategory("invalid"))
            throw new InvalidOperationException("專案支出類別驗證失敗。");

        // 定案報價 100 萬、訂單 90 萬、預估成本 60 萬、實際支出 66 萬（超支 110%）、已出貨 50 萬、已開票 30 萬
        var over = ComputeProfit("accepted", 1_000_000m, 900_000m, 600_000m, 500_000m, 300_000m, 660_000m);
        if (over.EstimatedProfit != 300_000m || over.EstimatedMarginRate != 33.3m)
            throw new InvalidOperationException("預估毛利計算失敗（應以訂單收入計算）。");
        if (over.ActualProfit != 240_000m || over.ActualMarginRate != 26.7m)
            throw new InvalidOperationException("實際毛利計算失敗（應以訂單收入計算）。");
        if (over.ShippedProfit != -160_000m || over.CostUtilizationRate != 110.0m || !over.IsOverBudget)
            throw new InvalidOperationException("成本執行率或超支判斷失敗。");

        // 還沒有訂單：沒有訂單收入，毛利與毛利率都不計算
        var pending = ComputeProfit("latest_quote", 200_000m, null, 120_000m, 0m, 0m, 30_000m);
        if (pending.OrderRevenue is not null || pending.EstimatedProfit is not null || pending.ActualProfit is not null
            || pending.EstimatedMarginRate is not null || pending.ActualMarginRate is not null || pending.IsOverBudget)
            throw new InvalidOperationException("沒有訂單的專案損益計算失敗。");
    }
}
