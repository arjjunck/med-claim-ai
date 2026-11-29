using System.Text.RegularExpressions;

namespace MediClaim.Application.Documents;

public record TextChunk(string Content, string? SourcePage);

public partial class TextChunker
{
    public List<string> Chunk(string text, int maxWords = 220, int overlapWords = 40)
    {
        return ChunkWithPages(text, maxWords, overlapWords)
            .Select(chunk => chunk.Content)
            .ToList();
    }

    // Splits on the "--- Page N ---" markers written by PdfTextExtractor and
    // records which page(s) each chunk came from, e.g. "3" or "3-4".
    public List<TextChunk> ChunkWithPages(string text, int maxWords = 220, int overlapWords = 40)
    {
        var words = new List<(string Word, int? Page)>();
        int? currentPage = null;

        // With a capture group, Regex.Split alternates: text, page number, text, ...
        var parts = PageMarker().Split(text);
        for (var i = 0; i < parts.Length; i++)
        {
            if (i % 2 == 1)
            {
                currentPage = int.Parse(parts[i]);
                continue;
            }

            foreach (var word in parts[i].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                words.Add((word, currentPage));
        }

        var chunks = new List<TextChunk>();

        var start = 0;

        while (start < words.Count)
        {
            var current = words
                .Skip(start)
                .Take(maxWords)
                .ToList();

            var chunk = string.Join(' ', current.Select(w => w.Word));

            if (chunk.Length > 50)
            {
                chunks.Add(new TextChunk(chunk, FormatPages(current.Select(w => w.Page))));
            }

            start += maxWords - overlapWords;
        }

        return chunks;
    }

    /// <summary>
    /// Structure-aware chunking: one chunk per numbered section ("2. Covered Services"), so a chunk is
    /// about one topic and its embedding is not diluted by neighbouring sections. Sections shorter than
    /// <paramref name="minWords"/> are merged into the next one; sections longer than
    /// <paramref name="maxWords"/> are split with overlap, and every piece after the first starts with the
    /// section heading so it keeps its context. Text before the first heading is its own section.
    /// Only numbered headings on their own line count; title-case lines are ignored because table headers
    /// look the same.
    /// </summary>
    public List<TextChunk> ChunkBySections(string text, int maxWords = 300, int overlapWords = 40, int minWords = 40)
    {
        var sections = new List<(string? Heading, List<(string Word, int? Page)> Words)>();
        var current = (Heading: (string?)null, Words: new List<(string Word, int? Page)>());
        int? page = null;

        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            var marker = PageMarker().Match(line);
            if (marker.Success)
            {
                page = int.Parse(marker.Groups[1].Value);
                continue;
            }

            if (SectionHeading().IsMatch(line))
            {
                if (current.Words.Count > 0)
                    sections.Add(current);
                current = (line, new List<(string Word, int? Page)>());
            }

            foreach (var word in line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                current.Words.Add((word, page));
        }
        if (current.Words.Count > 0)
            sections.Add(current);

        // Merge short sections forward so a lone heading or a two-line intro does not become its own chunk.
        var merged = new List<(string? Heading, List<(string Word, int? Page)> Words)>();
        for (var i = 0; i < sections.Count; i++)
        {
            var section = sections[i];
            while (section.Words.Count < minWords && i + 1 < sections.Count)
            {
                var next = sections[++i];
                section = (next.Heading ?? section.Heading, section.Words.Concat(next.Words).ToList());
            }
            merged.Add(section);
        }

        var chunks = new List<TextChunk>();
        foreach (var (heading, words) in merged)
        {
            for (var start = 0; start < words.Count; start += maxWords - overlapWords)
            {
                var window = words.Skip(start).Take(maxWords).ToList();
                var content = string.Join(' ', window.Select(w => w.Word));
                if (start > 0 && heading is not null)
                    content = $"{heading} (continued): {content}";
                if (content.Length > 50)
                    chunks.Add(new TextChunk(content, FormatPages(window.Select(w => w.Page))));
                if (start + maxWords >= words.Count)
                    break;
            }
        }
        return chunks;
    }

    // "2. Covered Services", "6. Risk Indicators for Manual Review", "3.1 Limits": a number, a short
    // capitalised title, no sentence punctuation at the end.
    [GeneratedRegex(@"^\d+(\.\d+)*\.?\s+[A-Z][A-Za-z0-9 ,&/()'-]{2,80}$")]
    private static partial Regex SectionHeading();

    private static string? FormatPages(IEnumerable<int?> pages)
    {
        var known = pages.Where(p => p.HasValue).Select(p => p!.Value).ToList();
        if (known.Count == 0)
            return null;

        var first = known.Min();
        var last = known.Max();
        return first == last ? first.ToString() : $"{first}-{last}";
    }

    [GeneratedRegex(@"---\s*Page\s+(\d+)\s*---")]
    private static partial Regex PageMarker();
}
