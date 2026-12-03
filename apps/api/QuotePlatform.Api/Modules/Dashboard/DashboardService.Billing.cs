using Microsoft.EntityFrameworkCore;
using QuotePlatform.Api.Infrastructure;
using QuotePlatform.Api.Modules.Common;
using QuotePlatform.Api.Modules.ProjectDocuments;

namespace QuotePlatform.Api.Modules.Dashboard;

/// <summary>
/// 首頁帳務提醒的查詢條件。
/// </summary>
/// <param name="Kind">清單種類：<c>pending</c>（待補開發票，預設）或 <c>over</c>（多開發票）。</param>
public sealed record BillingAlertQuery(string? Kind);

// 首頁帳務提醒：開票應等於已出貨。和專案「出貨／發票請款」頁籤同一套規則（OrderRules），
// 逐張未取消訂單計算待補開與多開，不跨訂單互抵；未綁定訂單的舊發票只在同一個專案內扣抵。
public sealed partial class DashboardService
{
    /// <summary>可看帳務提醒：要同時看得到訂單（出貨）與發票，否則兩邊的金額湊不起來。</summary>
    private static bool CanSeeBilling(RequestScope scope) => scope.Has("orders", "read") && scope.Has("invoices", "read");

    /// <summary>首頁小卡用的合計：待補開與多開的金額與專案數。</summary>
    private async Task<object> BillingAlertTotalsAsync(IQueryable<Project> projects, CancellationToken cancellationToken)
    {
        var rows = await BillingByProjectAsync(projects, cancellationToken);
        return new
        {
            pendingTotal = rows.Sum(value => value.Pending),
            pendingProjects = rows.Count(value => value.Pending > 0),
            overTotal = rows.Sum(value => value.Over),
            overProjects = rows.Count(value => value.Over > 0),
        };
    }

    /// <summary>
    /// 帳務提醒的專案清單：有待補開（或多開）發票的專案，依金額由大到小分頁。
    /// </summary>
    /// <param name="scope">目前使用者範圍（需 dashboard:view_amount、orders:read、invoices:read）。</param>
    /// <param name="filter">與 Summary 相同的部門、負責業務篩選。</param>
    /// <param name="query">清單種類（pending／over）。</param>
    /// <param name="list">關鍵字（專案編號、名稱、客戶）與分頁。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns><c>{ total, page, pageSize, items }</c>；每列含專案、客戶、負責人、已出貨、已開票與差額（含稅）。</returns>
    public async Task<ServiceResult<object>> BillingAlertsPageAsync(RequestScope scope, DashboardQuery filter, BillingAlertQuery query, ListQuery list, CancellationToken cancellationToken)
    {
        var kind = string.IsNullOrWhiteSpace(query.Kind) ? "pending" : query.Kind.Trim();
        if (kind is not ("pending" or "over")) return ServiceResult<object>.BadRequest("清單種類只能是 pending 或 over。");
        var projects = await FilteredProjectsAsync(scope, filter, cancellationToken);
        if (projects is null) return ServiceResult<object>.BadRequest("部門不在您的資料範圍內。");
        if (list.KeywordText is string keyword)
        {
            projects = projects.Where(value => value.ProjectNo.Contains(keyword) || value.Name.Contains(keyword) || value.Client.Name.Contains(keyword)
                || (value.Client.ShortName != null && value.Client.ShortName.Contains(keyword)));
        }

        // 金額要逐張訂單套用 OrderRules 才算得出來，無法交給資料庫排序；先算出每個專案的差額，在後端排序後分頁。
        var rows = (await BillingByProjectAsync(projects, cancellationToken))
            .Select(value => (value.ProjectId, value.Shipped, value.Invoiced, Amount: kind == "over" ? value.Over : value.Pending))
            .Where(value => value.Amount > 0)
            .OrderByDescending(value => value.Amount)
            .ToList();
        var pageRows = rows.Skip(list.Skip).Take(list.PageSizeValue).ToList();
        var ids = pageRows.Select(value => value.ProjectId).ToList();
        var info = await db.Projects.AsNoTracking().Where(value => ids.Contains(value.Id))
            .Select(value => new { value.Id, value.ProjectNo, value.Name, ClientName = value.Client.ShortName ?? value.Client.Name, value.OwnerUserId })
            .ToDictionaryAsync(value => value.Id, cancellationToken);
        var ownerIds = info.Values.Select(value => value.OwnerUserId).Distinct().ToList();
        var owners = await db.Users.AsNoTracking().Where(value => ownerIds.Contains(value.Id)).ToDictionaryAsync(value => value.Id, value => value.DisplayName, cancellationToken);

        return ServiceResult<object>.Ok(new
        {
            total = rows.Count,
            page = list.PageValue,
            pageSize = list.PageSizeValue,
            items = pageRows.Where(value => info.ContainsKey(value.ProjectId)).Select(value =>
            {
                var project = info[value.ProjectId];
                return new
                {
                    projectId = project.Id,
                    project.ProjectNo,
                    projectName = project.Name,
                    project.ClientName,
                    ownerName = owners.GetValueOrDefault(project.OwnerUserId),
                    shipped = value.Shipped,
                    invoiced = value.Invoiced,
                    amount = value.Amount,
                };
            }),
        });
    }

    /// <summary>每個專案的已出貨、已開票、待補開與多開（含稅）；只回傳有出貨或有發票的專案。</summary>
    private async Task<List<(Guid ProjectId, decimal Shipped, decimal Invoiced, decimal Pending, decimal Over)>> BillingByProjectAsync(IQueryable<Project> projects, CancellationToken cancellationToken)
    {
        var orders = await db.ProjectOrders.AsNoTracking()
            .Where(value => value.Status != "cancelled")
            .Join(projects, order => order.ProjectId, project => project.Id, (order, project) => new { order.Id, order.ProjectId, order.TaxIncluded, order.TaxType, order.TaxRate, order.Amount, order.Total, order.Currency })
            .ToListAsync(cancellationToken);
        var allocated = await db.ProjectShipments.AsNoTracking()
            .Where(value => value.Status != "cancelled")
            .Join(projects, shipment => shipment.ProjectId, project => project.Id, (shipment, project) => shipment)
            .SelectMany(value => value.Allocations, (shipment, allocation) => new { shipment.OrderId, allocation.Amount })
            .GroupBy(value => value.OrderId)
            .Select(group => new { group.Key, Amount = group.Sum(value => value.Amount) })
            .ToDictionaryAsync(value => value.Key, value => value.Amount, cancellationToken);
        var invoices = await db.ProjectInvoices.AsNoTracking()
            .Where(value => value.Status == "issued")
            .Join(projects, invoice => invoice.ProjectId, project => project.Id, (invoice, project) => invoice)
            .GroupBy(value => new { value.ProjectId, value.OrderId })
            .Select(group => new { group.Key.ProjectId, group.Key.OrderId, Total = group.Sum(value => value.TotalAmount) })
            .ToListAsync(cancellationToken);
        var invoicedByOrder = invoices.Where(value => value.OrderId is not null).ToDictionary(value => value.OrderId!.Value, value => value.Total);
        var unlinkedByProject = invoices.Where(value => value.OrderId is null).ToDictionary(value => value.ProjectId, value => value.Total);

        var withOrders = orders.Select(value => value.ProjectId).ToHashSet();
        // 只有舊發票（未綁定訂單）、沒有有效訂單的專案：沒有出貨可對，開出去的發票全部算多開。
        var unlinkedOnly = unlinkedByProject.Where(value => !withOrders.Contains(value.Key))
            .Select(value => (ProjectId: value.Key, Shipped: 0m, Invoiced: value.Value, Pending: 0m, Over: value.Value));

        return orders.GroupBy(value => value.ProjectId)
            .Select(group =>
            {
                var pairs = group.Select(order =>
                {
                    var (_, shipped) = OrderRules.ShipmentAmounts(allocated.GetValueOrDefault(order.Id), order.TaxIncluded, order.TaxType, order.TaxRate, order.Amount, order.Total, order.Currency);
                    return new OrderBillingPair(shipped, invoicedByOrder.GetValueOrDefault(order.Id));
                }).ToList();
                var unlinked = unlinkedByProject.GetValueOrDefault(group.Key);
                return (
                    ProjectId: group.Key,
                    Shipped: pairs.Sum(value => value.ShippedTotal),
                    Invoiced: pairs.Sum(value => value.InvoicedTotal) + unlinked,
                    Pending: OrderRules.PendingInvoiceTotal(pairs, unlinked),
                    Over: OrderRules.OverInvoicedTotal(pairs, unlinked));
            })
            .Concat(unlinkedOnly)
            .Where(value => value.Shipped > 0 || value.Invoiced > 0)
            .ToList();
    }
}
