using System.Diagnostics;

namespace MediClaim.Application.Chat;

/// <summary>
/// Activity sources for one trace per question: rag.retrieve (embed, search, rerank) and rag.generate.
/// Generation tags follow the OpenTelemetry GenAI semantic conventions so tools such as Langfuse
/// recognise model and token usage without custom mapping.
/// </summary>
public static class RagTelemetry
{
    public const string SourceName = "MediClaim.Rag";
    public static readonly ActivitySource Source = new(SourceName);
}

public record AnswerResult(string Text, string Model, int? InputTokens, int? OutputTokens);

/// <summary>A streamed text delta, or (at the end) the usage summary.</summary>
public record StreamPiece(string? Delta, AnswerResult? Final);
