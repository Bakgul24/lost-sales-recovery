namespace LostSales.Infrastructure.Ai;

public sealed class AiOptions
{
    public const string Section = "Ai";

    /// <summary>Claude API key. Falls back to the ANTHROPIC_API_KEY environment variable.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Cheapest capable model is enough for short explanations and classification.</summary>
    public string Model { get; set; } = "claude-haiku-5-5";

    public int MaxOutputTokens { get; set; } = 400;

    public string? ResolvedApiKey =>
        !string.IsNullOrWhiteSpace(ApiKey) ? ApiKey : Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ResolvedApiKey);
}

/// <summary>USD per million tokens (https://platform.claude.com/docs/en/about-claude/pricing).</summary>
public static class AiPricing
{
    private static readonly Dictionary<string, (decimal Input, decimal Output)> PerMillion = new()
    {
        ["claude-haiku-5-5"] = (0.10m, 0.50m),
        ["claude-sonnet-5-5"] = (2m, 10m),
        ["claude-opus-5-5"] = (4m, 20m),
    };

    public static decimal Cost(string model, long inputTokens, long outputTokens)
    {
        var (input, output) = PerMillion.GetValueOrDefault(model, (2m, 10m));
        return (inputTokens * input + outputTokens * output) / 1_000_000m;
    }
}
