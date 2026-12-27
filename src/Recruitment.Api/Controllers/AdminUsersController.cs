using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Recruitment.Api.Auth;
using Recruitment.Api.Services;
using Recruitment.Application.Abstractions.Audit;
using Recruitment.Application.Abstractions.Persistence;
using Recruitment.Application.DTOs;
using Recruitment.Application.Mapping;
using Recruitment.Domain.Entities;

namespace Recruitment.Api.Controllers;

/// <summary>Administrator-only User Directory, Role Manager, and Security &amp; GDPR Events API.</summary>
[ApiController]
[Route("api/admin/users")]
[Authorize(Policy = RecruitmentPolicies.Administrators)]
public class AdminUsersController : ControllerBase
{
    private static readonly string[] ValidRoles =
    {
        RecruitmentRoles.Candidate,
        RecruitmentRoles.Recruiter,
        RecruitmentRoles.Administrator
    };

    private static readonly HashSet<string> SecurityActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "LoginFailed",
        "PasswordChanged",
        "PasswordResetByAdmin",
        "UserDisabled",
        "UserEnabled",
        "UserRolesUpdated",
        "StaffAccountCreated",
        "CandidateDataExported",
        "CandidateProfileDeleted"
    };

    private readonly IUserStore _users;
    private readonly ITalentRepository _repository;
    private readonly IAuditLogger _audit;
    private readonly ICurrentUser _currentUser;

    public AdminUsersController(
        IUserStore users,
        ITalentRepository repository,
        IAuditLogger audit,
        ICurrentUser currentUser)
    {
        _users = users;
        _repository = repository;
        _audit = audit;
        _currentUser = currentUser;
    }

    /// <summary>Lists all accounts (staff &amp; candidates) enriched with linked profile names, last login, and failed login counts.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AdminUserSummaryDto>>> ListAll(
        [FromQuery] string? search = null,
        [FromQuery] string? tab = null,
        CancellationToken ct = default)
    {
        var users = await _users.ListAllAsync(ct);
        var candidates = (await _repository.ListCandidatesAsync(ct))
            .ToDictionary(c => c.Id, c => c.FullName);

        var (auditEntries, _, _) = await _audit.QueryAsync(new AuditQueryDto { Page = 1, PageSize = 5000 }, ct);
        var lastLogins = auditEntries
            .Where(e => string.Equals(e.Action, "UserLoggedIn", StringComparison.OrdinalIgnoreCase))
            .GroupBy(e => e.Actor, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Max(x => x.CreatedAtUtc), StringComparer.OrdinalIgnoreCase);
        var failedCounts = auditEntries
            .Where(e => string.Equals(e.Action, "LoginFailed", StringComparison.OrdinalIgnoreCase))
            .GroupBy(e => e.Actor, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        IEnumerable<AppUser> filtered = users;
        if (string.Equals(tab, "staff", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(u => u.Roles.Any(r =>
                string.Equals(r, RecruitmentRoles.Recruiter, StringComparison.OrdinalIgnoreCase)
                || string.Equals(r, RecruitmentRoles.Administrator, StringComparison.OrdinalIgnoreCase)));
        }
        else if (string.Equals(tab, "candidates", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(u => u.Roles.Any(r =>
                string.Equals(r, RecruitmentRoles.Candidate, StringComparison.OrdinalIgnoreCase)));
        }
        else if (string.Equals(tab, "disabled", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(u => u.IsDisabled);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            filtered = filtered.Where(u =>
                u.Username.Contains(s, StringComparison.OrdinalIgnoreCase)
                || u.DisplayName.Contains(s, StringComparison.OrdinalIgnoreCase)
                || (u.Email?.Contains(s, StringComparison.OrdinalIgnoreCase) == true));
        }

        var result = filtered.Select(u => new AdminUserSummaryDto(
            u.Username,
            u.DisplayName,
            u.Email,
            u.Roles,
            u.IsDisabled,
            u.CandidateId,
            u.CandidateId is { } cid && candidates.TryGetValue(cid, out var cname) ? cname : null,
            u.CreatedAtUtc,
            lastLogins.TryGetValue(u.Username, out var ll) ? ll : null,
            failedCounts.GetValueOrDefault(u.Username, 0))).ToList();

        return Ok(result);
    }

    /// <summary>Updates a user's roles (with self-lockout guard preventing removal of own Administrator role).</summary>
    [HttpPut("{username}/roles")]
    public async Task<IActionResult> UpdateRoles(
        string username,
        [FromBody] UpdateUserRolesRequestDto request,
        CancellationToken ct)
    {
        var user = await _users.FindAsync(username, ct);
        if (user is null)
        {
            return NotFound(new { message = $"User '{username}' was not found." });
        }

        var roles = (request.Roles ?? Array.Empty<string>())
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(r => ValidRoles.FirstOrDefault(v => string.Equals(v, r.Trim(), StringComparison.OrdinalIgnoreCase)) ?? r.Trim())
            .ToArray();

        if (roles.Length == 0 || roles.Except(ValidRoles, StringComparer.OrdinalIgnoreCase).Any())
        {
            return BadRequest(new { message = $"Roles must be a non-empty subset of: {string.Join(", ", ValidRoles)}." });
        }

        var isSelf = string.Equals(user.Username, _currentUser.Username, StringComparison.OrdinalIgnoreCase);
        if (isSelf && !roles.Contains(RecruitmentRoles.Administrator, StringComparer.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = "You cannot remove your own Administrator role." });
        }

        await _users.UpdateRolesAsync(user.Username, roles, ct);
        await _audit.LogAsync(new AuditEntry(_currentUser.Username, "UserRolesUpdated", nameof(AppUser), user.Username,
            $"Roles updated to: {string.Join(", ", roles)}"), ct);

        return Ok(new { user.Username, roles });
    }

    /// <summary>Enables or disables an account (with self-lockout guard).</summary>
    [HttpPatch("{username}/status")]
    public async Task<IActionResult> SetStatus(
        string username,
        [FromBody] SetUserStatusRequestDto request,
        CancellationToken ct)
    {
        var user = await _users.FindAsync(username, ct);
        if (user is null)
        {
            return NotFound(new { message = $"User '{username}' was not found." });
        }

        var isSelf = string.Equals(user.Username, _currentUser.Username, StringComparison.OrdinalIgnoreCase);
        if (isSelf && request.IsDisabled)
        {
            return BadRequest(new { message = "You cannot disable your own administrator account." });
        }

        await _users.SetDisabledAsync(user.Username, request.IsDisabled, ct);
        var action = request.IsDisabled ? "UserDisabled" : "UserEnabled";
        await _audit.LogAsync(new AuditEntry(_currentUser.Username, action, nameof(AppUser), user.Username,
            request.IsDisabled ? "Account disabled by administrator." : "Account re-enabled by administrator."), ct);

        return Ok(new { user.Username, isDisabled = request.IsDisabled });
    }

    /// <summary>Resets a user's password to a temporary password set by the administrator (never logs password).</summary>
    [HttpPost("{username}/reset-password")]
    public async Task<IActionResult> ResetPassword(
        string username,
        [FromBody] AdminResetPasswordRequestDto request,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 6)
        {
            return BadRequest(new { message = "Temporary password must be at least 6 characters." });
        }

        var user = await _users.FindAsync(username, ct);
        if (user is null)
        {
            return NotFound(new { message = $"User '{username}' was not found." });
        }

        await _users.UpdatePasswordAsync(user.Username, PasswordHasher.Hash(request.NewPassword), ct);
        await _audit.LogAsync(new AuditEntry(_currentUser.Username, "PasswordResetByAdmin", nameof(AppUser), user.Username,
            "Temporary password set by administrator."), ct);

        return Ok(new { user.Username, message = $"Password reset for '{user.Username}'." });
    }

    /// <summary>Returns recent security and GDPR compliance audit events.</summary>
    [HttpGet("security-events")]
    public async Task<ActionResult<IReadOnlyList<AuditEntryDto>>> GetSecurityEvents(
        [FromQuery] int count = 50,
        CancellationToken ct = default)
    {
        var (all, _, _) = await _audit.QueryAsync(new AuditQueryDto { Page = 1, PageSize = 1000 }, ct);
        var filtered = all
            .Where(e => SecurityActions.Contains(e.Action))
            .Take(Math.Clamp(count, 1, 200))
            .Select(e => e.ToDto())
            .ToList();

        return Ok(filtered);
    }
}
