using DailyOverview.Tests.Infrastructure;
using TeamsMessageFetcher;
using TeamsMessageFetcher.Data;
using TeamsMessageFetcher.Services;

namespace DailyOverview.Tests.Services;

public sealed class ActivityCacheTests : IDisposable
{
    private static readonly DateOnly Day = new(2024, 5, 10);

    private readonly SqliteTestDb _db = new();
    private readonly ActivityCache _cache;

    public ActivityCacheTests() => _cache = new ActivityCache(_db);

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task TryGet_returns_null_when_never_stored()
    {
        var result = await _cache.TryGetAsync<TodoTask>(Day, ActivitySection.Todo, TestContext.Current.CancellationToken);

        Assert.Null(result);
    }

    [Fact]
    public async Task Save_then_TryGet_roundtrips_items_in_order()
    {
        var items = new List<TodoTask>
        {
            new() { Id = "1", Title = "first",  Status = "completed" },
            new() { Id = "2", Title = "second", Status = "notStarted" },
        };

        await _cache.SaveAsync(Day, ActivitySection.Todo, items, TestContext.Current.CancellationToken);
        var result = await _cache.TryGetAsync<TodoTask>(Day, ActivitySection.Todo, TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.Equal(["1", "2"], result.Select(t => t.Id));
        Assert.True(result[0].IsCompleted);
    }

    [Fact]
    public async Task Save_empty_list_is_a_cache_hit()
    {
        await _cache.SaveAsync(Day, ActivitySection.Todo, new List<TodoTask>(), TestContext.Current.CancellationToken);

        var result = await _cache.TryGetAsync<TodoTask>(Day, ActivitySection.Todo, TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.Empty(result);
    }

    [Fact]
    public async Task Save_replaces_previous_content()
    {
        var ct = TestContext.Current.CancellationToken;
        await _cache.SaveAsync(Day, ActivitySection.Todo, new List<TodoTask> { new() { Id = "old" } }, ct);
        await _cache.SaveAsync(Day, ActivitySection.Todo, new List<TodoTask> { new() { Id = "new" } }, ct);

        var result = await _cache.TryGetAsync<TodoTask>(Day, ActivitySection.Todo, ct);

        Assert.Equal(["new"], result!.Select(t => t.Id));
    }

    [Fact]
    public async Task Sections_and_dates_are_isolated()
    {
        var ct = TestContext.Current.CancellationToken;
        await _cache.SaveAsync(Day, ActivitySection.Todo, new List<TodoTask> { new() { Id = "t" } }, ct);

        Assert.Null(await _cache.TryGetAsync<TodoTask>(Day, ActivitySection.Events, ct));
        Assert.Null(await _cache.TryGetAsync<TodoTask>(Day.AddDays(1), ActivitySection.Todo, ct));
    }

    [Fact]
    public async Task TryGet_returns_null_when_payload_cannot_be_deserialized()
    {
        var ct = TestContext.Current.CancellationToken;
        await _cache.SaveAsync(Day, ActivitySection.Todo, new List<string> { "not-an-object" }, ct);

        var result = await _cache.TryGetAsync<TodoTask>(Day, ActivitySection.Todo, ct);

        Assert.Null(result);
    }

    [Fact]
    public async Task Purge_removes_only_entries_older_than_cutoff()
    {
        var ct = TestContext.Current.CancellationToken;
        var old    = Day.AddDays(-1);
        var cutoff = Day;
        await _cache.SaveAsync(old,    ActivitySection.Todo, new List<TodoTask> { new() { Id = "a" }, new() { Id = "b" } }, ct);
        await _cache.SaveAsync(cutoff, ActivitySection.Todo, new List<TodoTask> { new() { Id = "c" } }, ct);

        var removed = await _cache.PurgeOlderThanAsync(cutoff, ct);

        Assert.Equal(2, removed);
        Assert.Null(await _cache.TryGetAsync<TodoTask>(old, ActivitySection.Todo, ct));
        Assert.NotNull(await _cache.TryGetAsync<TodoTask>(cutoff, ActivitySection.Todo, ct));
    }
}
