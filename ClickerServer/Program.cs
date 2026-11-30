using ClickerServer;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls(Environment.GetEnvironmentVariable("CLICKER_SERVER_URL") ?? "http://localhost:5080");
builder.Services.AddDbContext<GameDb>(options =>
    options.UseSqlite("Data Source=clicker.db"));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<GameDb>();
    await GameDb.InitializeAsync(db);
}

app.MapGet("/", () => "who is osi? API is running");

app.MapPost("/api/players/register", async (RegisterPlayerRequest? request, GameDb db) =>
{
    var username = request?.Username?.Trim();
    if (string.IsNullOrWhiteSpace(username) || username.Length > 40)
        return Results.BadRequest(new { message = "Имя игрока должно содержать от 1 до 40 символов." });

    var player = await db.Players.FirstOrDefaultAsync(p => p.Username == username);
    if (player is null)
    {
        player = new PlayerState { Username = username, LastUpdatedUtc = DateTime.UtcNow };
        db.Players.Add(player);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            player = await db.Players.FirstOrDefaultAsync(p => p.Username == username);
            if (player is null) throw;
        }
    }

    return Results.Ok(ToDto(player));
});

app.MapGet("/api/players/{id:int}", async (int id, GameDb db) =>
{
    var player = await db.Players.FindAsync(id);
    return player is null ? Results.NotFound(new { message = "Игрок не найден." }) : Results.Ok(ToDto(player));
});

app.MapPost("/api/players/{id:int}/click", async (int id, ClickBatchRequest request, GameDb db) =>
{
    if (request.OperationId == Guid.Empty)
        return Results.BadRequest(new { message = "Нужен уникальный идентификатор операции." });
    if (request.ClickCount is < 1 or > 10_000)
        return Results.BadRequest(new { message = "Количество кликов должно быть от 1 до 10 000." });

    await using var transaction = await db.Database.BeginTransactionAsync();
    var operation = await db.ClickOperations.FindAsync(request.OperationId);
    if (operation is not null)
    {
        if (operation.PlayerId != id || operation.ClickCount != request.ClickCount)
            return Results.Conflict(new { message = "Этот идентификатор уже использован для другого пакета кликов." });

        var savedPlayer = await db.Players.FindAsync(id);
        if (savedPlayer is null) return Results.NotFound(new { message = "Игрок не найден." });
        return Results.Ok(ToDto(savedPlayer));
    }

    var player = await db.Players.FindAsync(id);
    if (player is null) return Results.NotFound(new { message = "Игрок не найден." });
    if (player.TotalClicks > long.MaxValue - request.ClickCount)
        return Results.BadRequest(new { message = "Достигнут предел счётчика кликов." });

    ApplyPassiveIncome(player);
    var addedCookies = player.ClickPower * request.ClickCount;
    if (!double.IsFinite(addedCookies) || !double.IsFinite(player.Cookies + addedCookies) ||
        !double.IsFinite(player.TotalCookiesEarned + addedCookies))
        return Results.BadRequest(new { message = "Пакет кликов превышает допустимый диапазон." });

    player.Cookies += addedCookies;
    player.TotalClicks += request.ClickCount;
    player.TotalCookiesEarned += addedCookies;
    db.ClickOperations.Add(new ClickOperation
    {
        OperationId = request.OperationId,
        PlayerId = id,
        ClickCount = request.ClickCount,
        CreatedAtUtc = DateTime.UtcNow
    });
    await db.SaveChangesAsync();
    await transaction.CommitAsync();
    return Results.Ok(ToDto(player));
});

app.MapGet("/api/leaderboard", async (int? limit, GameDb db) =>
{
    var take = Math.Clamp(limit ?? 100, 1, 100);
    var leaders = await db.Players.AsNoTracking()
        .OrderByDescending(p => p.TotalClicks)
        .ThenBy(p => p.Username)
        .Take(take)
        .Select(p => new LeaderboardDto(p.Id, p.Username, p.TotalClicks, p.CreatedAtUtc))
        .ToListAsync();
    return Results.Ok(leaders);
});

app.MapGet("/api/game/{playerId:int}", async (int playerId, GameDb db) =>
{
    var player = await db.Players.FindAsync(playerId);
    if (player is null) return Results.NotFound(new { message = "Игрок не найден." });
    ApplyPassiveIncome(player);
    await db.SaveChangesAsync();
    return Results.Ok(ToDto(player));
});

app.MapPost("/api/game/{playerId:int}/click", async (int playerId, GameDb db) =>
{
    var player = await db.Players.FindAsync(playerId);
    if (player is null) return Results.NotFound(new { message = "Игрок не найден." });
    ApplyPassiveIncome(player);
    if (player.TotalClicks == long.MaxValue || !double.IsFinite(player.Cookies + player.ClickPower) ||
        !double.IsFinite(player.TotalCookiesEarned + player.ClickPower))
        return Results.BadRequest(new { message = "Достигнут предел игрового счётчика." });
    player.Cookies += player.ClickPower;
    player.TotalClicks++;
    player.TotalCookiesEarned += player.ClickPower;
    await db.SaveChangesAsync();
    return Results.Ok(ToDto(player));
});

app.MapPost("/api/game/{playerId:int}/upgrade/{type}", async (int playerId, string type, GameDb db) =>
{
    var player = await db.Players.FindAsync(playerId);
    if (player is null) return Results.NotFound(new { message = "Игрок не найден." });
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

app.MapPost("/api/game/{playerId:int}/rebirth", async (int playerId, GameDb db) =>
{
    var player = await db.Players.FindAsync(playerId);
    if (player is null) return Results.NotFound(new { message = "Игрок не найден." });
    ApplyPassiveIncome(player);

    var gainedPoints = (int)Math.Floor(Math.Sqrt(player.Cookies / 10000.0));
    if (gainedPoints < 1)
        return Results.BadRequest(new { message = "Нужно минимум 10 000 печенек для перерождения." });

    if (player.RebirthPoints > int.MaxValue - gainedPoints || player.Rebirths == int.MaxValue)
        return Results.BadRequest(new { message = "Достигнут предел счётчика перерождений." });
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
        p.Id, p.Username, p.Cookies, p.ClickPower, p.PassivePerSecond,
        p.TotalClicks, p.TotalCookiesEarned, p.ClickUpgradeCount,
        p.PassiveUpgradeCount, p.RebirthPoints, p.Rebirths,
        ClickUpgradeCost(p.ClickUpgradeCount), PassiveUpgradeCost(p.PassiveUpgradeCount), achievements);
}
