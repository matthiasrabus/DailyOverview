namespace TeamsMessageFetcher.Services;

public record UserContext(string Email, string UserId);

public interface IDailyActivityService
{
    Task<UserContext> AuthenticateAsync(CancellationToken ct = default);

    Task<List<TeamMessage>> FetchMessagesAsync(UserContext user, DateOnly date, Action<string>? onWarning = null, CancellationToken ct = default, bool forceRefresh = false, Action<List<TeamMessage>>? onPartial = null);
    Task<List<CalendarEvent>> FetchEventsAsync(UserContext user, DateOnly date, Action<string>? onWarning = null, CancellationToken ct = default, bool forceRefresh = false);
    Task<List<MailMessage>> FetchEmailsAsync(UserContext user, DateOnly date, Action<string>? onWarning = null, CancellationToken ct = default, bool forceRefresh = false);
    Task<List<DevOpsCommit>> FetchCommitsAsync(UserContext user, DateOnly date, Action<string>? onWarning = null, CancellationToken ct = default, bool forceRefresh = false);
    Task<List<DevOpsWorkItem>> FetchWorkItemsAsync(UserContext user, DateOnly date, Action<string>? onWarning = null, CancellationToken ct = default, bool forceRefresh = false);
    Task<List<TodoTask>> FetchTodoTasksAsync(UserContext user, DateOnly date, Action<string>? onWarning = null, CancellationToken ct = default, bool forceRefresh = false);
}
