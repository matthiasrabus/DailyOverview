using Microsoft.Extensions.Logging;
using TeamsMessageFetcher;

namespace DailyOverview.Tests.Services;

public sealed class JsonConfigStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dailyoverview-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _path;

    public JsonConfigStoreTests()
    {
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "appsettings.json");
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private JsonConfigStore Store(Func<string, string?>? prompt = null) => new(_path, prompt ?? (_ => null));

    [Fact]
    public void Save_then_Load_roundtrips_values()
    {
        var config = new AppConfig
        {
            TenantId = "tenant", ClientId = "client", DevOpsOrganization = "org", DevOpsPat = "pat",
            TodoListName = "Mine", EnableEmails = false, ShowWarnings = false,
            MinLogLevel = LogLevel.Warning, RetentionDays = 7,
        };

        Store().Save(config);
        var loaded = Store().Load();

        Assert.Equal("org", loaded.DevOpsOrganization);
        Assert.Equal("Mine", loaded.TodoListName);
        Assert.False(loaded.EnableEmails);
        Assert.True(loaded.EnableEvents);
        Assert.False(loaded.ShowWarnings);
        Assert.Equal(LogLevel.Warning, loaded.MinLogLevel);
        Assert.Equal(7, loaded.RetentionDays);
    }

    [Fact]
    public void Save_normalizes_invalid_retention()
    {
        Store().Save(new AppConfig { TenantId = "t", ClientId = "c", RetentionDays = 0 });

        Assert.Equal(30, Store().Load().RetentionDays);
    }

    [Fact]
    public void Load_prompts_when_ids_are_missing()
    {
        Environment.SetEnvironmentVariable("TEAMS_TENANT_ID", null);
        Environment.SetEnvironmentVariable("TEAMS_CLIENT_ID", null);
        var asked = new List<string>();

        var loaded = Store(label => { asked.Add(label); return label.Contains("Tenant") ? " tid " : "cid"; }).Load();

        Assert.Equal(2, asked.Count);
        Assert.Equal("tid", loaded.TenantId);
        Assert.Equal("cid", loaded.ClientId);
        Assert.Equal("Tasks", loaded.TodoListName);
    }

    [Fact]
    public void Load_throws_when_ids_cannot_be_determined()
    {
        Environment.SetEnvironmentVariable("TEAMS_TENANT_ID", null);
        Environment.SetEnvironmentVariable("TEAMS_CLIENT_ID", null);

        Assert.Throws<InvalidOperationException>(() => Store().Load());
    }
}
