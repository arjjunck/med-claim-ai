using System.Text.RegularExpressions;

namespace MediClaim.Application.Chat;

/// <param name="Answer">The answer with citation labels that do not exist removed.</param>
/// <param name="CitedPositions">1-based positions of cited context chunks, in first-cited order.</param>
/// <param name="InvalidLabels">Labels the model produced that were not in the context.</param>
public record CitationResult(string Answer, IReadOnlyList<int> CitedPositions, IReadOnlyList<string> InvalidLabels);

/// <summary>
/// Context chunks are labelled [C1]..[Cn] in the prompt and the model is told to cite them. The model can
/// cite a label that was never given (or skip citing), so citations are checked against the retrieved set
/// instead of being trusted: unknown labels are removed from the answer and reported.
/// </summary>
public static partial class Citations
{
    public static string Label(int position) => $"C{position}";

    public static CitationResult Validate(string answer, int contextCount)
    {
        var cited = new List<int>();
        var invalid = new List<string>();

        var cleaned = CitationPattern().Replace(answer, match =>
        {
            var position = int.Parse(match.Groups[1].Value);
            if (position < 1 || position > contextCount)
            {
                invalid.Add(match.Value);
                return "";
            }
            if (!cited.Contains(position))
                cited.Add(position);
            return match.Value;
        });

        // Removing a label can leave "word  ." or a double space.
        cleaned = SpaceBeforePunctuation().Replace(cleaned, "$1");
        cleaned = MultipleSpaces().Replace(cleaned, " ").Trim();
        return new CitationResult(cleaned, cited, invalid);
    }

    [GeneratedRegex(@"\[C(\d+)\]")]
    private static partial Regex CitationPattern();

    [GeneratedRegex(@"[ \t]+([.,;:!?])")]
    private static partial Regex SpaceBeforePunctuation();

    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex MultipleSpaces();
}
