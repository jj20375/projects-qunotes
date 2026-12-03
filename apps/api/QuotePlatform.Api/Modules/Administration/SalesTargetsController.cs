using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QuotePlatform.Api.Infrastructure;
using QuotePlatform.Api.Modules.Common;
using QuotePlatform.Api.Modules.Dashboard;

namespace QuotePlatform.Api.Modules.Administration;

/// <summary>單筆業績目標輸入（對應全公司、單一部門或單一業務的四季未稅目標）。</summary>
/// <param name="ScopeType">目標層級：<c>company</c>、<c>department</c>、<c>user</c>。</param>
/// <param name="TargetId">目標對象識別碼；<c>company</c> 時傳 null 或 <see cref="Guid.Empty"/>。</param>
/// <param name="Q1">第 1 季目標金額（>= 0）。</param>
/// <param name="Q2">第 2 季目標金額（>= 0）。</param>
/// <param name="Q3">第 3 季目標金額（>= 0）。</param>
/// <param name="Q4">第 4 季目標金額（>= 0）。</param>
public sealed record SalesTargetRowInput(string ScopeType, Guid? TargetId, decimal Q1, decimal Q2, decimal Q3, decimal Q4);

/// <summary>批次更新年度／口徑業績目標之請求契約。</summary>
/// <param name="FiscalYear">會計年度（例如 2026）。</param>
/// <param name="Metric">衡量口徑：<c>shipped</c>（預設）、<c>accepted</c>、<c>orders</c>、<c>invoiced</c>。</param>
/// <param name="Items">要儲存的各層級目標清單；四季皆為 0 的列會從資料表清除。</param>
public sealed record SaveSalesTargetsRequest(int FiscalYear, string? Metric, IReadOnlyList<SalesTargetRowInput>? Items);

/// <summary>
/// 公司／部門／個人業務年度與季度業績目標設定控制器（需 company.settings 權限）。
/// </summary>
/// <param name="db">資料庫上下文。</param>
/// <param name="audit">稽核紀錄服務。</param>
[Route("api/admin/sales-targets")]
public sealed class SalesTargetsController(QuoteDbContext db, AuditService audit) : ScopedControllerBase
{
    private static readonly string[] ScopeTypes = ["company", "department", "user"];

    /// <summary>
    /// 取得指定會計年度與口徑的全公司、各啟用部門與各啟用成員之業績目標表。
    /// </summary>
    /// <param name="year">會計年度；未傳時使用目前會計年度。</param>
    /// <param name="metric">衡量口徑；預設 <c>shipped</c>（出貨）。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>包含全公司、部門與業務目標列之設定物件。</returns>
    [HttpGet]
    public async Task<ActionResult> Get([FromQuery] int? year, [FromQuery] string? metric, CancellationToken cancellationToken)
    {
        if (!TryCompany("company.settings", "read", out _)) return Forbidden();
        var resolvedMetric = metric ?? DashboardService.DefaultMetric;
        if (!DashboardService.Metrics.Contains(resolvedMetric)) return BadRequest(new { message = DashboardService.MetricError });

        var startMonth = await db.CompanySettings.AsNoTracking().Select(value => (int?)value.FiscalYearStartMonth).SingleOrDefaultAsync(cancellationToken) ?? 1;
        var today = BusinessTime.Today;
        var currentFiscalYear = today.Month >= startMonth ? today.Year : today.Year - 1;
        var fiscalYear = year ?? currentFiscalYear;
        if (fiscalYear < 2000 || fiscalYear > today.Year + 5) return BadRequest(new { message = "年度不正確。" });

        var existing = await db.SalesTargets.AsNoTracking()
            .Where(value => value.FiscalYear == fiscalYear && value.Metric == resolvedMetric)
            .ToListAsync(cancellationToken);
        var byKey = existing.ToDictionary(value => (value.ScopeType, value.TargetId));

        var departments = await db.Departments.AsNoTracking()
            .Where(value => value.IsActive)
            .OrderBy(value => value.SortOrder).ThenBy(value => value.Name)
            .Select(value => new { value.Id, value.ParentId, value.Name })
            .ToListAsync(cancellationToken);
        var deptNames = departments.ToDictionary(value => value.Id, value => value.Name);

        var members = await db.CompanyMemberships.AsNoTracking()
            .Where(value => value.IsActive && value.User.Status == "active")
            .OrderBy(value => value.User.DisplayName)
            .Select(value => new { value.UserId, value.User.DisplayName, value.User.Account, value.DepartmentId })
            .ToListAsync(cancellationToken);

        static object Quarters(SalesTarget? row)
        {
            var q1 = row?.Q1 ?? 0m;
            var q2 = row?.Q2 ?? 0m;
            var q3 = row?.Q3 ?? 0m;
            var q4 = row?.Q4 ?? 0m;
            return new { q1, q2, q3, q4, annual = q1 + q2 + q3 + q4 };
        }

        byKey.TryGetValue(("company", Guid.Empty), out var companyRow);
        return Ok(new
        {
            fiscalYear,
            fiscalYearStartMonth = startMonth,
            metric = resolvedMetric,
            company = Quarters(companyRow),
            departments = departments.Select(dept =>
            {
                byKey.TryGetValue(("department", dept.Id), out var row);
                var q1 = row?.Q1 ?? 0m;
                var q2 = row?.Q2 ?? 0m;
                var q3 = row?.Q3 ?? 0m;
                var q4 = row?.Q4 ?? 0m;
                return new { targetId = dept.Id, dept.ParentId, name = dept.Name, q1, q2, q3, q4, annual = q1 + q2 + q3 + q4 };
            }),
            users = members.Select(member =>
            {
                byKey.TryGetValue(("user", member.UserId), out var row);
                var q1 = row?.Q1 ?? 0m;
                var q2 = row?.Q2 ?? 0m;
                var q3 = row?.Q3 ?? 0m;
                var q4 = row?.Q4 ?? 0m;
                return new
                {
                    targetId = member.UserId,
                    name = member.DisplayName,
                    account = member.Account,
                    departmentName = member.DepartmentId is Guid deptId ? deptNames.GetValueOrDefault(deptId) : null,
                    q1,
                    q2,
                    q3,
                    q4,
                    annual = q1 + q2 + q3 + q4,
                };
            }),
        });
    }

    /// <summary>
    /// 批次儲存指定會計年度與口徑的業績目標（全公司／部門／個人）；四季皆為 0 之列會清除。
    /// </summary>
    /// <param name="request">業績目標批次請求。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>成功回傳 204 NoContent；資料不合法回 400。</returns>
    [HttpPut]
    public async Task<ActionResult> Save(SaveSalesTargetsRequest request, CancellationToken cancellationToken)
    {
        if (!TryCompany("company.settings", "update", out var scope)) return Forbidden();
        var metric = request.Metric ?? DashboardService.DefaultMetric;
        if (!DashboardService.Metrics.Contains(metric)) return BadRequest(new { message = DashboardService.MetricError });
        var today = BusinessTime.Today;
        if (request.FiscalYear < 2000 || request.FiscalYear > today.Year + 5) return BadRequest(new { message = "年度不正確。" });
        if (request.Items is null) return BadRequest(new { message = "請提供業績目標清單。" });

        var validDepartments = await db.Departments.AsNoTracking().Select(value => value.Id).ToHashSetAsync(cancellationToken);
        var validUsers = await db.CompanyMemberships.AsNoTracking().Select(value => value.UserId).ToHashSetAsync(cancellationToken);

        var normalized = new Dictionary<(string ScopeType, Guid TargetId), (decimal Q1, decimal Q2, decimal Q3, decimal Q4)>();
        foreach (var item in request.Items)
        {
            if (!ScopeTypes.Contains(item.ScopeType)) return BadRequest(new { message = "目標層級不正確。" });
            if (item.Q1 < 0 || item.Q2 < 0 || item.Q3 < 0 || item.Q4 < 0) return BadRequest(new { message = "季度目標金額不可小於 0。" });
            var targetId = item.ScopeType == "company" ? Guid.Empty : item.TargetId ?? Guid.Empty;
            if (item.ScopeType == "department" && !validDepartments.Contains(targetId)) return BadRequest(new { message = "包含不屬於本公司的部門。" });
            if (item.ScopeType == "user" && !validUsers.Contains(targetId)) return BadRequest(new { message = "包含不屬於本公司的成員。" });

            normalized[(item.ScopeType, targetId)] = (
                Math.Round(item.Q1, 2, MidpointRounding.AwayFromZero),
                Math.Round(item.Q2, 2, MidpointRounding.AwayFromZero),
                Math.Round(item.Q3, 2, MidpointRounding.AwayFromZero),
                Math.Round(item.Q4, 2, MidpointRounding.AwayFromZero));
        }

        var existing = await db.SalesTargets
            .Where(value => value.FiscalYear == request.FiscalYear && value.Metric == metric)
            .ToListAsync(cancellationToken);
        var existingByKey = existing.ToDictionary(value => (value.ScopeType, value.TargetId));
        var now = DateTimeOffset.UtcNow;

        foreach (var (key, values) in normalized)
        {
            var isZero = values.Q1 == 0 && values.Q2 == 0 && values.Q3 == 0 && values.Q4 == 0;
            if (existingByKey.TryGetValue(key, out var row))
            {
                if (isZero)
                {
                    db.SalesTargets.Remove(row);
                }
                else
                {
                    row.Q1 = values.Q1;
                    row.Q2 = values.Q2;
                    row.Q3 = values.Q3;
                    row.Q4 = values.Q4;
                    row.UpdatedBy = scope.UserId;
                    row.UpdatedAt = now;
                }
            }
            else if (!isZero)
            {
                db.SalesTargets.Add(new SalesTarget
                {
                    FiscalYear = request.FiscalYear,
                    Metric = metric,
                    ScopeType = key.ScopeType,
                    TargetId = key.TargetId,
                    Q1 = values.Q1,
                    Q2 = values.Q2,
                    Q3 = values.Q3,
                    Q4 = values.Q4,
                    UpdatedBy = scope.UserId,
                    UpdatedAt = now,
                });
            }
        }

        audit.Add(scope.CompanyId, scope.UserId, "sales_target", null, "update",
            null, new { request.FiscalYear, metric, updatedCount = normalized.Count });
        await db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }
}
