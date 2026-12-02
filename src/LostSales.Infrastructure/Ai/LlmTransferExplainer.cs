using System.Globalization;
using LostSales.Core.Ai;
using LostSales.Core.Planning;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace LostSales.Infrastructure.Ai;

/// <summary>
/// Asks the LLM to turn the planner's numbers into a 2-3 sentence explanation a store manager can
/// approve with confidence. All figures come from the planner; the model only writes, it never decides.
/// </summary>
public sealed class LlmTransferExplainer(IChatClient chat, AiOptions options, ILogger<LlmTransferExplainer> logger)
    : ITransferExplainer
{
    internal const string SystemPrompt = """
        Sen bir moda perakende zincirinde stok planlama asistanısın.
        Görevin: mağazalar arası transfer önerisini, onaylayacak mağaza müdürü için 2-3 cümlede Türkçe açıklamak.

        Kurallar:
        - SADECE verilen rakamları kullan. Yeni rakam, yüzde veya tahmin uydurma.
        - Önce sorunu (kaçan satış), sonra çözümü (transfer), sonra kazancı söyle.
        - Para birimini "TL" yaz, binlik ayırıcı nokta olsun (örn. 12.500 TL).
        - Samimi ama profesyonel ol. Emoji, madde işareti, başlık kullanma.
        - En fazla 60 kelime.
        """;

    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    public async Task<string> ExplainAsync(TransferRecommendationDraft d, CancellationToken ct = default)
    {
        try
        {
            var response = await chat.GetResponseAsync(
                [new ChatMessage(ChatRole.System, SystemPrompt), new ChatMessage(ChatRole.User, BuildFacts(d))],
                new ChatOptions
                {
                    MaxOutputTokens = options.MaxOutputTokens,
                    Temperature = 0.3f,
                    AdditionalProperties = new() { [MeteredChatClient.FeatureKey] = "TRANSFER_REASONING" },
                }, ct);

            var text = response.Text.Trim();
            return string.IsNullOrWhiteSpace(text) ? TemplateTransferExplainer.Explain(d) : text;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "LLM explanation failed, falling back to template");
            return TemplateTransferExplainer.Explain(d);
        }
    }

    internal static string BuildFacts(TransferRecommendationDraft d) => string.Create(Tr, $"""
        Ürün: {d.To.ProductName} ({d.To.ProductCode}), beden {d.To.SizeCode}, etiket fiyatı {d.To.RetailPrice:N0} TL
        Alıcı mağaza: {d.To.StoreName} | stok {d.To.OnHandQty} adet | günlük talep {d.To.AvgDailyDemand:0.##} adet | son 14 günde stoksuz gün: {d.To.StockoutDays14}
        Verici mağaza: {d.From.StoreName} | stok {d.From.OnHandQty} adet | günlük talep {d.From.AvgDailyDemand:0.##} adet | stok yeterliliği: {(d.From.WeeksOfCover is { } w ? w.ToString("0.#", Tr) + " hafta" : "satış yok")}
        Önerilen transfer: {d.Qty} adet ({(d.IsCrossRegion ? "bölgeler arası" : "aynı bölge içi")})
        Beklenen ciro: {d.ExpectedRevenue:N0} TL | transfer maliyeti: {d.TransferCost:N0} TL | net katkı: {d.ExpectedNetBenefit:N0} TL
        """);
}
