using Microsoft.EntityFrameworkCore;
using QuotePlatform.Api.Infrastructure;
using QuotePlatform.Api.Modules.Common;
using QuotePlatform.Api.Modules.FollowUps;

namespace QuotePlatform.Api.Modules.Notifications;

/// <summary>站內通知的查詢與已讀；使用者只能看到與操作自己的通知。</summary>
/// <remarks>
/// 列表只包含「收件人目前看得到的專案」、而且「來源待辦仍是待處理、約定日期仍是這則通知的到期日」的通知
/// （經 <see cref="ProjectAccessService"/>）：資料範圍或專案成員異動後看不到的專案不會從通知洩漏名稱，
/// 跟進紀錄被刪除、改期或標為已完成之後，已經不需要處理的通知也不會再顯示。
/// </remarks>
public sealed class NotificationService(QuoteDbContext db, ProjectAccessService access)
{
    /// <summary>
    /// 查詢目前使用者的通知。
    /// </summary>
    /// <param name="scope">目前使用者範圍。</param>
    /// <param name="query">只看未讀與分頁。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>
    /// <c>{ total, unreadCount, page, pageSize, items }</c>；只含仍待處理的通知，未讀排前面，其次依產生時間新到舊。
    /// 跟進到期通知的 <c>followUpId</c> 是來源待辦，<c>followUpSubject</c> 是那筆的主旨（要做的事），每次查詢才讀，不隨通知保存。
    /// </returns>
    public async Task<ServiceResult<object>> ListAsync(RequestScope scope, NotificationQuery query, CancellationToken cancellationToken)
    {
        var visible = access.VisibleProjects(scope);
        var inactive = FollowUpRules.InactiveProjectStatuses.ToList();
        // 跟進到期只留「仍待處理」的通知（來源待辦仍是待處理、約定日期仍相符，且專案未結案）；
        // 客戶線上簽回／婉拒通知則只要專案仍在收件人資料範圍內就顯示。
        var mine = db.Notifications.AsNoTracking().Where(value => value.UserId == scope.UserId
            && (value.Type == NotificationTypes.FollowUpDue
                ? visible.Any(project => project.Id == value.ProjectId && !inactive.Contains(project.Status))
                    && db.ProjectFollowUps.Any(row => row.Id == value.SourceId && row.Status == FollowUpStatuses.Pending && row.NextFollowUpOn == value.DueOn)
                : visible.Any(project => project.Id == value.ProjectId)));
        var unreadCount = await mine.CountAsync(value => value.ReadAt == null, cancellationToken);
        var rows = query.Unread == true ? mine.Where(value => value.ReadAt == null) : mine;

        var pageSize = Math.Clamp(query.PageSize ?? 10, 1, 50);
        var page = Math.Max(query.Page ?? 1, 1);
        var total = query.Unread == true ? unreadCount : await rows.CountAsync(cancellationToken);
        var items = await rows
            .OrderBy(value => value.ReadAt != null).ThenByDescending(value => value.CreatedAt).ThenBy(value => value.DueOn).ThenBy(value => value.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(value => new
            {
                value.Id,
                value.Type,
                value.ProjectId,
                value.DueOn,
                value.CreatedAt,
                value.ReadAt,
                value.SourceId,
                FollowUpSubject = db.ProjectFollowUps.Where(row => row.Id == value.SourceId).Select(row => row.Summary).FirstOrDefault(),
                Project = db.Projects.Where(project => project.Id == value.ProjectId).Select(project => new
                {
                    project.ProjectNo,
                    project.Name,
                    project.Status,
                    ClientName = project.Client.ShortName ?? project.Client.Name,
                }).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        return ServiceResult<object>.Ok(new
        {
            total,
            unreadCount,
            page,
            pageSize,
            items = items.Select(item => new
            {
                item.Id,
                item.Type,
                item.ProjectId,
                item.DueOn,
                item.CreatedAt,
                item.ReadAt,
                FollowUpId = item.Type == NotificationTypes.FollowUpDue ? item.SourceId : (Guid?)null,
                FollowUpSubject = item.Type == NotificationTypes.FollowUpDue ? item.FollowUpSubject : null,
                item.Project,
            }),
        });
    }

    /// <summary>
    /// 把一則通知標為已讀。
    /// </summary>
    /// <param name="scope">目前使用者範圍。</param>
    /// <param name="id">通知識別碼。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>成功回 204；不是自己的通知一律回 404。</returns>
    public async Task<ServiceResult<Empty>> MarkReadAsync(RequestScope scope, Guid id, CancellationToken cancellationToken)
    {
        var mine = db.Notifications.Where(value => value.Id == id && value.UserId == scope.UserId);
        if (!await mine.AnyAsync(cancellationToken)) return ServiceResult<Empty>.NotFound("找不到通知。");
        var now = DateTimeOffset.UtcNow;
        await mine.Where(value => value.ReadAt == null).ExecuteUpdateAsync(setters => setters.SetProperty(value => value.ReadAt, now), cancellationToken);
        return ServiceResult<Empty>.Ok(Empty.Value);
    }

    /// <summary>
    /// 把目前使用者所有未讀通知標為已讀。
    /// </summary>
    /// <param name="scope">目前使用者範圍。</param>
    /// <param name="cancellationToken">非同步取消權杖。</param>
    /// <returns>回 204。</returns>
    public async Task<ServiceResult<Empty>> MarkAllReadAsync(RequestScope scope, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        await db.Notifications.Where(value => value.UserId == scope.UserId && value.ReadAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(value => value.ReadAt, now), cancellationToken);
        return ServiceResult<Empty>.Ok(Empty.Value);
    }
}
