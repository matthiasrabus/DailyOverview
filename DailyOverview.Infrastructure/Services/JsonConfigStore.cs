using System.Text.Json;
using System.Text.Json.Nodes;

namespace TeamsMessageFetcher;

/// <summary>JSON file based <see cref="IConfigStore"/> (appsettings.json) with environment variable overlay.</summary>
public class JsonConfigStore : IConfigStore
{
    private readonly string _settingsPath;
    private readonly Func<string, string?> _prompt;
    private readonly ISecretStore? _secrets;
    private readonly bool _useEnvironmentVariables;

    private const string DevOpsPatKey = "DevOpsPat";

    public JsonConfigStore(string? settingsPath = null, Func<string, string?>? prompt = null, ISecretStore? secrets = null, bool useEnvironmentVariables = true)
    {
        _secrets      = secrets;
        _settingsPath = settingsPath ?? Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        _prompt       = prompt ?? (label => { Console.Write(label); return Console.ReadLine(); });
        _useEnvironmentVariables = useEnvironmentVariables;
    }

    public void Save(AppConfig config)
    {
        var settings = new AppSettings
        {
            TenantId           = config.TenantId,
            ClientId           = config.ClientId,
            DevOpsOrganization = config.DevOpsOrganization,
            DevOpsPat          = _secrets is null ? config.DevOpsPat : null,
            TodoListName       = config.TodoListName,
            EnableMessages     = config.EnableMessages,
            EnableEvents       = config.EnableEvents,
            EnableEmails       = config.EnableEmails,
            EnableCommits      = config.EnableCommits,
            EnableWorkItems    = config.EnableWorkItems,
            EnableTodo         = config.EnableTodo,
            ShowWarnings       = config.ShowWarnings,
            MinLogLevel        = config.MinLogLevel.ToString(),
            RetentionDays      = config.RetentionDays < 1 ? 30 : config.RetentionDays,
        };
        _secrets?.Set(DevOpsPatKey, config.DevOpsPat);
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };
        File.WriteAllText(_settingsPath, JsonSerializer.Serialize(settings, options));
    }

    public AppConfig Load()
    {
        var tenantId  = _useEnvironmentVariables ? Environment.GetEnvironmentVariable("TEAMS_TENANT_ID") : null;
        var clientId  = _useEnvironmentVariables ? Environment.GetEnvironmentVariable("TEAMS_CLIENT_ID") : null;
        string? devOpsOrg = null;
        string? devOpsPat = null;
        string? todoListName = _useEnvironmentVariables ? Environment.GetEnvironmentVariable("TEAMS_TODO_LIST") : null;
        AppSettings? settings = null;

        if (File.Exists(_settingsPath))
        {
            var json = File.ReadAllText(_settingsPath);
            settings = JsonSerializer.Deserialize<AppSettings>(json);

            tenantId  ??= settings?.TenantId;
            clientId  ??= settings?.ClientId;
            devOpsOrg ??= settings?.DevOpsOrganization;
            todoListName ??= settings?.TodoListName;
        }

        if (_secrets is null)
        {
            devOpsPat = settings?.DevOpsPat;
        }
        else
        {
            devOpsPat = _secrets.Get(DevOpsPatKey);
            if (string.IsNullOrEmpty(devOpsPat) && !string.IsNullOrEmpty(settings?.DevOpsPat))
            {
                devOpsPat = settings.DevOpsPat;
                _secrets.Set(DevOpsPatKey, devOpsPat);
            }
            if (!string.IsNullOrEmpty(settings?.DevOpsPat))
                RemovePlaintextPat();
        }

        if (string.IsNullOrEmpty(tenantId))
            tenantId = _prompt("Enter your Azure AD Tenant ID: ")?.Trim();

        if (string.IsNullOrEmpty(clientId))
            clientId = _prompt("Enter your Azure AD Client ID (App Registration): ")?.Trim();

        if (string.IsNullOrEmpty(tenantId) || string.IsNullOrEmpty(clientId))
            throw new InvalidOperationException("TenantId and ClientId are required. Start the web app to configure them, or set TEAMS_TENANT_ID and TEAMS_CLIENT_ID.");

        return new AppConfig
        {
            TenantId           = tenantId,
            ClientId           = clientId,
            DevOpsOrganization = devOpsOrg,
            DevOpsPat          = devOpsPat,
            TodoListName       = string.IsNullOrWhiteSpace(todoListName) ? "Tasks" : todoListName,
            EnableMessages     = settings?.EnableMessages ?? true,
            EnableEvents       = settings?.EnableEvents   ?? true,
            EnableEmails       = settings?.EnableEmails   ?? true,
            EnableCommits      = settings?.EnableCommits  ?? true,
            EnableWorkItems    = settings?.EnableWorkItems ?? true,
            EnableTodo         = settings?.EnableTodo     ?? true,
            ShowWarnings       = settings?.ShowWarnings   ?? true,
            MinLogLevel        = Enum.TryParse<LogLevel>(settings?.MinLogLevel, true, out var minLevel)
                                     ? minLevel : LogLevel.Information,
            RetentionDays      = settings?.RetentionDays is > 0 ? settings.RetentionDays.Value : 30,
        };
    }

    public void RemovePlaintextPat()
    {
        if (JsonNode.Parse(File.ReadAllText(_settingsPath)) is JsonObject obj && obj.Remove("DevOpsPat"))
            File.WriteAllText(_settingsPath, obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private class AppSettings
    {
        public string? TenantId           { get; set; }
        public string? ClientId           { get; set; }
        public string? DevOpsOrganization { get; set; }
        public string? DevOpsPat          { get; set; }
        public string? TodoListName       { get; set; }
        public bool?   EnableMessages     { get; set; }
        public bool?   EnableEvents       { get; set; }
        public bool?   EnableEmails       { get; set; }
        public bool?   EnableCommits      { get; set; }
        public bool?   EnableWorkItems    { get; set; }
        public bool?   EnableTodo         { get; set; }
        public bool?   ShowWarnings       { get; set; }
        public string? MinLogLevel        { get; set; }
        public int?    RetentionDays      { get; set; }
    }
}
