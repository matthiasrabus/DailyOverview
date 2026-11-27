using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TeamsMessageFetcher.Data;

namespace DailyOverview.Tests.Infrastructure;

/// <summary>SQLite in-memory database shared by all contexts created through the factory.</summary>
public sealed class SqliteTestDb : IDbContextFactory<DailyOverviewDbContext>, IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly DbContextOptions<DailyOverviewDbContext> _options;

    public SqliteTestDb()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<DailyOverviewDbContext>().UseSqlite(_connection).Options;
        using var db = CreateDbContext();
        db.Database.EnsureCreated();
    }

    public DailyOverviewDbContext CreateDbContext() => new(_options);

    public void Dispose() => _connection.Dispose();
}
