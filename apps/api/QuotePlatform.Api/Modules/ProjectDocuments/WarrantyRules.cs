using QuotePlatform.Api.Infrastructure;

namespace QuotePlatform.Api.Modules.ProjectDocuments;

/// <summary>
/// 保固書狀態常數（依日期即時計算，不存資料庫）。
/// </summary>
public static class WarrantyStates
{
    /// <summary>尚未開始：今天早於保固開始日。</summary>
    public const string NotStarted = "not_started";

    /// <summary>保固中：已開始且距到期日超過 90 天。</summary>
    public const string Active = "active";

    /// <summary>即將到期：已開始且 90 天內到期。</summary>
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

    /// <summary>會被系統依保固書自動轉換的專案狀態；評估中、未成案、已結案一律不動（已結案只在本票改回未取回時退回）。</summary>
    public static readonly string[] AutoManagedStatuses = [ProjectStatuses.InProgress, ProjectStatuses.Completed, ProjectStatuses.UnderWarranty, ProjectStatuses.WarrantyExpired];

    /// <summary>
    /// 計算單張保固書的狀態。
    /// </summary>
    /// <param name="startDate">保固開始日。</param>
    /// <param name="endDate">保固到期日。</param>
    /// <param name="hasNote">是否附保固本票。</param>
    /// <param name="returnedOn">本票取回日期。</param>
    /// <param name="today">今天（台灣日期）。</param>
    /// <returns><see cref="WarrantyStates"/> 其中之一。</returns>
    public static string StateOf(DateOnly startDate, DateOnly endDate, bool hasNote, DateOnly? returnedOn, DateOnly today)
    {
        if (hasNote && returnedOn is not null) return WarrantyStates.NoteReturned;
        if (endDate < today) return hasNote ? WarrantyStates.NoteOutstanding : WarrantyStates.Expired;
        if (startDate > today) return WarrantyStates.NotStarted;
        return endDate <= today.AddDays(90) ? WarrantyStates.Expiring : WarrantyStates.Active;
    }

    /// <summary>保固剩餘天數；到期後為負數（例如過期 15 天為 -15），到期日當天為 0。</summary>
    /// <param name="endDate">保固到期日。</param>
    /// <param name="today">今天（台灣日期）。</param>
    /// <returns>剩餘天數。</returns>
    public static int RemainingDays(DateOnly endDate, DateOnly today) => endDate.DayNumber - today.DayNumber;

    /// <summary>
    /// 依專案底下所有保固書的狀態，算出專案應有的狀態（多張時取最需要處理的）。
    /// </summary>
    /// <param name="states">各保固書狀態（<see cref="StateOf"/> 的結果）。</param>
    /// <returns>
    /// 全部完成（本票已取回，或沒附本票且已到期）為已結案；有任何一張已到期但本票未取回為已過保；
    /// 有任何一張在保固期內為保固中；沒有保固書或全部尚未開始時為 null（不由保固決定）。
    /// </returns>
    public static string? TargetProjectStatus(IReadOnlyCollection<string> states)
    {
        if (states.Count == 0) return null;
        if (states.All(state => state is WarrantyStates.NoteReturned or WarrantyStates.Expired)) return ProjectStatuses.Closed;
        if (states.Contains(WarrantyStates.NoteOutstanding)) return ProjectStatuses.WarrantyExpired;
        if (states.Any(state => state is WarrantyStates.Active or WarrantyStates.Expiring)) return ProjectStatuses.UnderWarranty;
        return null;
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
        // 已結案通常是人工決定或系統完成閉環；只有使用者把本票改回未取回時，才依保固書退回。
        var reopen = current == ProjectStatuses.Closed && allowReopen;
        if (!AutoManagedStatuses.Contains(current) && !reopen) return null;
        // 保固階段的專案失去保固依據（保固書刪光或改成尚未開始）時退回已完成，避免一直停在保固中或已過保。
        var next = target ?? (reopen || current is ProjectStatuses.UnderWarranty or ProjectStatuses.WarrantyExpired ? ProjectStatuses.Completed : null);
        return next == current ? null : next;
    }

    /// <summary>供 <c>--self-test</c> 驗證保固書狀態與專案自動轉換規則。</summary>
    public static void AssertExamples()
    {
        var today = new DateOnly(2026, 11, 27);
        var started = today.AddDays(-10);
        Expect("保固中", StateOf(started, today.AddDays(200), false, null, today) == WarrantyStates.Active);
        Expect("尚未開始", StateOf(today.AddDays(1), today.AddDays(200), true, null, today) == WarrantyStates.NotStarted);
        Expect("開始日當天即開始", StateOf(today, today.AddDays(200), true, null, today) == WarrantyStates.Active);
        Expect("即將到期", StateOf(started, today.AddDays(90), true, null, today) == WarrantyStates.Expiring);
        Expect("到期日當天仍在保固", StateOf(started, today, true, null, today) == WarrantyStates.Expiring);
        Expect("沒附本票已到期", StateOf(started, today.AddDays(-1), false, null, today) == WarrantyStates.Expired);
        Expect("本票未取回", StateOf(started, today.AddDays(-1), true, null, today) == WarrantyStates.NoteOutstanding);
        Expect("提前取回本票視為完成", StateOf(today.AddDays(5), today.AddDays(100), true, today, today) == WarrantyStates.NoteReturned);
        Expect("沒附本票時取回日不影響", StateOf(started, today.AddDays(-1), false, today, today) == WarrantyStates.Expired);
        Expect("剩餘天數為負", RemainingDays(today.AddDays(-15), today) == -15);

        Expect("沒有保固書不決定", TargetProjectStatus([]) is null);
        Expect("全部尚未開始不決定", TargetProjectStatus([WarrantyStates.NotStarted]) is null);
        Expect("全部完成即結案", TargetProjectStatus([WarrantyStates.NoteReturned, WarrantyStates.Expired]) == ProjectStatuses.Closed);
        Expect("有本票未取回即已過保", TargetProjectStatus([WarrantyStates.NoteOutstanding, WarrantyStates.Active]) == ProjectStatuses.WarrantyExpired);
        Expect("有一張在保固期內即保固中", TargetProjectStatus([WarrantyStates.NoteReturned, WarrantyStates.Active]) == ProjectStatuses.UnderWarranty);
        Expect("即將到期也算保固中", TargetProjectStatus([WarrantyStates.Expiring, WarrantyStates.NotStarted]) == ProjectStatuses.UnderWarranty);

        Expect("執行中到保固開始日轉保固中", NextProjectStatus(ProjectStatuses.InProgress, ProjectStatuses.UnderWarranty, false) == ProjectStatuses.UnderWarranty);
        Expect("已完成轉保固中", NextProjectStatus(ProjectStatuses.Completed, ProjectStatuses.UnderWarranty, false) == ProjectStatuses.UnderWarranty);
        Expect("保固中轉已過保", NextProjectStatus(ProjectStatuses.UnderWarranty, ProjectStatuses.WarrantyExpired, false) == ProjectStatuses.WarrantyExpired);
        Expect("已過保轉結案", NextProjectStatus(ProjectStatuses.WarrantyExpired, ProjectStatuses.Closed, false) == ProjectStatuses.Closed);
        Expect("評估中不自動轉換", NextProjectStatus(ProjectStatuses.Evaluating, ProjectStatuses.UnderWarranty, false) is null);
        Expect("未成案不自動轉換", NextProjectStatus(ProjectStatuses.Lost, ProjectStatuses.Closed, false) is null);
        Expect("執行中保固尚未開始維持原狀", NextProjectStatus(ProjectStatuses.InProgress, null, false) is null);
        Expect("保固書刪光時保固中退回已完成", NextProjectStatus(ProjectStatuses.UnderWarranty, null, false) == ProjectStatuses.Completed);
        Expect("已結案不被背景工作退回", NextProjectStatus(ProjectStatuses.Closed, ProjectStatuses.WarrantyExpired, false) is null);
        Expect("本票改回未取回可退回已過保", NextProjectStatus(ProjectStatuses.Closed, ProjectStatuses.WarrantyExpired, true) == ProjectStatuses.WarrantyExpired);
        Expect("本票改回未取回且仍在保固期內退回保固中", NextProjectStatus(ProjectStatuses.Closed, ProjectStatuses.UnderWarranty, true) == ProjectStatuses.UnderWarranty);
        Expect("狀態相同不變更", NextProjectStatus(ProjectStatuses.UnderWarranty, ProjectStatuses.UnderWarranty, false) is null);
    }

    private static void Expect(string name, bool condition)
    {
        if (!condition) throw new InvalidOperationException($"保固書規則驗證失敗（{name}）");
    }
}
