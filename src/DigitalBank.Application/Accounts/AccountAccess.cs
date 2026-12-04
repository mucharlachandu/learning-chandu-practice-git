using DigitalBank.Application.Abstractions;
using DigitalBank.Application.Common;
using DigitalBank.Domain.Accounts;
using Microsoft.EntityFrameworkCore;

namespace DigitalBank.Application.Accounts;

/// <summary>Resource-level authorization for accounts: customers reach only their own; staff reach all.</summary>
public sealed class AccountAccess(IBankDbContext db, ICurrentUser user)
{
    private Guid? _customerId;
    private bool _resolved;

    public bool IsStaff => user.IsStaff();

    public async Task<Guid?> CurrentCustomerIdAsync(CancellationToken ct)
    {
        if (_resolved) return _customerId;
        _customerId = await db.Customers.Where(c => c.UserId == user.UserId).Select(c => (Guid?)c.Id).SingleOrDefaultAsync(ct);
        _resolved = true;
        return _customerId;
    }

    /// <summary>Restricts a query to the accounts the caller may see.</summary>
    public async Task<IQueryable<Account>> VisibleAccountsAsync(CancellationToken ct)
    {
        if (IsStaff) return db.Accounts.AsNoTracking();
        var customerId = await CurrentCustomerIdAsync(ct);
        return db.Accounts.AsNoTracking().Where(a => a.CustomerId != null && a.CustomerId == customerId);
    }

    /// <summary>
    /// Ensures the caller may operate on the account; unknown or foreign accounts both yield 404 so that
    /// account ids cannot be probed.
    /// </summary>
    public async Task<AccountSummary> EnsureAccessibleAsync(Guid accountId, CancellationToken ct)
    {
        var visible = await VisibleAccountsAsync(ct);
        return await visible.Where(a => a.Id == accountId && a.Kind != AccountKind.Internal)
                   .Select(a => new AccountSummary(a.Id, a.CustomerId, a.Kind, a.Currency, a.Status, a.AccountNumber))
                   .SingleOrDefaultAsync(ct)
               ?? throw new NotFoundException("Account");
    }
}

public sealed record AccountSummary(Guid Id, Guid? CustomerId, AccountKind Kind, string Currency, AccountStatus Status, string AccountNumber);
