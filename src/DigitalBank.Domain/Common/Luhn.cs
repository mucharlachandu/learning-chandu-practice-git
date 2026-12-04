using System.Security.Cryptography;

namespace DigitalBank.Domain.Common;

/// <summary>Luhn (mod 10) check digits, used for account and card numbers.</summary>
public static class Luhn
{
    public static int ComputeCheckDigit(string digitsWithoutCheck)
    {
        var sum = 0;
        var doubleIt = true; // the rightmost payload digit is doubled once the check digit is appended
        for (var i = digitsWithoutCheck.Length - 1; i >= 0; i--)
        {
            var d = digitsWithoutCheck[i] - '0';
            if (d is < 0 or > 9) throw new ArgumentException("Only digits are allowed.", nameof(digitsWithoutCheck));
            if (doubleIt) { d *= 2; if (d > 9) d -= 9; }
            sum += d;
            doubleIt = !doubleIt;
        }
        return (10 - sum % 10) % 10;
    }

    public static bool IsValid(string number) =>
        number.Length >= 2 && number.All(char.IsAsciiDigit) &&
        ComputeCheckDigit(number[..^1]) == number[^1] - '0';

    /// <summary>Generates <paramref name="prefix"/> + random digits + check digit, totalling <paramref name="length"/> digits.</summary>
    public static string Generate(string prefix, int length)
    {
        var randomCount = length - prefix.Length - 1;
        var chars = new char[randomCount];
        for (var i = 0; i < randomCount; i++) chars[i] = (char)('0' + RandomNumberGenerator.GetInt32(10));
        var payload = prefix + new string(chars);
        return payload + ComputeCheckDigit(payload);
    }
}
