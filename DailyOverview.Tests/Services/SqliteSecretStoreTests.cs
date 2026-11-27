using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using TeamsMessageFetcher;

namespace DailyOverview.Tests.Services;

public sealed class SqliteSecretStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dailyoverview-secrets-" + Guid.NewGuid().ToString("N"));
    private readonly string _db;
    private readonly string _settings;

    public SqliteSecretStoreTests()
    {
        Directory.CreateDirectory(_dir);
        _db = Path.Combine(_dir, "test.db");
        _settings = Path.Combine(_dir, "appsettings.json");
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private SqliteSecretStore Store() => new(_db, new EphemeralDataProtectionProvider());

    [Fact]
    public void Set_then_Get_roundtrips()
    {
        var store = Store();
        store.Set("k", "secret");

        Assert.Equal("secret", store.Get("k"));
    }

    [Fact]
    public void Get_returns_null_for_unknown_key()
    {
        Assert.Null(Store().Get("missing"));
    }

    [Fact]
    public void Set_overwrites_and_empty_value_deletes()
    {
        var store = Store();
        store.Set("k", "one");
        store.Set("k", "two");
        Assert.Equal("two", store.Get("k"));

        store.Set("k", null);
        Assert.Null(store.Get("k"));
    }

    [Fact]
    public void Value_is_not_stored_in_plaintext()
    {
        Store().Set("k", "my-plain-secret");

        using var connection = new SqliteConnection($"Data Source={_db};Pooling=False");
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT EncryptedValue FROM Secrets WHERE Key = 'k'";
        var raw = (string)cmd.ExecuteScalar()!;

        Assert.NotEmpty(raw);
        Assert.DoesNotContain("my-plain-secret", raw);
    }

    [Fact]
    public void ConfigStore_saves_pat_in_secret_store_not_in_json()
    {
        var secrets = Store();
        var config = new AppConfig { TenantId = "t", ClientId = "c", DevOpsPat = "pat-123" };

        new JsonConfigStore(_settings, _ => null, secrets).Save(config);

        Assert.DoesNotContain("pat-123", File.ReadAllText(_settings));
        Assert.Equal("pat-123", new JsonConfigStore(_settings, _ => null, secrets).Load().DevOpsPat);
    }

    [Fact]
    public void ConfigStore_migrates_plaintext_pat_from_json()
    {
        File.WriteAllText(_settings, """{ "TenantId": "t", "ClientId": "c", "DevOpsPat": "legacy-pat" }""");
        var secrets = Store();

        var loaded = new JsonConfigStore(_settings, _ => null, secrets).Load();

        Assert.Equal("legacy-pat", loaded.DevOpsPat);
        Assert.Equal("legacy-pat", secrets.Get("DevOpsPat"));
        Assert.DoesNotContain("legacy-pat", File.ReadAllText(_settings));
    }
}
