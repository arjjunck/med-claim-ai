namespace MediClaim.Application.Chat;

/// <summary>
/// Which side of a retrieval pair the text is. NVIDIA retrieval embedding models are
/// asymmetric: questions and documents are embedded differently, so the caller must say which.
/// </summary>
public enum EmbeddingInputType
{
    /// <summary>A user question that searches for documents.</summary>
    Query,

    /// <summary>A document chunk that will be stored and searched.</summary>
    Passage
}
