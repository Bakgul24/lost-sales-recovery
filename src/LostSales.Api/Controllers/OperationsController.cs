using LostSales.Api.Auth;
using LostSales.Core.Detection;
using LostSales.Core.ReadModels;
using LostSales.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc;

namespace LostSales.Api.Controllers;

/// <summary>Operational endpoints: trigger runs, triage complaints, monitor AI cost.</summary>
[ApiController]
[Route("api")]
public sealed class OperationsController(
    DetectionService detection, DashboardQueries queries, ComplaintTriage triage) : ControllerBase
{
    /// <summary>Runs detection + planning now (HQ or service key only).</summary>
    [HttpPost("detection/run")]
    public async Task<ActionResult<DetectionResult>> RunDetection(CancellationToken ct)
    {
        if (!IsHqOrSystem()) return HqOnly();
        return await detection.RunAsync(HttpContext.Caller().UserName == "system" ? "Api" : "Manual", ct);
    }

    [HttpGet("detection/runs")]
    public Task<IReadOnlyList<DetectionRunView>> Runs([FromQuery] int top = 20, CancellationToken ct = default) =>
        queries.GetRunsAsync(Math.Clamp(top, 1, 200), ct);

    /// <summary>Classifies not-yet-classified complaints with the LLM (keyword fallback without an API key).</summary>
    [HttpPost("complaints/classify")]
    public async Task<ActionResult<TriageResult>> Classify([FromQuery] int limit = 50, CancellationToken ct = default)
    {
        if (!IsHqOrSystem()) return HqOnly();
        return await triage.ClassifyPendingAsync(Math.Clamp(limit, 1, 500), ct);
    }

    [HttpGet("complaints/summary")]
    public Task<IReadOnlyList<ComplaintSummary>> ComplaintSummary(CancellationToken ct) => queries.GetComplaintSummaryAsync(ct);

    /// <summary>What customers search for but we don't sell (zero-result searches).</summary>
    [HttpGet("insights/demand-gaps")]
    public Task<IReadOnlyList<DemandGap>> DemandGaps([FromQuery] int top = 10, CancellationToken ct = default) =>
        queries.GetDemandGapsAsync(Math.Clamp(top, 1, 100), ct);

    /// <summary>LLM calls, tokens and USD cost per feature.</summary>
    [HttpGet("ai/usage")]
    public Task<IReadOnlyList<AiUsageByFeature>> AiUsage([FromQuery] int days = 30, CancellationToken ct = default) =>
        queries.GetAiUsageAsync(Math.Clamp(days, 1, 365), ct);

    /// <summary>Application users (head office only).</summary>
    [HttpGet("users")]
    public async Task<ActionResult<IReadOnlyList<AppUser>>> Users([FromServices] UserDirectory users, CancellationToken ct) =>
        IsHqOrSystem() ? Ok(await users.ListAsync(ct)) : HqOnly();

    private bool IsHqOrSystem() => HttpContext.Caller() is { Role: "HQ" or "System" };

    // Forbid() needs an authentication scheme; this demo uses header identity, so answer 403 directly
    private ObjectResult HqOnly() => StatusCode(StatusCodes.Status403Forbidden, new { error = "Only HQ users or the service key can do this." });
}
