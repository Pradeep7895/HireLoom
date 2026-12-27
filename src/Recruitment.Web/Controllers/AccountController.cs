using System.Security.Claims;
using Recruitment.Application.DTOs;
using Recruitment.Web.Auth;
using Recruitment.Web.Models;
using Recruitment.Web.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Recruitment.Web.Controllers;

/// <summary>Sign-in, candidate self-registration, sign-out and password management for all roles.</summary>
public class AccountController : Controller
{
    private readonly RecruitmentApiClient _api;

    public AccountController(RecruitmentApiClient api) => _api = api;

    [AllowAnonymous]
    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToLanding();
        }

        return View(new LoginViewModel { ReturnUrl = returnUrl });
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        (AuthResultDto? Result, string? Error) outcome;
        try
        {
            outcome = await _api.LoginAsync(new LoginRequestDto(model.Username, model.Password), ct);
        }
        catch (HttpRequestException)
        {
            ModelState.AddModelError(string.Empty, "Backend API unreachable. Start the Recruitment.Api project.");
            return View(model);
        }

        if (outcome.Result is null)
        {
            ModelState.AddModelError(string.Empty, outcome.Error ?? "Invalid username or password.");
            return View(model);
        }

        await SignInAsync(outcome.Result);
        return RedirectAfterAuth(outcome.Result, model.ReturnUrl);
    }

    [AllowAnonymous]
    [HttpGet]
    public IActionResult Register()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToLanding();
        }

        return View(new RegisterViewModel());
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        (AuthResultDto? Result, string? Error) outcome;
        try
        {
            outcome = await _api.RegisterAsync(
                new RegisterRequestDto(model.Username, model.Password, model.DisplayName, model.Email), ct);
        }
        catch (HttpRequestException)
        {
            ModelState.AddModelError(string.Empty, "Backend API unreachable. Start the Recruitment.Api project.");
            return View(model);
        }

        if (outcome.Result is null)
        {
            ModelState.AddModelError(string.Empty, outcome.Error ?? "Registration failed.");
            return View(model);
        }

        await SignInAsync(outcome.Result);
        return RedirectToAction("Index", "Portal");
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction(nameof(Login));
    }

    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(
        string currentPassword,
        string newPassword,
        string confirmPassword,
        string? returnUrl = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(currentPassword) || string.IsNullOrWhiteSpace(newPassword))
        {
            TempData["Error"] = "Current and new passwords are required.";
        }
        else if (newPassword.Length < 6)
        {
            TempData["Error"] = "New password must be at least 6 characters.";
        }
        else if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
        {
            TempData["Error"] = "New password and confirmation do not match.";
        }
        else
        {
            var (ok, error) = await _api.ChangePasswordAsync(new ChangePasswordRequestDto(currentPassword, newPassword), ct);
            TempData[ok ? "Message" : "Error"] = ok
                ? "Your password has been updated successfully."
                : error ?? "Could not change password.";
        }

        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return Redirect(returnUrl);
        }

        return RedirectToLanding();
    }

    [AllowAnonymous]
    [HttpGet]
    public IActionResult AccessDenied() => View();

    private async Task SignInAsync(AuthResultDto auth)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, auth.DisplayName),
            new("username", auth.Username),
            new(RecruitmentApiClient.AccessTokenClaim, auth.Token)
        };

        claims.AddRange(auth.Roles.Select(r => new Claim(ClaimTypes.Role, r)));

        if (auth.CandidateId is { } candidateId)
        {
            claims.Add(new Claim("candidate_id", candidateId.ToString()));
        }

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var properties = new AuthenticationProperties
        {
            IsPersistent = true,
            ExpiresUtc = auth.ExpiresAtUtc
        };

        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity), properties);
    }

    private IActionResult RedirectAfterAuth(AuthResultDto auth, string? returnUrl)
    {
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return Redirect(returnUrl);
        }

        return IsRecruiter(auth.Roles)
            ? RedirectToAction("Index", "Home")
            : RedirectToAction("Index", "Portal");
    }

    private IActionResult RedirectToLanding() =>
        User.IsInRole(WebRoles.Recruiter) || User.IsInRole(WebRoles.Administrator)
            ? RedirectToAction("Index", "Home")
            : RedirectToAction("Index", "Portal");

    private static bool IsRecruiter(IEnumerable<string> roles) =>
        roles.Any(r => r is WebRoles.Recruiter or WebRoles.Administrator);
}
