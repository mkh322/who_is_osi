using Microsoft.EntityFrameworkCore;

namespace ClickerServer;

public class GameDb : DbContext
{
    public GameDb(DbContextOptions<GameDb> options) : base(options) { }
    public DbSet<PlayerState> Players => Set<PlayerState>();
    public DbSet<PlayerAccount> PlayerAccounts => Set<PlayerAccount>();
    public DbSet<PlayerSession> PlayerSessions => Set<PlayerSession>();
    public DbSet<ProcessedClickBatch> ProcessedClickBatches => Set<ProcessedClickBatch>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PlayerAccount>(entity =>
        {
            entity.HasKey(account => account.PlayerId);
            entity.HasIndex(account => account.NormalizedUsername).IsUnique();
        });

        modelBuilder.Entity<PlayerSession>(entity =>
        {
            entity.HasKey(session => session.TokenHash);
            entity.HasIndex(session => session.PlayerId);
        });

        modelBuilder.Entity<ProcessedClickBatch>(entity =>
        {
            entity.HasKey(batch => batch.BatchId);
        });
    }
}

public class PlayerState
{
    public int Id { get; set; }
    public string Username { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public double Cookies { get; set; }
    public double ClickPower { get; set; } = 1;
    public double PassivePerSecond { get; set; }
    public long TotalClicks { get; set; }
    public double TotalCookiesEarned { get; set; }
    public int ClickUpgradeCount { get; set; }
    public int PassiveUpgradeCount { get; set; }
    public int GrandmaCount { get; set; }
    public int FarmCount { get; set; }
    public int RebirthClickLevel { get; set; }
    public int RebirthPassiveLevel { get; set; }
    public int RebirthPoints { get; set; }
    public int Rebirths { get; set; }
    public DateTime LastUpdatedUtc { get; set; } = DateTime.UtcNow;
}

public class PlayerAccount
{
    public string PlayerId { get; set; } = "";
    public string Username { get; set; } = "";
    public string NormalizedUsername { get; set; } = "";
    public string PasswordHash { get; set; } = "";
}

public class PlayerSession
{
    public string TokenHash { get; set; } = "";
    public string PlayerId { get; set; } = "";
    public DateTime ExpiresAtUtc { get; set; }
}

public record GameDto(
    string PlayerId,
    double Cookies,
    double ClickPower,
    double PassivePerSecond,
    long TotalClicks,
    double TotalCookiesEarned,
    int ClickUpgradeCount,
    int PassiveUpgradeCount,
    int GrandmaCount,
    int FarmCount,
    int GrandmaUpgradeCost,
    int FarmUpgradeCost,
    int RebirthClickLevel,
    int RebirthPassiveLevel,
    int RebirthClickCost,
    int RebirthPassiveCost,
    int RebirthPoints,
    int Rebirths,
    double ClickUpgradeCost,
    double PassiveUpgradeCost,
    List<string> Achievements);

public record LeaderboardPlayerDto(string Username, long TotalClicks, int Rebirths);

public record LeaderboardDto(int Rank, string Username, long TotalClicks, int Rebirths);

public class ProcessedClickBatch
{
    public string BatchId { get; set; } = "";
    public string PlayerId { get; set; } = "";
}
