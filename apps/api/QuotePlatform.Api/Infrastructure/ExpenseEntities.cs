namespace QuotePlatform.Api.Infrastructure;

/// <summary>
/// 專案實際成本／費用支出紀錄（供專案實際損益比對預估毛利使用）。
/// 實作 <see cref="ICompanyOwned"/> 與 <see cref="ISoftDelete"/>，自動受公司隔離與軟刪除過濾保護。
/// </summary>
public sealed class ProjectExpense : ICompanyOwned, ISoftDelete
{
    /// <summary>支出紀錄唯一識別碼。</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>所屬公司識別碼。</summary>
    public Guid CompanyId { get; set; }

    /// <summary>所屬專案識別碼。</summary>
    public Guid ProjectId { get; set; }

    /// <summary>支出類別：<c>material</c>（材料採購）、<c>subcontract</c>（外包施工）、<c>travel</c>（差旅交通）、<c>other</c>（其他成本）。</summary>
    public string Category { get; set; } = "material";

    /// <summary>支出發生日期（台灣業務日期）。</summary>
    public DateOnly ExpenseDate { get; set; }

    /// <summary>廠商或收款對象名稱（選填）。</summary>
    public string? VendorName { get; set; }

    /// <summary>支出項目摘要說明。</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>未稅支出金額。</summary>
    public decimal Amount { get; set; }

    /// <summary>進項稅額。</summary>
    public decimal TaxAmount { get; set; }

    /// <summary>含稅支出合計（由後端依未稅金額＋稅額計算）。</summary>
    public decimal TotalAmount { get; set; }

    /// <summary>進項發票或憑證編號（選填）。</summary>
    public string? InvoiceNo { get; set; }

    /// <summary>備註說明（選填）。</summary>
    public string? Note { get; set; }

    /// <summary>是否已軟刪除。</summary>
    public bool IsDeleted { get; set; }

    /// <summary>軟刪除時間戳記（UTC）。</summary>
    public DateTimeOffset? DeletedAt { get; set; }

    /// <summary>建立者使用者識別碼。</summary>
    public Guid CreatedBy { get; set; }

    /// <summary>建立時間戳記（UTC）。</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>最後修改者使用者識別碼。</summary>
    public Guid? UpdatedBy { get; set; }

    /// <summary>最後更新時間戳記（UTC）。</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
