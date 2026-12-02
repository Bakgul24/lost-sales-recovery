using LostSales.Api.Auth;
using LostSales.Infrastructure.Data;
using LostSales.Infrastructure.Reporting;
using Microsoft.AspNetCore.Mvc;

namespace LostSales.Api.Controllers;

/// <summary>Weekly executive report as PDF, scoped to the caller's stores.</summary>
[ApiController]
[Route("api/reports")]
public sealed class ReportsController(WeeklyReportQueries queries, UserDirectory users) : ControllerBase
{
    /// <summary>Last 7 days of the latest detection run vs the 7 days before, with priority actions.</summary>
    [HttpGet("weekly")]
    [Produces("application/pdf")]
    public async Task<IActionResult> Weekly(CancellationToken ct)
    {
        var caller = HttpContext.Caller();
        var scope = caller.Role is "HQ" or "System"
            ? "Genel Merkez · tüm mağazalar"
            : (await users.FindAsync(caller.UserName, ct))?.FullName ?? caller.UserName;

        var report = await queries.BuildAsync(caller.Context, scope, ct);
        if (report is null) return Problem("No successful detection run yet.", statusCode: StatusCodes.Status409Conflict);

        var pdf = WeeklyReportDocument.Render(report);
        return File(pdf, "application/pdf", $"kacan-ciro-haftalik-{report.WeekEnd:yyyy-MM-dd}.pdf");
    }
}
