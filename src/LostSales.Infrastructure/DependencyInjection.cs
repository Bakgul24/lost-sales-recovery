using Anthropic;
using LostSales.Core.Ai;
using LostSales.Core.Detection;
using LostSales.Core.Planning;
using LostSales.Infrastructure.Ai;
using LostSales.Infrastructure.Data;
using LostSales.Infrastructure.Reporting;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LostSales.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers data access, the planner, detection and the AI layer.
    /// Without an API key the system runs fully on deterministic fallbacks (template / keyword rules).
    /// </summary>
    public static IServiceCollection AddLostSales(this IServiceCollection services, IConfiguration config)
    {
        services.AddSingleton(new SqlConnectionFactory(ConnectionStrings.Resolve(config.GetConnectionString("LostSales"))));
        services.AddSingleton<ILostSalesRepository, LostSalesRepository>();
        services.AddSingleton<DashboardQueries>();
        services.AddSingleton<RecommendationStore>();
        services.AddSingleton<ComplaintTriage>();
        services.AddSingleton<UserDirectory>();
        services.AddSingleton<WeeklyReportQueries>();

        services.AddSingleton(config.GetSection("Planner").Get<TransferPlannerOptions>() ?? new TransferPlannerOptions());
        services.AddSingleton<TransferPlanner>();
        services.AddSingleton(config.GetSection("Detection").Get<DetectionOptions>() ?? new DetectionOptions());
        services.AddSingleton<DetectionService>();

        var ai = config.GetSection(AiOptions.Section).Get<AiOptions>() ?? new AiOptions();
        services.AddSingleton(ai);
        services.AddSingleton<TemplateTransferExplainer>();
        services.AddSingleton<KeywordComplaintClassifier>();

        if (ai.IsConfigured)
        {
            services.AddSingleton<IChatClient>(sp =>
                new MeteredChatClient(
                    new AnthropicClient { ApiKey = ai.ResolvedApiKey }.AsIChatClient(ai.Model),
                    ai.Model,
                    sp.GetRequiredService<SqlConnectionFactory>(),
                    sp.GetRequiredService<ILogger<MeteredChatClient>>()));
            services.AddSingleton<ITransferExplainer, LlmTransferExplainer>();
            services.AddSingleton<IComplaintClassifier, LlmComplaintClassifier>();
        }
        else
        {
            services.AddSingleton<ITransferExplainer>(sp => sp.GetRequiredService<TemplateTransferExplainer>());
            services.AddSingleton<IComplaintClassifier>(sp => sp.GetRequiredService<KeywordComplaintClassifier>());
        }

        return services;
    }
}
