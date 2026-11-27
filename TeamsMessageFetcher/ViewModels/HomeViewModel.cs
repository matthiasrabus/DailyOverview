using Microsoft.Extensions.Logging;
using TeamsMessageFetcher.Services;

namespace TeamsMessageFetcher.ViewModels;

/// <summary>State and commands of the home page; free of any UI framework dependency.</summary>
public class HomeViewModel : IDisposable
{
    private readonly IDailyActivityService _service;
    private readonly ILogger<HomeViewModel> _logger;
    private CancellationTokenSource? _cts;

    public HomeViewModel(IDailyActivityService service, AppConfig config, ILogger<HomeViewModel> logger)
    {
        _service = service;
        Config   = config;
        _logger  = logger;
    }

    public AppConfig Config { get; }

    /// <summary>Raised whenever state changed; may be raised from any thread.</summary>
    public event Action? Changed;

    public DateTime  SelectedDate { get; set; } = DateTime.Today;
    public DateTime? FetchedDate  { get; private set; }
    public bool      HasFetched   { get; private set; }
    public bool      IsFetching   { get; private set; }
    public string?   AuthError    { get; set; }
    public List<string> Warnings  { get; } = [];

    public SectionState<TeamMessage>   Messages  { get; } = new();
    public SectionState<CalendarEvent> Events    { get; } = new();
    public SectionState<MailMessage>   Emails    { get; } = new();
    public SectionState<DevOpsCommit>  Commits   { get; } = new();
    public SectionState<DevOpsWorkItem> WorkItems { get; } = new();
    public SectionState<TodoTask>      Todo      { get; } = new();

    public bool CanForceRefresh => !IsFetching && SelectedDate.Date < DateTime.Today;

    public async Task FetchAsync(bool forceRefresh = false)
    {
        _cts?.Cancel();
        _cts?.Dispose();
        var cts = _cts = new CancellationTokenSource();
        var ct  = cts.Token;

        IsFetching  = true;
        HasFetched  = true;
        FetchedDate = SelectedDate;
        AuthError   = null;
        Warnings.Clear();

        Messages.Reset(Config.EnableMessages);
        Events.Reset(Config.EnableEvents);
        Emails.Reset(Config.EnableEmails);
        Commits.Reset(Config.EnableCommits);
        WorkItems.Reset(Config.EnableWorkItems);
        Todo.Reset(Config.EnableTodo);
        Changed?.Invoke();

        try
        {
            var date = DateOnly.FromDateTime(SelectedDate);
            var user = await _service.AuthenticateAsync(ct);

            // All fetchers run simultaneously; each pushes an update when done
            await Task.WhenAll(
                RunSection(Config.EnableMessages,  Messages,  () => _service.FetchMessagesAsync(user, date, AddWarning, ct, forceRefresh, OnPartialMessages)),
                RunSection(Config.EnableEvents,    Events,    () => _service.FetchEventsAsync(user, date, AddWarning, ct, forceRefresh)),
                RunSection(Config.EnableEmails,    Emails,    () => _service.FetchEmailsAsync(user, date, AddWarning, ct, forceRefresh)),
                RunSection(Config.EnableCommits,   Commits,   () => _service.FetchCommitsAsync(user, date, AddWarning, ct, forceRefresh)),
                RunSection(Config.EnableWorkItems, WorkItems, () => _service.FetchWorkItemsAsync(user, date, AddWarning, ct, forceRefresh)),
                RunSection(Config.EnableTodo,      Todo,      () => _service.FetchTodoTasksAsync(user, date, AddWarning, ct, forceRefresh)));
        }
        catch (OperationCanceledException)
        {
            ResetToStart();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Authentication failed");
            AuthError = ex.Message;
            Messages.IsLoading = Events.IsLoading = Emails.IsLoading = Commits.IsLoading = Todo.IsLoading = WorkItems.IsLoading = false;
        }
        finally
        {
            if (ReferenceEquals(_cts, cts))
            {
                IsFetching = false;
                _cts = null;
            }
            cts.Dispose();
            Changed?.Invoke();
        }
    }

    public void Cancel() => _cts?.Cancel();

    public void DismissAuthError() { AuthError = null; Changed?.Invoke(); }

    public void ClearWarnings() { Warnings.Clear(); Changed?.Invoke(); }

    public void Dispose() => _cts?.Cancel();

    private void ResetToStart()
    {
        HasFetched  = false;
        FetchedDate = null;
        Messages.Reset(false);
        Events.Reset(false);
        Emails.Reset(false);
        Commits.Reset(false);
        WorkItems.Reset(false);
        Todo.Reset(false);
        Warnings.Clear();
    }

    private void OnPartialMessages(List<TeamMessage> partial)
    {
        Messages.Items = partial;
        Changed?.Invoke();
    }

    private void AddWarning(string message)
    {
        lock (Warnings) Warnings.Add(message);
        Changed?.Invoke();
    }

    private async Task RunSection<T>(bool enabled, SectionState<T> state, Func<Task<List<T>>> fetch)
    {
        if (!enabled)
        {
            state.IsLoading = false;
            return;
        }

        try
        {
            state.Items = await fetch();
        }
        catch (OperationCanceledException)
        {
            // cancelled: handled by FetchAsync
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fetching a section failed");
            state.Error = ex.Message;
        }
        finally
        {
            state.IsLoading = false;
            Changed?.Invoke();
        }
    }
}
