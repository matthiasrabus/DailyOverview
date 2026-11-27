using DailyOverview.McpServer;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using TeamsMessageFetcher;
using TeamsMessageFetcher.Data;
using TeamsMessageFetcher.Services;

namespace DailyOverview.Tests.Mcp;

public class BackgroundLoadTests
{
    private static readonly DateOnly Day = new(2025, 1, 2);
    private readonly IDailyActivityService _service = Substitute.For<IDailyActivityService>();
    private readonly IActivityCache _cache = Substitute.For<IActivityCache>();
    private readonly IHostApplicationLifetime _lifetime = Substitute.For<IHostApplicationLifetime>();
    private readonly AppConfig _config = new()
    {
        EnableMessages = true, EnableEvents = false, EnableEmails = false,
        EnableCommits = false, EnableWorkItems = false, EnableTodo = false
    };

    private BackgroundLoadManager Create(CancellationToken stopping = default)
    {
        _lifetime.ApplicationStopping.Returns(stopping);
        _service.AuthenticateAsync(Arg.Any<CancellationToken>()).Returns(new UserContext("user@example.test", "id"));
        _service.FetchMessagesAsync(default!, default, default, default, default).ReturnsForAnyArgs(new List<TeamMessage>());
        return new(_service, _cache, _config, _lifetime, NullLogger<BackgroundLoadManager>.Instance);
    }

    private static async Task<LoadJobStatus> WaitForFinished(BackgroundLoadManager manager, Guid id)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            var status = manager.GetStatus(id);
            if (status.FinishedAt is not null) return status;
            await Task.Delay(10, timeout.Token);
        }
    }

    [Fact]
    public async Task Missing_dates_are_loaded_and_empty_results_are_cached()
    {
        var manager = Create();
        var job = manager.Start(Day, Day.AddDays(1), false);
        var status = await WaitForFinished(manager, job.JobId);

        Assert.Equal("completed", status.Status);
        Assert.Equal(2, status.CompletedDays);
        await _cache.Received(1).SaveAsync(Day, ActivitySection.Messages, Arg.Is<List<TeamMessage>>(x => x.Count == 0), Arg.Any<CancellationToken>());
        await _cache.Received(1).SaveAsync(Day.AddDays(1), ActivitySection.Messages, Arg.Any<List<TeamMessage>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Existing_cache_is_skipped_unless_refresh_is_requested()
    {
        var manager = Create();
        _cache.TryGetAsync<TeamMessage>(Day, ActivitySection.Messages, Arg.Any<CancellationToken>()).Returns(new List<TeamMessage>());
        var cached = manager.Start(Day, Day, false);
        Assert.Equal("completed", (await WaitForFinished(manager, cached.JobId)).Status);
        await _service.DidNotReceiveWithAnyArgs().FetchMessagesAsync(default!, default, default, default, default);
        var refreshed = manager.Start(Day, Day, true);
        Assert.Equal("completed", (await WaitForFinished(manager, refreshed.JobId)).Status);
        await _service.Received(1).FetchMessagesAsync(Arg.Any<UserContext>(), Day, Arg.Any<Action<string>>(), Arg.Any<CancellationToken>(), true);
        await _cache.Received(1).SaveAsync(Day, ActivitySection.Messages, Arg.Any<List<TeamMessage>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Concurrent_jobs_survive_client_request_and_complete_independently()
    {
        var manager = Create();
        var gate = new TaskCompletionSource<List<TeamMessage>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = 0;
        var bothEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _service.FetchMessagesAsync(default!, default, default, default, default).ReturnsForAnyArgs(_ =>
        {
            if (Interlocked.Increment(ref entered) == 2) bothEntered.TrySetResult();
            return gate.Task;
        });
        var first = manager.Start(Day, Day, true);
        var second = manager.Start(Day.AddDays(1), Day.AddDays(1), true);
        await bothEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotEqual(first.JobId, second.JobId);
        Assert.Equal("running", manager.GetStatus(first.JobId).Status);
        gate.SetResult([]);
        Assert.Equal("completed", (await WaitForFinished(manager, first.JobId)).Status);
        Assert.Equal("completed", (await WaitForFinished(manager, second.JobId)).Status);
    }

    [Fact]
    public async Task Parallel_days_across_jobs_share_a_three_day_limit()
    {
        var manager = Create();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var threeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var active = 0;
        var maxActive = 0;
        var totalStarted = 0;
        var sync = new object();
        _service.FetchMessagesAsync(default!, default, default, default, default).ReturnsForAnyArgs(async _ =>
        {
            lock (sync)
            {
                active++;
                maxActive = Math.Max(maxActive, active);
                if (++totalStarted == 3) threeStarted.TrySetResult();
            }
            await release.Task;
            lock (sync) active--;
            return new List<TeamMessage>();
        });

        var first = manager.Start(Day, Day.AddDays(4), true);
        var second = manager.Start(Day.AddDays(10), Day.AddDays(11), true);
        await threeStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        lock (sync) Assert.Equal(3, active);
        Assert.Equal(0, manager.GetStatus(first.JobId).CompletedDays);
        release.SetResult();
        var firstStatus = await WaitForFinished(manager, first.JobId);
        var secondStatus = await WaitForFinished(manager, second.JobId);

        Assert.Equal("completed", firstStatus.Status);
        Assert.Equal(5, firstStatus.CompletedDays);
        Assert.Equal("completed", secondStatus.Status);
        Assert.Equal(2, secondStatus.CompletedDays);
        Assert.Equal(7, totalStarted);
        Assert.Equal(3, maxActive);
    }

    [Fact]
    public async Task Overlapping_jobs_serialize_the_same_date()
    {
        var manager = Create();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var otherDayEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var concurrent = 0;
        var maxConcurrent = 0;
        _service.FetchMessagesAsync(default!, default, default, default, default).ReturnsForAnyArgs(async call =>
        {
            if (call.Arg<DateOnly>() != Day)
            {
                otherDayEntered.TrySetResult();
                return new List<TeamMessage>();
            }
            var current = Interlocked.Increment(ref concurrent);
            if (current > maxConcurrent) maxConcurrent = current;
            entered.TrySetResult();
            await release.Task;
            Interlocked.Decrement(ref concurrent);
            return new List<TeamMessage>();
        });
        var first = manager.Start(Day, Day, true);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var second = manager.Start(Day, Day.AddDays(1), true);
        await otherDayEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, Volatile.Read(ref concurrent));
        release.SetResult();
        Assert.Equal("completed", (await WaitForFinished(manager, first.JobId)).Status);
        Assert.Equal("completed", (await WaitForFinished(manager, second.JobId)).Status);
        Assert.Equal(1, maxConcurrent);
        await _service.Received(2).FetchMessagesAsync(Arg.Any<UserContext>(), Day, Arg.Any<Action<string>>(), Arg.Any<CancellationToken>(), true);
    }

    [Fact]
    public async Task Warning_for_one_parallel_day_does_not_prevent_caching_another()
    {
        var manager = Create();
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _service.FetchMessagesAsync(default!, default, default, default, default).ReturnsForAnyArgs(async call =>
        {
            var date = call.Arg<DateOnly>();
            if (date == Day)
            {
                firstStarted.TrySetResult();
                await release.Task;
            }
            else
            {
                await firstStarted.Task;
                call.Arg<Action<string>>()!("incomplete");
                release.TrySetResult();
            }
            return new List<TeamMessage>();
        });
        var job = manager.Start(Day, Day.AddDays(1), true);
        var result = await WaitForFinished(manager, job.JobId);

        Assert.Equal("completed_with_warnings", result.Status);
        await _cache.Received(1).SaveAsync(Day, ActivitySection.Messages, Arg.Any<List<TeamMessage>>(), Arg.Any<CancellationToken>());
        await _cache.DidNotReceive().SaveAsync(Day.AddDays(1), ActivitySection.Messages, Arg.Any<List<TeamMessage>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Warnings_and_storage_errors_are_visible_and_warning_results_are_not_cached()
    {
        var manager = Create();
        _service.FetchMessagesAsync(default!, default, default, default, default).ReturnsForAnyArgs(call =>
        {
            call.Arg<Action<string>>()?.Invoke("incomplete");
            return Task.FromResult(new List<TeamMessage>());
        });
        var warningJob = manager.Start(Day, Day, true);
        var warning = await WaitForFinished(manager, warningJob.JobId);
        Assert.Equal("completed_with_warnings", warning.Status);
        Assert.Contains(warning.Warnings, x => x.Section == "Messages" && x.Message == "incomplete");
        await _cache.DidNotReceiveWithAnyArgs().SaveAsync<TeamMessage>(default, default, default!, default);

        _service.FetchMessagesAsync(default!, default, default, default, default).ReturnsForAnyArgs(new List<TeamMessage>());
        _cache.SaveAsync<TeamMessage>(default, default, default!, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("storage failed"));
        var errorJob = manager.Start(Day, Day, true);
        var error = await WaitForFinished(manager, errorJob.JobId);
        Assert.Equal("failed", error.Status);
        Assert.Contains(error.Errors, x => x.Section == "Messages" && x.Message == "storage failed");
    }

    [Fact]
    public async Task Server_stopping_cancels_running_jobs()
    {
        using var stopping = new CancellationTokenSource();
        var manager = Create(stopping.Token);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _service.FetchMessagesAsync(default!, default, default, default, default).ReturnsForAnyArgs(async call =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, call.Arg<CancellationToken>());
            return new List<TeamMessage>();
        });
        var job = manager.Start(Day, Day.AddDays(13), true);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        stopping.Cancel();
        var status = await WaitForFinished(manager, job.JobId);
        Assert.Equal("cancelled", status.Status);
        Assert.Equal(0, status.CompletedDays);
        Assert.Throws<InvalidOperationException>(() => manager.Start(Day, Day, false));
    }

    [Fact]
    public async Task Authentication_failure_is_reported_in_job_status()
    {
        var manager = Create();
        _service.AuthenticateAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("sign-in failed"));
        var job = manager.Start(Day, Day, false);
        var status = await WaitForFinished(manager, job.JobId);

        Assert.Equal("failed", status.Status);
        Assert.Contains(status.Errors, issue => issue.Message == "sign-in failed");
    }

    [Fact]
    public async Task Tool_defaults_to_today_and_status_is_accessible_by_id()
    {
        var manager = Create();
        var tools = new BackgroundLoadTools(manager);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var job = tools.StartDataLoad();

        Assert.Equal(today, job.StartDate);
        Assert.Equal(today, job.EndDate);
        await WaitForFinished(manager, job.JobId);
        Assert.Equal("completed", tools.GetDataLoadStatus(job.JobId.ToString()).Status);
    }

    [Fact]
    public async Task Fourteen_days_are_accepted_but_fifteen_are_rejected()
    {
        var manager = Create();
        var tools = new BackgroundLoadTools(manager);
        var job = tools.StartDataLoad("2025-01-01", "2025-01-14");
        Assert.Equal(14, job.TotalDays);
        Assert.Equal(14, (await WaitForFinished(manager, job.JobId)).CompletedDays);
        var error = Assert.Throws<McpException>(() => tools.StartDataLoad("2025-01-01", "2025-01-15"));
        Assert.Contains("14 days", error.Message);
    }

    [Fact]
    public void Input_validation_and_missing_job_are_explicit()
    {
        var tools = new BackgroundLoadTools(Create());
        Assert.Throws<McpException>(() => tools.StartDataLoad("02.01.2025"));
        Assert.Throws<McpException>(() => tools.StartDataLoad("2025-01-03", "2025-01-02"));
        Assert.Throws<McpException>(() => tools.StartDataLoad("2025-01-01", "2026-01-02"));
        Assert.Throws<McpException>(() => tools.StartDataLoad(endDate: "2025-01-02"));
        Assert.Throws<ArgumentException>(() => tools.GetDataLoadStatus("not-a-guid"));
        Assert.Throws<KeyNotFoundException>(() => tools.GetDataLoadStatus(Guid.NewGuid().ToString()));
    }
}
