namespace TeamsMessageFetcher;

// ─── App Configuration ────────────────────────────────────────────────────────

public class AppConfig
{
    public string  TenantId           { get; set; } = string.Empty;
    public string  ClientId           { get; set; } = string.Empty;

    // Azure DevOps — optional; commits are skipped when either is absent
    public string? DevOpsOrganization { get; set; }
    public string? DevOpsPat          { get; set; }

    // Microsoft To Do — optional; defaults to "Tasks" when absent
    public string  TodoListName       { get; set; } = "Tasks";

    // Component switches
    public bool EnableMessages { get; set; } = true;
    public bool EnableEvents   { get; set; } = true;
    public bool EnableEmails   { get; set; } = true;
    public bool EnableCommits  { get; set; } = true;
    public bool EnableWorkItems { get; set; } = true;
    public bool EnableTodo     { get; set; } = true;
    public bool ShowWarnings   { get; set; } = true;

    // Minimum severity written to the console and the log file
    public LogLevel MinLogLevel { get; set; } = LogLevel.Information;

    // Days to keep cached data in the local database (minimum 1)
    public int RetentionDays { get; set; } = 30;
}
