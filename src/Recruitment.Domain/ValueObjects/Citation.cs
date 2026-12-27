namespace Recruitment.Domain.ValueObjects;

/// <summary>
/// Points back to the source document/chunk that grounded an AI-generated statement,
/// so recruiters can trace every recommendation back to its evidence.
/// </summary>
/// <param name="SourceId">Identifier of the chunk/document in the vector store.</param>
/// <param name="SourceName">Human-readable document name (e.g. "Software Developer JD").</param>
/// <param name="Snippet">The excerpt that backs up the statement.</param>
/// <param name="Score">Relevance score assigned to the retrieved chunk.</param>
public readonly record struct Citation(string SourceId, string SourceName, string Snippet, double Score);
