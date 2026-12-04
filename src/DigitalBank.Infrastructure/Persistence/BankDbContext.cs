using DigitalBank.Application.Abstractions;
using DigitalBank.Domain.Accounts;
using DigitalBank.Domain.Audit;
using DigitalBank.Domain.Cards;
using DigitalBank.Domain.Customers;
using DigitalBank.Domain.Ledger;
using DigitalBank.Domain.Loans;
using DigitalBank.Domain.Notifications;
using DigitalBank.Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace DigitalBank.Infrastructure.Persistence;

public sealed class BankDbContext(DbContextOptions<BankDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options), IBankDbContext, IDataProtectionKeyContext
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<LedgerTransaction> LedgerTransactions => Set<LedgerTransaction>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<Card> Cards => Set<Card>();
    public DbSet<CardAuthorization> CardAuthorizations => Set<CardAuthorization>();
    public DbSet<Loan> Loans => Set<Loan>();
    public DbSet<LoanInstallment> LoanInstallments => Set<LoanInstallment>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<EmailMessage> EmailMessages => Set<EmailMessage>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(BankDbContext).Assembly);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<decimal>().HavePrecision(19, 4);
    }

    public async Task<Dictionary<Guid, Account>> LockAccountsAsync(IEnumerable<Guid> accountIds, CancellationToken cancellationToken)
    {
        if (Database.CurrentTransaction is null)
            throw new InvalidOperationException("Account rows can only be locked inside a transaction.");
        var ids = accountIds.Distinct().ToArray();

        // A previously tracked instance would be returned unchanged by FromSql; detach it so we read the locked row.
        foreach (var tracked in Accounts.Local.Where(a => ids.Contains(a.Id)).ToList())
            Entry(tracked).State = EntityState.Detached;

        var rows = await Accounts
            .FromSql($"SELECT *, xmin FROM accounts WHERE id = ANY({ids}) ORDER BY id FOR UPDATE") // xmin is a system column, not part of *
            .ToListAsync(cancellationToken);
        if (rows.Count != ids.Length)
            throw new Application.Common.NotFoundException("Account");
        return rows.ToDictionary(a => a.Id);
    }

    public bool IsUniqueViolation(Exception exception, string constraintName) =>
        exception is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg }
        && string.Equals(pg.ConstraintName, constraintName, StringComparison.Ordinal);

    public void ClearChangeTracker() => ChangeTracker.Clear();
}
