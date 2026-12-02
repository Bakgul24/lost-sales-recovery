using LostSales.Core.Domain;
using LostSales.Core.Planning;

namespace LostSales.Core.Detection;

public interface ILostSalesRepository
{
    Task<DateTime> GetLatestBusinessDateAsync(CancellationToken ct = default);
    Task<int> StartRunAsync(DateTime from, DateTime to, string triggeredBy, CancellationToken ct = default);
    Task<IReadOnlyList<LostSalesBySource>> DetectLostSalesAsync(int runId, DateTime from, DateTime to, CancellationToken ct = default);
    Task<IReadOnlyList<StoreSkuPosition>> GetPositionsAsync(CancellationToken ct = default);
    Task SaveRecommendationsAsync(int runId, IEnumerable<(TransferRecommendationDraft Draft, string Reasoning)> items, CancellationToken ct = default);
    Task CompleteRunAsync(int runId, CancellationToken ct = default);
    Task FailRunAsync(int runId, string error, CancellationToken ct = default);
}

public sealed record LostSalesBySource(string Source, decimal LostUnits, decimal LostRevenue);
