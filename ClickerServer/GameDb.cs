using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace ClickerServer;

public class GameDb : DbContext
{
    public GameDb(DbContextOptions<GameDb> options) : base(options) { }
    public DbSet<PlayerState> Players => Set<PlayerState>();
    public DbSet<ClickOperation> ClickOperations => Set<ClickOperation>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PlayerState>(entity =>
        {
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Username).IsRequired().UseCollation("NOCASE");
            entity.HasIndex(p => p.Username).IsUnique();
        });

        modelBuilder.Entity<ClickOperation>(entity =>
        {
            entity.HasKey(o => o.OperationId);
            entity.HasOne<PlayerState>().WithMany().HasForeignKey(o => o.PlayerId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    public static async Task InitializeAsync(GameDb db)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
            await connection.OpenAsync();

        await using (var check = connection.CreateCommand())
        {
            check.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name='Players';";
            var exists = await check.ExecuteScalarAsync();
            if (exists is null)
            {
                await db.Database.EnsureCreatedAsync();
                return;
            }
        }

        string? idType = null;
        await using (var columns = connection.CreateCommand())
        {
            columns.CommandText = "PRAGMA table_info('Players');";
            await using var reader = await columns.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                if (string.Equals(reader.GetString(1), "Id", StringComparison.OrdinalIgnoreCase))
                {
                    idType = reader.GetString(2);
                    break;
                }
            }
        }

        if (string.Equals(idType, "TEXT", StringComparison.OrdinalIgnoreCase))
        {
            await using var transaction = await connection.BeginTransactionAsync();
            try
            {
                await ExecuteAsync(connection, transaction, "ALTER TABLE Players RENAME TO Players_Legacy;");
                await ExecuteAsync(connection, transaction, """
                    CREATE TABLE Players (
                        Id INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
                        Username TEXT NOT NULL COLLATE NOCASE,
                        CreatedAtUtc TEXT NOT NULL,
                        Cookies REAL NOT NULL,
                        ClickPower REAL NOT NULL,
                        PassivePerSecond REAL NOT NULL,
                        TotalClicks INTEGER NOT NULL,
                        TotalCookiesEarned REAL NOT NULL,
                        ClickUpgradeCount INTEGER NOT NULL,
                        PassiveUpgradeCount INTEGER NOT NULL,
                        RebirthPoints INTEGER NOT NULL,
                        Rebirths INTEGER NOT NULL,
                        LastUpdatedUtc TEXT NOT NULL
                    );
                    """);
                await ExecuteAsync(connection, transaction, """
                    INSERT INTO Players (Username, CreatedAtUtc, Cookies, ClickPower, PassivePerSecond, TotalClicks,
                        TotalCookiesEarned, ClickUpgradeCount, PassiveUpgradeCount, RebirthPoints,
                        Rebirths, LastUpdatedUtc)
                    SELECT Id, LastUpdatedUtc, Cookies, ClickPower, PassivePerSecond, TotalClicks,
                        TotalCookiesEarned, ClickUpgradeCount, PassiveUpgradeCount, RebirthPoints,
                        Rebirths, LastUpdatedUtc
                    FROM Players_Legacy ORDER BY Id;
                    """);
                await ExecuteAsync(connection, transaction,
                    "CREATE UNIQUE INDEX IX_Players_Username ON Players (Username COLLATE NOCASE);");
                await ExecuteAsync(connection, transaction, "DROP TABLE Players_Legacy;");
                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }
        else if (idType is null)
        {
            throw new InvalidOperationException("Таблица Players существует, но её схема не распознана. База данных не изменена.");
        }

        await db.Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX IF NOT EXISTS IX_Players_Username ON Players (Username COLLATE NOCASE);");
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS ClickOperations (
                OperationId TEXT NOT NULL PRIMARY KEY,
                PlayerId INTEGER NOT NULL,
                ClickCount INTEGER NOT NULL,
                CreatedAtUtc TEXT NOT NULL,
                FOREIGN KEY (PlayerId) REFERENCES Players (Id) ON DELETE CASCADE
            );
            """);
    }

    private static async Task ExecuteAsync(DbConnection connection, DbTransaction transaction, string sql)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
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
    public int RebirthPoints { get; set; }
    public int Rebirths { get; set; }
    public DateTime LastUpdatedUtc { get; set; } = DateTime.UtcNow;
}

public class ClickOperation
{
    public Guid OperationId { get; set; }
    public int PlayerId { get; set; }
    public int ClickCount { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public record RegisterPlayerRequest(string Username);
public record ClickBatchRequest(Guid OperationId, int ClickCount);
public record GameDto(
    int PlayerId,
    string Username,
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
public record LeaderboardDto(int PlayerId, string Username, long TotalClicks, DateTime CreatedAtUtc);
