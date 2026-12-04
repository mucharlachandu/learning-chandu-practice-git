namespace DigitalBank.Domain.Notifications;

public enum NotificationCategory { Transaction, Account, Card, Loan, Security, AdminAlert }

public sealed class Notification
{
    private Notification() { }

    public Guid Id { get; private set; }
    /// <summary>Recipient user; <c>null</c> means a staff-wide administrative alert.</summary>
    public Guid? UserId { get; private set; }
    public NotificationCategory Category { get; private set; }
    public string Title { get; private set; } = null!;
    public string Body { get; private set; } = null!;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? ReadAt { get; private set; }

    public static Notification Create(Guid? userId, NotificationCategory category, string title, string body, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(), UserId = userId, Category = category, Title = title, Body = body, CreatedAt = now,
    };

    public void MarkRead(DateTimeOffset now) => ReadAt ??= now;
}

/// <summary>Transactional outbox row for simulated email; delivered by a background worker.</summary>
public sealed class EmailMessage
{
    private EmailMessage() { }

    public Guid Id { get; private set; }
    public string To { get; private set; } = null!;
    public string Subject { get; private set; } = null!;
    public string Body { get; private set; } = null!;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? SentAt { get; private set; }
    public int Attempts { get; private set; }
    public string? LastError { get; private set; }

    public static EmailMessage Create(string to, string subject, string body, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(), To = to, Subject = subject, Body = body, CreatedAt = now,
    };

    public void MarkSent(DateTimeOffset now) { SentAt = now; Attempts++; LastError = null; }
    public void MarkFailed(string error) { Attempts++; LastError = error.Length > 500 ? error[..500] : error; }
}
