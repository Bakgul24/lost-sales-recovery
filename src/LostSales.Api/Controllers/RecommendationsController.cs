using LostSales.Api.Auth;
using LostSales.Core.ReadModels;
using LostSales.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc;

namespace LostSales.Api.Controllers;

[ApiController]
[Route("api/recommendations")]
public sealed class RecommendationsController(RecommendationStore store) : ControllerBase
{
    /// <summary>Transfer recommendations, highest priority first.</summary>
    /// <param name="status">Pending, Approved, Rejected, Expired, Executed</param>
    /// <param name="storeId">Only transfers from or to this store</param>
    /// <param name="top">Max rows (1-500)</param>
    [HttpGet]
    public Task<IReadOnlyList<RecommendationView>> List(
        [FromQuery] string? status = "Pending", [FromQuery] int? storeId = null, [FromQuery] int top = 50, CancellationToken ct = default) =>
        store.ListAsync(HttpContext.Caller().Context, status, storeId, Math.Clamp(top, 1, 500), ct);

    [HttpGet("{id:int}")]
    public async Task<ActionResult<RecommendationView>> Get(int id, CancellationToken ct) =>
        await store.GetAsync(HttpContext.Caller().Context, id, ct) is { } r ? r : NotFound();

    /// <summary>Approve: creates the transfer order. Called from the n8n approval message or the dashboard.</summary>
    [HttpPost("{id:int}/approve")]
    public Task<IActionResult> Approve(int id, [FromBody] DecisionRequest? body, CancellationToken ct) => Decide(id, true, body, ct);

    [HttpPost("{id:int}/reject")]
    public Task<IActionResult> Reject(int id, [FromBody] DecisionRequest? body, CancellationToken ct) => Decide(id, false, body, ct);

    private async Task<IActionResult> Decide(int id, bool approve, DecisionRequest? body, CancellationToken ct)
    {
        var caller = HttpContext.Caller();
        var decidedBy = string.IsNullOrWhiteSpace(body?.DecidedBy) ? caller.UserName : body.DecidedBy!;

        return await store.DecideAsync(caller.Context, id, approve, decidedBy, ct) switch
        {
            DecisionOutcome.Ok => Ok(await store.GetAsync(caller.Context, id, ct)),
            DecisionOutcome.NotPending => Conflict(new { error = "Recommendation is no longer pending." }),
            _ => NotFound(),
        };
    }
}

public sealed record DecisionRequest(string? DecidedBy, string? Note);
