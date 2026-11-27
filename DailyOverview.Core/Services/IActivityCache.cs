using TeamsMessageFetcher.Data;

namespace TeamsMessageFetcher.Services;

public interface IActivityCache
{
    Task<List<T>?> TryGetAsync<T>(DateOnly date, ActivitySection section, CancellationToken ct = default);
    Task SaveAsync<T>(DateOnly date, ActivitySection section, List<T> items, CancellationToken ct = default);
    Task<int> PurgeOlderThanAsync(DateOnly cutoff, CancellationToken ct = default);
    Task<List<CacheCount>> GetCountsAsync(CancellationToken ct = default);
}

/// <summary>Number of stored items for one day and section.</summary>
public record CacheCount(DateOnly Date, ActivitySection Section, int Count);
