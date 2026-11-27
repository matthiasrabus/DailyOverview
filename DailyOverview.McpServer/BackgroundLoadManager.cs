using System.Collections.Concurrent;
using TeamsMessageFetcher;
using TeamsMessageFetcher.Data;
using TeamsMessageFetcher.Services;

namespace DailyOverview.McpServer;

public record LoadIssue(DateOnly? Date, string? Section, string Message);
public record LoadJobStatus(Guid JobId, string Status, DateOnly StartDate, DateOnly EndDate, bool Refresh,
    int TotalDays, int CompletedDays, DateTimeOffset CreatedAt, DateTimeOffset? FinishedAt,
    IReadOnlyList<LoadIssue> Warnings, IReadOnlyList<LoadIssue> Errors);

public sealed class BackgroundLoadManager(
    IDailyActivityService service, IActivityCache cache, AppConfig config,
    IHostApplicationLifetime lifetime, ILogger<BackgroundLoadManager> logger)
{
    private const int MaxDaysPerJob = 14;
    private const int MaxConcurrentDays = 3;
    private readonly ConcurrentDictionary<Guid, Job> _jobs = new();
    private readonly SemaphoreSlim _daySlots = new(MaxConcurrentDays, MaxConcurrentDays);
    private readonly SemaphoreSlim[] _dateLocks = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    public LoadJobStatus Start(DateOnly start, DateOnly end, bool refresh)
    {
        if (end < start) throw new ArgumentException("End date must not precede start date.");
        var totalDays = end.DayNumber - start.DayNumber + 1;
        if (totalDays > MaxDaysPerJob) throw new ArgumentException($"A load job may cover at most {MaxDaysPerJob} days.");
        if (lifetime.ApplicationStopping.IsCancellationRequested) throw new InvalidOperationException("The server is stopping.");

        var job = new Job(start, end, refresh, totalDays);
        if (!_jobs.TryAdd(job.Id, job)) throw new InvalidOperationException("Could not register the load job.");
        _ = Task.Run(() => RunAsync(job, lifetime.ApplicationStopping));
        return job.Snapshot();
    }

    public LoadJobStatus GetStatus(Guid id)
        => _jobs.TryGetValue(id, out var job) ? job.Snapshot() : throw new KeyNotFoundException($"Load job {id} was not found. Jobs are not retained after a server restart.");

    private async Task RunAsync(Job job, CancellationToken ct)
    {
        job.SetStatus("running");
        try
        {
            ct.ThrowIfCancellationRequested();
            var user = await service.AuthenticateAsync(ct);
            await Task.WhenAll(Enumerable.Range(0, job.TotalDays)
                .Select(index => LoadDayAsync(job.Start.AddDays(index), user, job, ct)));
            ct.ThrowIfCancellationRequested();
            job.Finish();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            job.SetStatus("cancelled", finished: true);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Background load job {JobId} failed", job.Id);
            job.AddError(new LoadIssue(null, null, ex.Message));
            job.SetStatus("failed", finished: true);
        }
    }

    private async Task LoadDayAsync(DateOnly date, UserContext user, Job job, CancellationToken ct)
    {
        var dateLock = _dateLocks[date.DayNumber % _dateLocks.Length];
        await dateLock.WaitAsync(ct);
        try
        {
            await _daySlots.WaitAsync(ct);
            try
            {
                await LoadSection(config.EnableMessages, ActivitySection.Messages, date, job, warn => service.FetchMessagesAsync(user, date, warn, ct, true), ct);
                await LoadSection(config.EnableEvents, ActivitySection.Events, date, job, warn => service.FetchEventsAsync(user, date, warn, ct, true), ct);
                await LoadSection(config.EnableEmails, ActivitySection.Emails, date, job, warn => service.FetchEmailsAsync(user, date, warn, ct, true), ct);
                await LoadSection(config.EnableCommits, ActivitySection.Commits, date, job, warn => service.FetchCommitsAsync(user, date, warn, ct, true), ct);
                await LoadSection(config.EnableWorkItems, ActivitySection.WorkItems, date, job, warn => service.FetchWorkItemsAsync(user, date, warn, ct, true), ct);
                await LoadSection(config.EnableTodo, ActivitySection.Todo, date, job, warn => service.FetchTodoTasksAsync(user, date, warn, ct, true), ct);
                ct.ThrowIfCancellationRequested();
                job.DayCompleted();
            }
            finally { _daySlots.Release(); }
        }
        finally { dateLock.Release(); }
    }

    private async Task LoadSection<T>(bool enabled, ActivitySection section, DateOnly date, Job job,
        Func<Action<string>, Task<List<T>>> fetch, CancellationToken ct)
    {
        if (!enabled) return;
        ct.ThrowIfCancellationRequested();
        try
        {
            if (!job.Refresh && await cache.TryGetAsync<T>(date, section, ct) is not null) return;
            var hadWarning = 0;
            var items = await fetch(message =>
            {
                Interlocked.Exchange(ref hadWarning, 1);
                job.AddWarning(new LoadIssue(date, section.ToString(), message));
            });
            ct.ThrowIfCancellationRequested();
            if (Volatile.Read(ref hadWarning) == 0)
                await cache.SaveAsync(date, section, items, ct);
            else
                job.AddWarning(new LoadIssue(date, section.ToString(), "Section was not cached because the fetch reported warnings."));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            logger.LogError(ex, "Background load job {JobId} failed for {Date} {Section}", job.Id, date, section);
            job.AddError(new LoadIssue(date, section.ToString(), ex.Message));
        }
    }

    private sealed class Job(DateOnly start, DateOnly end, bool refresh, int totalDays)
    {
        private readonly object _lock = new();
        private readonly List<LoadIssue> _warnings = [];
        private readonly List<LoadIssue> _errors = [];
        private readonly DateTimeOffset _created = DateTimeOffset.UtcNow;
        private string _status = "queued";
        private int _completed;
        private DateTimeOffset? _finished;
        public Guid Id { get; } = Guid.NewGuid();
        public DateOnly Start { get; } = start;
        public DateOnly End { get; } = end;
        public int TotalDays { get; } = totalDays;
        public bool Refresh { get; } = refresh;
        public void AddWarning(LoadIssue issue) { lock (_lock) _warnings.Add(issue); }
        public void AddError(LoadIssue issue) { lock (_lock) _errors.Add(issue); }
        public void DayCompleted() { lock (_lock) _completed++; }
        public void SetStatus(string status, bool finished = false) { lock (_lock) { _status = status; if (finished) _finished = DateTimeOffset.UtcNow; } }
        public void Finish() { lock (_lock) { _status = _errors.Count > 0 ? "failed" : _warnings.Count > 0 ? "completed_with_warnings" : "completed"; _finished = DateTimeOffset.UtcNow; } }
        public LoadJobStatus Snapshot() { lock (_lock) return new(Id, _status, Start, End, Refresh, TotalDays, _completed, _created, _finished, _warnings.ToArray(), _errors.ToArray()); }
    }
}
