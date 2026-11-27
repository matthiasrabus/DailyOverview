using Microsoft.EntityFrameworkCore;
using TeamsMessageFetcher;
using TeamsMessageFetcher.Data;
using TeamsMessageFetcher.Services;
using TeamsMessageFetcher.ViewModels;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
	.AddInteractiveServerComponents();

var dbPath = Path.Combine(AppContext.BaseDirectory, "dailyoverview.db");
var secretStore = SqliteSecretStore.Create(dbPath, Path.Combine(AppContext.BaseDirectory, "keys"));
var configStore = new JsonConfigStore(secrets: secretStore);
var config = configStore.Load();
builder.Services.AddSingleton<IConfigStore>(configStore);
builder.Services.AddSingleton(config);

// Level is evaluated on every call, so changes in Settings apply immediately
builder.Logging.SetMinimumLevel(LogLevel.Trace);
builder.Logging.AddFilter((_, level) => level >= config.MinLogLevel);
builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
builder.Logging.AddFilter("System", LogLevel.Warning);
builder.Logging.AddFilter("Microsoft.Hosting.Lifetime", LogLevel.Information);
builder.Logging.AddProvider(new FileLoggerProvider(Path.Combine(AppContext.BaseDirectory, "logs")));

builder.Services.AddInfrastructure(config, dbPath);
builder.Services.AddScoped<HomeViewModel>();
builder.Services.AddScoped<SettingsViewModel>();

var app = builder.Build();
FetchLog.Initialize(app.Services.GetRequiredService<ILoggerFactory>());

try
{
	var dbFactory = app.Services.GetRequiredService<IDbContextFactory<DailyOverviewDbContext>>();
	await using (var db = await dbFactory.CreateDbContextAsync())
	{
		// EnsureCreated does nothing when the file already contains tables (e.g. created by
		// SqliteSecretStore), so the cache tables would be missing. Create them idempotently.
		await db.Database.EnsureCreatedAsync();
		var script = db.Database.GenerateCreateScript()
			.Replace("CREATE TABLE ", "CREATE TABLE IF NOT EXISTS ")
			.Replace("CREATE UNIQUE INDEX ", "CREATE UNIQUE INDEX IF NOT EXISTS ")
			.Replace("CREATE INDEX ", "CREATE INDEX IF NOT EXISTS ");
		await db.Database.ExecuteSqlRawAsync(script);
	}

	var cutoff  = DateOnly.FromDateTime(DateTime.Today).AddDays(-config.RetentionDays);
	var removed = await app.Services.GetRequiredService<IActivityCache>().PurgeOlderThanAsync(cutoff);
	app.Logger.LogInformation("Local cache cleanup: {Count} entries older than {Cutoff} removed", removed, cutoff);
}
catch (Exception ex)
{
	app.Logger.LogError(ex, "Local cache initialization failed");
}

if (!app.Environment.IsDevelopment())
{
	app.UseExceptionHandler("/Error", createScopeForErrors: true);
	app.UseHsts();
}

app.UseHttpsRedirection();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
	.AddInteractiveServerRenderMode();

app.Run();
