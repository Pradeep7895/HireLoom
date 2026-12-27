using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Recruitment.Api.Auth;
using Recruitment.Application.Abstractions.Audit;
using Recruitment.Application.Common;
using Recruitment.Application.DTOs;
using Recruitment.Application.Features.Audit;
using Recruitment.Application.Mapping;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Recruitment.Api.Controllers;

/// <summary>Audit APIs — searchable trail, facets, end-to-end entity trace, and CSV/JSON export (admins only).</summary>
[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = RecruitmentPolicies.Administrators)]
public class AuditController : ControllerBase
{
    private readonly IQueryHandler<GetAuditTrailQuery, IReadOnlyList<AuditEntryDto>> _audit;
    private readonly IAuditLogger _logger;

    public AuditController(
        IQueryHandler<GetAuditTrailQuery, IReadOnlyList<AuditEntryDto>> audit,
        IAuditLogger logger)
    {
        _audit = audit;
        _logger = logger;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AuditEntryDto>>> Get([FromQuery] int count = 100, CancellationToken ct = default)
        => Ok(await _audit.HandleAsync(new GetAuditTrailQuery(count), ct));

    /// <summary>Multi-facet server-side search and pagination across all audit entries.</summary>
    [HttpGet("search")]
    public async Task<ActionResult<AuditPageDto>> Search(
        [FromQuery] string? search = null,
        [FromQuery] string? action = null,
        [FromQuery] string? entityType = null,
        [FromQuery] string? entityId = null,
        [FromQuery] string? actor = null,
        [FromQuery] DateTimeOffset? fromUtc = null,
        [FromQuery] DateTimeOffset? toUtc = null,
        [FromQuery] bool failuresOnly = false,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        var clampedPage = Math.Max(1, page);
        var clampedSize = Math.Clamp(pageSize, 1, 200);
        var query = new AuditQueryDto
        {
            Search = search,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Actor = actor,
            FromUtc = fromUtc,
            ToUtc = toUtc,
            FailuresOnly = failuresOnly,
            Page = clampedPage,
            PageSize = clampedSize
        };

        var (items, totalCount, failureCount) = await _logger.QueryAsync(query, ct);
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)clampedSize));

        return Ok(new AuditPageDto(
            items.Select(e => e.ToDto()).ToList(),
            totalCount,
            clampedPage,
            clampedSize,
            totalPages,
            failureCount));
    }

    /// <summary>Returns distinct actions, entity types, and recent entities for filter dropdowns &amp; trace chips.</summary>
    [HttpGet("facets")]
    public async Task<ActionResult<AuditFacetsDto>> Facets(CancellationToken ct = default)
        => Ok(await _logger.GetFacetsAsync(ct));

    /// <summary>Returns the chronological end-to-end trace timeline for an entity or actor.</summary>
    [HttpGet("trace")]
    public async Task<ActionResult<IReadOnlyList<AuditEntryDto>>> Trace(
        [FromQuery] string? entityType = null,
        [FromQuery] string? entityId = null,
        [FromQuery] string? actor = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(entityType)
            && string.IsNullOrWhiteSpace(entityId)
            && string.IsNullOrWhiteSpace(actor))
        {
            return Ok(Array.Empty<AuditEntryDto>());
        }

        var entries = await _logger.GetTraceAsync(entityType, entityId, actor, ct);
        return Ok(entries.Select(e => e.ToDto()).ToList());
    }

    /// <summary>Exports filtered audit entries as CSV or JSON (up to 5,000 rows).</summary>
    [HttpGet("export")]
    public async Task<IActionResult> Export(
        [FromQuery] string format = "csv",
        [FromQuery] string? search = null,
        [FromQuery] string? action = null,
        [FromQuery] string? entityType = null,
        [FromQuery] string? entityId = null,
        [FromQuery] string? actor = null,
        [FromQuery] DateTimeOffset? fromUtc = null,
        [FromQuery] DateTimeOffset? toUtc = null,
        [FromQuery] bool failuresOnly = false,
        CancellationToken ct = default)
    {
        var query = new AuditQueryDto
        {
            Search = search,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Actor = actor,
            FromUtc = fromUtc,
            ToUtc = toUtc,
            FailuresOnly = failuresOnly,
            Page = 1,
            PageSize = 5000
        };

        var (items, _, _) = await _logger.QueryAsync(query, ct);
        var dtos = items.Select(e => e.ToDto()).ToList();

        if (string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
        {
            var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(dtos, new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                WriteIndented = true,
                Converters = { new JsonStringEnumConverter() }
            });
            return File(jsonBytes, "application/json", "audit-trail.json");
        }

        var sb = new StringBuilder();
        sb.AppendLine("TimestampUtc,Actor,Action,EntityType,EntityId,Details");
        foreach (var e in dtos)
        {
            sb.AppendLine(string.Join(",",
                Csv(e.TimestampUtc.ToString("O")),
                Csv(e.Actor),
                Csv(e.Action),
                Csv(e.EntityType),
                Csv(e.EntityId),
                Csv(e.Details)));
        }

        return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", "audit-trail.csv");
    }

    private static string Csv(string? value) => $"\"{(value ?? string.Empty).Replace("\"", "\"\"")}\"";
}
