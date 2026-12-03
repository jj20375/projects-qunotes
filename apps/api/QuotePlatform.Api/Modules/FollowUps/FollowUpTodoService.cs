using Microsoft.EntityFrameworkCore;
using QuotePlatform.Api.Infrastructure;
using QuotePlatform.Api.Modules.Common;

namespace QuotePlatform.Api.Modules.FollowUps;

/// <summary>今日待辦：約定日期已到或快到的待處理跟進紀錄，一筆一列。</summary>
/// <remarks>
/// 範圍一律經 <see cref="ProjectAccessService"/>，專案不是未成案、已結案（與到期通知相同）。
/// 同一個專案有多筆待處理就會出現多列，各自標示完成。
/// 「我的」是自己負責的專案裡的待辦，加上自己寫的待辦，與到期通知的收件人相同，所以通知裡提到的事一定出現在自己的待辦裡。
/// </remarks>
public sealed class FollowUpTodoService(QuoteDbContext db, ProjectAccessService access)
{
    /// <summary>「即將到期」涵蓋明天起算的天數。</summary>
    public const int UpcomingDays = 7;

    /// <summary>
    /// 查詢待辦清單與三個區間的件數。
    /// </summary>
    /// <param name="scope">目前使用者範圍。</param>
    /// <param name="query">區間、是否只看自己的與分頁。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>
    /// <c>{ total, page, pageSize, counts, items }</c>；counts 為各區間的待辦筆數，不受 range 影響。
    /// 每一列的 <c>id</c> 是跟進紀錄識別碼，<c>projectId</c> 才是專案。
    /// </returns>
    public async Task<ServiceResult<object>> ListAsync(RequestScope scope, FollowUpTodoQuery query, CancellationToken cancellationToken)
    {
        var range = FollowUpRules.Clean(query.Range) ?? FollowUpTodoRanges.Overdue;
        if (!FollowUpTodoRanges.All.Contains(range)) return ServiceResult<object>.BadRequest("待辦區間不正確。");

        var today = BusinessTime.Today;
        var userId = scope.UserId;
        var visible = access.VisibleProjects(scope).AsNoTracking();
        // 用 List 而不是陣列：.NET 10 對陣列的 Contains 會改走 ReadOnlySpan 的擴充方法，EF Core 無法翻譯。
        var inactive = FollowUpRules.InactiveProjectStatuses.ToList();
        var pending = db.ProjectFollowUps.AsNoTracking().Where(row => row.Status == FollowUpStatuses.Pending && row.NextFollowUpOn != null
            && visible.Any(project => project.Id == row.ProjectId && !inactive.Contains(project.Status)));
        if (query.Mine ?? true)
        {
            pending = pending.Where(row => row.CreatedBy == userId || visible.Any(project => project.Id == row.ProjectId && project.OwnerUserId == userId));
        }

        var counts = new
        {
            overdue = await InRange(pending, FollowUpTodoRanges.Overdue, today).CountAsync(cancellationToken),
            today = await InRange(pending, FollowUpTodoRanges.Today, today).CountAsync(cancellationToken),
            upcoming = await InRange(pending, FollowUpTodoRanges.Upcoming, today).CountAsync(cancellationToken),
        };
        var rows = InRange(pending, range, today);
        var pageSize = Math.Clamp(query.PageSize ?? 10, 1, 100);
        var page = Math.Max(query.Page ?? 1, 1);
        var total = range switch { FollowUpTodoRanges.Overdue => counts.overdue, FollowUpTodoRanges.Today => counts.today, _ => counts.upcoming };
        var items = await rows
            .OrderBy(row => row.NextFollowUpOn).ThenBy(row => row.NextFollowUpTime).ThenBy(row => row.CreatedAt).ThenBy(row => row.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(row => new
            {
                row.Id,
                row.ProjectId,
                Project = db.Projects.Where(project => project.Id == row.ProjectId).Select(project => new
                {
                    project.ProjectNo,
                    project.Name,
                    project.Status,
                    ClientName = project.Client.ShortName ?? project.Client.Name,
                    project.OwnerUserId,
                }).First(),
                row.NextFollowUpOn,
                row.NextFollowUpTime,
                NextAction = row.Summary,
                row.Type,
                row.ContactName,
                row.CreatedAt,
            })
            .ToListAsync(cancellationToken);
        var ownerIds = items.Select(item => item.Project.OwnerUserId).Distinct().ToList();
        var owners = await db.Users.AsNoTracking().Where(user => ownerIds.Contains(user.Id)).ToDictionaryAsync(user => user.Id, user => user.DisplayName, cancellationToken);

        return ServiceResult<object>.Ok(new
        {
            total,
            page,
            pageSize,
            counts,
            items = items.Select(item => new
            {
                item.Id,
                item.ProjectId,
                item.Project.ProjectNo,
                item.Project.Name,
                item.Project.Status,
                item.Project.ClientName,
                item.NextFollowUpOn,
                item.NextFollowUpTime,
                item.NextAction,
                item.Type,
                item.ContactName,
                item.CreatedAt,
                Owner = new FollowUpUser(item.Project.OwnerUserId, owners.GetValueOrDefault(item.Project.OwnerUserId)),
            }),
        });
    }

    /// <summary>區間篩選：逾期＝今天以前；今天；即將到期＝明天起算 <see cref="UpcomingDays"/> 天內。</summary>
    private static IQueryable<ProjectFollowUp> InRange(IQueryable<ProjectFollowUp> rows, string range, DateOnly today)
    {
        var upcomingEnd = today.AddDays(UpcomingDays);
        return range switch
        {
            FollowUpTodoRanges.Overdue => rows.Where(row => row.NextFollowUpOn < today),
            FollowUpTodoRanges.Today => rows.Where(row => row.NextFollowUpOn == today),
            _ => rows.Where(row => row.NextFollowUpOn > today && row.NextFollowUpOn <= upcomingEnd),
        };
    }
}

/// <summary>今日待辦的區間代碼。</summary>
public static class FollowUpTodoRanges
{
    /// <summary>已逾期：約定日期早於今天。</summary>
    public const string Overdue = "overdue";

    /// <summary>今天：約定日期就是今天。</summary>
    public const string Today = "today";

    /// <summary>即將到期：明天起算 <see cref="FollowUpTodoService.UpcomingDays"/> 天內。</summary>
    public const string Upcoming = "upcoming";

    /// <summary>所有合法區間。</summary>
    public static readonly IReadOnlyList<string> All = [Overdue, Today, Upcoming];
}
