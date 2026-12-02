using System.Diagnostics;
using Dapper;
using LostSales.Infrastructure.Data;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace LostSales.Infrastructure.Ai;

/// <summary>
/// Decorator around any IChatClient that records every call (feature, tokens, USD cost, latency, success)
/// into analytics.AiUsageLog. Callers tag the call with <see cref="FeatureKey"/> in ChatOptions.AdditionalProperties.
/// </summary>
public sealed class MeteredChatClient(
    IChatClient inner, string model, SqlConnectionFactory db, ILogger<MeteredChatClient> logger)
    : DelegatingChatClient(inner)
{
    public const string FeatureKey = "lsr.feature";

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var feature = options?.AdditionalProperties?.TryGetValue(FeatureKey, out var f) == true ? f?.ToString() : null;
        var sw = Stopwatch.StartNew();
        try
        {
            var response = await base.GetResponseAsync(messages, options, cancellationToken);
            await RecordAsync(feature, response.Usage?.InputTokenCount ?? 0, response.Usage?.OutputTokenCount ?? 0,
                              (int)sw.ElapsedMilliseconds, succeeded: true, error: null);
            return response;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await RecordAsync(feature, 0, 0, (int)sw.ElapsedMilliseconds, succeeded: false, error: ex.Message);
            throw;
        }
    }

    private async Task RecordAsync(string? feature, long input, long output, int latencyMs, bool succeeded, string? error)
    {
        try
        {
            await using var cn = await db.OpenAsync(UserContext.System);
            await cn.ExecuteAsync("""
                INSERT analytics.AiUsageLog (Feature, Model, InputTokens, OutputTokens, CostUsd, LatencyMs, Succeeded, ErrorMessage)
                VALUES (@feature, @model, @input, @output, @cost, @latencyMs, @succeeded, LEFT(@error, 500))
                """,
                new { feature = feature ?? "UNTAGGED", model, input, output,
                      cost = AiPricing.Cost(model, input, output), latencyMs, succeeded, error });
        }
        catch (Exception ex)
        {
            // Metering must never break the business call
            logger.LogWarning(ex, "Could not record AI usage");
        }
    }
}
