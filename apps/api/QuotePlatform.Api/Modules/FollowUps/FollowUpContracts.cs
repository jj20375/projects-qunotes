namespace QuotePlatform.Api.Modules.FollowUps;

/// <summary>新增或修改跟進紀錄的輸入。</summary>
/// <param name="Type">類型（call、visit、meeting、email、message、other）。</param>
/// <param name="ContactId">對象聯絡人；必須屬於專案的客戶，選了就以聯絡人姓名為準。</param>
/// <param name="ContactName">對象姓名；沒有選聯絡人時使用（100 字內）。</param>
/// <param name="Summary">主旨（必填，200 字內）：寫約好要做的事。</param>
/// <param name="Content">內容（4000 字內）：談話重點、細節。</param>
/// <param name="NextFollowUpOn">約定日期（台灣日期），選填；有日期就是待辦（待處理，到期提醒），沒有就只是單純記錄。不限制早晚，已過去的日期會直接列為逾期。</param>
/// <param name="CompleteIds">新增時順便標為已完成的同專案待處理紀錄；修改時忽略。</param>
/// <param name="NextFollowUpTime">約定時間（台灣時間，HH:mm），選填；沒有約定日期時忽略，秒數一律捨去。</param>
public sealed record FollowUpInput(string? Type, Guid? ContactId, string? ContactName, string? Summary, string? Content, DateOnly? NextFollowUpOn, Guid[]? CompleteIds = null, TimeOnly? NextFollowUpTime = null);

/// <summary>跨專案跟進紀錄總表的查詢條件；範圍一律限於目前使用者看得到的專案。</summary>
/// <param name="Keyword">關鍵字（主旨、內容、對象姓名、專案編號、專案名稱、客戶名稱）。</param>
/// <param name="Type">類型。</param>
/// <param name="Status">處理狀態：pending 待處理、done 已完成。</param>
/// <param name="CreatedBy">撰寫人使用者識別碼。</param>
/// <param name="DepartmentId">專案所屬部門（含下層部門）。</param>
/// <param name="ProjectId">指定專案。</param>
/// <param name="From">記錄日期起（台灣日期，含當天）。</param>
/// <param name="To">記錄日期迄（台灣日期，含當天）。</param>
/// <param name="Page">頁碼（預設 1）。</param>
/// <param name="PageSize">每頁筆數（預設 20，最多 200）。</param>
/// <param name="Sort">排序欄位：createdAt（預設，記錄時間）或 nextFollowUpOn（約定日期，沒有約定日期的排最後）。</param>
/// <param name="Desc">是否降冪（預設 true）。</param>
public sealed record FollowUpSearchQuery(string? Keyword, string? Type, string? Status, Guid? CreatedBy, Guid? DepartmentId, Guid? ProjectId, DateOnly? From, DateOnly? To, int? Page, int? PageSize, string? Sort, bool? Desc);

/// <summary>今日待辦的查詢條件。</summary>
/// <param name="Range">區間：overdue 已逾期（預設）、today 今天、upcoming 明天起 7 天內。</param>
/// <param name="Mine">是否只看自己的（自己負責的專案，或自己寫的待辦）；預設 true。</param>
/// <param name="Page">頁碼（預設 1）。</param>
/// <param name="PageSize">每頁筆數（預設 10，最多 100）。</param>
public sealed record FollowUpTodoQuery(string? Range, bool? Mine, int? Page, int? PageSize);

/// <summary>專案目前的跟進狀態；每次寫入後回傳，畫面據此更新。</summary>
/// <param name="LastFollowUpAt">最新一筆的記錄時間；沒有紀錄時為 null。</param>
/// <param name="NextFollowUpOn">下次聯絡日（所有待處理紀錄中最早的約定日期）；沒有待處理時為 null。</param>
/// <param name="NextAction">要做的事：最早那筆待處理紀錄的主旨；沒有待處理時為 null。</param>
/// <param name="PendingCount">待處理紀錄的筆數。</param>
public sealed record FollowUpProjectState(DateTimeOffset? LastFollowUpAt, DateOnly? NextFollowUpOn, string? NextAction, int PendingCount);

/// <summary>人員摘要（撰寫人、修改人）。</summary>
/// <param name="Id">使用者識別碼。</param>
/// <param name="DisplayName">顯示名稱。</param>
public sealed record FollowUpUser(Guid Id, string? DisplayName);

/// <summary>一筆跟進紀錄的回傳內容。</summary>
/// <param name="Id">跟進紀錄識別碼。</param>
/// <param name="ProjectId">所屬專案識別碼。</param>
/// <param name="Type">類型。</param>
/// <param name="ContactId">對象聯絡人識別碼。</param>
/// <param name="ContactName">對象姓名。</param>
/// <param name="Summary">主旨。</param>
/// <param name="Content">內容。</param>
/// <param name="NextFollowUpOn">約定日期。</param>
/// <param name="NextFollowUpTime">約定時間（時分）；沒有指定時間時為 null。</param>
/// <param name="Status">處理狀態：pending 待處理、done 已完成；沒有約定日期的單純記錄固定為 done。</param>
/// <param name="CompletedAt">標示完成的時間；沒有時為 null。</param>
/// <param name="CompletedBy">標示完成的人；沒有時為 null。</param>
/// <param name="CreatedBy">撰寫人。</param>
/// <param name="CreatedAt">建立時間（記錄時間）。</param>
/// <param name="UpdatedBy">最後修改人；沒有修改過為 null。</param>
/// <param name="UpdatedAt">最後更新時間。</param>
public sealed record FollowUpItem(
    Guid Id,
    Guid ProjectId,
    string Type,
    Guid? ContactId,
    string? ContactName,
    string Summary,
    string? Content,
    DateOnly? NextFollowUpOn,
    TimeOnly? NextFollowUpTime,
    string Status,
    DateTimeOffset? CompletedAt,
    FollowUpUser? CompletedBy,
    FollowUpUser CreatedBy,
    DateTimeOffset CreatedAt,
    FollowUpUser? UpdatedBy,
    DateTimeOffset UpdatedAt);
