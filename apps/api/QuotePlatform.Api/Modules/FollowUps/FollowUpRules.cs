using QuotePlatform.Api.Infrastructure;

namespace QuotePlatform.Api.Modules.FollowUps;

/// <summary>跟進紀錄的純規則：輸入檢查、台灣日期換算與提醒範圍；不碰資料庫，供 <c>--self-test</c> 驗證。</summary>
public static class FollowUpRules
{
    /// <summary>主旨長度上限。</summary>
    public const int SummaryMaxLength = 200;

    /// <summary>內容長度上限。</summary>
    public const int ContentMaxLength = 4000;

    /// <summary>對象姓名長度上限。</summary>
    public const int ContactNameMaxLength = 100;

    /// <summary>專案列表 <c>followUp</c> 篩選可用的值：pending 待跟進、overdue 已逾期、none 沒有下次聯絡。</summary>
    public static readonly IReadOnlyList<string> FilterValues = ["pending", "overdue", "none"];

    /// <summary>不算「待跟進」的專案狀態：未成案、已結案（日期保留，專案重新啟動後會再出現）。</summary>
    public static readonly IReadOnlyList<string> InactiveProjectStatuses = [ProjectStatuses.Lost, ProjectStatuses.Closed];

    /// <summary>
    /// 檢查跟進紀錄輸入。
    /// </summary>
    /// <param name="input">輸入內容。</param>
    /// <returns>錯誤訊息；通過時為 null。</returns>
    /// <remarks>
    /// 約定日期選填：有日期是待辦（待處理），沒有日期只是單純記錄。
    /// 日期不限制早晚：補記一件已經約過的事時，日期可能已經過去（會直接列為逾期）。
    /// </remarks>
    public static string? Validate(FollowUpInput input)
    {
        if (input.Type is null || !FollowUpTypes.All.Contains(input.Type)) return "請選擇跟進類型。";
        if (string.IsNullOrWhiteSpace(input.Summary)) return "請輸入主旨。";
        if (input.Summary.Trim().Length > SummaryMaxLength) return $"主旨不可超過 {SummaryMaxLength} 字。";
        if (input.Content?.Trim().Length > ContentMaxLength) return $"內容不可超過 {ContentMaxLength} 字。";
        if (input.ContactName?.Trim().Length > ContactNameMaxLength) return $"對象姓名不可超過 {ContactNameMaxLength} 字。";
        return null;
    }

    /// <summary>
    /// 去除前後空白，空字串轉成 null。
    /// </summary>
    /// <param name="value">原始字串。</param>
    /// <returns>整理後的字串或 null。</returns>
    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// 換算台灣日期。
    /// </summary>
    /// <param name="value">時間。</param>
    /// <returns>該時間在台灣的日期。</returns>
    public static DateOnly TaiwanDate(DateTimeOffset value) => DateOnly.FromDateTime(value.ToOffset(BusinessTime.Offset).DateTime);

    /// <summary>供 <c>--self-test</c> 驗證輸入檢查與台灣日期換算。</summary>
    public static void AssertExamples()
    {
        FollowUpInput Valid() => new("call", null, null, "確認規格", null, new DateOnly(2026, 11, 4));

        Check(Validate(Valid()) is null, "合法輸入應通過");
        Check(Validate(Valid() with { NextFollowUpOn = new DateOnly(2020, 1, 1) }) is null, "約定日期不限制早晚");
        Check(Validate(Valid() with { NextFollowUpOn = null }) is null, "沒有約定日期是單純記錄");
        Check(Validate(Valid() with { Type = "fax" }) == "請選擇跟進類型。", "不支援的類型");
        Check(Validate(Valid() with { Type = null }) == "請選擇跟進類型。", "沒有類型");
        Check(Validate(Valid() with { Summary = "  " }) == "請輸入主旨。", "空白主旨");
        Check(Validate(Valid() with { Summary = new string('字', 201) }) == "主旨不可超過 200 字。", "主旨過長");
        Check(Validate(Valid() with { Content = new string('字', 4001) }) == "內容不可超過 4000 字。", "內容過長");
        Check(Validate(Valid() with { ContactName = new string('字', 101) }) == "對象姓名不可超過 100 字。", "姓名過長");

        // UTC 11/3 17:00 是台灣 11/4 01:00。
        Check(TaiwanDate(new DateTimeOffset(2026, 11, 3, 17, 0, 0, TimeSpan.Zero)) == new DateOnly(2026, 11, 4), "台灣日期換算");
        Check(Clean("  ") is null && Clean(" 甲 ") == "甲", "Clean");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException($"FollowUpRules：{message}");
    }
}

/// <summary>跟進紀錄與專案跟進狀態查詢的共用規則。</summary>
public static class FollowUpQueryExtensions
{
    /// <summary>
    /// 「最新一筆」的排序：建立時間新到舊，同時間再比 Id。
    /// </summary>
    /// <param name="rows">跟進紀錄查詢。</param>
    /// <returns>排序後的查詢。</returns>
    /// <remarks>時間軸與專案的「最後跟進時間」都用這個排序，兩者才會一致。</remarks>
    public static IOrderedQueryable<ProjectFollowUp> LatestFirst(this IQueryable<ProjectFollowUp> rows) =>
        rows.OrderByDescending(value => value.CreatedAt).ThenByDescending(value => value.Id);

    /// <summary>
    /// 依約定（行程）日期由晚到早排序：日期越晚越上面，沒有約定日期的排最後；同一天再比時間與記錄時間。
    /// </summary>
    /// <param name="rows">跟進紀錄查詢。</param>
    /// <returns>排序後的查詢。</returns>
    public static IOrderedQueryable<ProjectFollowUp> ScheduleLatestFirst(this IQueryable<ProjectFollowUp> rows) =>
        rows.OrderBy(value => value.NextFollowUpOn == null)
            .ThenByDescending(value => value.NextFollowUpOn)
            .ThenByDescending(value => value.NextFollowUpTime)
            .ThenByDescending(value => value.CreatedAt)
            .ThenByDescending(value => value.Id);

    /// <summary>
    /// 還需要跟進的專案：有下次聯絡日（至少一筆待處理），且專案狀態不是未成案、已結案。
    /// </summary>
    /// <param name="projects">專案查詢。</param>
    /// <returns>篩選後的查詢；與專案列表「待跟進」篩選使用同一條規則，今日待辦與到期通知則逐筆待處理紀錄套用同樣的專案狀態條件。</returns>
    public static IQueryable<Project> WithPendingFollowUp(this IQueryable<Project> projects)
    {
        var inactive = FollowUpRules.InactiveProjectStatuses.ToList();
        return projects.Where(value => value.NextFollowUpOn != null && !inactive.Contains(value.Status));
    }
}
