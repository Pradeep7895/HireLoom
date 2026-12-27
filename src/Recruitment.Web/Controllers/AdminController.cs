using Recruitment.Application.DTOs;
using Recruitment.Web.Auth;
using Recruitment.Web.Models;
using Recruitment.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Recruitment.Web.Controllers;

/// <summary>Administrator-only screens, e.g. creating staff (Recruiter/Admin) accounts.</summary>
[Authorize(Roles = WebRoles.Administrator)]
public class AdminController : Controller
{
    private readonly RecruitmentApiClient _api;

    public AdminController(RecruitmentApiClient api) => _api = api;

    [HttpGet]
    public async Task<IActionResult> System(CancellationToken ct = default)
    {
        try
        {
            var overview = await _api.GetSystemOverviewAsync(ct);
            if (overview is null)
            {
                TempData["Error"] = "Could not load system overview.";
            }

            return View(overview);
        }
        catch (HttpRequestException ex)
        {
            TempData["Error"] = $"Backend API unreachable: {ex.Message}.";
            return View(null);
        }
    }

    [HttpPost]
    public async Task<IActionResult> TestAi(CancellationToken ct)
    {
        var result = await _api.TestAiConnectionAsync(ct);
        return result is null ? BadRequest(new { message = "AI test failed." }) : Ok(result);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RebuildEmbeddings(CancellationToken ct)
    {
        var result = await _api.RebuildEmbeddingsAsync(ct);
        TempData[result is not null ? "Message" : "Error"] = result is not null
            ? $"Vector index checked: rebuilt {result.RebuiltCount} missing embedding(s) ({result.AlreadyIndexedCount} already indexed)."
            : "Could not rebuild vector embeddings.";
        return RedirectToAction(nameof(System));
    }

    [HttpGet]
    public async Task<IActionResult> DownloadBackup(CancellationToken ct)
    {
        var file = await _api.DownloadDatabaseBackupAsync(ct);
        if (file is null)
        {
            TempData["Error"] = "Database backup is not available.";
            return RedirectToAction(nameof(System));
        }

        return File(file.Value.Bytes, "application/octet-stream", file.Value.FileName);
    }

    [HttpGet]
    public async Task<IActionResult> Users(string? search = null, string tab = "all", CancellationToken ct = default)
    {
        var activeTab = string.IsNullOrWhiteSpace(tab) ? "all" : tab.ToLowerInvariant();
        var vm = new AdminUsersViewModel
        {
            Search = search ?? string.Empty,
            ActiveTab = activeTab
        };

        try
        {
            vm.AllUsers = await _api.ListAdminUsersAsync(null, null, ct);
            vm.Users = await _api.ListAdminUsersAsync(search, activeTab == "all" ? null : activeTab, ct);
            vm.SecurityEvents = await _api.GetSecurityEventsAsync(40, ct);
        }
        catch (HttpRequestException ex)
        {
            TempData["Error"] = $"Backend API unreachable: {ex.Message}.";
        }

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateRoles(string username, List<string> roles, string? search, string tab = "all", CancellationToken ct = default)
    {
        var (ok, error) = await _api.UpdateUserRolesAsync(username, roles ?? new List<string>(), ct);
        TempData[ok ? "Message" : "Error"] = ok
            ? $"Updated roles for '{username}'."
            : error ?? "Could not update roles.";
        return RedirectToAction(nameof(Users), new { search, tab });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetStatus(string username, bool isDisabled, string? search, string tab = "all", CancellationToken ct = default)
    {
        var (ok, error) = await _api.SetUserStatusAsync(username, isDisabled, ct);
        TempData[ok ? "Message" : "Error"] = ok
            ? $"Account '{username}' {(isDisabled ? "disabled" : "re-enabled")}."
            : error ?? "Could not update account status.";
        return RedirectToAction(nameof(Users), new { search, tab });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(string username, string newPassword, string? search, string tab = "all", CancellationToken ct = default)
    {
        var (ok, error) = await _api.AdminResetPasswordAsync(username, newPassword, ct);
        TempData[ok ? "Message" : "Error"] = ok
            ? $"Temporary password set for '{username}'."
            : error ?? "Could not reset password.";
        return RedirectToAction(nameof(Users), new { search, tab });
    }

    [HttpGet]
    public async Task<IActionResult> Trace(string? entityType = null, string? entityId = null, string? actor = null, CancellationToken ct = default)
    {
        var vm = new EntityTraceViewModel
        {
            EntityType = entityType,
            EntityId = entityId,
            Actor = actor
        };

        try
        {
            vm.Facets = await _api.GetAuditFacetsAsync(ct);
            if (!string.IsNullOrWhiteSpace(entityType)
                || !string.IsNullOrWhiteSpace(entityId)
                || !string.IsNullOrWhiteSpace(actor))
            {
                vm.Events = await _api.GetAuditTraceAsync(entityType, entityId, actor, ct);
            }
        }
        catch (HttpRequestException ex)
        {
            TempData["Error"] = $"Backend API unreachable: {ex.Message}.";
        }

        return View(vm);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReprocessFromError(Guid id, CancellationToken ct)
    {
        var (result, error) = await _api.ReprocessResumeAsync(id, ct);
        TempData[result is not null ? "Message" : "Error"] = result is not null
            ? $"Re-processed resume for {result.CandidateName} (status: {result.Status})."
            : error ?? "Could not re-process resume.";
        return RedirectToAction("Analytics", "Home", new { tab = "errors" });
    }

    [HttpGet]
    public IActionResult CreateStaff() => View(new CreateStaffAccountViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateStaff(CreateStaffAccountViewModel model, CancellationToken ct)
    {
        var roles = SelectedRoles(model);
        if (roles.Count == 0)
        {
            ModelState.AddModelError(string.Empty, "Select at least one role.");
        }

        if (!ModelState.IsValid)
        {
            return View(model);
        }

        (AuthResultDto? Result, string? Error) outcome;
        try
        {
            outcome = await _api.CreateStaffAccountAsync(
                new CreateStaffAccountRequestDto(model.Username, model.Password, model.DisplayName, model.Email, roles), ct);
        }
        catch (HttpRequestException)
        {
            ModelState.AddModelError(string.Empty, "Backend API unreachable. Start the Recruitment.Api project.");
            return View(model);
        }

        if (outcome.Result is null)
        {
            ModelState.AddModelError(string.Empty, outcome.Error ?? "Staff account creation failed.");
            return View(model);
        }

        TempData["Message"] = $"Staff account '{outcome.Result.Username}' created with roles: {string.Join(", ", outcome.Result.Roles)}.";
        return RedirectToAction(nameof(CreateStaff));
    }

    private static List<string> SelectedRoles(CreateStaffAccountViewModel model)
    {
        var roles = new List<string>();
        if (model.IsRecruiter)
        {
            roles.Add(WebRoles.Recruiter);
        }

        if (model.IsAdministrator)
        {
            roles.Add(WebRoles.Administrator);
        }

        return roles;
    }
}
