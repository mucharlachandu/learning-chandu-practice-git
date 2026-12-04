using System.Text;
using DigitalBank.Domain.Notifications;
using DigitalBank.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DigitalBank.Infrastructure.Email;

public sealed class EmailOptions
{
    /// <summary>Folder that receives simulated emails as .eml files. Nothing is ever sent over the network.</summary>
    public string PickupDirectory { get; set; } = ".mail";
    public string From { get; set; } = "no-reply@quillstone-bank.example";
    public int PollIntervalSeconds { get; set; } = 2;
    public int MaxAttempts { get; set; } = 5;
}

/// <summary>
/// Delivers the transactional email outbox to the pickup directory. Rows are claimed with
/// <c>FOR UPDATE SKIP LOCKED</c>, so several API instances can run the worker without double delivery.
/// </summary>
public sealed class EmailOutboxWorker(IServiceScopeFactory scopes, IOptions<EmailOptions> options, TimeProvider clock,
    ILogger<EmailOutboxWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Directory.CreateDirectory(options.Value.PickupDirectory);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.PollIntervalSeconds));
        do
        {
            try { await DeliverBatchAsync(stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Email outbox delivery failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<int> DeliverBatchAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BankDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var max = options.Value.MaxAttempts;
        var batch = await db.EmailMessages
            .FromSql($"SELECT * FROM email_outbox WHERE sent_at IS NULL AND attempts < {max} ORDER BY created_at LIMIT 20 FOR UPDATE SKIP LOCKED")
            .ToListAsync(ct);
        foreach (var message in batch)
        {
            try
            {
                var path = Path.Combine(options.Value.PickupDirectory, $"{message.CreatedAt:yyyyMMdd-HHmmss}-{message.Id:N}.eml");
                await File.WriteAllTextAsync(path, Render(message), Encoding.UTF8, ct);
                message.MarkSent(clock.GetUtcNow());
                logger.LogInformation("Simulated email {EmailId} delivered to pickup directory", message.Id);
            }
            catch (IOException ex)
            {
                message.MarkFailed(ex.Message);
                logger.LogWarning(ex, "Simulated email {EmailId} failed", message.Id);
            }
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return batch.Count;
    }

    private string Render(EmailMessage m) =>
        $"From: {options.Value.From}\r\nTo: {m.To}\r\nSubject: {m.Subject}\r\nDate: {m.CreatedAt:R}\r\n" +
        $"Message-ID: <{m.Id:N}@quillstone-bank.example>\r\nX-Simulated: true\r\nMIME-Version: 1.0\r\n" +
        $"Content-Type: text/plain; charset=utf-8\r\n\r\n{m.Body.Replace("\n", "\r\n")}\r\n";
}
