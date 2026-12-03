using Microsoft.Data.Sqlite;
using TeamsMessageFetcher;

namespace DailyOverview.Tests.Services;

public sealed class ApplicationDataTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dailyoverview-migration-" + Guid.NewGuid().ToString("N"));
    private string WebOutput => Path.Combine(_root, "TeamsMessageFetcher", "bin", "Debug", "net10.0");
    private string McpOutput => Path.Combine(_root, "DailyOverview.McpServer", "bin", "Debug", "net10.0");
    private string Shared => Path.Combine(_root, "shared");

    public ApplicationDataTests()
    {
        Directory.CreateDirectory(WebOutput);
        Directory.CreateDirectory(McpOutput);
        File.WriteAllText(Path.Combine(_root, "TeamsMessageFetcher", "TeamsMessageFetcher.csproj"), "<Project />");
    }

    public void Dispose() => Directory.Delete(_root, true);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Either_application_migrates_web_database_and_encrypted_pat(bool mcpFirst)
    {
        var oldDb = Path.Combine(WebOutput, "dailyoverview.db");
        var oldSecrets = SqliteSecretStore.Create(oldDb, Path.Combine(WebOutput, "keys"));
        var oldStore = new JsonConfigStore(Path.Combine(WebOutput, "appsettings.json"), _ => null, oldSecrets);
        oldStore.Save(new AppConfig { TenantId = "tenant", ClientId = "client", DevOpsPat = "secret", EnableEmails = false });
        using (var connection = new SqliteConnection($"Data Source={oldDb};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE CacheMarker (Value TEXT); INSERT INTO CacheMarker VALUES ('preserved')";
            command.ExecuteNonQuery();
        }

        var first = ApplicationData.Open(null, mcpFirst ? McpOutput : WebOutput, _ => null, Shared);
        var second = ApplicationData.Open(null, mcpFirst ? WebOutput : McpOutput, _ => null, Shared);

        Assert.Equal("tenant", first.Config.TenantId);
        Assert.Equal("secret", first.Config.DevOpsPat);
        Assert.Equal("secret", second.Config.DevOpsPat);
        Assert.False(second.Config.EnableEmails);
        using var shared = new SqliteConnection($"Data Source={Path.Combine(Shared, "dailyoverview.db")};Pooling=False");
        shared.Open();
        using var query = shared.CreateCommand();
        query.CommandText = "SELECT Value FROM CacheMarker";
        Assert.Equal("preserved", query.ExecuteScalar());
        query.CommandText = "SELECT SettingsJson FROM AppSettings";
        Assert.DoesNotContain("secret", (string)query.ExecuteScalar()!);
        query.CommandText = "SELECT EncryptedValue FROM Secrets WHERE Key = 'DevOpsPat'";
        Assert.DoesNotContain("secret", (string)query.ExecuteScalar()!);
    }

    [Fact]
    public void Migrates_plaintext_pat_and_removes_it_only_after_save()
    {
        var settings = Path.Combine(WebOutput, "appsettings.json");
        File.WriteAllText(settings, """{ "TenantId": "tenant", "ClientId": "client", "DevOpsPat": "old-pat" }""");

        var result = ApplicationData.Open(null, McpOutput, _ => null, Shared);

        Assert.Equal("old-pat", result.Config.DevOpsPat);
        Assert.DoesNotContain("old-pat", File.ReadAllText(settings));
        Assert.Equal("old-pat", ApplicationData.Open(null, WebOutput, _ => null, Shared).Config.DevOpsPat);
    }

    [Fact]
    public void Existing_shared_configuration_is_not_overwritten_by_legacy_data()
    {
        var first = ApplicationData.Open(Shared, WebOutput, label => label.Contains("Tenant") ? "new-tenant" : "new-client");
        first.Config.DevOpsPat = "new-pat";
        first.Store.Save(first.Config);
        File.WriteAllText(Path.Combine(WebOutput, "appsettings.json"), """{ "TenantId": "old", "ClientId": "old", "DevOpsPat": "old-pat" }""");

        var result = ApplicationData.Open(null, McpOutput, _ => null, Shared);

        Assert.Equal("new-tenant", result.Config.TenantId);
        Assert.Equal("new-pat", result.Config.DevOpsPat);
        Assert.Contains("old-pat", File.ReadAllText(Path.Combine(WebOutput, "appsettings.json")));
    }

    [Fact]
    public void Existing_settings_do_not_depend_on_legacy_json()
    {
        ApplicationData.Open(Shared, WebOutput, label => label.Contains("Tenant") ? "tenant" : "client");
        File.WriteAllText(Path.Combine(WebOutput, "appsettings.json"), "not valid json");
        File.WriteAllText(Path.Combine(Shared, "appsettings.json"), "not valid json");

        var result = ApplicationData.Open(null, McpOutput, _ => null, Shared);

        Assert.Equal("tenant", result.Config.TenantId);
    }

    [Fact]
    public void Configured_directory_is_used_by_both_and_initial_input_is_saved()
    {
        var first = ApplicationData.Open(Shared, WebOutput, label => label.Contains("Tenant") ? "tenant" : "client");
        var second = ApplicationData.Open(Shared, McpOutput, _ => null);
        Assert.Equal(first.DataDirectory, second.DataDirectory);
        Assert.Equal("tenant", second.Config.TenantId);
        Assert.Equal("client", second.Config.ClientId);
    }

    [Fact]
    public void Missing_configuration_reports_how_to_initialize()
    {
        var error = Assert.Throws<InvalidOperationException>(() => ApplicationData.Open(Shared, McpOutput, _ => null));
        Assert.Contains("Start the web app", error.Message);
        Assert.Contains("TEAMS_TENANT_ID", error.Message);
    }

    [Fact]
    public void Failed_settings_save_does_not_change_secret()
    {
        var result = ApplicationData.Open(Shared, WebOutput, label => label.Contains("Tenant") ? "tenant" : "client");
        result.Config.DevOpsPat = "original";
        result.Store.Save(result.Config);
        using (var connection = new SqliteConnection($"Data Source={Path.Combine(Shared, "dailyoverview.db")};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TRIGGER RejectSettings BEFORE UPDATE ON AppSettings BEGIN SELECT RAISE(FAIL, 'rejected'); END";
            command.ExecuteNonQuery();
        }
        result.Config.DevOpsPat = "replacement";

        Assert.Throws<SqliteException>(() => result.Store.Save(result.Config));
        Assert.Equal("original", result.Store.Load().DevOpsPat);
    }

    [Fact]
    public void Failed_legacy_import_keeps_plaintext_source_unchanged()
    {
        var settings = Path.Combine(WebOutput, "appsettings.json");
        File.WriteAllText(settings, """{ "ClientId": "client", "DevOpsPat": "old-pat" }""");

        Assert.Throws<InvalidOperationException>(() => ApplicationData.Open(null, McpOutput, _ => null, Shared));
        Assert.Contains("old-pat", File.ReadAllText(settings));
    }

    [Fact]
    public void Existing_database_is_preserved_and_legacy_secret_is_reencrypted()
    {
        var oldDb = Path.Combine(WebOutput, "dailyoverview.db");
        var oldSecrets = SqliteSecretStore.Create(oldDb, Path.Combine(WebOutput, "keys"));
        new JsonConfigStore(Path.Combine(WebOutput, "appsettings.json"), _ => null, oldSecrets)
            .Save(new AppConfig { TenantId = "tenant", ClientId = "client", DevOpsPat = "old-pat" });
        Directory.CreateDirectory(Shared);
        var sharedDb = Path.Combine(Shared, "dailyoverview.db");
        using (var connection = new SqliteConnection($"Data Source={sharedDb};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE ExistingMarker (Value TEXT); INSERT INTO ExistingMarker VALUES ('retained')";
            command.ExecuteNonQuery();
        }

        var result = ApplicationData.Open(null, McpOutput, _ => null, Shared);

        Assert.Equal("old-pat", result.Config.DevOpsPat);
        using var shared = new SqliteConnection($"Data Source={sharedDb};Pooling=False");
        shared.Open();
        using var query = shared.CreateCommand();
        query.CommandText = "SELECT Value FROM ExistingMarker";
        Assert.Equal("retained", query.ExecuteScalar());
    }
}
