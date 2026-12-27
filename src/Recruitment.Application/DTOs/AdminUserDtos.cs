namespace Recruitment.Application.DTOs;

public record AdminUserSummaryDto(
    string Username,
    string DisplayName,
    string? Email,
    IReadOnlyList<string> Roles,
    bool IsDisabled,
    Guid? CandidateId,
    string? CandidateName,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? LastLoginUtc,
    int FailedLoginCount);

public record UpdateUserRolesRequestDto(IReadOnlyList<string> Roles);

public record SetUserStatusRequestDto(bool IsDisabled);

public record AdminResetPasswordRequestDto(string NewPassword);
