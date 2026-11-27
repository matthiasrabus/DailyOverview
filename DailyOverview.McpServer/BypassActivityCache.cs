using TeamsMessageFetcher.Data;
using TeamsMessageFetcher.Services;

namespace DailyOverview.McpServer;

internal sealed class BypassActivityCache : IActivityCache
{
    public Task<List<T>?> TryGetAsync<T>(DateOnly date, ActivitySection section, CancellationToken ct = default)
        => Task.FromResult<List<T>?>(null);

    public Task SaveAsync<T>(DateOnly date, ActivitySection section, List<T> items, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task<int> PurgeOlderThanAsync(DateOnly cutoff, CancellationToken ct = default)
        => throw new NotSupportedException();

    public Task<List<CacheCount>> GetCountsAsync(CancellationToken ct = default)
        => throw new NotSupportedException();
}
