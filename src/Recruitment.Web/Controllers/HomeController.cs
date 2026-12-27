using Recruitment.Application.DTOs;
using Recruitment.Web.Auth;
using Recruitment.Web.Models;
using Recruitment.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Recruitment.Web.Controllers;

/// <summary>Recruiter Dashboard and Admin Audit Explorer screens.</summary>
[Authorize]
public class HomeController : Controller
{
    private readonly RecruitmentApiClient _api;

    public HomeController(RecruitmentApiClient api) => _api = api;

    public async Task<IActionResult> Index(CancellationToken ct)
    {
        // Candidates get their own portal; the dashboard is a recruiter surface.
        if (User.IsInRole(WebRoles.Candidate)
            && !(User.IsInRole(WebRoles.Recruiter) || User.IsInRole(WebRoles.Administrator)))
        {
            return RedirectToAction("Index", "Portal");
        }

        var vm = new DashboardViewModel();
        try
        {
            vm.Candidates = await _api.GetCandidatesAsync(ct);
            vm.Jobs = await _api.GetJobDescriptionsAsync(includeClosed: true, ct);
            vm.Applications = await _api.GetAllApplicationsAsync(null, ct);
            vm.Evaluations = await _api.GetAllEvaluationsAsync(ct);
            vm.Resumes = await _api.ListAllResumesAsync(null, null, ct);
            vm.ApiReachable = true;
            // Best-effort: audit trail is admin-only server-side; GetAuditAsync already
            // swallows unauthorized/unreachable responses and returns an empty list.
            vm.RecentActivity = await _api.GetAuditAsync(8, ct);
        }
        catch (Exception ex)
        {
            vm.ApiReachable = false;
            vm.Error = ex.Message;
        }

        return View(vm);
    }

    [Authorize(Roles = WebRoles.Administrator)]
    public async Task<IActionResult> Analytics(
        string? search = null,
        string? auditAction = null,
        string? entityType = null,
        string? entityId = null,
        string? actor = null,
        string dateRange = "all",
        DateTime? from = null,
        DateTime? to = null,
        bool failuresOnly = false,
        int page = 1,
        int pageSize = 50,
        string tab = "explorer",
        CancellationToken ct = default)
    {
        var (fromUtc, toUtc) = ResolveDateRange(dateRange, from, to);
        var query = new AuditQueryDto
        {
            Search = search,
            Action = auditAction,
            EntityType = entityType,
            EntityId = entityId,
            Actor = actor,
            FromUtc = fromUtc,
            ToUtc = toUtc,
            FailuresOnly = failuresOnly,
            Page = Math.Max(1, page),
            PageSize = Math.Clamp(pageSize, 10, 200)
        };

        var vm = new AuditExplorerViewModel
        {
            Query = query,
            DateRange = string.IsNullOrWhiteSpace(dateRange) ? "all" : dateRange,
            ActiveTab = string.Equals(tab, "errors", StringComparison.OrdinalIgnoreCase) ? "errors" : "explorer"
        };

        try
        {
            vm.Page = await _api.SearchAuditAsync(query, ct);
            vm.ErrorsPage = await _api.SearchAuditAsync(new AuditQueryDto
            {
                FailuresOnly = true,
                Page = 1,
                PageSize = 50
            }, ct);
            vm.Facets = await _api.GetAuditFacetsAsync(ct);
        }
        catch (HttpRequestException ex)
        {
            TempData["Error"] = $"Backend API unreachable: {ex.Message}.";
        }

        ViewBag.FromDate = from?.ToString("yyyy-MM-dd") ?? "";
        ViewBag.ToDate = to?.ToString("yyyy-MM-dd") ?? "";
        return View(vm);
    }

    [Authorize(Roles = WebRoles.Administrator)]
    [HttpGet]
    public async Task<IActionResult> ExportAudit(
        string format = "csv",
        string? search = null,
        string? auditAction = null,
        string? entityType = null,
        string? entityId = null,
        string? actor = null,
        string dateRange = "all",
        DateTime? from = null,
        DateTime? to = null,
        bool failuresOnly = false,
        CancellationToken ct = default)
    {
        var (fromUtc, toUtc) = ResolveDateRange(dateRange, from, to);
        var query = new AuditQueryDto
        {
            Search = search,
            Action = auditAction,
            EntityType = entityType,
            EntityId = entityId,
            Actor = actor,
            FromUtc = fromUtc,
            ToUtc = toUtc,
            FailuresOnly = failuresOnly
        };

        var file = await _api.ExportAuditAsync(format, query, ct);
        if (file is null)
        {
            TempData["Error"] = "Could not export audit trail.";
            return RedirectToAction(nameof(Analytics));
        }

        return File(file.Value.Bytes, file.Value.ContentType, file.Value.FileName);
    }

    private static (DateTimeOffset? FromUtc, DateTimeOffset? ToUtc) ResolveDateRange(string dateRange, DateTime? from, DateTime? to)
    {
        var now = DateTimeOffset.UtcNow;
        return (dateRange?.ToLowerInvariant()) switch
        {
            "today" => (new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero), now),
            "7d" => (now.AddDays(-7), now),
            "30d" => (now.AddDays(-30), now),
            "custom" => (
                from.HasValue ? new DateTimeOffset(DateTime.SpecifyKind(from.Value.Date, DateTimeKind.Utc)) : null,
                to.HasValue ? new DateTimeOffset(DateTime.SpecifyKind(to.Value.Date.AddDays(1).AddTicks(-1), DateTimeKind.Utc)) : null),
            _ => (null, null)
        };
    }

    [AllowAnonymous]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error() => View();
}
