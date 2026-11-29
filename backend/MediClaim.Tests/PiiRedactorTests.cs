using MediClaim.Application.Privacy;

namespace MediClaim.Tests;

public class PiiRedactorTests
{
    [Theory]
    [InlineData("Contact jane.doe+claims@example.ie today", "Contact [EMAIL] today", "EMAIL")]
    [InlineData("Call +353 89 123 4567 or 021 456 7890.", "Call [PHONE] or [PHONE].", "PHONE")]
    [InlineData("Pay to IE29 AIBK 9311 5212 3456 78 please", "Pay to [IBAN] please", "IBAN")]
    [InlineData("Card 4111 1111 1111 1111 on file", "Card [CARD] on file", "CARD")]
    [InlineData("PPSN 1234567TA recorded", "PPSN [PPSN] recorded", "PPSN")]
    [InlineData("DOB: 14/03/1987, treatment 02/05/2026", "[DOB], treatment 02/05/2026", "DOB")]
    public void Redacts_structured_identifiers(string input, string expected, string label)
    {
        var result = PiiRedactor.Redact(input);

        Assert.Equal(expected, result.Text);
        Assert.True(result.Counts[label] >= 1);
    }

    [Theory]
    [InlineData("Diagnostic imaging is covered up to EUR 1,000 per claim.")]
    [InlineData("Dental claims above EUR 700 trigger review.")]
    [InlineData("Up to 8 sessions per policy year, treatment date 02/05/2026.")]
    [InlineData("Claim CLM-2026-000123 for procedure D2740")]
    [InlineData("A 16 digit number that fails Luhn: 1234 5678 9012 3456")]
    public void Leaves_policy_text_amounts_dates_and_codes_alone(string input)
    {
        var result = PiiRedactor.Redact(input);

        Assert.Equal(input, result.Text);
        Assert.Equal(0, result.Total);
    }
}
