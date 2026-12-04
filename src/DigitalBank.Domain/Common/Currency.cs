namespace DigitalBank.Domain.Common;

/// <summary>ISO-4217 currencies supported by the simulation, with their minor-unit precision.</summary>
public static class Currency
{
    public const string Default = "USD";

    private static readonly Dictionary<string, int> MinorUnits = new(StringComparer.Ordinal)
    {
        ["USD"] = 2,
        ["EUR"] = 2,
        ["GBP"] = 2,
    };

    public static IReadOnlyCollection<string> Supported => MinorUnits.Keys;

    public static bool IsSupported(string? code) => code is not null && MinorUnits.ContainsKey(code);

    public static int MinorUnitsOf(string code) =>
        MinorUnits.TryGetValue(code, out var units)
            ? units
            : throw new DomainException(ErrorCodes.UnsupportedCurrency, $"Currency '{code}' is not supported.");
}
