using DigitalBank.Domain.Accounts;
using DigitalBank.Domain.Audit;
using DigitalBank.Domain.Cards;
using DigitalBank.Domain.Customers;
using DigitalBank.Domain.Ledger;
using DigitalBank.Domain.Loans;
using DigitalBank.Domain.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace DigitalBank.Application.Abstractions;

public interface IBankDbContext
{
    DbSet<Customer> Customers { get; }
    DbSet<Account> Accounts { get; }
    DbSet<LedgerTransaction> LedgerTransactions { get; }
    DbSet<LedgerEntry> LedgerEntries { get; }
    DbSet<Card> Cards { get; }
    DbSet<CardAuthorization> CardAuthorizations { get; }
    DbSet<Loan> Loans { get; }
    DbSet<LoanInstallment> LoanInstallments { get; }
    DbSet<Notification> Notifications { get; }
    DbSet<EmailMessage> EmailMessages { get; }
    DbSet<AuditLog> AuditLogs { get; }

    DatabaseFacade Database { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads and row-locks (<c>SELECT … FOR UPDATE</c>) the given accounts in ascending id order, so concurrent
    /// postings always acquire locks in the same order and cannot deadlock. Must run inside a transaction.
    /// Accounts must not already be tracked by this context, or stale values would be returned.
    /// </summary>
    Task<Dictionary<Guid, Account>> LockAccountsAsync(IEnumerable<Guid> accountIds, CancellationToken cancellationToken);

    /// <summary>True when <paramref name="exception"/> is a unique-constraint violation of <paramref name="constraintName"/>.</summary>
    bool IsUniqueViolation(Exception exception, string constraintName);

    /// <summary>Detaches all tracked entities (used after a rolled-back transaction).</summary>
    void ClearChangeTracker();
}

/// <summary>The authenticated caller.</summary>
public interface ICurrentUser
{
    Guid UserId { get; }
    string? Email { get; }
    bool IsInRole(string role);
}

/// <summary>Request metadata recorded in audit logs.</summary>
public interface IRequestContext
{
    string? CorrelationId { get; }
    string? IpAddress { get; }
}
