using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TeamsMessageFetcher.Data;

namespace TeamsMessageFetcher.Services;

public class ActivityCache : IActivityCache
{
    private readonly IDbContextFactory<DailyOverviewDbContext> _factory;

    public ActivityCache(IDbContextFactory<DailyOverviewDbContext> factory) => _factory = factory;

    // Returns null when the day/section was never stored (cache miss); an empty list is a valid hit
    public async Task<List<T>?> TryGetAsync<T>(DateOnly date, ActivitySection section, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);

        if (!await db.FetchMarkers.AnyAsync(m => m.Date == date && m.Section == section, ct))
            return null;

        var payloads = await db.CachedItems
            .Where(i => i.Date == date && i.Section == section)
            .OrderBy(i => i.Id)
            .Select(i => i.PayloadJson)
            .ToListAsync(ct);

        try
        {
            var result = new List<T>(payloads.Count);
            foreach (var json in payloads)
            {
                var item = JsonSerializer.Deserialize<T>(json);
                if (item is not null) result.Add(item);
            }
            return result;
        }
        catch (JsonException)
        {
            // Model changed since storing: treat as cache miss
            return null;
        }
    }

    public async Task SaveAsync<T>(DateOnly date, ActivitySection section, List<T> items, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        await db.CachedItems.Where(i => i.Date == date && i.Section == section).ExecuteDeleteAsync(ct);
        await db.FetchMarkers.Where(m => m.Date == date && m.Section == section).ExecuteDeleteAsync(ct);

        db.CachedItems.AddRange(items.Select(i => new CachedItem
        {
            Date        = date,
            Section     = section,
            PayloadJson = JsonSerializer.Serialize(i)
        }));
        db.FetchMarkers.Add(new FetchMarker { Date = date, Section = section, FetchedAtUtc = DateTime.UtcNow });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<int> PurgeOlderThanAsync(DateOnly cutoff, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var items = await db.CachedItems.Where(i => i.Date < cutoff).ExecuteDeleteAsync(ct);
        await db.FetchMarkers.Where(m => m.Date < cutoff).ExecuteDeleteAsync(ct);
        return items;
    }

    public async Task<List<CacheCount>> GetCountsAsync(CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);

        var counts = await db.CachedItems
            .GroupBy(i => new { i.Date, i.Section })
            .Select(g => new { g.Key.Date, g.Key.Section, Count = g.Count() })
            .ToListAsync(ct);
        var markers = await db.FetchMarkers
            .Select(m => new { m.Date, m.Section })
            .ToListAsync(ct);

        var result = counts.Select(c => new CacheCount(c.Date, c.Section, c.Count)).ToList();
        foreach (var m in markers)
        {
            if (!result.Any(r => r.Date == m.Date && r.Section == m.Section))
                result.Add(new CacheCount(m.Date, m.Section, 0));
        }
        return result;
    }
}
