namespace QuotePlatform.Api.Infrastructure;

/// <summary>專案跟進紀錄：與客戶約定的一件事（電話、拜訪、會議等）；主旨寫要做的事，可附約定日期。</summary>
/// <remarks>
/// 可見範圍完全繼承所屬專案。紀錄只有一個由使用者決定的時間點：約定日期（<see cref="NextFollowUpOn"/>）。
/// 有約定日期的紀錄是「待辦」，有狀態：待處理（<see cref="FollowUpStatuses.Pending"/>）到完成為止都會提醒，
/// 一個專案可以同時有多筆待處理；沒有約定日期的紀錄只是單純記錄，狀態固定為已完成、不會提醒。
/// 專案的 <see cref="Project.LastFollowUpAt"/>、<see cref="Project.NextFollowUpOn"/>
/// 由 FollowUpService 依紀錄重算（最新建立時間、最早的待處理約定日期），其他程式不得直接寫入。
/// </remarks>
public sealed class ProjectFollowUp : ICompanyOwned, ISoftDelete
{
    /// <summary>跟進紀錄唯一識別碼。</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>所屬公司識別碼。</summary>
    public Guid CompanyId { get; set; }

    /// <summary>所屬專案識別碼。</summary>
    public Guid ProjectId { get; set; }

    /// <summary>類型（參考 <see cref="FollowUpTypes"/>）。</summary>
    public string Type { get; set; } = FollowUpTypes.Call;

    /// <summary>對象聯絡人；必須屬於專案的客戶，聯絡人刪除時設為 null。</summary>
    public Guid? ContactId { get; set; }

    /// <summary>對象姓名快照；選了聯絡人時為聯絡人姓名。</summary>
    public string? ContactName { get; set; }

    /// <summary>主旨。</summary>
    public string Summary { get; set; } = string.Empty;

    /// <summary>內容。</summary>
    public string? Content { get; set; }

    /// <summary>約定日期（台灣日期）：與客戶約好要做主旨這件事的日期；沒有日期的紀錄只是單純記錄。</summary>
    public DateOnly? NextFollowUpOn { get; set; }

    /// <summary>約定時間（台灣時間，精確到分）；選填，只在有約定日期時才有值。到期提醒仍以日期判斷。</summary>
    public TimeOnly? NextFollowUpTime { get; set; }

    /// <summary>處理狀態（參考 <see cref="FollowUpStatuses"/>）；沒有約定日期時固定為已完成。</summary>
    public string Status { get; set; } = FollowUpStatuses.Done;

    /// <summary>標示完成的時間（UTC）；待處理、單純記錄、或舊資料被後來的紀錄取代而轉成已完成時可能為 null。</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>標示完成的使用者識別碼。</summary>
    public Guid? CompletedBy { get; set; }

    /// <summary>撰寫者使用者識別碼。</summary>
    public Guid CreatedBy { get; set; }

    /// <summary>建立時間戳記（UTC）；也是「最新一筆」的排序依據。</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>最後修改者使用者識別碼；沒有修改過為 null。</summary>
    public Guid? UpdatedBy { get; set; }

    /// <summary>最後更新時間戳記（UTC）。</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>是否已軟刪除。</summary>
    public bool IsDeleted { get; set; }

    /// <summary>軟刪除時間戳記（UTC）。</summary>
    public DateTimeOffset? DeletedAt { get; set; }
}

/// <summary>跟進紀錄的處理狀態代碼。</summary>
public static class FollowUpStatuses
{
    /// <summary>待處理：有約定日期、還沒做；到期後會提醒。</summary>
    public const string Pending = "pending";

    /// <summary>已完成：已處理，或單純記錄（沒有約定日期）；不提醒。</summary>
    public const string Done = "done";

    /// <summary>所有合法狀態。</summary>
    public static readonly IReadOnlyList<string> All = [Pending, Done];
}

/// <summary>跟進紀錄類型代碼。</summary>
public static class FollowUpTypes
{
    /// <summary>電話。</summary>
    public const string Call = "call";

    /// <summary>拜訪客戶。</summary>
    public const string Visit = "visit";

    /// <summary>會議（含視訊會議）。</summary>
    public const string Meeting = "meeting";

    /// <summary>Email。</summary>
    public const string Email = "email";

    /// <summary>即時訊息（LINE 等）。</summary>
    public const string Message = "message";

    /// <summary>其他。</summary>
    public const string Other = "other";

    /// <summary>全部類型，順序即畫面上的按鈕順序。</summary>
    public static readonly IReadOnlyList<string> All = [Call, Visit, Meeting, Email, Message, Other];
}
