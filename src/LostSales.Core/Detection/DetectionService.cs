using LostSales.Core.Ai;
using LostSales.Core.Planning;
using Microsoft.Extensions.Logging;

namespace LostSales.Core.Detection;

public sealed class DetectionOptions
{
    /// <summary>Days of history scanned per run.</summary>
    public int LookbackDays { get; init; } = 30;

    /// <summary>Only the top-N recommendations are explained by the LLM; the rest use a template (cost control).</summary>
    public int MaxLlmExplanationsPerRun { get; init; } = 30;
}

public sealed record DetectionResult(
    int RunId, DateTime From, DateTime To,
    IReadOnlyList<LostSalesBySource> LostSales,
    int RecommendationCount, decimal RecommendedRevenue)
{
    public decimal TotalLostRevenue => LostSales.Sum(s => s.LostRevenue);
}

/// <summary>
/// One end-to-end run: detect lost sales -> plan transfers -> explain the top ones -> save.
/// Triggered nightly by the Worker or on demand by n8n / the API.
/// </summary>
public sealed class DetectionService(
    ILostSalesRepository repository,
    TransferPlanner planner,
    ITransferExplainer llmExplainer,
    TemplateTransferExplainer templateExplainer,
    DetectionOptions options,
    ILogger<DetectionService> logger)
{
    public async Task<DetectionResult> RunAsync(string triggeredBy, CancellationToken ct = default)
    {
        var to = await repository.GetLatestBusinessDateAsync(ct);
        var from = to.AddDays(-(options.LookbackDays - 1));
        var runId = await repository.StartRunAsync(from, to, triggeredBy, ct);
        logger.LogInformation("Detection run {RunId} started ({From:d} - {To:d}) by {TriggeredBy}", runId, from, to, triggeredBy);

        try
        {
            var lost = await repository.DetectLostSalesAsync(runId, from, to, ct);

            var positions = await repository.GetPositionsAsync(ct);
            var drafts = planner.Plan(positions);

            var explained = new List<(TransferRecommendationDraft, string)>(drafts.Count);
            for (var i = 0; i < drafts.Count; i++)
            {
                var explainer = i < options.MaxLlmExplanationsPerRun ? llmExplainer : templateExplainer;
                explained.Add((drafts[i], await explainer.ExplainAsync(drafts[i], ct)));
            }

            await repository.SaveRecommendationsAsync(runId, explained, ct);
            await repository.CompleteRunAsync(runId, ct);

            var result = new DetectionResult(runId, from, to, lost, drafts.Count, drafts.Sum(d => d.ExpectedRevenue));
            logger.LogInformation("Run {RunId}: lost {Lost:N0} TL, {Count} transfers worth {Rev:N0} TL",
                runId, result.TotalLostRevenue, result.RecommendationCount, result.RecommendedRevenue);
            return result;
        }
        catch (Exception ex)
        {
            await repository.FailRunAsync(runId, ex.Message, CancellationToken.None);
            logger.LogError(ex, "Detection run {RunId} failed", runId);
            throw;
        }
    }
}
