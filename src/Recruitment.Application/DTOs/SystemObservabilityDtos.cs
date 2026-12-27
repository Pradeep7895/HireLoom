namespace Recruitment.Application.DTOs;

public record AiUsageEntryDto(
    Guid Id,
    DateTimeOffset TimestampUtc,
    string Feature,
    string Model,
    long DurationMs,
    bool Success,
    bool UsedFallback,
    string? ErrorSnippet);

public record AiFeatureStatsDto(
    string Feature,
    int TotalCalls,
    int LiveSuccessCount,
    int FallbackOrErrorCount,
    double AvgDurationMs);

public record AiProviderStatusDto(
    string Provider,
    string EndpointHost,
    string Model,
    bool IsLive,
    int TotalCalls,
    int LiveSuccessCount,
    int FallbackOrErrorCount,
    double LiveRatePercent,
    double AvgLatencyMs,
    IReadOnlyList<AiFeatureStatsDto> ByFeature,
    IReadOnlyList<AiUsageEntryDto> RecentCalls);

public record AiConnectionTestResultDto(
    bool Success,
    bool IsLive,
    string Model,
    long LatencyMs,
    string Message);

public record TableCountDto(string TableName, int RowCount);

public record StorageHealthDto(
    string DatabaseSizeLabel,
    long DatabaseSizeBytes,
    int BlobFileCount,
    long BlobTotalBytes,
    string BlobSizeLabel,
    int TotalCandidates,
    int IndexedCandidates,
    int MissingEmbeddings,
    IReadOnlyList<TableCountDto> TableCounts);

public record DailyActivityPointDto(
    string Date,
    int Uploads,
    int Applications,
    int Evaluations,
    int Logins);

public record ActionCountDto(string Action, int Count);

public record RecruiterLeaderboardRowDto(
    string Actor,
    int ResumesProcessed,
    int EvaluationsRun,
    int ReviewsOrNotes,
    int ApplicationsMoved,
    int JobsCreated,
    int TotalActions);

public record RebuildEmbeddingsResultDto(int TotalCandidates, int RebuiltCount, int AlreadyIndexedCount);

public record SystemObservabilityOverviewDto(
    AiProviderStatusDto Ai,
    StorageHealthDto Storage,
    IReadOnlyList<DailyActivityPointDto> ActivityTimeline,
    IReadOnlyList<ActionCountDto> ActionBreakdown,
    IReadOnlyList<RecruiterLeaderboardRowDto> Leaderboard);
