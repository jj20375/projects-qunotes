namespace QuotePlatform.Api.Modules.Projects;

/// <summary>
/// 專案預估毛利與實際毛利計算結果。
/// </summary>
/// <param name="Basis">預估基準：<c>accepted</c>（所有定案報價合計）／<c>latest_quote</c>（最新有效報價）／<c>none</c>（尚無報價）。</param>
/// <param name="EstimatedRevenue">預估未稅收入（基準報價 NetAmount 的合計）。</param>
/// <param name="EstimatedCost">預估成本（基準報價 CostTotal 的合計）。</param>
/// <param name="EstimatedProfit">預估毛利額（預估收入 − 預估成本）。</param>
/// <param name="EstimatedMarginRate">預估毛利率（%）；預估收入為 0 時為 null。</param>
/// <param name="ContractRevenue">合約未稅收入基準（所有定案報價未稅額合計；未定案時改以已出貨未稅收入代替）。</param>
/// <param name="ShippedRevenue">有效訂單下未取消出貨單認列之未稅收入合計。</param>
/// <param name="InvoicedRevenue">已開立未作廢發票之未稅銷售額合計（供與出貨金額核對）。</param>
/// <param name="ActualCost">實際未稅成本支出合計。</param>
/// <param name="ActualProfit">實際毛利額（合約收入 − 實際成本）。</param>
/// <param name="ActualMarginRate">實際毛利率（%）；合約收入為 0 時為 null。</param>
/// <param name="ShippedProfit">已出貨入帳實質損益（已出貨未稅收入 − 實際成本）。</param>
/// <param name="CostUtilizationRate">成本執行率（實際成本 ÷ 預估成本 × 100%）；預估成本為 0 時為 null。</param>
/// <param name="IsOverBudget">是否已超過預估成本（實際成本 &gt; 預估成本且預估成本 &gt; 0，或無預估成本卻已有支出）。</param>
public sealed record ProjectProfitSummary(
    string Basis,
    decimal EstimatedRevenue,
    decimal EstimatedCost,
    decimal EstimatedProfit,
    decimal? EstimatedMarginRate,
    decimal ContractRevenue,
    decimal ShippedRevenue,
    decimal InvoicedRevenue,
    decimal ActualCost,
    decimal ActualProfit,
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
    /// <param name="basis">預估基準代碼（accepted／latest_quote／none）。</param>
    /// <param name="estimatedRevenue">預估未稅收入。</param>
    /// <param name="estimatedCost">預估成本。</param>
    /// <param name="shippedRevenue">未取消出貨單認列之未稅收入合計。</param>
    /// <param name="invoicedRevenue">已開立未作廢發票未稅銷售額合計。</param>
    /// <param name="actualCost">實際未稅成本支出合計。</param>
    /// <returns>完整損益對比彙總結果。</returns>
    public static ProjectProfitSummary ComputeProfit(
        string basis,
        decimal estimatedRevenue,
        decimal estimatedCost,
        decimal shippedRevenue,
        decimal invoicedRevenue,
        decimal actualCost)
    {
        var estRev = Round2(estimatedRevenue);
        var estCost = Round2(estimatedCost);
        var shipRev = Round2(shippedRevenue);
        var invRev = Round2(invoicedRevenue);
        var actCost = Round2(actualCost);

        var estimatedProfit = Round2(estRev - estCost);
        decimal? estimatedMarginRate = estRev > 0
            ? Math.Round(estimatedProfit / estRev * 100m, 1, MidpointRounding.AwayFromZero)
            : null;

        // 尚未定案（無 accepted 報價）時不以草稿／送審報價當作合約收入，改以已出貨未稅收入衡量實際毛利。
        var contractRevenue = basis == "accepted" ? estRev : shipRev;
        var actualProfit = Round2(contractRevenue - actCost);
        decimal? actualMarginRate = contractRevenue > 0
            ? Math.Round(actualProfit / contractRevenue * 100m, 1, MidpointRounding.AwayFromZero)
            : null;

        var shippedProfit = Round2(shipRev - actCost);
        decimal? costUtilizationRate = estCost > 0
            ? Math.Round(actCost / estCost * 100m, 1, MidpointRounding.AwayFromZero)
            : null;
        var isOverBudget = estCost > 0 ? actCost > estCost : actCost > 0 && basis == "accepted";

        return new ProjectProfitSummary(
            basis,
            estRev,
            estCost,
            estimatedProfit,
            estimatedMarginRate,
            contractRevenue,
            shipRev,
            invRev,
            actCost,
            actualProfit,
            actualMarginRate,
            shippedProfit,
            costUtilizationRate,
            isOverBudget);
    }

    private static decimal Round2(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// 供 <c>--self-test</c> 驗證損益與成本超支計算規則。
    /// </summary>
    public static void AssertExamples()
    {
        if (!IsValidCategory("material") || !IsValidCategory("subcontract") || IsValidCategory("invalid"))
            throw new InvalidOperationException("專案支出類別驗證失敗。");

        // 定案報價 100 萬、預估成本 60 萬、實際支出 66 萬（超支 110%）、已出貨 50 萬、已開票 30 萬
        var over = ComputeProfit("accepted", 1_000_000m, 600_000m, 500_000m, 300_000m, 660_000m);
        if (over.EstimatedProfit != 400_000m || over.EstimatedMarginRate != 40.0m)
            throw new InvalidOperationException("預估毛利計算失敗。");
        if (over.ActualProfit != 340_000m || over.ActualMarginRate != 34.0m)
            throw new InvalidOperationException("實際毛利計算失敗。");
        if (over.ShippedProfit != -160_000m || over.CostUtilizationRate != 110.0m || !over.IsOverBudget)
            throw new InvalidOperationException("成本執行率或超支判斷失敗。");

        // 尚未定案時以已出貨未稅收入為實際毛利基準
        var pending = ComputeProfit("latest_quote", 200_000m, 120_000m, 0m, 0m, 30_000m);
        if (pending.ContractRevenue != 0m || pending.ActualMarginRate is not null || pending.ActualProfit != -30_000m || pending.IsOverBudget)
            throw new InvalidOperationException("未定案專案損益計算失敗。");
    }
}
