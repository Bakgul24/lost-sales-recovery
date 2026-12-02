using Dapper;
using LostSales.Core.Ai;

namespace LostSales.Infrastructure.Data;

public sealed record TriageResult(int Processed, int ByLlm, IReadOnlyDictionary<string, int> ByCategory);

/// <summary>Classifies complaints that have not been classified yet (batch, triggered through the API or the dashboard).</summary>
public sealed class ComplaintTriage(SqlConnectionFactory factory, IComplaintClassifier classifier)
{
    public async Task<TriageResult> ClassifyPendingAsync(int limit, CancellationToken ct = default)
    {
        await using var cn = await factory.OpenAsync(UserContext.System, ct);
        var pending = (await cn.QueryAsync<(int Id, string Body)>(
            "SELECT TOP (@limit) ComplaintId, Body FROM cx.CustomerComplaint WHERE AiClassifiedAt IS NULL ORDER BY ReceivedAt DESC",
            new { limit })).ToList();

        var counts = new Dictionary<string, int>();
        var byLlm = 0;
        foreach (var (id, body) in pending)
        {
            var c = await classifier.ClassifyAsync(body, ct);
            if (c.FromLlm) byLlm++;
            counts[c.Category] = counts.GetValueOrDefault(c.Category) + 1;

            await cn.ExecuteAsync("""
                UPDATE cx.CustomerComplaint
                SET AiCategory = @Category, AiProductHint = LEFT(@ProductHint, 150), AiSizeHint = LEFT(@SizeHint, 10),
                    AiClassifiedAt = SYSUTCDATETIME()
                WHERE ComplaintId = @id
                """, new { id, c.Category, c.ProductHint, c.SizeHint });
        }

        return new TriageResult(pending.Count, byLlm, counts);
    }
}
