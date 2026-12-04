using DigitalBank.Domain.Accounts;
using DigitalBank.Domain.Audit;
using DigitalBank.Domain.Cards;
using DigitalBank.Domain.Customers;
using DigitalBank.Domain.Ledger;
using DigitalBank.Domain.Loans;
using DigitalBank.Domain.Notifications;
using DigitalBank.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DigitalBank.Infrastructure.Persistence.Configurations;

// Critical invariants are enforced by the database as well as by the domain (defence in depth).
// Enum values are stored as text so the database is readable and CHECK constraints can name them.

internal static class Concurrency
{
    /// <summary>PostgreSQL's system column xmin acts as an optimistic-concurrency row version.</summary>
    public static void HasXminRowVersion<T>(this EntityTypeBuilder<T> b) where T : class =>
        b.Property<uint>("Version").HasColumnName("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
}

internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> b)
    {
        b.ToTable("customers");
        b.HasKey(x => x.Id);
        b.Property(x => x.FirstName).HasMaxLength(60).IsRequired();
        b.Property(x => x.LastName).HasMaxLength(60).IsRequired();
        b.Property(x => x.Email).HasMaxLength(256).IsRequired();
        b.Property(x => x.Phone).HasMaxLength(20);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
        b.Property(x => x.KycStatus).HasConversion<string>().HasMaxLength(16);
        b.Property(x => x.GovernmentIdLast4).HasMaxLength(4).IsFixedLength();
        b.Property(x => x.KycReference).HasMaxLength(20);
        b.Ignore(x => x.FullName);
        b.OwnsOne(x => x.Address, a =>
        {
            a.Property(p => p.Line1).HasColumnName("address_line1").HasMaxLength(100);
            a.Property(p => p.Line2).HasColumnName("address_line2").HasMaxLength(100);
            a.Property(p => p.City).HasColumnName("address_city").HasMaxLength(60);
            a.Property(p => p.State).HasColumnName("address_state").HasMaxLength(60);
            a.Property(p => p.PostalCode).HasColumnName("address_postal_code").HasMaxLength(10);
            a.Property(p => p.Country).HasColumnName("address_country").HasMaxLength(2).IsFixedLength();
        });
        b.HasIndex(x => x.UserId).IsUnique().HasDatabaseName("ux_customers_user_id");
        b.HasIndex(x => x.Email).HasDatabaseName("ix_customers_email");
        b.HasOne<ApplicationUser>().WithOne().HasForeignKey<Customer>(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.HasXminRowVersion();
    }
}

internal sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> b)
    {
        b.ToTable("accounts", t =>
        {
            t.HasCheckConstraint("ck_accounts_balance_floor", "kind = 'Internal' OR balance >= -overdraft_limit");
            t.HasCheckConstraint("ck_accounts_overdraft_non_negative", "overdraft_limit >= 0");
            t.HasCheckConstraint("ck_accounts_owner", "(kind = 'Internal') = (customer_id IS NULL)");
            t.HasCheckConstraint("ck_accounts_internal_code", "(kind = 'Internal') = (system_code IS NOT NULL)");
            t.HasCheckConstraint("ck_accounts_closed", "status <> 'Closed' OR (balance = 0 AND closed_at IS NOT NULL)");
            t.HasCheckConstraint("ck_accounts_number_format", "account_number ~ '^[0-9]{12}$'");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.AccountNumber).HasMaxLength(12).IsFixedLength();
        b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
        b.Property(x => x.Currency).HasMaxLength(3).IsFixedLength();
        b.Property(x => x.Name).HasMaxLength(60);
        b.Property(x => x.SystemCode).HasMaxLength(32);
        b.Ignore(x => x.IsInternal);
        b.Ignore(x => x.AvailableBalance);
        b.HasIndex(x => x.AccountNumber).IsUnique().HasDatabaseName("ux_accounts_account_number");
        b.HasIndex(x => new { x.SystemCode, x.Currency }).IsUnique().HasFilter("system_code IS NOT NULL").HasDatabaseName("ux_accounts_system_code");
        b.HasIndex(x => x.CustomerId).HasDatabaseName("ix_accounts_customer_id");
        b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasXminRowVersion();
    }
}

internal sealed class LedgerTransactionConfiguration : IEntityTypeConfiguration<LedgerTransaction>
{
    public void Configure(EntityTypeBuilder<LedgerTransaction> b)
    {
        b.ToTable("ledger_transactions", t => t.HasCheckConstraint("ck_ledger_transactions_amount_positive", "amount > 0"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Reference).HasMaxLength(24);
        b.Property(x => x.Type).HasConversion<string>().HasMaxLength(24);
        b.Property(x => x.Description).HasMaxLength(200);
        b.Property(x => x.Currency).HasMaxLength(3).IsFixedLength();
        b.Property(x => x.IdempotencyKey).HasMaxLength(64);
        b.Property(x => x.RequestHash).HasMaxLength(64);
        b.HasIndex(x => x.Reference).IsUnique().HasDatabaseName("ux_ledger_transactions_reference");
        b.HasIndex(x => new { x.InitiatedByUserId, x.IdempotencyKey }).IsUnique()
            .HasFilter("idempotency_key IS NOT NULL").HasDatabaseName("ux_ledger_transactions_idempotency");
        b.HasIndex(x => x.ReversalOfId).IsUnique().HasFilter("reversal_of_id IS NOT NULL").HasDatabaseName("ux_ledger_transactions_reversal_of");
        b.HasIndex(x => x.CreatedAt).HasDatabaseName("ix_ledger_transactions_created_at");
        b.HasOne<LedgerTransaction>().WithMany().HasForeignKey(x => x.ReversalOfId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Entries).WithOne().HasForeignKey(e => e.TransactionId).OnDelete(DeleteBehavior.Restrict);
        b.Navigation(x => x.Entries).HasField("_entries").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class LedgerEntryConfiguration : IEntityTypeConfiguration<LedgerEntry>
{
    public void Configure(EntityTypeBuilder<LedgerEntry> b)
    {
        b.ToTable("ledger_entries", t =>
        {
            t.HasCheckConstraint("ck_ledger_entries_amount_positive", "amount > 0");
            t.HasCheckConstraint("ck_ledger_entries_direction", "direction IN ('Debit','Credit')");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).UseIdentityAlwaysColumn();
        b.Property(x => x.Direction).HasConversion<string>().HasMaxLength(6);
        b.Property(x => x.Currency).HasMaxLength(3).IsFixedLength();
        b.HasIndex(x => new { x.TransactionId, x.Sequence }).IsUnique().HasDatabaseName("ux_ledger_entries_transaction_sequence");
        b.HasIndex(x => new { x.AccountId, x.Id }).HasDatabaseName("ix_ledger_entries_account_id_id");
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CardConfiguration : IEntityTypeConfiguration<Card>
{
    public void Configure(EntityTypeBuilder<Card> b)
    {
        b.ToTable("cards", t =>
        {
            t.HasCheckConstraint("ck_cards_daily_limit", "daily_limit > 0");
            t.HasCheckConstraint("ck_cards_last4", "last4 ~ '^[0-9]{4}$'");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Type).HasConversion<string>().HasMaxLength(8);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
        b.Property(x => x.Last4).HasMaxLength(4).IsFixedLength();
        b.Property(x => x.CardholderName).HasMaxLength(130);
        b.Ignore(x => x.MaskedNumber);
        b.HasIndex(x => x.CustomerId).HasDatabaseName("ix_cards_customer_id");
        b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        b.HasXminRowVersion();
    }
}

internal sealed class CardAuthorizationConfiguration : IEntityTypeConfiguration<CardAuthorization>
{
    public void Configure(EntityTypeBuilder<CardAuthorization> b)
    {
        b.ToTable("card_authorizations", t =>
        {
            t.HasCheckConstraint("ck_card_authorizations_amount_positive", "amount > 0");
            t.HasCheckConstraint("ck_card_authorizations_outcome",
                "(outcome = 'Approved' AND ledger_transaction_id IS NOT NULL AND decline_reason IS NULL) OR (outcome = 'Declined' AND ledger_transaction_id IS NULL AND decline_reason IS NOT NULL)");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Merchant).HasMaxLength(80);
        b.Property(x => x.Currency).HasMaxLength(3).IsFixedLength();
        b.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(10);
        b.Property(x => x.DeclineReason).HasMaxLength(40);
        b.Property(x => x.IdempotencyKey).HasMaxLength(64);
        b.HasIndex(x => new { x.CardId, x.CreatedAt }).HasDatabaseName("ix_card_authorizations_card_id_created_at");
        b.HasIndex(x => new { x.CardId, x.IdempotencyKey }).IsUnique().HasFilter("idempotency_key IS NOT NULL")
            .HasDatabaseName("ux_card_authorizations_idempotency");
        b.HasOne<Card>().WithMany().HasForeignKey(x => x.CardId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<LedgerTransaction>().WithMany().HasForeignKey(x => x.LedgerTransactionId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class LoanConfiguration : IEntityTypeConfiguration<Loan>
{
    public void Configure(EntityTypeBuilder<Loan> b)
    {
        b.ToTable("loans", t =>
        {
            t.HasCheckConstraint("ck_loans_principal", "principal > 0");
            t.HasCheckConstraint("ck_loans_outstanding", "outstanding_principal >= 0 AND outstanding_principal <= principal");
            t.HasCheckConstraint("ck_loans_term", "term_months BETWEEN 1 AND 360");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Currency).HasMaxLength(3).IsFixedLength();
        b.Property(x => x.Purpose).HasMaxLength(200);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
        b.Property(x => x.AnnualRatePercent).HasPrecision(7, 4);
        b.Property(x => x.RejectionReason).HasMaxLength(300);
        b.HasIndex(x => x.CustomerId).HasDatabaseName("ix_loans_customer_id");
        b.HasIndex(x => x.Status).HasDatabaseName("ix_loans_status");
        b.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.DisbursementAccountId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<LedgerTransaction>().WithMany().HasForeignKey(x => x.DisbursementTransactionId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Installments).WithOne().HasForeignKey(i => i.LoanId).OnDelete(DeleteBehavior.Restrict);
        b.Navigation(x => x.Installments).HasField("_installments").UsePropertyAccessMode(PropertyAccessMode.Field);
        b.HasXminRowVersion();
    }
}

internal sealed class LoanInstallmentConfiguration : IEntityTypeConfiguration<LoanInstallment>
{
    public void Configure(EntityTypeBuilder<LoanInstallment> b)
    {
        b.ToTable("loan_installments", t =>
        {
            t.HasCheckConstraint("ck_loan_installments_amounts", "principal > 0 AND interest >= 0");
            t.HasCheckConstraint("ck_loan_installments_paid", "(status = 'Paid') = (paid_at IS NOT NULL AND ledger_transaction_id IS NOT NULL)");
        });
        b.HasKey(x => new { x.LoanId, x.Number });
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(8);
        b.Ignore(x => x.Total);
        b.HasOne<LedgerTransaction>().WithMany().HasForeignKey(x => x.LedgerTransactionId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> b)
    {
        b.ToTable("notifications");
        b.HasKey(x => x.Id);
        b.Property(x => x.Category).HasConversion<string>().HasMaxLength(16);
        b.Property(x => x.Title).HasMaxLength(120);
        b.Property(x => x.Body).HasMaxLength(1000);
        b.HasIndex(x => new { x.UserId, x.CreatedAt }).HasDatabaseName("ix_notifications_user_id_created_at");
    }
}

internal sealed class EmailMessageConfiguration : IEntityTypeConfiguration<EmailMessage>
{
    public void Configure(EntityTypeBuilder<EmailMessage> b)
    {
        b.ToTable("email_outbox");
        b.HasKey(x => x.Id);
        b.Property(x => x.To).HasMaxLength(256);
        b.Property(x => x.Subject).HasMaxLength(200);
        b.Property(x => x.LastError).HasMaxLength(500);
        b.HasIndex(x => x.CreatedAt).HasFilter("sent_at IS NULL").HasDatabaseName("ix_email_outbox_pending");
    }
}

internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> b)
    {
        b.ToTable("audit_logs");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).UseIdentityAlwaysColumn();
        b.Property(x => x.Action).HasMaxLength(64);
        b.Property(x => x.EntityType).HasMaxLength(40);
        b.Property(x => x.EntityId).HasMaxLength(64);
        b.Property(x => x.Details).HasColumnType("jsonb");
        b.Property(x => x.CorrelationId).HasMaxLength(64);
        b.Property(x => x.IpAddress).HasMaxLength(45);
        b.HasIndex(x => x.OccurredAt).HasDatabaseName("ix_audit_logs_occurred_at");
        b.HasIndex(x => new { x.EntityType, x.EntityId }).HasDatabaseName("ix_audit_logs_entity");
        b.HasIndex(x => x.Action).HasDatabaseName("ix_audit_logs_action");
    }
}
