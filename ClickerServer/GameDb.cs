using Microsoft.EntityFrameworkCore;

namespace ClickerServer;

public class GameDb : DbContext
{
    public GameDb(DbContextOptions<GameDb> options) : base(options) { }
    public DbSet<PlayerState> Players => Set<PlayerState>();
}

public class PlayerState
{
    public string Id { get; set; } = "";
    public double Cookies { get; set; }
    public double ClickPower { get; set; } = 1;
    public double PassivePerSecond { get; set; }
    public long TotalClicks { get; set; }
    public double TotalCookiesEarned { get; set; }
    public int ClickUpgradeCount { get; set; }
    public int PassiveUpgradeCount { get; set; }
    public int RebirthPoints { get; set; }
    public int Rebirths { get; set; }
    public DateTime LastUpdatedUtc { get; set; } = DateTime.UtcNow;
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
    int RebirthPoints,
    int Rebirths,
    double ClickUpgradeCost,
    double PassiveUpgradeCost,
    List<string> Achievements);
