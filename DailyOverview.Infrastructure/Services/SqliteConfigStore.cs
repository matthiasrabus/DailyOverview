using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace TeamsMessageFetcher;

/// <summary>Stores application settings in SQLite and the PAT in the encrypted secret store.</summary>
public sealed class SqliteConfigStore : IConfigStore
{
    private const string PatKey = "DevOpsPat";
    private readonly string _connectionString;
    private readonly SqliteSecretStore _secrets;
    private readonly Func<string, string?> _prompt;

    public SqliteConfigStore(string databasePath, SqliteSecretStore secrets, Func<string, string?>? prompt = null)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString();
        _secrets = secrets;
        _prompt = prompt ?? (label => { Console.Write(label); return Console.ReadLine(); });
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS AppSettings (Id INTEGER NOT NULL PRIMARY KEY CHECK (Id = 1), SettingsJson TEXT NOT NULL)";
        command.ExecuteNonQuery();
    }

    public bool HasSettings()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM AppSettings WHERE Id = 1)";
        return Convert.ToInt64(command.ExecuteScalar()) == 1;
    }

    public void Save(AppConfig config)
    {
        var settings = new AppConfig
        {
            TenantId = config.TenantId, ClientId = config.ClientId,
            DevOpsOrganization = config.DevOpsOrganization, TodoListName = config.TodoListName,
            EnableMessages = config.EnableMessages, EnableEvents = config.EnableEvents,
            EnableEmails = config.EnableEmails, EnableCommits = config.EnableCommits,
            EnableWorkItems = config.EnableWorkItems, EnableTodo = config.EnableTodo,
            ShowWarnings = config.ShowWarnings, MinLogLevel = config.MinLogLevel,
            RetentionDays = config.RetentionDays < 1 ? 30 : config.RetentionDays
        };
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        _secrets.Set(connection, transaction, PatKey, config.DevOpsPat);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO AppSettings (Id, SettingsJson) VALUES (1, $json) ON CONFLICT(Id) DO UPDATE SET SettingsJson = excluded.SettingsJson";
        command.Parameters.AddWithValue("$json", JsonSerializer.Serialize(settings));
        command.ExecuteNonQuery();
        transaction.Commit();
    }

    public AppConfig Load()
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: true);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT SettingsJson FROM AppSettings WHERE Id = 1";
        var json = command.ExecuteScalar() as string;
        var config = json is null ? new AppConfig() : JsonSerializer.Deserialize<AppConfig>(json)
            ?? throw new InvalidOperationException("Stored application settings are invalid.");
        config.DevOpsPat = _secrets.Get(connection, transaction, PatKey);
        transaction.Commit();
        config.TenantId = Environment.GetEnvironmentVariable("TEAMS_TENANT_ID") ?? config.TenantId;
        config.ClientId = Environment.GetEnvironmentVariable("TEAMS_CLIENT_ID") ?? config.ClientId;
        config.TodoListName = Environment.GetEnvironmentVariable("TEAMS_TODO_LIST") ?? config.TodoListName;
        if (string.IsNullOrWhiteSpace(config.TenantId))
            config.TenantId = _prompt("Enter your Azure AD Tenant ID: ")?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(config.ClientId))
            config.ClientId = _prompt("Enter your Azure AD Client ID (App Registration): ")?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(config.TenantId) || string.IsNullOrWhiteSpace(config.ClientId))
            throw new InvalidOperationException("TenantId and ClientId are required. Start the web app to configure them, or set TEAMS_TENANT_ID and TEAMS_CLIENT_ID.");
        if (string.IsNullOrWhiteSpace(config.TodoListName)) config.TodoListName = "Tasks";
        return config;
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}
