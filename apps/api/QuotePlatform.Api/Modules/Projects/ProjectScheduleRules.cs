using System.Linq.Expressions;
using QuotePlatform.Api.Infrastructure;

namespace QuotePlatform.Api.Modules.Projects;

/// <summary>
/// 專案時程的共用規則：下單日與實際完成日。專案明細的 overview 與專案列表共用同一組口徑，避免兩邊算出不同的日期。
/// </summary>
public static class ProjectScheduleRules
{
    /// <summary>有效訂單條件（排除已取消）；下單日取有效訂單中最早的 <c>OrderDate</c>。</summary>
    public static readonly Expression<Func<ProjectOrder, bool>> ActiveOrder = order => order.Status != "cancelled";

    /// <summary>「進入已完成」的狀態異動條件；實際完成日取其中最後一次的 <c>ChangedAt</c>。</summary>
    public static readonly Expression<Func<ProjectStatusHistory, bool>> EnteredCompleted = history => history.ToStatus == ProjectStatuses.Completed;

    /// <summary>
    /// 專案目前是否處於「完成之後」的階段（已完成、保固中、已過保、已結案）。
    /// </summary>
    /// <param name="status">專案狀態代碼。</param>
    /// <returns>處於完成之後的階段時為 true。</returns>
    public static bool IsPostCompletion(string status) =>
        status is ProjectStatuses.Completed or ProjectStatuses.UnderWarranty or ProjectStatuses.WarrantyExpired or ProjectStatuses.Closed;

    /// <summary>
    /// 換算實際完成日。只在專案目前處於完成之後的階段才有值；重開回執行中時不沿用舊的完成日，所以取的是「最後一次」進入已完成的時間，並以台灣時間切日。
    /// </summary>
    /// <param name="status">專案目前狀態代碼。</param>
    /// <param name="lastCompletedAt">最後一次進入已完成的時間；從未完成過為 null。</param>
    /// <returns>實際完成日；不在完成之後的階段或沒有完成紀錄時為 null。</returns>
    public static DateOnly? CompletedOn(string status, DateTimeOffset? lastCompletedAt) =>
        IsPostCompletion(status) && lastCompletedAt is DateTimeOffset at
            ? DateOnly.FromDateTime(at.ToOffset(BusinessTime.Offset).DateTime)
            : null;

    /// <summary>
    /// 供 <c>--self-test</c> 驗證實際完成日的換算規則。
    /// </summary>
    public static void AssertExamples()
    {
        // 台灣時間 2026-12-03 01:00 ＝ UTC 2026-12-02 17:00，跨日要以台灣時間為準。
        var crossDay = new DateTimeOffset(2026, 12, 2, 17, 0, 0, TimeSpan.Zero);
        if (CompletedOn(ProjectStatuses.Completed, crossDay) != new DateOnly(2026, 12, 3))
            throw new InvalidOperationException("實際完成日未以台灣時間切日。");
        foreach (var status in new[] { ProjectStatuses.UnderWarranty, ProjectStatuses.WarrantyExpired, ProjectStatuses.Closed })
            if (CompletedOn(status, crossDay) != new DateOnly(2026, 12, 3))
                throw new InvalidOperationException($"狀態 {status} 應顯示實際完成日。");
        // 沒有完成紀錄，或專案目前不在完成之後的階段（含重開回執行中），一律是 null。
        if (CompletedOn(ProjectStatuses.Completed, null) is not null)
            throw new InvalidOperationException("沒有完成紀錄時實際完成日應為 null。");
        foreach (var status in new[] { ProjectStatuses.Evaluating, ProjectStatuses.Lost, ProjectStatuses.InProgress })
            if (CompletedOn(status, crossDay) is not null)
                throw new InvalidOperationException($"狀態 {status} 不應顯示實際完成日。");
    }
}
