namespace QuotePlatform.Api.Modules.Projects;

/// <summary>專案列表的客戶摘要。</summary>
/// <param name="Id">客戶識別碼。</param>
/// <param name="Code">客戶代碼。</param>
/// <param name="Name">客戶名稱。</param>
public sealed record ProjectListClient(Guid Id, string Code, string Name);

/// <summary>專案列表的負責業務摘要。</summary>
/// <param name="Id">使用者識別碼。</param>
/// <param name="DisplayName">顯示名稱。</param>
public sealed record ProjectListOwner(Guid Id, string DisplayName);

/// <summary>
/// <c>GET /api/projects</c> 列表中的單筆專案。欄位只增不減，既有欄位的名稱、型別與語意不可變動。
/// </summary>
public sealed record ProjectListItem
{
    /// <summary>專案識別碼。</summary>
    public Guid Id { get; init; }

    /// <summary>專案編號。</summary>
    public string ProjectNo { get; init; } = string.Empty;

    /// <summary>專案名稱。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>專案狀態代碼。</summary>
    public string Status { get; init; } = string.Empty;

    /// <summary>所屬客戶。</summary>
    public ProjectListClient Client { get; init; } = null!;

    /// <summary>所屬部門識別碼。</summary>
    public Guid? DepartmentId { get; init; }

    /// <summary>所屬部門名稱。</summary>
    public string? DepartmentName { get; init; }

    /// <summary>負責業務。</summary>
    public ProjectListOwner Owner { get; init; } = null!;

    /// <summary>預計開始日期（專案表單填寫的計畫值，不是實際下單日）。</summary>
    public DateOnly? StartDate { get; init; }

    /// <summary>預計完工或截止日期。</summary>
    public DateOnly? EndDate { get; init; }

    /// <summary>
    /// 下單日：有效（未取消）訂單中最早的下單日期，與專案明細 overview 的 <c>schedule.orderDate</c> 同口徑。
    /// 沒有有效訂單或沒有 orders:read 權限時為 null。
    /// </summary>
    public DateOnly? OrderDate { get; init; }

    /// <summary>
    /// 實際完成日（台灣日期）：專案目前處於已完成、保固中、已過保或已結案時，最後一次進入「已完成」的日期，
    /// 與專案明細 overview 的 <c>schedule.completedOn</c> 同口徑；從未完成或已重開回執行中時為 null。
    /// </summary>
    public DateOnly? CompletedOn { get; init; }

    /// <summary>預估商機金額（未稅）。</summary>
    public decimal? ExpectedAmount { get; init; }

    /// <summary>契約未稅金額。</summary>
    public decimal? ContractAmount { get; init; }

    /// <summary>契約總金額（含稅）。</summary>
    public decimal? ContractTotal { get; init; }

    /// <summary>
    /// 訂單合計（未稅）：未取消訂單的 <c>Amount</c> 加總，與專案明細 overview 的 <c>amounts.orderAmount</c> 同口徑。
    /// 和成交金額（已接受報價合計）不同：報價接受但還沒開訂單、訂單被取消時兩者會有差距。沒有有效訂單或沒有 orders:read 時為 null。
    /// </summary>
    public decimal? OrderAmount { get; init; }

    /// <summary>訂單合計（含稅）：未取消訂單的 <c>Total</c> 加總；沒有有效訂單或沒有 orders:read 時為 null。</summary>
    public decimal? OrderTotal { get; init; }

    /// <summary>幣別。</summary>
    public string Currency { get; init; } = "TWD";

    /// <summary>建立時間。</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>專案成員數。</summary>
    public int MemberCount { get; init; }

    /// <summary>最新一筆跟進紀錄的記錄時間；沒有 followups:read 時為 null。</summary>
    public DateTimeOffset? LastFollowUpAt { get; init; }

    /// <summary>下次聯絡日；沒有排定或沒有 followups:read 時為 null。</summary>
    public DateOnly? NextFollowUpOn { get; init; }
}
