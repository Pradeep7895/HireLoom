using Recruitment.Domain.Common;
using Recruitment.Domain.Enums;

namespace Recruitment.Domain.Entities;

/// <summary>
/// An uploaded resume file and where it currently stands in the
/// Extract -> Parse -> Embed -> Evaluate pipeline.
/// </summary>
public class Resume : Entity
{
    public Guid? CandidateId { get; private set; }
    public string FileName { get; private set; }
    public string BlobPath { get; private set; }
    public string? RawText { get; private set; }
    public ResumeStatus Status { get; private set; } = ResumeStatus.Uploaded;
    public string? FailureReason { get; private set; }
    public bool IsActive { get; private set; } = true;

    public Resume(string fileName, string blobPath)
    {
        FileName = string.IsNullOrWhiteSpace(fileName)
            ? throw new DomainException("Resume file name is required.")
            : fileName;
        BlobPath = blobPath ?? string.Empty;
    }

    private Resume()
    {
        FileName = string.Empty;
        BlobPath = string.Empty;
    }

    public void SetActive(bool isActive) => IsActive = isActive;

    public void MarkFailed(string reason)
    {
        Status = ResumeStatus.Failed;
        FailureReason = reason;
    }

    public void MarkEvaluated() => Status = ResumeStatus.Evaluated;

    public void MarkEmbedded()
    {
        Status = ResumeStatus.Embedded;
        FailureReason = null;
    }

    public void MarkParsed(Guid candidateId)
    {
        CandidateId = candidateId;
        Status = ResumeStatus.Parsed;
        FailureReason = null;
    }

    public void MarkExtracted(string rawText)
    {
        RawText = rawText;
        Status = ResumeStatus.Extracted;
        FailureReason = null;
    }
}
