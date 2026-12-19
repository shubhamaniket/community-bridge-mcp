using System.Globalization;
using System.Text.RegularExpressions;

namespace CommunityBridge.Core;

/// <summary>USD amounts are whole cents (long) inside the system and "0.00" strings at the edges.</summary>
public static partial class Money
{
    /// <summary>Largest amount one request may ask for: $10,000.00.</summary>
    public const long MaxRequestCents = 1_000_000;

    // [0-9] and \z are deliberate: \d also matches non-English digits, and $ allows a trailing newline.
    [GeneratedRegex(@"^[0-9]{1,7}(\.[0-9]{1,2})?\z")]
    private static partial Regex AmountPattern();

    public static long ParseRequestAmount(string? text)
    {
        if (text is null || !AmountPattern().IsMatch(text))
        {
            throw new AppException(ErrorCodes.Validation,
                "amount must be a positive USD value with at most 2 decimal places, for example \"300.00\".");
        }

        var parts = text.Split('.');
        long dollars = long.Parse(parts[0], CultureInfo.InvariantCulture);
        long cents = parts.Length == 2
            ? long.Parse(parts[1].PadRight(2, '0'), CultureInfo.InvariantCulture)
            : 0;
        long total = dollars * 100 + cents;

        if (total <= 0 || total > MaxRequestCents)
        {
            throw new AppException(ErrorCodes.Validation, "amount must be between 0.01 and 10000.00.");
        }

        return total;
    }

    public static string Format(long cents)
    {
        if (cents < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cents), "Amounts in this system are never negative.");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{cents / 100}.{cents % 100:D2}");
    }
}
