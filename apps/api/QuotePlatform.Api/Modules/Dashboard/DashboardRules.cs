namespace QuotePlatform.Api.Modules.Dashboard;

/// <summary>單一帳齡區間定義。</summary>
/// <param name="Key">區間代碼（current / d1_30 / d31_60 / d61_90 / d90_plus）。</param>
/// <param name="Label">繁體中文顯示名稱。</param>
public sealed record AgingBucketDefinition(string Key, string Label);

/// <summary>業績目標達成進度計算結果。</summary>
/// <param name="AnnualTarget">年度總目標（Q1～Q4 加總）。</param>
/// <param name="AnnualRate">年度達成率百分比（四捨五入至小數 1 位）。</param>
/// <param name="AnnualGap">距離年度目標之缺口金額（已超標時為 0）。</param>
/// <param name="CurrentQuarterTarget">當季目標金額；非當年度時為 null。</param>
/// <param name="CurrentQuarterRate">當季達成率百分比；非當年度或當季目標為 0 時為 null。</param>
/// <param name="ProjectedRate">依本年度已過天數推算之年底預估達成率百分比；非當年度時為 null。</param>
public sealed record TargetProgress(
    decimal AnnualTarget,
    decimal AnnualRate,
    decimal AnnualGap,
    decimal? CurrentQuarterTarget,
    decimal? CurrentQuarterRate,
    decimal? ProjectedRate);

/// <summary>
/// Dashboard 帳齡分桶與業績目標達成率之純運算規則，不依賴資料庫，供服務與 <c>--self-test</c> 共用。
/// </summary>
public static class DashboardRules
{
    /// <summary>應收帳款 5 個帳齡區間的固定順序與顯示名稱。</summary>
    public static readonly IReadOnlyList<AgingBucketDefinition> AgingBuckets =
    [
        new("current", "未到期"),
        new("d1_30", "逾期 1–30 天"),
        new("d31_60", "逾期 31–60 天"),
        new("d61_90", "逾期 61–90 天"),
        new("d90_plus", "逾期 90 天以上"),
    ];

    /// <summary>合法的帳齡篩選值（含 5 個區間與全部逾期 <c>overdue</c>）。</summary>
    public static readonly IReadOnlySet<string> ValidAgingFilters =
        new HashSet<string>(AgingBuckets.Select(value => value.Key).Append("overdue"), StringComparer.Ordinal);

    /// <summary>計算發票截至今日之逾期天數；未填到期日或尚未到期回傳 0。</summary>
    /// <param name="dueDate">發票到期日。</param>
    /// <param name="today">台灣時間今日日期。</param>
    /// <returns>大於等於 0 的逾期天數。</returns>
    public static int OverdueDays(DateOnly? dueDate, DateOnly today) =>
        dueDate is DateOnly due && due < today ? today.DayNumber - due.DayNumber : 0;

    /// <summary>將發票到期日歸類至 5 個帳齡區間之一。</summary>
    /// <param name="dueDate">發票到期日。</param>
    /// <param name="today">台灣時間今日日期。</param>
    /// <returns>區間代碼。</returns>
    public static string ClassifyAgingBucket(DateOnly? dueDate, DateOnly today)
    {
        var days = OverdueDays(dueDate, today);
        return days switch
        {
            0 => "current",
            <= 30 => "d1_30",
            <= 60 => "d31_60",
            <= 90 => "d61_90",
            _ => "d90_plus",
        };
    }

    /// <summary>依四季目標與實際業績計算年度達成率、缺口、當季達成率與年底預估達成率。</summary>
    /// <param name="quarterTargets">長度為 4 的季度目標陣列（Q1～Q4）。</param>
    /// <param name="yearActual">該會計年度實際累計業績。</param>
    /// <param name="currentQuarterActual">當季實際累計業績。</param>
    /// <param name="currentQuarterIndex">當季索引（0～3）。</param>
    /// <param name="isCurrentYear">查詢年度是否為目前會計年度。</param>
    /// <param name="fiscalStart">會計年度起始日。</param>
    /// <param name="today">台灣時間今日日期。</param>
    /// <returns>年度總目標大於 0 時回傳 <see cref="TargetProgress"/>；否則回傳 null。</returns>
    public static TargetProgress? ComputeTargetProgress(
        IReadOnlyList<decimal> quarterTargets,
        decimal yearActual,
        decimal currentQuarterActual,
        int currentQuarterIndex,
        bool isCurrentYear,
        DateOnly fiscalStart,
        DateOnly today)
    {
        var annualTarget = quarterTargets.Sum();
        if (annualTarget <= 0) return null;

        var annualRate = Math.Round(yearActual / annualTarget * 100m, 1, MidpointRounding.AwayFromZero);
        var annualGap = Math.Max(0m, annualTarget - yearActual);

        decimal? currentQuarterTarget = null;
        decimal? currentQuarterRate = null;
        decimal? projectedRate = null;
        if (isCurrentYear && currentQuarterIndex is >= 0 and < 4)
        {
            currentQuarterTarget = quarterTargets[currentQuarterIndex];
            if (currentQuarterTarget > 0)
            {
                currentQuarterRate = Math.Round(currentQuarterActual / currentQuarterTarget.Value * 100m, 1, MidpointRounding.AwayFromZero);
            }
            var totalDays = fiscalStart.AddYears(1).DayNumber - fiscalStart.DayNumber;
            // 至少以 1 天計，避免會計年度第一天除以 0。
            var elapsedDays = Math.Clamp(today.DayNumber - fiscalStart.DayNumber + 1, 1, totalDays);
            var projectedAnnual = yearActual / elapsedDays * totalDays;
            projectedRate = Math.Round(projectedAnnual / annualTarget * 100m, 1, MidpointRounding.AwayFromZero);
        }

        return new TargetProgress(annualTarget, annualRate, annualGap, currentQuarterTarget, currentQuarterRate, projectedRate);
    }

    /// <summary>供 <c>--self-test</c> 驗證帳齡分桶邊界與業績目標達成率公式。</summary>
    /// <exception cref="InvalidOperationException">任一驗證條件不成立時拋出。</exception>
    public static void AssertExamples()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException($"戰情規則：{message}");
        }

        var today = new DateOnly(2026, 6, 15);
        Check(OverdueDays(null, today) == 0 && ClassifyAgingBucket(null, today) == "current", "未填到期日應歸為未到期");
        Check(OverdueDays(today, today) == 0 && ClassifyAgingBucket(today, today) == "current", "今日到期應歸為未到期");
        Check(ClassifyAgingBucket(today.AddDays(-1), today) == "d1_30", "逾期 1 天應為 d1_30");
        Check(ClassifyAgingBucket(today.AddDays(-30), today) == "d1_30", "逾期 30 天應為 d1_30");
        Check(ClassifyAgingBucket(today.AddDays(-31), today) == "d31_60", "逾期 31 天應為 d31_60");
        Check(ClassifyAgingBucket(today.AddDays(-60), today) == "d31_60", "逾期 60 天應為 d31_60");
        Check(ClassifyAgingBucket(today.AddDays(-61), today) == "d61_90", "逾期 61 天應為 d61_90");
        Check(ClassifyAgingBucket(today.AddDays(-90), today) == "d61_90", "逾期 90 天應為 d61_90");
        Check(ClassifyAgingBucket(today.AddDays(-91), today) == "d90_plus", "逾期 91 天應為 d90_plus");

        Check(ComputeTargetProgress([0m, 0m, 0m, 0m], 100m, 50m, 1, true, new DateOnly(2026, 1, 1), today) is null, "年度目標為 0 時應回傳 null");
        var progress = ComputeTargetProgress([100m, 200m, 300m, 400m], 500m, 150m, 1, true, new DateOnly(2026, 1, 1), new DateOnly(2026, 7, 2));
        Check(progress is { AnnualTarget: 1000m, AnnualRate: 50.0m, AnnualGap: 500m, CurrentQuarterTarget: 200m, CurrentQuarterRate: 75.0m }, "目標達成率與缺口計算不符");
        Check(progress!.ProjectedRate is > 95m and < 105m, "過半年度達成 50% 時預估達成率應接近 100%");
    }
}
