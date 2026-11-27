using QuotePlatform.Api.Infrastructure;

namespace QuotePlatform.Api.Modules.ProjectDocuments;

/// <summary>
/// 保固書狀態常數（依日期即時計算，不存資料庫）。
/// </summary>
public static class WarrantyStates
{
    /// <summary>保固中：距到期日超過 90 天。</summary>
    public const string Active = "active";

    /// <summary>即將到期：90 天內到期。</summary>
    public const string Expiring = "expiring";

    /// <summary>已過保：保固已到期，且沒有附本票。</summary>
    public const string Expired = "expired";

    /// <summary>已過保、本票未取回：保固已到期，附有本票但還沒取回。</summary>
    public const string NoteOutstanding = "note_outstanding";

    /// <summary>本票已取回：附有本票且已登記取回（不論是否到期，這張保固書視為完成）。</summary>
    public const string NoteReturned = "note_returned";
}

/// <summary>
/// 保固書與專案狀態的純計算規則（供服務、背景工作與 <c>--self-test</c> 共用）。
/// </summary>
public static class WarrantyRules
{
    /// <summary>單號前綴與流水號位數：W{西元年月}-{4 碼}，每月重新起算。</summary>
    public const int NumberDigits = 4;

    /// <summary>會被系統依保固書自動轉換的專案狀態；其他狀態（執行中、已取消…）一律不動。</summary>
    public static readonly string[] AutoManagedStatuses = [ProjectStatuses.Completed, ProjectStatuses.WarrantyExpired];

    /// <summary>
    /// 計算單張保固書的狀態。
    /// </summary>
    /// <param name="endDate">保固到期日。</param>
    /// <param name="hasNote">是否附銀行本票。</param>
    /// <param name="returnedOn">本票取回日期。</param>
    /// <param name="today">今天（台灣日期）。</param>
    /// <returns><see cref="WarrantyStates"/> 其中之一。</returns>
    public static string StateOf(DateOnly endDate, bool hasNote, DateOnly? returnedOn, DateOnly today)
    {
        if (hasNote && returnedOn is not null) return WarrantyStates.NoteReturned;
        if (endDate < today) return hasNote ? WarrantyStates.NoteOutstanding : WarrantyStates.Expired;
        return endDate <= today.AddDays(90) ? WarrantyStates.Expiring : WarrantyStates.Active;
    }

    /// <summary>保固剩餘天數；到期後為負數（例如過期 15 天為 -15），到期日當天為 0。</summary>
    /// <param name="endDate">保固到期日。</param>
    /// <param name="today">今天（台灣日期）。</param>
    /// <returns>剩餘天數。</returns>
    public static int RemainingDays(DateOnly endDate, DateOnly today) => endDate.DayNumber - today.DayNumber;

    /// <summary>
    /// 依專案底下所有保固書的狀態，算出專案應有的狀態。
    /// </summary>
    /// <param name="states">各保固書狀態（<see cref="StateOf"/> 的結果）。</param>
    /// <returns>
    /// 沒有保固書時為 null（不由保固決定）；全部完成（本票已取回或沒附本票且已到期）為已結案；
    /// 有任何一張已到期但本票未取回為已過保；其餘為已完工。
    /// </returns>
    public static string? TargetProjectStatus(IReadOnlyCollection<string> states)
    {
        if (states.Count == 0) return null;
        if (states.All(state => state is WarrantyStates.NoteReturned or WarrantyStates.Expired)) return ProjectStatuses.Closed;
        if (states.Contains(WarrantyStates.NoteOutstanding)) return ProjectStatuses.WarrantyExpired;
        return ProjectStatuses.Completed;
    }

    /// <summary>
    /// 決定專案要轉成哪個狀態；不需要變更時回傳 null。
    /// </summary>
    /// <param name="current">專案目前狀態。</param>
    /// <param name="target">依保固書算出的狀態（<see cref="TargetProjectStatus"/>）。</param>
    /// <param name="allowReopen">本次是否為「本票改回未取回」：只有這種人工回溯才可以把已結案的專案退回。</param>
    /// <returns>要轉成的狀態；維持不變時為 null。</returns>
    public static string? NextProjectStatus(string current, string? target, bool allowReopen)
    {
        if (target is null || target == current) return null;
        if (AutoManagedStatuses.Contains(current)) return target;
        // 已結案通常是人工決定或系統完成閉環；只有使用者把本票改回未取回時，才依保固書退回已過保／已完工。
        if (current == ProjectStatuses.Closed && allowReopen) return target;
        return null;
    }

    /// <summary>供 <c>--self-test</c> 驗證保固書狀態與專案自動轉換規則。</summary>
    public static void AssertExamples()
    {
        var today = new DateOnly(2026, 11, 27);
        Expect("保固中", StateOf(today.AddDays(200), false, null, today) == WarrantyStates.Active);
        Expect("即將到期", StateOf(today.AddDays(90), true, null, today) == WarrantyStates.Expiring);
        Expect("到期日當天仍在保固", StateOf(today, true, null, today) == WarrantyStates.Expiring);
        Expect("沒附本票已到期", StateOf(today.AddDays(-1), false, null, today) == WarrantyStates.Expired);
        Expect("本票未取回", StateOf(today.AddDays(-1), true, null, today) == WarrantyStates.NoteOutstanding);
        Expect("提前取回本票視為完成", StateOf(today.AddDays(100), true, today, today) == WarrantyStates.NoteReturned);
        Expect("沒附本票時取回日不影響", StateOf(today.AddDays(-1), false, today, today) == WarrantyStates.Expired);
        Expect("剩餘天數為負", RemainingDays(today.AddDays(-15), today) == -15);

        Expect("沒有保固書不決定", TargetProjectStatus([]) is null);
        Expect("全部完成即結案", TargetProjectStatus([WarrantyStates.NoteReturned, WarrantyStates.Expired]) == ProjectStatuses.Closed);
        Expect("有本票未取回即已過保", TargetProjectStatus([WarrantyStates.NoteOutstanding, WarrantyStates.Active]) == ProjectStatuses.WarrantyExpired);
        Expect("仍在保固為已完工", TargetProjectStatus([WarrantyStates.NoteReturned, WarrantyStates.Active]) == ProjectStatuses.Completed);

        Expect("已完工轉已過保", NextProjectStatus(ProjectStatuses.Completed, ProjectStatuses.WarrantyExpired, false) == ProjectStatuses.WarrantyExpired);
        Expect("已過保轉結案", NextProjectStatus(ProjectStatuses.WarrantyExpired, ProjectStatuses.Closed, false) == ProjectStatuses.Closed);
        Expect("執行中不自動轉換", NextProjectStatus(ProjectStatuses.InProgress, ProjectStatuses.Closed, false) is null);
        Expect("已結案不被背景工作退回", NextProjectStatus(ProjectStatuses.Closed, ProjectStatuses.WarrantyExpired, false) is null);
        Expect("本票改回未取回可退回已過保", NextProjectStatus(ProjectStatuses.Closed, ProjectStatuses.WarrantyExpired, true) == ProjectStatuses.WarrantyExpired);
        Expect("狀態相同不變更", NextProjectStatus(ProjectStatuses.Completed, ProjectStatuses.Completed, false) is null);
    }

    private static void Expect(string name, bool condition)
    {
        if (!condition) throw new InvalidOperationException($"保固書規則驗證失敗（{name}）");
    }
}
