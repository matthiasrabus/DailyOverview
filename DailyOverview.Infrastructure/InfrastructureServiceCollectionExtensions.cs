using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TeamsMessageFetcher.Data;
using TeamsMessageFetcher.Services;

namespace TeamsMessageFetcher;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, AppConfig config, string databasePath)
    {
        services.AddDbContextFactory<DailyOverviewDbContext>(o => o.UseSqlite($"Data Source={databasePath}"));
        services.AddSingleton<IActivityCache, ActivityCache>();
        services.AddSingleton<IDailyActivityService>(sp => new DailyActivityService(config, sp.GetRequiredService<IActivityCache>()));
        return services;
    }
}
