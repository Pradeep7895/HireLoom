using Recruitment.Api.Auth;
using Recruitment.Api.Services;
using Recruitment.Application.Abstractions.Audit;
using Recruitment.Application.DTOs;
using Recruitment.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Recruitment.Api.Controllers;

/// <summary>
/// Authentication APIs — self-issued JWT login &amp; candidate registration, plus the
/// identity of the current user.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly IUserStore _users;
    private readonly JwtTokenService _tokens;
    private readonly ICurrentUser _currentUser;
    private readonly IAuditLogger _audit;

    public AuthController(IUserStore users, JwtTokenService tokens, ICurrentUser currentUser, IAuditLogger audit)
    {
        _users = users;
        _tokens = tokens;
        _currentUser = currentUser;
        _audit = audit;
    }

    /// <summary>Exchange username/password for a signed JWT bearer token.</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<ActionResult<AuthResultDto>> Login([FromBody] LoginRequestDto request, CancellationToken ct)
    {
        var user = await _users.FindAsync(request.Username, ct);
        if (user is null || !PasswordHasher.Verify(request.Password, user.PasswordHash))
        {
            var safeUser = string.IsNullOrWhiteSpace(request.Username) ? "unknown" : request.Username.Trim();
            var reason = user is null ? "Unknown username." : "Invalid password.";
            await _audit.LogAsync(new AuditEntry(safeUser, "LoginFailed", nameof(AppUser), safeUser, reason), ct);
            return Unauthorized(new { message = "Invalid username or password." });
        }

        if (user.IsDisabled)
        {
            await _audit.LogAsync(new AuditEntry(user.Username, "LoginFailed", nameof(AppUser), user.Username, "Account is disabled."), ct);
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "This account has been disabled. Contact an administrator." });
        }

        await _audit.LogAsync(new AuditEntry(user.Username, "UserLoggedIn", nameof(AppUser), user.Username,
            $"Roles: {string.Join(", ", user.Roles)}"), ct);

        return Ok(BuildResult(user));
    }

    /// <summary>Self-service candidate sign-up. New accounts get the Candidate role only.</summary>
    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<ActionResult<AuthResultDto>> Register([FromBody] RegisterRequestDto request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequest(new { message = "Username and password are required." });
        }

        if (request.Password.Length < 6)
        {
            return BadRequest(new { message = "Password must be at least 6 characters." });
        }

        var (registered, user) = await _users.TryRegisterCandidateAsync(request.Username, request.Password, request.DisplayName, request.Email, ct);
        if (!registered || user is null)
        {
            return Conflict(new { message = "That username is already taken." });
        }

        await _audit.LogAsync(new AuditEntry(user.Username, "CandidateRegistered", nameof(AppUser), user.Username,
            "Self-service candidate sign-up."), ct);

        return Ok(BuildResult(user));
    }

    /// <summary>Returns the authenticated user's identity and roles.</summary>
    [HttpGet("me")]
    [Authorize]
    public async Task<ActionResult<UserProfileDto>> Me(CancellationToken ct)
    {
        var user = await _users.FindAsync(_currentUser.Username, ct);
        var roles = User.FindAll(RecruitmentClaims.Role).Select(c => c.Value).Distinct().ToList();

        return Ok(new UserProfileDto(
            _currentUser.Username,
            user?.DisplayName ?? _currentUser.Name,
            roles,
            user?.CandidateId));
    }

    /// <summary>
    /// Administrator-only account creation for staff (Recruiter / RecruitmentAdministrator).
    /// Keeps public self-registration limited to candidates.
    /// </summary>
    [HttpPost("staff")]
    [Authorize(Policy = RecruitmentPolicies.Administrators)]
    public async Task<ActionResult<AuthResultDto>> CreateStaffAccount([FromBody] CreateStaffAccountRequestDto request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequest(new { message = "Username and password are required." });
        }

        if (request.Password.Length < 6)
        {
            return BadRequest(new { message = "Password must be at least 6 characters." });
        }

        var allowedRoles = new[] { RecruitmentRoles.Recruiter, RecruitmentRoles.Administrator };
        var requestedRoles = (request.Roles ?? Array.Empty<string>()).Distinct().ToArray();

        if (requestedRoles.Length == 0 || requestedRoles.Except(allowedRoles).Any())
        {
            return BadRequest(new { message = $"Roles must be a non-empty subset of: {string.Join(", ", allowedRoles)}." });
        }

        var (registered, user) = await _users.TryRegisterStaffAsync(request.Username, request.Password, request.DisplayName, request.Email, requestedRoles, ct);
        if (!registered || user is null)
        {
            return Conflict(new { message = "That username is already taken." });
        }

        await _audit.LogAsync(new AuditEntry(_currentUser.Username, "StaffAccountCreated", nameof(AppUser), user.Username,
            $"Roles: {string.Join(", ", user.Roles)}"), ct);

        return Ok(BuildResult(user));
    }

    /// <summary>Change the authenticated user's password.</summary>
    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequestDto request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.CurrentPassword) || string.IsNullOrWhiteSpace(request.NewPassword))
        {
            return BadRequest(new { message = "Current and new passwords are required." });
        }

        if (request.NewPassword.Length < 6)
        {
            return BadRequest(new { message = "New password must be at least 6 characters." });
        }

        var user = await _users.FindAsync(_currentUser.Username, ct);
        if (user is null || !PasswordHasher.Verify(request.CurrentPassword, user.PasswordHash))
        {
            return BadRequest(new { message = "Current password is incorrect." });
        }

        var updated = await _users.UpdatePasswordAsync(_currentUser.Username, PasswordHasher.Hash(request.NewPassword), ct);
        if (!updated)
        {
            return NotFound(new { message = "User account not found." });
        }

        await _audit.LogAsync(new AuditEntry(_currentUser.Username, "PasswordChanged", nameof(AppUser), _currentUser.Username,
            "User changed their password."), ct);

        return Ok(new { message = "Password updated successfully." });
    }

    private AuthResultDto BuildResult(AppUser user)
    {
        var (token, expires) = _tokens.CreateToken(user);
        return new AuthResultDto(token, user.Username, user.DisplayName, user.Roles, expires, user.CandidateId);
    }
}
