using System.Globalization;

namespace Chummer.Android.Native;

internal static class Sr5PlayDecimalInput
{
    internal static decimal Parse(string text)
    {
        string normalized = Normalize(text) ?? throw new FormatException("Enter digits with at most one decimal separator.");
        return decimal.Parse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
    }

    internal static bool TryParse(string? text, out decimal value)
        => decimal.TryParse(Normalize(text), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);

    internal static bool TryParse(string? text, out decimal value, int maximumDecimalPlaces)
    {
        string? normalized = Normalize(text);
        if (normalized is not null)
        {
            int point = normalized.IndexOf('.');
            if (point >= 0 && normalized.Length - point - 1 > maximumDecimalPlaces
                && normalized.AsSpan(point + 1 + maximumDecimalPlaces).ContainsAnyExcept('0'))
            {
                value = default;
                return false;
            }
        }
        return decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }

    private static string? Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        // Numeric keyboards use the local decimal separator; retain invariant input too.
        // Normalize only that separator, never grouping, signs or whitespace.
        string separator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        string normalized = separator == "." ? text : text.Replace(separator, ".", StringComparison.Ordinal);
        bool decimalPoint = false;
        foreach (char c in normalized)
        {
            if (c is >= '0' and <= '9') continue;
            if (c == '.' && !decimalPoint)
            {
                decimalPoint = true;
                continue;
            }
            return null;
        }
        return normalized;
    }
}
