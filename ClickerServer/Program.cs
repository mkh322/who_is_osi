using ClickerServer;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://localhost:5080");
builder.Services.AddDbContext<GameDb>(options =>
    options.UseSqlite("Data Source=clicker.db"));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<GameDb>();
    db.Database.EnsureCreated();
}

app.MapGet("/", () => "who is osi? API is running");

app.MapGet("/api/game/{playerId}", async (string playerId, GameDb db) =>
{
    var player = await GetPlayer(playerId, db);
    ApplyPassiveIncome(player);
    await db.SaveChangesAsync();
    return Results.Ok(ToDto(player));
});

app.MapPost("/api/game/{playerId}/click", async (string playerId, GameDb db) =>
{
    var player = await GetPlayer(playerId, db);
    ApplyPassiveIncome(player);
    player.Cookies += player.ClickPower;
    player.TotalClicks++;
    player.TotalCookiesEarned += player.ClickPower;
    await db.SaveChangesAsync();
    return Results.Ok(ToDto(player));
});

app.MapPost("/api/game/{playerId}/upgrade/{type}", async (string playerId, string type, GameDb db) =>
{
    var player = await GetPlayer(playerId, db);
    ApplyPassiveIncome(player);

    if (type == "click")
    {
        var cost = ClickUpgradeCost(player.ClickUpgradeCount);
        if (player.Cookies < cost)
            return Results.BadRequest(new { message = "Не хватает печенек." });

        player.Cookies -= cost;
        player.ClickPower += 1;
        player.ClickUpgradeCount++;
    }
    else if (type == "passive")
    {
        var cost = PassiveUpgradeCost(player.PassiveUpgradeCount);
        if (player.Cookies < cost)
            return Results.BadRequest(new { message = "Не хватает печенек." });

        player.Cookies -= cost;
        player.PassivePerSecond += 1;
        player.PassiveUpgradeCount++;
    }
    else
    {
        return Results.BadRequest(new { message = "Неизвестное улучшение." });
    }

    await db.SaveChangesAsync();
    return Results.Ok(ToDto(player));
});

app.MapPost("/api/game/{playerId}/rebirth", async (string playerId, GameDb db) =>
{
    var player = await GetPlayer(playerId, db);
    ApplyPassiveIncome(player);

    // Очки перерождения начисляются за накопленные печеньки.
    var gainedPoints = (int)Math.Floor(Math.Sqrt(player.Cookies / 10000.0));
    if (gainedPoints < 1)
        return Results.BadRequest(new { message = "Нужно минимум 10 000 печенек для перерождения." });

    player.RebirthPoints += gainedPoints;
    player.Rebirths++;
    player.Cookies = 0;
    player.ClickPower = 1;
    player.PassivePerSecond = 0;
    player.ClickUpgradeCount = 0;
    player.PassiveUpgradeCount = 0;
    player.LastUpdatedUtc = DateTime.UtcNow;

    await db.SaveChangesAsync();
    return Results.Ok(ToDto(player));
});

app.Run();

static async Task<PlayerState> GetPlayer(string playerId, GameDb db)
{
    playerId = playerId.Trim();
    if (string.IsNullOrWhiteSpace(playerId) || playerId.Length > 40)
        throw new ArgumentException("Имя игрока должно содержать от 1 до 40 символов.");

    var player = await db.Players.FindAsync(playerId);
    if (player != null) return player;

    player = new PlayerState { Id = playerId, LastUpdatedUtc = DateTime.UtcNow };
    db.Players.Add(player);
    await db.SaveChangesAsync();
    return player;
}

static void ApplyPassiveIncome(PlayerState player)
{
    var now = DateTime.UtcNow;
    var seconds = Math.Clamp((now - player.LastUpdatedUtc).TotalSeconds, 0, 60 * 60 * 24);
    var earned = seconds * player.PassivePerSecond;
    player.Cookies += earned;
    player.TotalCookiesEarned += earned;
    player.LastUpdatedUtc = now;
}

static double ClickUpgradeCost(int count) => Math.Round(10 * Math.Pow(1.7, count), 0);
static double PassiveUpgradeCost(int count) => Math.Round(25 * Math.Pow(1.8, count), 0);

static GameDto ToDto(PlayerState p)
{
    var achievements = new List<string>();
    if (p.TotalClicks >= 1) achievements.Add("Первый клик");
    if (p.TotalClicks >= 100) achievements.Add("100 кликов");
    if (p.TotalClicks >= 1000) achievements.Add("Ты не устал?");
    if (p.TotalCookiesEarned >= 1000) achievements.Add("Первая тысяча");
    if (p.PassivePerSecond >= 10) achievements.Add("Пассивный доход 10/сек");
    if (p.Rebirths >= 1) achievements.Add("Первое перерождение");
    if (p.Rebirths >= 5) achievements.Add("Пять перерождений");

    return new GameDto(
        p.Id, p.Cookies, p.ClickPower, p.PassivePerSecond,
        p.TotalClicks, p.TotalCookiesEarned, p.ClickUpgradeCount,
        p.PassiveUpgradeCount, p.RebirthPoints, p.Rebirths,
        ClickUpgradeCost(p.ClickUpgradeCount),
        PassiveUpgradeCost(p.PassiveUpgradeCount), achievements);
}
