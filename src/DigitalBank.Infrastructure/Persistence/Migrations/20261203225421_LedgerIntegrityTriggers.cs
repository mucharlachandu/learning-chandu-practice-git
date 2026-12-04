using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DigitalBank.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Database-level guarantees for financial records (defence in depth behind the domain model):
    /// 1. ledger_transactions, ledger_entries and audit_logs are append-only (UPDATE, DELETE and TRUNCATE are rejected).
    /// 2. At commit time every journal transaction must have at least two entries and Σdebits = Σcredits
    ///    (deferred constraint triggers, so entries may be inserted after their header within one transaction).
    /// 3. An entry's currency must match its account's and its transaction's currency.
    /// </summary>
    public partial class LedgerIntegrityTriggers : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE FUNCTION bank_reject_mutation() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'table % is append-only: % is not allowed', TG_TABLE_NAME, TG_OP
                        USING ERRCODE = 'integrity_constraint_violation';
                END $$;

                CREATE TRIGGER trg_ledger_transactions_append_only BEFORE UPDATE OR DELETE ON ledger_transactions
                    FOR EACH ROW EXECUTE FUNCTION bank_reject_mutation();
                CREATE TRIGGER trg_ledger_transactions_no_truncate BEFORE TRUNCATE ON ledger_transactions
                    FOR EACH STATEMENT EXECUTE FUNCTION bank_reject_mutation();
                CREATE TRIGGER trg_ledger_entries_append_only BEFORE UPDATE OR DELETE ON ledger_entries
                    FOR EACH ROW EXECUTE FUNCTION bank_reject_mutation();
                CREATE TRIGGER trg_ledger_entries_no_truncate BEFORE TRUNCATE ON ledger_entries
                    FOR EACH STATEMENT EXECUTE FUNCTION bank_reject_mutation();
                CREATE TRIGGER trg_audit_logs_append_only BEFORE UPDATE OR DELETE ON audit_logs
                    FOR EACH ROW EXECUTE FUNCTION bank_reject_mutation();
                CREATE TRIGGER trg_audit_logs_no_truncate BEFORE TRUNCATE ON audit_logs
                    FOR EACH STATEMENT EXECUTE FUNCTION bank_reject_mutation();

                CREATE FUNCTION bank_assert_transaction_balanced(txn_id uuid) RETURNS void LANGUAGE plpgsql AS $$
                DECLARE
                    net numeric;
                    entry_count int;
                BEGIN
                    SELECT COALESCE(SUM(CASE WHEN direction = 'Debit' THEN amount ELSE -amount END), 0), COUNT(*)
                      INTO net, entry_count
                      FROM ledger_entries WHERE transaction_id = txn_id;
                    IF entry_count < 2 OR net <> 0 THEN
                        RAISE EXCEPTION 'ledger transaction % is unbalanced (net %, % entries)', txn_id, net, entry_count
                            USING ERRCODE = 'check_violation';
                    END IF;
                END $$;

                -- Two trigger functions: PL/pgSQL resolves every NEW.field reference, so one function cannot serve both tables.
                CREATE FUNCTION bank_check_transaction_balanced() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    PERFORM bank_assert_transaction_balanced(NEW.id);
                    RETURN NULL;
                END $$;

                CREATE FUNCTION bank_check_entry_transaction_balanced() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    PERFORM bank_assert_transaction_balanced(NEW.transaction_id);
                    RETURN NULL;
                END $$;

                CREATE CONSTRAINT TRIGGER trg_ledger_transactions_balanced AFTER INSERT ON ledger_transactions
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION bank_check_transaction_balanced();
                CREATE CONSTRAINT TRIGGER trg_ledger_entries_balanced AFTER INSERT ON ledger_entries
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION bank_check_entry_transaction_balanced();

                CREATE FUNCTION bank_check_entry_currency() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF NEW.currency <> (SELECT currency FROM accounts WHERE id = NEW.account_id)
                       OR NEW.currency <> (SELECT currency FROM ledger_transactions WHERE id = NEW.transaction_id) THEN
                        RAISE EXCEPTION 'ledger entry currency % does not match its account or transaction', NEW.currency
                            USING ERRCODE = 'check_violation';
                    END IF;
                    RETURN NEW;
                END $$;

                CREATE TRIGGER trg_ledger_entries_currency BEFORE INSERT ON ledger_entries
                    FOR EACH ROW EXECUTE FUNCTION bank_check_entry_currency();
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_ledger_entries_currency ON ledger_entries;
                DROP TRIGGER IF EXISTS trg_ledger_entries_balanced ON ledger_entries;
                DROP TRIGGER IF EXISTS trg_ledger_transactions_balanced ON ledger_transactions;
                DROP TRIGGER IF EXISTS trg_audit_logs_no_truncate ON audit_logs;
                DROP TRIGGER IF EXISTS trg_audit_logs_append_only ON audit_logs;
                DROP TRIGGER IF EXISTS trg_ledger_entries_no_truncate ON ledger_entries;
                DROP TRIGGER IF EXISTS trg_ledger_entries_append_only ON ledger_entries;
                DROP TRIGGER IF EXISTS trg_ledger_transactions_no_truncate ON ledger_transactions;
                DROP TRIGGER IF EXISTS trg_ledger_transactions_append_only ON ledger_transactions;
                DROP FUNCTION IF EXISTS bank_check_entry_currency();
                DROP FUNCTION IF EXISTS bank_check_entry_transaction_balanced();
                DROP FUNCTION IF EXISTS bank_check_transaction_balanced();
                DROP FUNCTION IF EXISTS bank_assert_transaction_balanced(uuid);
                DROP FUNCTION IF EXISTS bank_reject_mutation();
                """);
        }
    }
}
