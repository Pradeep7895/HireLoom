using Recruitment.Domain.Enums;

namespace Recruitment.Application.DTOs;

public record RecruiterNoteDto(
    Guid Id,
    string Author,
    string Content,
    DateTimeOffset CreatedAtUtc);

public record RecruiterCandidateReviewDto(
    Guid CandidateId,
    int StarRating,
    IReadOnlyList<string> Tags,
    IReadOnlyList<RecruiterNoteDto> Notes,
    DateTimeOffset UpdatedAtUtc);

public record UpdateRecruiterReviewRequestDto(
    int StarRating,
    IReadOnlyList<string> Tags);

public record AddRecruiterNoteRequestDto(string Content);

public record ResumeLibraryItemDto(
    Guid Id,
    Guid? CandidateId,
    string? CandidateName,
    string FileName,
    ResumeStatus Status,
    bool IsActive,
    string? FailureReason,
    string? Snippet,
    DateTimeOffset CreatedAtUtc);

public record CandidateSearchHitDto(
    CandidateDto Candidate,
    double Score,
    string Snippet);

public record RecruiterCandidateSummaryDto(
    CandidateDto Candidate,
    int StarRating,
    IReadOnlyList<string> Tags,
    int NoteCount);
