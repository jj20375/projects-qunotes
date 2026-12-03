namespace QuotePlatform.Api.Infrastructure;

/// <summary>
/// 年度／季度業績目標（依公司、會計年度、衡量口徑與層級唯一）。
/// 全公司層級的 <see cref="TargetId"/> 固定為 <see cref="Guid.Empty"/>，避免 MariaDB 唯一索引忽略 NULL 值。
/// </summary>
public sealed class SalesTarget : ICompanyOwned
{
    /// <summary>目標紀錄唯一識別碼。</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>所屬公司識別碼。</summary>
    public Guid CompanyId { get; set; }

    /// <summary>會計年度（以起始月所在的西元年命名，例如 2026）。</summary>
    public int FiscalYear { get; set; }

    /// <summary>衡量口徑：<c>shipped</c>（出貨，業績認列的預設口徑）、<c>accepted</c>（報價接受）、<c>orders</c>（接單）、<c>invoiced</c>（開票）。</summary>
    public string Metric { get; set; } = "accepted";

    /// <summary>目標層級：<c>company</c>（全公司）、<c>department</c>（部門）、<c>user</c>（業務個人）。</summary>
    public string ScopeType { get; set; } = "company";

    /// <summary>目標對象識別碼：全公司為 <see cref="Guid.Empty"/>，部門為 DepartmentId，業務個人為 UserId。</summary>
    public Guid TargetId { get; set; } = Guid.Empty;

    /// <summary>第 1 季目標金額（未稅）。</summary>
    public decimal Q1 { get; set; }

    /// <summary>第 2 季目標金額（未稅）。</summary>
    public decimal Q2 { get; set; }

    /// <summary>第 3 季目標金額（未稅）。</summary>
    public decimal Q3 { get; set; }

    /// <summary>第 4 季目標金額（未稅）。</summary>
    public decimal Q4 { get; set; }

    /// <summary>最後修改者使用者識別碼。</summary>
    public Guid? UpdatedBy { get; set; }

    /// <summary>最後更新時間戳記（UTC）。</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
