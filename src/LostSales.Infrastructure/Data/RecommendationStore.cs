using Dapper;
using LostSales.Core.ReadModels;

namespace LostSales.Infrastructure.Data;

public enum DecisionOutcome { Ok, NotFound, NotPending }

/// <summary>Transfer recommendations: listing and the manager's approve / reject decision.</summary>
public sealed class RecommendationStore(SqlConnectionFactory factory)
{
    private const string SelectView = """
        SELECT r.RecommendationId, r.RunId, r.CreatedAt, r.Status,
               r.FromStoreId, f.StoreName AS FromStoreName, r.ToStoreId, t.StoreName AS ToStoreName,
               p.ProductCode, p.ProductName, v.SizeCode,
               r.Qty, r.ExpectedRevenue, r.PriorityScore, r.AiReasoning, r.DecidedBy, r.DecidedAt
        FROM analytics.TransferRecommendation r
        JOIN retail.Store f          ON f.StoreId = r.FromStoreId
        JOIN retail.Store t          ON t.StoreId = r.ToStoreId
        JOIN retail.ProductVariant v ON v.VariantId = r.VariantId
        JOIN retail.Product p        ON p.ProductId = v.ProductId
        """;

    public async Task<IReadOnlyList<RecommendationView>> ListAsync(
        UserContext user, string? status, int? storeId, int top, CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(user, ct);
        return (await cn.QueryAsync<RecommendationView>($"""
            {SelectView}
            WHERE (@status IS NULL OR r.Status = @status)
              AND (@storeId IS NULL OR r.ToStoreId = @storeId OR r.FromStoreId = @storeId)
            ORDER BY r.PriorityScore DESC
            OFFSET 0 ROWS FETCH NEXT @top ROWS ONLY
            """, new { status, storeId, top })).ToList();
    }

    public async Task<RecommendationView?> GetAsync(UserContext user, int id, CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(user, ct);
        return await cn.QueryFirstOrDefaultAsync<RecommendationView>($"{SelectView} WHERE r.RecommendationId = @id", new { id });
    }

    /// <summary>
    /// Approving creates the actual transfer order in retail.InventoryTransfer; both happen in one transaction.
    /// Row-level security applies: a manager can only decide on transfers involving their stores.
    /// </summary>
    public async Task<DecisionOutcome> DecideAsync(UserContext user, int id, bool approve, string decidedBy, CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(user, ct);
        await using var tx = await cn.BeginTransactionAsync(ct);

        var status = await cn.ExecuteScalarAsync<string?>(
            "SELECT Status FROM analytics.TransferRecommendation WITH (UPDLOCK) WHERE RecommendationId = @id", new { id }, tx);
        if (status is null) return DecisionOutcome.NotFound;
        if (status != "Pending") return DecisionOutcome.NotPending;

        await cn.ExecuteAsync("""
            UPDATE analytics.TransferRecommendation
            SET Status = @newStatus, DecidedBy = @decidedBy, DecidedAt = SYSUTCDATETIME()
            WHERE RecommendationId = @id
            """, new { id, decidedBy, newStatus = approve ? "Approved" : "Rejected" }, tx);

        if (approve)
            await cn.ExecuteAsync("""
                INSERT retail.InventoryTransfer (FromStoreId, ToStoreId, VariantId, Qty, SourceRecommendationId)
                SELECT FromStoreId, ToStoreId, VariantId, Qty, RecommendationId
                FROM analytics.TransferRecommendation WHERE RecommendationId = @id
                """, new { id }, tx);

        await tx.CommitAsync(ct);
        return DecisionOutcome.Ok;
    }
}
