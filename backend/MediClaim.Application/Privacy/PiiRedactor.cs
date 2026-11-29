using System.Text.RegularExpressions;

namespace MediClaim.Application.Privacy;

public record RedactionResult(string Text, IReadOnlyDictionary<string, int> Counts)
{
    public int Total => Counts.Values.Sum();
}

/// <summary>
/// Pattern-based redaction of personal data before text is embedded, stored, logged or sent to the LLM
/// provider (data minimisation for EU medical data). It catches structured identifiers only; names and
/// free-text addresses need an NER model and are not handled.
/// </summary>
public static partial class PiiRedactor
{
    public static RedactionResult Redact(string text)
    {
        var counts = new Dictionary<string, int>();

        string Replace(string input, Regex pattern, string label, Func<Match, bool>? accept = null) =>
            pattern.Replace(input, match =>
            {
                if (accept is not null && !accept(match)) return match.Value;
                counts[label] = counts.GetValueOrDefault(label) + 1;
                return $"[{label}]";
            });

        // Order matters: specific formats before the broad phone pattern.
        text = Replace(text, Email(), "EMAIL");
        text = Replace(text, Iban(), "IBAN");
        text = Replace(text, CardNumber(), "CARD", m => PassesLuhn(m.Value));
        text = Replace(text, IrishPpsn(), "PPSN");
        text = Replace(text, DateOfBirth(), "DOB");
        text = Replace(text, Phone(), "PHONE", m => m.Value.Count(char.IsDigit) >= 9);
        return new RedactionResult(text, counts);
    }

    private static bool PassesLuhn(string value)
    {
        var digits = value.Where(char.IsDigit).Select(c => c - '0').ToArray();
        if (digits.Length is < 13 or > 19) return false;
        var sum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            var d = digits[digits.Length - 1 - i];
            if (i % 2 == 1) { d *= 2; if (d > 9) d -= 9; }
            sum += d;
        }
        return sum % 10 == 0;
    }

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+")]
    private static partial Regex Email();

    // IE29 AIBK 9311 5212 3456 78, with or without spaces
    [GeneratedRegex(@"\b[A-Z]{2}\d{2}(?:\s?[A-Z0-9]{4}){3,7}(?:\s?[A-Z0-9]{1,3})?\b")]
    private static partial Regex Iban();

    [GeneratedRegex(@"\b(?:\d[ -]?){12,18}\d\b")]
    private static partial Regex CardNumber();

    // Irish Personal Public Service Number: 7 digits + 1 or 2 letters, e.g. 1234567TA
    [GeneratedRegex(@"\b\d{7}[A-W][A-IW]?\b", RegexOptions.IgnoreCase)]
    private static partial Regex IrishPpsn();

    // Only dates labelled as a date of birth; treatment dates are policy-relevant and kept.
    [GeneratedRegex(@"\b(?:DOB|D\.O\.B\.|date of birth)\s*[:\-]?\s*\d{1,4}[./-]\d{1,2}[./-]\d{1,4}", RegexOptions.IgnoreCase)]
    private static partial Regex DateOfBirth();

    // +353 89 123 4567, 089-123-4567, (021) 456 7890; at least 9 digits (checked above)
    [GeneratedRegex(@"(?<![\w.,])(?:\+\d{1,3}[\s-]?|\(?0)\d{1,4}\)?(?:[\s-]?\d{2,4}){2,4}(?!\w|[.,]\d)")]
    private static partial Regex Phone();
}
