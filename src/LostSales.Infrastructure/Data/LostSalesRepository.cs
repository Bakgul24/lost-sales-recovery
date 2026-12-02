using System.Data;
using Dapper;
using LostSales.Core.Detection;
using LostSales.Core.Domain;
using LostSales.Core.Planning;

namespace LostSales.Infrastructure.Data;

/// <summary>Data access for detection runs. Always runs as the system identity (nightly job).</summary>
public sealed class LostSalesRepository(SqlConnectionFactory factory) : ILostSalesRepository
{
    public async Task<DateTime> GetLatestBusinessDateAsync(CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(UserContext.System, ct);
        return await cn.ExecuteScalarAsync<DateTime>("SELECT MAX(SnapshotDate) FROM retail.InventoryDaily");
    }

    public async Task<int> StartRunAsync(DateTime from, DateTime to, string triggeredBy, CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(UserContext.System, ct);
        return await cn.ExecuteScalarAsync<int>("""
            INSERT analytics.DetectionRun (PeriodStart, PeriodEnd, TriggeredBy)
            OUTPUT INSERTED.RunId VALUES (@from, @to, @triggeredBy)
            """, new { from, to, triggeredBy });
    }

    public async Task<IReadOnlyList<LostSalesBySource>> DetectLostSalesAsync(int runId, DateTime from, DateTime to, CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(UserContext.System, ct);
        var rows = await cn.QueryAsync<LostSalesBySource>(new CommandDefinition(
            "analytics.usp_DetectLostSales",
            new { RunId = runId, FromDate = from, ToDate = to },
            commandType: CommandType.StoredProcedure, commandTimeout: 300, cancellationToken: ct));
        return rows.ToList();
    }

    public async Task<IReadOnlyList<StoreSkuPosition>> GetPositionsAsync(CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(UserContext.System, ct);
        var rows = await cn.QueryAsync<StoreSkuPosition>(new CommandDefinition("""
            SELECT p.AsOfDate, p.StoreId, p.StoreCode, p.StoreName, r.RegionCode, p.VariantId, p.ProductId,
                   p.ProductCode, p.ProductName, p.SizeCode, p.RetailPrice, p.OnHandQty,
                   CAST(p.AvgDailyDemand AS DECIMAL(10,3)) AS AvgDailyDemand, p.StockoutDays14, p.UnitsSold14
            FROM analytics.vw_StoreSkuPosition p
            JOIN retail.Region r ON r.RegionId = p.RegionId
            """, commandTimeout: 300, cancellationToken: ct));
        return rows.ToList();
    }

    public async Task SaveRecommendationsAsync(int runId, IEnumerable<(TransferRecommendationDraft Draft, string Reasoning)> items, CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(UserContext.System, ct);
        await using var tx = await cn.BeginTransactionAsync(ct);

        // Older pending suggestions are superseded by this run
        await cn.ExecuteAsync("UPDATE analytics.TransferRecommendation SET Status = 'Expired' WHERE Status = 'Pending'", transaction: tx);

        await cn.ExecuteAsync("""
            INSERT analytics.TransferRecommendation
                (RunId, FromStoreId, ToStoreId, VariantId, Qty, ExpectedRevenue, PriorityScore, AiReasoning)
            VALUES (@RunId, @FromStoreId, @ToStoreId, @VariantId, @Qty, @ExpectedRevenue, @PriorityScore, @AiReasoning)
            """,
            items.Select(i => new
            {
                RunId = runId,
                FromStoreId = i.Draft.From.StoreId,
                ToStoreId = i.Draft.To.StoreId,
                VariantId = i.Draft.To.VariantId,
                i.Draft.Qty,
                i.Draft.ExpectedRevenue,
                i.Draft.PriorityScore,
                AiReasoning = i.Reasoning,
            }), transaction: tx);

        await tx.CommitAsync(ct);
    }

    public async Task CompleteRunAsync(int runId, CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(UserContext.System, ct);
        await cn.ExecuteAsync("UPDATE analytics.DetectionRun SET Status = 'Succeeded', FinishedAt = SYSUTCDATETIME() WHERE RunId = @runId", new { runId });
    }

    public async Task FailRunAsync(int runId, string error, CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(UserContext.System, ct);
        await cn.ExecuteAsync("""
            UPDATE analytics.DetectionRun SET Status = 'Failed', FinishedAt = SYSUTCDATETIME(), ErrorMessage = LEFT(@error, 1000)
            WHERE RunId = @runId
            """, new { runId, error });
    }
}
