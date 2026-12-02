using System.Text.Json;
using LostSales.Core.Ai;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace LostSales.Infrastructure.Ai;

/// <summary>Classifies Turkish complaint text into a fixed category set and extracts product/size hints.</summary>
public sealed class LlmComplaintClassifier(
    IChatClient chat, KeywordComplaintClassifier fallback, ILogger<LlmComplaintClassifier> logger) : IComplaintClassifier
{
    internal static readonly string SystemPrompt = $$"""
        Bir moda perakende markasına gelen müşteri şikâyetlerini sınıflandırıyorsun.

        Kategoriler:
        - SIZE_UNAVAILABLE: müşteri belirli bir bedeni bulamadı (mağazada veya online)
        - STOCKOUT: ürünün kendisi hiç yok / tükendi (beden belirtmeden)
        - RETURN: iade, para iadesi, değişim
        - GIFT_CARD: hediye kartı, bakiye
        - QUALITY: kumaş, dikiş, yıkama, renk solması
        - DELIVERY: kargo, sipariş gecikmesi, yanlış ürün/beden gönderimi
        - LOYALTY: doğum günü indirimi, puan, kampanya
        - OTHER: diğer her şey

        Yanıtı SADECE şu JSON biçiminde ver, başka hiçbir metin yazma:
        {"category": "<{{string.Join("|", ComplaintCategory.All)}}>", "product": "<ürün adı veya null>", "size": "<beden veya null>"}
        """;

    public async Task<ComplaintClassification> ClassifyAsync(string complaintText, CancellationToken ct = default)
    {
        try
        {
            var response = await chat.GetResponseAsync(
                [new ChatMessage(ChatRole.System, SystemPrompt), new ChatMessage(ChatRole.User, complaintText)],
                new ChatOptions
                {
                    MaxOutputTokens = 120,
                    Temperature = 0f,
                    AdditionalProperties = new() { [MeteredChatClient.FeatureKey] = "COMPLAINT_CLASSIFIER" },
                }, ct);

            return Parse(response.Text) ?? await fallback.ClassifyAsync(complaintText, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "LLM classification failed, using keyword fallback");
            return await fallback.ClassifyAsync(complaintText, ct);
        }
    }

    /// <summary>Tolerant parser: extracts the first JSON object and validates the category.</summary>
    internal static ComplaintClassification? Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var start = raw.IndexOf('{');
        var end = raw.LastIndexOf('}');
        if (start < 0 || end <= start) return null;

        try
        {
            using var doc = JsonDocument.Parse(raw[start..(end + 1)]);
            var root = doc.RootElement;
            var category = root.TryGetProperty("category", out var c) ? c.GetString()?.Trim().ToUpperInvariant() : null;
            if (category is null || !ComplaintCategory.All.Contains(category)) return null;

            return new ComplaintClassification(category, Clean(root, "product"), Clean(root, "size"), FromLlm: true);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Clean(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var e) || e.ValueKind != JsonValueKind.String) return null;
        var s = e.GetString()?.Trim();
        return string.IsNullOrEmpty(s) || s.Equals("null", StringComparison.OrdinalIgnoreCase) ? null : s;
    }
}
