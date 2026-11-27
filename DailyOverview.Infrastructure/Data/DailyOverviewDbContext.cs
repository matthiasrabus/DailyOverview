using Microsoft.EntityFrameworkCore;

namespace TeamsMessageFetcher.Data;

public class DailyOverviewDbContext : DbContext
{
    public DailyOverviewDbContext(DbContextOptions<DailyOverviewDbContext> options) : base(options) { }

    public DbSet<FetchMarker> FetchMarkers => Set<FetchMarker>();
    public DbSet<CachedItem>  CachedItems  => Set<CachedItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<FetchMarker>().HasKey(m => new { m.Date, m.Section });
        modelBuilder.Entity<CachedItem>().HasIndex(i => new { i.Date, i.Section });
    }
}
