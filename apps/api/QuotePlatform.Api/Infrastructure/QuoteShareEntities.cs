namespace QuotePlatform.Api.Infrastructure;

/// <summary>
/// 報價單客戶免登入檢視與線上簽回分享連結。
/// 資料庫只存 <see cref="TokenHash"/>（SHA-256 雜湊）與加鹽的 <see cref="PinHash"/>，不保存原始明文權杖與驗證碼。
/// </summary>
public sealed class QuoteShareLink : ICompanyOwned
{
    /// <summary>分享連結唯一識別碼。</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>所屬公司識別碼。</summary>
    public Guid CompanyId { get; set; }

    /// <summary>對應報價單識別碼。</summary>
    public Guid QuoteId { get; set; }

    /// <summary>分享權杖 SHA-256 雜湊值（64 碼小寫十六進位，唯一索引）。</summary>
    public string TokenHash { get; set; } = string.Empty;

    /// <summary>分享權杖前 8 碼（供內部人員辨識不同連結，不可還原原權杖）。</summary>
    public string TokenPrefix { get; set; } = string.Empty;

    /// <summary>選填存取驗證碼之加鹽雜湊（格式 <c>saltBase64:hashBase64</c>）；null 表示免驗證碼。</summary>
    public string? PinHash { get; set; }

    /// <summary>是否允許客戶於此連結執行線上簽回或婉拒。</summary>
    public bool AllowRespond { get; set; } = true;

    /// <summary>連結到期時間戳記（UTC）。</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>手動撤銷時間戳記（UTC）；非 null 即立即失效。</summary>
    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>客戶開啟檢視總次數。</summary>
    public int ViewCount { get; set; }

    /// <summary>客戶首次開啟檢視時間戳記（UTC）。</summary>
    public DateTimeOffset? FirstViewedAt { get; set; }

    /// <summary>客戶最後開啟檢視時間戳記（UTC）。</summary>
    public DateTimeOffset? LastViewedAt { get; set; }

    /// <summary>最後開啟檢視之來源 IP 位址。</summary>
    public string? LastViewedIp { get; set; }

    /// <summary>客戶線上回覆結果：<c>accepted</c>（接受簽回）／<c>rejected</c>（婉拒）；尚未回覆為 null。</summary>
    public string? RespondedAction { get; set; }

    /// <summary>客戶線上回覆時間戳記（UTC）。</summary>
    public DateTimeOffset? RespondedAt { get; set; }

    /// <summary>客戶簽核人姓名。</summary>
    public string? ResponderName { get; set; }

    /// <summary>客戶簽核人職稱或部門。</summary>
    public string? ResponderTitle { get; set; }

    /// <summary>客戶簽回備註或婉拒原因。</summary>
    public string? ResponderNote { get; set; }

    /// <summary>客戶線上簽核之來源 IP 位址。</summary>
    public string? ResponderIp { get; set; }

    /// <summary>客戶手寫簽名 PNG Data URL（選填，受格式與大小上限校驗）。</summary>
    public string? SignatureDataUrl { get; set; }

    /// <summary>建立連結之內部使用者識別碼。</summary>
    public Guid CreatedBy { get; set; }

    /// <summary>連結建立時間戳記（UTC）。</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
