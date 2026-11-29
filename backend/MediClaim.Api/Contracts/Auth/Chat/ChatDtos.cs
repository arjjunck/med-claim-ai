namespace MediClaim.Api.Contracts.Chat;

public record AskQuestionRequest(
    Guid DocumentId,
    string Question
);

public record SourceChunkResponse(
    Guid ChunkId,
    int ChunkIndex,
    string? SourcePage,
    string Content,
    // Label used in the answer, e.g. "C2". Cited is false when the model cited no valid label, in which
    // case all retrieved chunks are returned so the user still sees what the answer was based on.
    string Label,
    bool Cited
);

public record AskQuestionResponse(
    string Answer,
    List<SourceChunkResponse> Sources
);

public record ChatHistoryResponse(
    Guid Id,
    Guid DocumentId,
    string Question,
    string Answer,
    DateTime CreatedAt
);