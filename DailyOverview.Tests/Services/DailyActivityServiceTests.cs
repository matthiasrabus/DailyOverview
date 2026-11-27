using NSubstitute;
using NSubstitute.ExceptionExtensions;
using TeamsMessageFetcher;
using TeamsMessageFetcher.Data;
using TeamsMessageFetcher.Services;

namespace DailyOverview.Tests.Services;

public class DailyActivityServiceTests
{
    private static readonly DateOnly Past  = DateOnly.FromDateTime(DateTime.Today).AddDays(-3);
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    private readonly IActivityCache _cache = Substitute.For<IActivityCache>();
    private readonly DailyActivityService _sut;

    public DailyActivityServiceTests() => _sut = new DailyActivityService(new AppConfig(), _cache);

    private static Func<Action<string>, Task<List<string>>> Fetch(List<string> result, string? warning = null, Action? onCalled = null)
        => w =>
        {
            onCalled?.Invoke();
            if (warning is not null) w(warning);
            return Task.FromResult(result);
        };

    [Fact]
    public async Task Past_day_cache_hit_skips_fetch()
    {
        _cache.TryGetAsync<string>(Past, ActivitySection.Messages, Arg.Any<CancellationToken>()).Returns(["cached"]);
        var fetched = false;

        var result = await _sut.GetOrFetchAsync(ActivitySection.Messages, Past, false, null, Fetch(["live"], onCalled: () => fetched = true), default);

        Assert.Equal(["cached"], result);
        Assert.False(fetched);
    }

    [Fact]
    public async Task Past_day_cache_miss_fetches_and_saves()
    {
        _cache.TryGetAsync<string>(Past, ActivitySection.Events, Arg.Any<CancellationToken>()).Returns((List<string>?)null);

        var result = await _sut.GetOrFetchAsync(ActivitySection.Events, Past, false, null, Fetch(["live"]), default);

        Assert.Equal(["live"], result);
        await _cache.Received(1).SaveAsync(Past, ActivitySection.Events, Arg.Is<List<string>>(l => l.SequenceEqual(new[] { "live" })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ForceRefresh_bypasses_cache_read_but_saves()
    {
        var result = await _sut.GetOrFetchAsync(ActivitySection.Events, Past, true, null, Fetch(["live"]), default);

        Assert.Equal(["live"], result);
        await _cache.DidNotReceiveWithAnyArgs().TryGetAsync<string>(default, default, default);
        await _cache.Received(1).SaveAsync(Past, ActivitySection.Events, Arg.Any<List<string>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Today_never_uses_cache()
    {
        var result = await _sut.GetOrFetchAsync(ActivitySection.Events, Today, false, null, Fetch(["live"]), default);

        Assert.Equal(["live"], result);
        await _cache.DidNotReceiveWithAnyArgs().TryGetAsync<string>(default, default, default);
        await _cache.DidNotReceiveWithAnyArgs().SaveAsync<string>(default, default, default!, default);
    }

    [Fact]
    public async Task Warnings_prevent_saving_and_are_forwarded()
    {
        var warnings = new List<string>();

        await _sut.GetOrFetchAsync(ActivitySection.Emails, Past, true, warnings.Add, Fetch(["x"], warning: "careful"), default);

        Assert.Equal(["careful"], warnings);
        await _cache.DidNotReceiveWithAnyArgs().SaveAsync<string>(default, default, default!, default);
    }

    [Fact]
    public async Task Warnings_do_not_prevent_saving_when_cacheDespiteWarnings()
    {
        await _sut.GetOrFetchAsync(ActivitySection.Messages, Past, true, null, Fetch(["x"], warning: "skipped chat"), default, cacheDespiteWarnings: true);

        await _cache.Received(1).SaveAsync(Past, ActivitySection.Messages, Arg.Any<List<string>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Cache_read_failure_falls_back_to_fetch()
    {
        _cache.TryGetAsync<string>(default, default, default).ReturnsForAnyArgs<Task<List<string>?>>(_ => throw new InvalidOperationException("db"));

        var result = await _sut.GetOrFetchAsync(ActivitySection.Events, Past, false, null, Fetch(["live"]), default);

        Assert.Equal(["live"], result);
    }

    [Fact]
    public async Task Cache_write_failure_does_not_fail_the_fetch()
    {
        _cache.SaveAsync<string>(default, default, default!, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("db"));

        var result = await _sut.GetOrFetchAsync(ActivitySection.Events, Past, true, null, Fetch(["live"]), default);

        Assert.Equal(["live"], result);
    }

    [Fact]
    public async Task Cancellation_during_cache_read_propagates()
    {
        _cache.TryGetAsync<string>(default, default, default).ReturnsForAnyArgs<Task<List<string>?>>(_ => throw new OperationCanceledException());

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => _sut.GetOrFetchAsync(ActivitySection.Events, Past, false, null, Fetch(["live"]), default));
    }
}
