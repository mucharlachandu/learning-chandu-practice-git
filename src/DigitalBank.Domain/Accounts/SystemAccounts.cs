namespace DigitalBank.Domain.Accounts;

/// <summary>Codes of the internal general-ledger accounts seeded per currency.</summary>
public static class SystemAccounts
{
    public const string Cash = "GL-CASH";
    public const string CardSettlement = "GL-CARD-SETTLEMENT";
    public const string LoansReceivable = "GL-LOANS-RECEIVABLE";
    public const string InterestIncome = "GL-INTEREST-INCOME";

    public static readonly IReadOnlyDictionary<string, string> All = new Dictionary<string, string>
    {
        [Cash] = "Simulated cash vault",
        [CardSettlement] = "Card merchant settlement",
        [LoansReceivable] = "Loans receivable",
        [InterestIncome] = "Interest income",
    };
}
