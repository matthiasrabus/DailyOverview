using System.Runtime.CompilerServices;
using Microsoft.Graph;
using TeamsMessageFetcher.Data;

[assembly: InternalsVisibleTo("DailyOverview.Tests")]

namespace TeamsMessageFetcher.Services;

public class DailyActivityService : IDailyActivityService
{
    private readonly AppConfig _config;
    private GraphServiceClient? _graphClient;
    private UserContext? _user;
    private readonly SemaphoreSlim _authenticationLock = new(1, 1);

    private readonly IActivityCache _cache;

    public DailyActivityService(AppConfig config, IActivityCache cache)
    {
        _config = config;
        _cache  = cache;
    }

    // ─── Authentication ───────────────────────────────────────────────────────

    public async Task<UserContext> AuthenticateAsync(CancellationToken ct = default)
    {
        await _authenticationLock.WaitAsync(ct);
        try
        {
            _graphClient ??= GraphClientFactory.Build(_config);
            if (_user == null)
            {
                var me = await _graphClient.Me.GetAsync(cancellationToken: ct);
                _user = new UserContext(me?.Mail ?? me?.UserPrincipalName ?? string.Empty, me?.Id ?? string.Empty);
            }
            return _user;
        }
        finally
        {
            _authenticationLock.Release();
        }
    }

    private GraphServiceClient Graph => _graphClient
        ?? throw new InvalidOperationException("AuthenticateAsync must be called before fetching.");

    // ─── Individual fetchers ──────────────────────────────────────────────────

    // user.UserId is passed to MessageFetcher so it can detect "sent by me"
    // without making a redundant /me call of its own
    public Task<List<TeamMessage>> FetchMessagesAsync(UserContext user, DateOnly date, Action<string>? onWarning = null, CancellationToken ct = default, bool forceRefresh = false, Action<List<TeamMessage>>? onPartial = null)
        => GetOrFetchAsync(ActivitySection.Messages, date, forceRefresh, onWarning, w => new MessageFetcher(Graph, user.UserId).GetMessagesForDateAsync(date, w, ct, onPartial), ct, cacheDespiteWarnings: true);

    public Task<List<CalendarEvent>> FetchEventsAsync(UserContext user, DateOnly date, Action<string>? onWarning = null, CancellationToken ct = default, bool forceRefresh = false)
        => GetOrFetchAsync(ActivitySection.Events, date, forceRefresh, onWarning, w => new CalendarFetcher(Graph).GetEventsForDateAsync(date, w, ct), ct);

    public Task<List<MailMessage>> FetchEmailsAsync(UserContext user, DateOnly date, Action<string>? onWarning = null, CancellationToken ct = default, bool forceRefresh = false)
        => GetOrFetchAsync(ActivitySection.Emails, date, forceRefresh, onWarning, w => new MailFetcher(Graph).GetMailForDateAsync(date, w, ct), ct);

    public Task<List<DevOpsCommit>> FetchCommitsAsync(UserContext user, DateOnly date, Action<string>? onWarning = null, CancellationToken ct = default, bool forceRefresh = false)
        => GetOrFetchAsync(ActivitySection.Commits, date, forceRefresh, onWarning, w => new DevOpsFetcher(_config, user.Email).GetCommitsForDateAsync(date, w, ct), ct);

    public Task<List<DevOpsWorkItem>> FetchWorkItemsAsync(UserContext user, DateOnly date, Action<string>? onWarning = null, CancellationToken ct = default, bool forceRefresh = false)
        => GetOrFetchAsync(ActivitySection.WorkItems, date, forceRefresh, onWarning, w => new DevOpsFetcher(_config, user.Email).GetWorkItemsForDateAsync(date, w, ct), ct);

    public Task<List<TodoTask>> FetchTodoTasksAsync(UserContext user, DateOnly date, Action<string>? onWarning = null, CancellationToken ct = default, bool forceRefresh = false)
        => GetOrFetchAsync(ActivitySection.Todo, date, forceRefresh, onWarning, w => new TodoFetcher(Graph, _config.TodoListName).GetTasksForDateAsync(date, w, ct), ct);

    // Past days are served from the local DB when available; today/future always hit the API.
    // Results are only stored when the fetch finished without warnings, unless the fetcher
    // reports routine per-item warnings (e.g. Teams chats/channels skipped for missing access).
    internal async Task<List<T>> GetOrFetchAsync<T>(
        ActivitySection section, DateOnly date, bool forceRefresh,
        Action<string>? onWarning, Func<Action<string>, Task<List<T>>> fetch, CancellationToken ct,
        bool cacheDespiteWarnings = false)
    {
        var isPast = date < DateOnly.FromDateTime(DateTime.Today);

        if (isPast && !forceRefresh)
        {
            try
            {
                var cached = await _cache.TryGetAsync<T>(date, section, ct);
                if (cached is not null) return cached;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                FetchLog.Error($"Cache read failed ({section}, {date})", ex);
            }
        }

        var hadWarning = false;
        var result = await fetch(w => { hadWarning = true; onWarning?.Invoke(w); });

        if (isPast && (!hadWarning || cacheDespiteWarnings))
        {
            try
            {
                await _cache.SaveAsync(date, section, result, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                FetchLog.Error($"Cache write failed ({section}, {date})", ex);
            }
        }

        return result;
    }
}
