using Microsoft.AspNetCore.Mvc;
using QuotePlatform.Api.Modules.Common;

namespace QuotePlatform.Api.Modules.Dashboard;

/// <summary>
/// 營運戰情 Dashboard 控制器（公司租戶範圍，需具備 dashboard:read 權限）。
/// 數據統計嚴格套用資料範圍過濾；金額欄位受 dashboard:view_amount 權限保護。
/// </summary>
/// <param name="service">戰情統計領域服務實體。</param>
[Route("api/dashboard")]
public sealed class DashboardController(DashboardService service) : ScopedControllerBase
{
    /// <summary>
    /// 取得指定會計年度與衡量口徑之營運戰情彙整指標與趨勢圖表數據。
    /// </summary>
    /// <param name="query">戰情統計查詢條件（年度、指標口徑、部門與業務篩選）。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回 Dashboard 綜合統計資料物件。</returns>
    [HttpGet("summary")]
    public async Task<ActionResult> Summary([FromQuery] DashboardQuery query, CancellationToken cancellationToken) =>
        TryCompany("dashboard", "read", out var scope) ? ToResult(await service.SummaryAsync(scope, query, cancellationToken)) : Forbidden();

    /// <summary>
    /// 取得 90 天內到期保固的分頁清單；需另具備 warranties:read。
    /// </summary>
    /// <param name="filter">與 Summary 相同的部門、負責業務篩選。</param>
    /// <param name="list">關鍵字（保固主旨、編號、專案、客戶）與分頁。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回 { total, page, pageSize, items }。</returns>
    [HttpGet("expiring-warranties")]
    public async Task<ActionResult> ExpiringWarranties([FromQuery] DashboardQuery filter, [FromQuery] ListQuery list, CancellationToken cancellationToken) =>
        TryCompany("dashboard", "read", out var scope) && scope.Has("warranties", "read") ? ToResult(await service.ExpiringWarrantiesPageAsync(scope, filter, list, cancellationToken)) : Forbidden();

    /// <summary>
    /// 取得帳務提醒的專案清單：已出貨尚未開票（pending）或開票超過出貨（over）的專案，依金額由大到小分頁；
    /// 需另具備 dashboard:view_amount、orders:read 與 invoices:read。
    /// </summary>
    /// <param name="filter">與 Summary 相同的部門、負責業務篩選。</param>
    /// <param name="query">清單種類（pending 待補開、over 多開）。</param>
    /// <param name="list">關鍵字（專案編號、名稱、客戶）與分頁。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回 { total, page, pageSize, items }。</returns>
    [HttpGet("billing-alerts")]
    public async Task<ActionResult> BillingAlerts([FromQuery] DashboardQuery filter, [FromQuery] BillingAlertQuery query, [FromQuery] ListQuery list, CancellationToken cancellationToken) =>
        TryCompany("dashboard", "read", out var scope) && scope.HasOption("dashboard", "view_amount") && scope.Has("orders", "read") && scope.Has("invoices", "read")
            ? ToResult(await service.BillingAlertsPageAsync(scope, filter, query, list, cancellationToken))
            : Forbidden();

    /// <summary>
    /// 取得待核准報價單分頁清單（老闆首頁快捷工作台）；需另具備 quotes:update 與 quotes:approve。
    /// </summary>
    /// <param name="filter">與 Summary 相同的部門、負責業務篩選。</param>
    /// <param name="list">關鍵字（報價單號、專案、客戶）與分頁。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回 { total, page, pageSize, canViewCost, items }。</returns>
    [HttpGet("pending-approvals")]
    public async Task<ActionResult> PendingApprovals([FromQuery] DashboardQuery filter, [FromQuery] ListQuery list, CancellationToken cancellationToken) =>
        TryCompany("dashboard", "read", out var scope) && scope.Has("quotes", "update") && scope.HasOption("quotes", "approve")
            ? ToResult(await service.PendingApprovalsPageAsync(scope, filter, list, cancellationToken))
            : Forbidden();

    /// <summary>
    /// 取得部門或個人業務之年度／本季業績目標達成總覽分頁清單。
    /// </summary>
    /// <param name="filter">與 Summary 相同的年度、口徑、部門與業務篩選。</param>
    /// <param name="query">檢視維度（department／user）、關鍵字、排序與分頁條件。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回 { total, withTargetCount, achievedCount, page, pageSize, items }。</returns>
    [HttpGet("target-performance")]
    public async Task<ActionResult> TargetPerformance([FromQuery] DashboardQuery filter, [FromQuery] TargetPerformanceQuery query, CancellationToken cancellationToken) =>
        TryCompany("dashboard", "read", out var scope) ? ToResult(await service.TargetPerformancePageAsync(scope, filter, query, cancellationToken)) : Forbidden();

    /// <summary>
    /// 獨立取得案件狀態統計（支援卡片局部篩選部門與負責業務）。
    /// </summary>
    /// <param name="filter">年度、部門與負責業務篩選。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>案件各狀態件數與成交率統計。</returns>
    [HttpGet("project-status")]
    public async Task<ActionResult> ProjectStatus([FromQuery] DashboardQuery filter, CancellationToken cancellationToken) =>
        TryCompany("dashboard", "read", out var scope) ? ToResult(await service.ProjectStatusAsync(scope, filter, cancellationToken)) : Forbidden();

    /// <summary>
    /// 獨立取得業務業績排行（支援卡片局部篩選部門與負責業務；需 dashboard:view_all_staff）。
    /// </summary>
    /// <param name="filter">年度、口徑、部門與負責業務篩選。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>傳回 { items } 業務排行陣列。</returns>
    [HttpGet("ranking")]
    public async Task<ActionResult> Ranking([FromQuery] DashboardQuery filter, CancellationToken cancellationToken) =>
        TryCompany("dashboard", "read", out var scope) && scope.HasOption("dashboard", "view_all_staff")
            ? ToResult(await service.RankingOnlyAsync(scope, filter, cancellationToken))
            : Forbidden();
}
