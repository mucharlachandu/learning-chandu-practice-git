using DigitalBank.Application.Abstractions;
using DigitalBank.Application.Common;
using DigitalBank.Domain.Notifications;
using Microsoft.EntityFrameworkCore;

namespace DigitalBank.Application.Notifications;

public sealed record NotificationDto(Guid Id, NotificationCategory Category, string Title, string Body, DateTimeOffset CreatedAt, DateTimeOffset? ReadAt);

public sealed record NotificationFilter(bool? UnreadOnly, int Page = 1, int PageSize = 20) : PageRequest(Page, PageSize);

public sealed class NotificationQueries(IBankDbContext db, ICurrentUser user, TimeProvider clock)
{
    public Task<PagedResult<NotificationDto>> ListMineAsync(NotificationFilter f, CancellationToken ct) =>
        Project(db.Notifications.AsNoTracking().Where(n => n.UserId == user.UserId), f, ct);

    public Task<int> UnreadCountAsync(CancellationToken ct) =>
        db.Notifications.CountAsync(n => n.UserId == user.UserId && n.ReadAt == null, ct);

    public Task<PagedResult<NotificationDto>> StaffAlertsAsync(NotificationFilter f, CancellationToken ct) =>
        Project(db.Notifications.AsNoTracking().Where(n => n.UserId == null), f, ct);

    public async Task MarkReadAsync(Guid id, bool staffAlert, CancellationToken ct)
    {
        var n = await db.Notifications.SingleOrDefaultAsync(x => x.Id == id && (staffAlert ? x.UserId == null : x.UserId == user.UserId), ct)
                ?? throw new NotFoundException("Notification");
        n.MarkRead(clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
    }

    public async Task<int> MarkAllReadAsync(CancellationToken ct) =>
        await db.Notifications.Where(n => n.UserId == user.UserId && n.ReadAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, clock.GetUtcNow()), ct);

    private static Task<PagedResult<NotificationDto>> Project(IQueryable<Notification> q, NotificationFilter f, CancellationToken ct)
    {
        if (f.UnreadOnly == true) q = q.Where(n => n.ReadAt == null);
        return q.OrderByDescending(n => n.CreatedAt)
            .Select(n => new NotificationDto(n.Id, n.Category, n.Title, n.Body, n.CreatedAt, n.ReadAt))
            .ToPagedAsync(f, ct);
    }
}
