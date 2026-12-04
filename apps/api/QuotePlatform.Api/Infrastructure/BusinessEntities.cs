namespace QuotePlatform.Api.Infrastructure;

/// <summary>軟刪除的業務主檔；Global Query Filter 會同時排除已刪除資料。</summary>
public interface ISoftDelete
{
    /// <summary>是否已軟刪除。</summary>
    bool IsDeleted { get; set; }

    /// <summary>軟刪除時間戳記；null 表示有效未刪除。</summary>
    DateTimeOffset? DeletedAt { get; set; }
}

/// <summary>客戶（報價對象，由美達特的商家機制轉化）；不登入系統。</summary>
public sealed class Client : ICompanyOwned, ISoftDelete
{
    /// <summary>客戶唯一識別碼。</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>所屬公司識別碼。</summary>
    public Guid CompanyId { get; set; }

    /// <summary>客戶代碼；在公司內不可重複。</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>客戶名稱。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>客戶簡稱。</summary>
    public string? ShortName { get; set; }

    /// <summary>統一編號。</summary>
    public string? TaxId { get; set; }

    /// <summary>集團／分公司關係，指向母公司識別碼，可選。</summary>
    public Guid? ParentClientId { get; set; }

    /// <summary>產業類別。</summary>
    public string? Industry { get; set; }

    /// <summary>代表電話。</summary>
    public string? Phone { get; set; }

    /// <summary>傳真號碼。</summary>
    public string? Fax { get; set; }

    /// <summary>電子郵件信箱。</summary>
    public string? Email { get; set; }

    /// <summary>公司登記地址或通訊地址。</summary>
    public string? Address { get; set; }

    /// <summary>發票抬頭。</summary>
    public string? InvoiceTitle { get; set; }

    /// <summary>發票寄送地址。</summary>
    public string? InvoiceAddress { get; set; }

    /// <summary>付款條件，例如月結 30 天；報價時帶入。</summary>
    public string? PaymentTerms { get; set; }

    /// <summary>業務負責人識別碼；決定非全公司範圍的人能否修改此客戶。</summary>
    public Guid? OwnerUserId { get; set; }

    /// <summary>
    /// 客戶所屬部門識別碼；決定誰看得到這個客戶（本人與部門範圍看自己部門，部門樹範圍含下層部門，全公司範圍全部）。
    /// 建立時預設為建立者的部門，只有全公司範圍的管理者可以移動。
    /// </summary>
    public Guid? DepartmentId { get; set; }

    /// <summary>客戶狀態：active（使用中）／inactive（停用）。</summary>
    public string Status { get; set; } = "active";

    /// <summary>備註說明。</summary>
    public string? Note { get; set; }

    /// <summary>建立者使用者識別碼。</summary>
    public Guid CreatedBy { get; set; }

    /// <summary>建立時間戳記（UTC）。</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>最後更新者使用者識別碼。</summary>
    public Guid? UpdatedBy { get; set; }

    /// <summary>最後更新時間戳記（UTC）。</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>是否已軟刪除。</summary>
    public bool IsDeleted { get; set; }

    /// <summary>軟刪除時間戳記（UTC）。</summary>
    public DateTimeOffset? DeletedAt { get; set; }
}

/// <summary>客戶聯絡人；<see cref="IsPrimary"/> 為報價預設帶入對象。</summary>
public sealed class ClientContact : ICompanyOwned
{
    /// <summary>聯絡人唯一識別碼。</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>所屬公司識別碼。</summary>
    public Guid CompanyId { get; set; }

    /// <summary>所屬客戶識別碼。</summary>
    public Guid ClientId { get; set; }

    /// <summary>聯絡人姓名。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>職稱。</summary>
    public string? Title { get; set; }

    /// <summary>公司聯絡電話／分機。</summary>
    public string? Phone { get; set; }

    /// <summary>行動電話號碼。</summary>
    public string? Mobile { get; set; }

    /// <summary>電子郵件信箱。</summary>
    public string? Email { get; set; }

    /// <summary>是否為主要聯絡人；同一客戶報價時預設帶入主要聯絡人資訊。</summary>
    public bool IsPrimary { get; set; }

    /// <summary>排序順序編號。</summary>
    public int SortOrder { get; set; }

    /// <summary>備註說明。</summary>
    public string? Note { get; set; }

    /// <summary>建立時間戳記（UTC）。</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>最後更新時間戳記（UTC）。</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>專案：報價、訂單、保固、發票都掛在專案底下並繼承其可見性。</summary>
public sealed class Project : ICompanyOwned, ISoftDelete
{
    /// <summary>專案唯一識別碼。</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>所屬公司識別碼。</summary>
    public Guid CompanyId { get; set; }

    /// <summary>專案編號；依取號規則自動編配。</summary>
    public string ProjectNo { get; set; } = string.Empty;

    /// <summary>專案名稱。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>客戶識別碼。</summary>
    public Guid ClientId { get; set; }

    /// <summary>關聯客戶主檔實體。</summary>
    public Client Client { get; set; } = null!;

    /// <summary>承辦／歸屬部門識別碼。</summary>
    public Guid? DepartmentId { get; set; }

    /// <summary>專案負責人使用者識別碼。</summary>
    public Guid OwnerUserId { get; set; }

    /// <summary>專案負責人使用者實體。</summary>
    public User Owner { get; set; } = null!;

    /// <summary>專案狀態；定義於 <see cref="ProjectStatuses"/>。</summary>
    public string Status { get; set; } = ProjectStatuses.Evaluating;

    /// <summary>舊的預計開始日期；工期起點已改由最早有效訂單的下單日決定，此欄位不再由表單寫入，只保留舊資料。</summary>
    public DateOnly? StartDate { get; set; }

    /// <summary>預計完成日（工期的結束日），由專案表單填寫。</summary>
    public DateOnly? EndDate { get; set; }

    /// <summary>預估專案金額。</summary>
    public decimal? ExpectedAmount { get; set; }

    /// <summary>成交未稅金額；由已接受之報價合計回寫。</summary>
    public decimal? ContractAmount { get; set; }

    /// <summary>成交含稅總金額。</summary>
    public decimal? ContractTotal { get; set; }

    /// <summary>計價幣別，預設 TWD。</summary>
    public string Currency { get; set; } = "TWD";

    /// <summary>專案說明或目標描述。</summary>
    public string? Description { get; set; }

    /// <summary>專案成交時間（第一次進入執行中，通常是客戶接受報價）；戰情室成交率以此計算。</summary>
    public DateTimeOffset? WonAt { get; set; }

    /// <summary>專案結案確認時間戳記。</summary>
    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>最新一筆跟進紀錄的建立時間（UTC）；只由 FollowUpService 重算寫入。</summary>
    public DateTimeOffset? LastFollowUpAt { get; set; }

    /// <summary>下次聯絡日（台灣日期）：所有待處理跟進紀錄中最早的約定日期；沒有待處理時為 null。只由 FollowUpService 重算寫入。</summary>
    public DateOnly? NextFollowUpOn { get; set; }

    /// <summary>建立者使用者識別碼。</summary>
    public Guid CreatedBy { get; set; }

    /// <summary>建立時間戳記（UTC）。</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>最後更新者使用者識別碼。</summary>
    public Guid? UpdatedBy { get; set; }

    /// <summary>最後更新時間戳記（UTC）。</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>是否已軟刪除。</summary>
    public bool IsDeleted { get; set; }

    /// <summary>軟刪除時間戳記（UTC）。</summary>
    public DateTimeOffset? DeletedAt { get; set; }

    /// <summary>專案協同參與成員清單。</summary>
    public List<ProjectMember> Members { get; set; } = [];
}

/// <summary>專案成員；viewer 只能讀，即使角色有修改權限。</summary>
public sealed class ProjectMember : ICompanyOwned
{
    /// <summary>所屬專案識別碼。</summary>
    public Guid ProjectId { get; set; }

    /// <summary>成員使用者識別碼。</summary>
    public Guid UserId { get; set; }

    /// <summary>成員使用者實體。</summary>
    public User User { get; set; } = null!;

    /// <summary>所屬公司識別碼。</summary>
    public Guid CompanyId { get; set; }

    /// <summary>專案角色（manager／member／viewer）；定義於 <see cref="ProjectRoles"/>。</summary>
    public string ProjectRole { get; set; } = ProjectRoles.Member;

    /// <summary>加入操作者使用者識別碼。</summary>
    public Guid AddedBy { get; set; }

    /// <summary>加入時間戳記（UTC）。</summary>
    public DateTimeOffset AddedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>專案狀態異動紀錄。</summary>
public sealed class ProjectStatusHistory : ICompanyOwned
{
    /// <summary>紀錄唯一識別碼。</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>所屬公司識別碼。</summary>
    public Guid CompanyId { get; set; }

    /// <summary>所屬專案識別碼。</summary>
    public Guid ProjectId { get; set; }

    /// <summary>變更前狀態；null 表示初始建立。</summary>
    public string? FromStatus { get; set; }

    /// <summary>變更後新狀態。</summary>
    public string ToStatus { get; set; } = string.Empty;

    /// <summary>狀態異動原因說明。</summary>
    public string? Reason { get; set; }

    /// <summary>變更操作者使用者識別碼。</summary>
    public Guid ChangedBy { get; set; }

    /// <summary>變更時間戳記（UTC）。</summary>
    public DateTimeOffset ChangedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>單號序號；以 (CompanyId, DocType, Period) 為主鍵，由 <see cref="NumberSequenceService"/> 原子遞增。</summary>
public sealed class NumberSequence : ICompanyOwned
{
    /// <summary>所屬公司識別碼。</summary>
    public Guid CompanyId { get; set; }

    /// <summary>單據類型識別碼（如 quote、project、order、shipment、invoice）。</summary>
    public string DocType { get; set; } = string.Empty;

    /// <summary>序號週期字串（例如西元年 yyyy 或年月 yyyyMM）。</summary>
    public string Period { get; set; } = string.Empty;

    /// <summary>單號前綴代碼。</summary>
    public string Prefix { get; set; } = string.Empty;

    /// <summary>當前最大流水序號值。</summary>
    public long CurrentValue { get; set; }

    /// <summary>最後更新取號時間戳記（UTC）。</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// 專案狀態（7 種，可隨時手動變更）。
/// 系統自動轉換：客戶接受報價 → 執行中；未成案又開始報價 → 評估中；保固書依日期與本票推進保固中／已過保／已結案（見 WarrantyProjectSync）。
/// 舊資料的草稿、報價中、得標、已取消已由 migration 轉換；只會留在狀態紀錄裡，前端保留它們的顯示名稱。
/// </summary>
public static class ProjectStatuses
{
    /// <summary>評估中：新增專案的預設狀態，含報價往來階段。</summary>
    public const string Evaluating = "evaluating";

    /// <summary>未成案：客戶婉拒、未得標或專案放棄；必填原因。之後又開始報價會自動回到評估中。</summary>
    public const string Lost = "lost";

    /// <summary>執行中：客戶接受報價後進行採購、備料、出貨等履約作業。</summary>
    public const string InProgress = "in_progress";

    /// <summary>已完成：交付驗收完成。</summary>
    public const string Completed = "completed";

    /// <summary>保固中：有保固書且已到保固開始日；由系統依保固書自動設定。</summary>
    public const string UnderWarranty = "under_warranty";

    /// <summary>已過保：保固已到期但保固本票尚未取回；由系統依保固書自動設定。</summary>
    public const string WarrantyExpired = "warranty_expired";

    /// <summary>已結案：保固書全部完成（本票已取回或沒附本票且已到期）時由系統自動結案，或由具結案權限者手動結案。</summary>
    public const string Closed = "closed";

    /// <summary>所有專案狀態，順序即畫面顯示順序。</summary>
    public static readonly string[] All = [Evaluating, Lost, InProgress, Completed, UnderWarranty, WarrantyExpired, Closed];

    /// <summary>
    /// 手動變更：7 種狀態之間可任意切換，只是不能改成目前同一個狀態。
    /// 改成已結案另需 <c>projects:close</c>（由服務檢查）。
    /// </summary>
    /// <param name="from">目前狀態。</param>
    /// <param name="to">目標狀態。</param>
    /// <returns>目標是有效狀態且不同於目前狀態時為 true。</returns>
    public static bool CanTransition(string from, string to) => from != to && All.Contains(to);
}

/// <summary>專案成員的角色權限層級。</summary>
public static class ProjectRoles
{
    /// <summary>專案主管／負責經理，擁有專案完整維護權限。</summary>
    public const string Manager = "manager";

    /// <summary>專案一般成員，可參與專案內容與單據協作。</summary>
    public const string Member = "member";

    /// <summary>專案檢視者，僅有唯讀權限不可修改任何專案單據。</summary>
    public const string Viewer = "viewer";

    /// <summary>所有專案角色清單。</summary>
    public static readonly string[] All = [Manager, Member, Viewer];
}

/// <summary>業務日期以台灣時間（UTC+8）切日；搜尋「建立日期」等 UTC 時間欄位時用來換算區間。</summary>
public static class BusinessTime
{
    /// <summary>台灣時區偏移量（UTC+8）。</summary>
    public static readonly TimeSpan Offset = TimeSpan.FromHours(8);

    /// <summary>
    /// 計算指定業務日期的開始時間戳記（對應台灣時間當日 00:00:00）。
    /// </summary>
    /// <param name="date">業務日期。</param>
    /// <returns>包含時區偏移的日期時間物件。</returns>
    public static DateTimeOffset StartOfDay(DateOnly date) => new(date.ToDateTime(TimeOnly.MinValue), Offset);

    /// <summary>
    /// 取得目前的台灣業務日期。
    /// </summary>
    public static DateOnly Today => DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(Offset).DateTime);
}
