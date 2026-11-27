using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using ModelContextProtocol.Server;
using TeamsMessageFetcher;
using TeamsMessageFetcher.Services;

namespace DailyOverview.McpServer;

[McpServerToolType]
public sealed class DailyOverviewTools(IDailyActivityService service, AppConfig config)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [McpServerTool(Name = "get_daily_overview", ReadOnly = true)]
    [Description("Returns the daily overview for one day: Teams messages, calendar events, emails, DevOps commits, work items and To Do tasks (only sections enabled in the settings). Teams message bodies are previews by default; request full bodies when needed.")]
    public async Task<string> GetDailyOverview(
        [Description("Date as yyyy-MM-dd. Defaults to today.")] string? date = null,
        [Description("Include complete Teams message bodies in addition to previews. Defaults to false to reduce response size.")] bool includeFullMessageBodies = false,
        CancellationToken ct = default)
    {
        DateOnly day;
        if (string.IsNullOrWhiteSpace(date)) day = DateOnly.FromDateTime(DateTime.Today);
        else if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day))
            throw new ArgumentException("Invalid date. Expected format: yyyy-MM-dd.", nameof(date));

        var user = await service.AuthenticateAsync(ct);
        var warnings = new List<string>();
        var sections = new Dictionary<string, object?>();

        async Task Run<T>(bool enabled, string name, Func<Task<List<T>>> fetch)
        {
            if (!enabled) return;
            try { sections[name] = await fetch(); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                warnings.Add($"{name}: {ex.Message}");
            }
        }

        void Warn(string w) { lock (warnings) warnings.Add(w); }

        await Run(config.EnableMessages, "messages", async () =>
        {
            var messages = await service.FetchMessagesAsync(user, day, Warn, ct);
            return messages.Select(message => new OverviewMessage(
                message.Id, message.Source, message.SenderName, message.IsSentByMe,
                message.Timestamp, message.BodyPreview, message.MessageType, message.WebLink,
                includeFullMessageBodies ? message.FullBody : null)).ToList();
        });
        await Run(config.EnableEvents,    "events",    () => service.FetchEventsAsync(user, day, Warn, ct));
        await Run(config.EnableEmails,    "emails",    () => service.FetchEmailsAsync(user, day, Warn, ct));
        await Run(config.EnableCommits,   "commits",   () => service.FetchCommitsAsync(user, day, Warn, ct));
        await Run(config.EnableWorkItems, "workItems", () => service.FetchWorkItemsAsync(user, day, Warn, ct));
        await Run(config.EnableTodo,      "todo",      () => service.FetchTodoTasksAsync(user, day, Warn, ct));

        return JsonSerializer.Serialize(new { date = day.ToString("yyyy-MM-dd"), user = user.Email, messageBodyMode = includeFullMessageBodies ? "full" : "preview", sections, warnings }, JsonOptions);
    }

    private sealed record OverviewMessage(
        string Id, string Source, string SenderName, bool IsSentByMe, DateTime Timestamp,
        string BodyPreview, string MessageType, string WebLink,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? FullBody);
}
