namespace DigitalBank.Domain.Common;

/// <summary>A business-rule violation. <see cref="Code"/> is a stable, machine-readable identifier returned to clients.</summary>
public class DomainException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>Stable error codes shared by the domain, the API and the frontend.</summary>
public static class ErrorCodes
{
    public const string InvalidAmount = "invalid_amount";
    public const string UnsupportedCurrency = "unsupported_currency";
    public const string CurrencyMismatch = "currency_mismatch";
    public const string InsufficientFunds = "insufficient_funds";
    public const string AccountNotActive = "account_not_active";
    public const string AccountClosed = "account_closed";
    public const string AccountHasBalance = "account_has_balance";
    public const string SameAccount = "same_account";
    public const string UnbalancedTransaction = "unbalanced_transaction";
    public const string AlreadyReversed = "already_reversed";
    public const string NotReversible = "not_reversible";
    public const string InvalidStatusTransition = "invalid_status_transition";
    public const string CustomerNotActive = "customer_not_active";
    public const string CardNotActive = "card_not_active";
    public const string CardExpired = "card_expired";
    public const string DailyLimitExceeded = "daily_limit_exceeded";
    public const string LoanNotPending = "loan_not_pending";
    public const string LoanNotActive = "loan_not_active";
    public const string InvalidLoanTerms = "invalid_loan_terms";
    public const string ValidationFailed = "validation_failed";
}
