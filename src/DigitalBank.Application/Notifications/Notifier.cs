using DigitalBank.Application.Abstractions;
using DigitalBank.Domain.Notifications;

namespace DigitalBank.Application.Notifications;

/// <summary>
/// Queues in-app notifications and simulated emails in the current unit of work (transactional outbox):
/// a notification exists if and only if the business change committed.
/// </summary>
public sealed class Notifier(IBankDbContext db, TimeProvider clock)
{
    public void Notify(Guid userId, string? email, NotificationCategory category, string title, string body)
    {
        var now = clock.GetUtcNow();
        db.Notifications.Add(Notification.Create(userId, category, title, body, now));
        if (!string.IsNullOrWhiteSpace(email))
            db.EmailMessages.Add(EmailMessage.Create(email, $"Quillstone Digital Bank: {title}", body + Footer, now));
    }

    public void Email(string email, string subject, string body) =>
        db.EmailMessages.Add(EmailMessage.Create(email, subject, body + Footer, clock.GetUtcNow()));

    /// <summary>Staff-wide alert shown on the administration dashboard.</summary>
    public void AlertStaff(string title, string body) =>
        db.Notifications.Add(Notification.Create(null, NotificationCategory.AdminAlert, title, body, clock.GetUtcNow()));

    private const string Footer = "\n\n-- \nThis is a simulated message from a demonstration bank. No real money is involved.";
}
