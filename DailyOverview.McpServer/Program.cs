using System.Security.Cryptography;
using System.Text;
using DailyOverview.McpServer;
using Microsoft.EntityFrameworkCore;
using TeamsMessageFetcher;
using TeamsMessageFetcher.Data;
using TeamsMessageFetcher.Services;

var builder = WebApplication.CreateBuilder(args);

var (dataDir, configStore, config) = ApplicationData.Open(
    builder.Configuration["DailyOverview:DataDirectory"], AppContext.BaseDirectory, prompt: _ => null);
var dbPath = Path.Combine(dataDir, "dailyoverview.db");

builder.Services.AddSingleton<IConfigStore>(configStore);
builder.Services.AddSingleton(config);
builder.Services.AddInfrastructure(config, dbPath);
builder.Services.AddSingleton(sp => new BackgroundLoadManager(
    new DailyActivityService(config, new BypassActivityCache()),
    sp.GetRequiredService<IActivityCache>(), config,
    sp.GetRequiredService<IHostApplicationLifetime>(), sp.GetRequiredService<ILogger<BackgroundLoadManager>>()));

builder.Services
    .AddMcpServer()
    .WithHttpTransport()
    .WithToolsFromAssembly();

var app = builder.Build();

await using (var db = await app.Services.GetRequiredService<IDbContextFactory<DailyOverviewDbContext>>().CreateDbContextAsync())
{
    await db.Database.EnsureCreatedAsync();
    var script = db.Database.GenerateCreateScript()
        .Replace("CREATE TABLE ", "CREATE TABLE IF NOT EXISTS ")
        .Replace("CREATE UNIQUE INDEX ", "CREATE UNIQUE INDEX IF NOT EXISTS ")
        .Replace("CREATE INDEX ", "CREATE INDEX IF NOT EXISTS ");
    await db.Database.ExecuteSqlRawAsync(script);
}

// Optional protection: set Mcp:ApiKey and send it as "Authorization: Bearer <key>" or "X-Api-Key".
var apiKey = app.Configuration["Mcp:ApiKey"];
if (!string.IsNullOrEmpty(apiKey))
{
    var expected = Encoding.UTF8.GetBytes(apiKey);
    app.Use(async (ctx, next) =>
    {
        var supplied = ctx.Request.Headers["X-Api-Key"].ToString();
        if (string.IsNullOrEmpty(supplied))
        {
            var auth = ctx.Request.Headers.Authorization.ToString();
            if (auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) supplied = auth[7..].Trim();
        }

        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(supplied), expected))
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
        await next();
    });
}

app.MapMcp("/mcp");

app.Run();
