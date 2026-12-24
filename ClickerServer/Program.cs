using System.Security.Cryptography;
using System.Globalization;
using System.Text;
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
    // Добавляем новые поля без удаления существующих данных у тех, кто уже играл.
    var newColumns = new[]
    {
        ("GrandmaCount", "INTEGER NOT NULL DEFAULT 0"),
        ("FarmCount", "INTEGER NOT NULL DEFAULT 0"),
        ("RebirthClickLevel", "INTEGER NOT NULL DEFAULT 0"),
        ("RebirthPassiveLevel", "INTEGER NOT NULL DEFAULT 0")
    };
    foreach (var column in newColumns)
    {
        try
        {
            db.Database.ExecuteSqlRaw($"ALTER TABLE Players ADD COLUMN {column.Item1} {column.Item2}");
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode == 1)
        {
            // Колонка уже существует — продолжаем запуск.
        }
    }
    db.Database.ExecuteSqlRaw("""
        CREATE TABLE IF NOT EXISTS "PlayerAccounts" (
            "PlayerId" TEXT NOT NULL CONSTRAINT "PK_PlayerAccounts" PRIMARY KEY,
            "Username" TEXT NOT NULL,
            "NormalizedUsername" TEXT NOT NULL,
            "PasswordHash" TEXT NOT NULL
        );
        CREATE UNIQUE INDEX IF NOT EXISTS "IX_PlayerAccounts_NormalizedUsername"
            ON "PlayerAccounts" ("NormalizedUsername");
        CREATE TABLE IF NOT EXISTS "PlayerSessions" (
            "TokenHash" TEXT NOT NULL CONSTRAINT "PK_PlayerSessions" PRIMARY KEY,
            "PlayerId" TEXT NOT NULL,
            "ExpiresAtUtc" TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS "IX_PlayerSessions_PlayerId"
            ON "PlayerSessions" ("PlayerId");
        CREATE TABLE IF NOT EXISTS "ProcessedClickBatches" (
            "BatchId" TEXT NOT NULL CONSTRAINT "PK_ProcessedClickBatches" PRIMARY KEY,
            "PlayerId" TEXT NOT NULL
        );
        """);
}

app.MapGet("/", () => "who is osi? API is running");

app.MapGet("/api/leaderboard", async (GameDb db) =>
{
    var players = await (
        from account in db.PlayerAccounts.AsNoTracking()
        join player in db.Players.AsNoTracking()
            on account.PlayerId equals player.Id.ToString()
        orderby player.TotalClicks descending, account.NormalizedUsername
        select new LeaderboardPlayerDto(account.Username, player.TotalClicks, player.Rebirths))
        .ToListAsync();

    var leaders = players.Select((player, index) =>
        new LeaderboardDto(index + 1, player.Username, player.TotalClicks, player.Rebirths));
    return Results.Ok(leaders);
});

app.MapPost("/api/auth/register", async (AuthRequest? request, GameDb db) =>
{
    if (request is null)
        return Results.BadRequest(new { message = "Укажите имя пользователя и пароль." });
    if (!TryNormalizeUsername(request.Username, out var username, out var normalizedUsername, out var usernameError))
        return Results.BadRequest(new { message = usernameError });

    if (request.Password is null || request.Password.Length < 8 || request.Password.Length > 128)
        return Results.BadRequest(new { message = "Пароль должен содержать от 8 до 128 символов." });

    if (await db.PlayerAccounts.AnyAsync(account => account.NormalizedUsername == normalizedUsername))
        return Results.Conflict(new { message = "Это имя пользователя уже занято." });

    var player = await db.Players.SingleOrDefaultAsync(existing => existing.Username == username);
    await using var transaction = await db.Database.BeginTransactionAsync();

    try
    {
        if (player is null)
        {
            var now = DateTime.UtcNow;
            player = new PlayerState
            {
                Username = username,
                CreatedAtUtc = now,
                LastUpdatedUtc = now
            };
            db.Players.Add(player);
            await db.SaveChangesAsync();
        }

        var playerId = player.Id.ToString(CultureInfo.InvariantCulture);
        var account = new PlayerAccount
        {
            PlayerId = playerId,
            Username = player.Username,
            NormalizedUsername = normalizedUsername,
            PasswordHash = HashPassword(request.Password)
        };
        var session = CreateSession(playerId);

        db.PlayerAccounts.Add(account);
        db.PlayerSessions.Add(session.Session);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        return Results.Created($"/api/game/{playerId}", new AuthResponse(
            playerId, username, session.AccessToken, session.Session.ExpiresAtUtc));
    }
    catch (DbUpdateException)
    {
        await transaction.RollbackAsync();
        db.ChangeTracker.Clear();

        if (await db.PlayerAccounts.AnyAsync(existing => existing.NormalizedUsername == normalizedUsername))
            return Results.Conflict(new { message = "Это имя пользователя уже занято." });

        throw;
    }
});

app.MapPost("/api/auth/login", async (AuthRequest? request, GameDb db) =>
{
    if (request is null)
        return Results.BadRequest(new { message = "Укажите имя пользователя и пароль." });
    if (!TryNormalizeUsername(request.Username, out _, out var normalizedUsername, out var usernameError))
        return Results.BadRequest(new { message = usernameError });

    if (request.Password is null)
        return Results.BadRequest(new { message = "Укажите пароль." });
    if (request.Password.Length > 128)
        return Results.BadRequest(new { message = "Пароль должен содержать не более 128 символов." });

    var account = await db.PlayerAccounts.SingleOrDefaultAsync(existing => existing.NormalizedUsername == normalizedUsername);
    if (account is null || !VerifyPassword(request.Password, account.PasswordHash))
        return Results.Unauthorized();

    var session = CreateSession(account.PlayerId);
    db.PlayerSessions.Add(session.Session);
    await db.SaveChangesAsync();

    return Results.Ok(new AuthResponse(
        account.PlayerId, account.Username, session.AccessToken, session.Session.ExpiresAtUtc));
});

app.MapGet("/api/game/{playerId}", async (string playerId, HttpContext context, GameDb db) =>
{
    var authenticatedPlayerId = await GetAuthenticatedPlayerId(context, db);
    if (authenticatedPlayerId is null)
        return Results.Unauthorized();
    if (!string.Equals(playerId, authenticatedPlayerId, StringComparison.Ordinal))
        return Results.StatusCode(StatusCodes.Status403Forbidden);

    if (!int.TryParse(authenticatedPlayerId, NumberStyles.None, CultureInfo.InvariantCulture, out var numericPlayerId))
        return Results.Unauthorized();
    var player = await db.Players.FindAsync(numericPlayerId);
    if (player is null)
        return Results.NotFound();

    ApplyPassiveIncome(player);
    await db.SaveChangesAsync();
    return Results.Ok(ToDto(player));
});

app.MapPost("/api/game/{playerId}/click", async (string playerId, HttpContext context, GameDb db) =>
{
    var authenticatedPlayerId = await GetAuthenticatedPlayerId(context, db);
    if (authenticatedPlayerId is null)
        return Results.Unauthorized();
    if (!string.Equals(playerId, authenticatedPlayerId, StringComparison.Ordinal))
        return Results.StatusCode(StatusCodes.Status403Forbidden);

    if (!int.TryParse(authenticatedPlayerId, NumberStyles.None, CultureInfo.InvariantCulture, out var numericPlayerId))
        return Results.Unauthorized();
    var player = await db.Players.FindAsync(numericPlayerId);
    if (player is null)
        return Results.NotFound();

    ApplyPassiveIncome(player);
    player.Cookies += player.ClickPower;
    player.TotalClicks++;
    player.TotalCookiesEarned += player.ClickPower;
    await db.SaveChangesAsync();
    return Results.Ok(ToDto(player));
});

app.MapPost("/api/game/{playerId}/clicks", async (string playerId, ClickBatchRequest? request, HttpContext context, GameDb db) =>
{
    var authenticatedPlayerId = await GetAuthenticatedPlayerId(context, db);
    if (authenticatedPlayerId is null)
        return Results.Unauthorized();
    if (!string.Equals(playerId, authenticatedPlayerId, StringComparison.Ordinal))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    if (request is null || request.BatchId == Guid.Empty || request.Clicks < 1 || request.Clicks > 10000)
        return Results.BadRequest(new { message = "Некорректная пачка кликов." });
    if (!int.TryParse(authenticatedPlayerId, NumberStyles.None, CultureInfo.InvariantCulture, out var numericPlayerId))
        return Results.Unauthorized();

    var player = await db.Players.FindAsync(numericPlayerId);
    if (player is null)
        return Results.NotFound();

    var batchId = request.BatchId.ToString("N");
    if (await db.ProcessedClickBatches.AnyAsync(batch => batch.BatchId == batchId))
        return Results.Ok(ToDto(player));

    await using var transaction = await db.Database.BeginTransactionAsync();
    ApplyPassiveIncome(player);
    var earned = player.ClickPower * request.Clicks;
    player.Cookies += earned;
    player.TotalClicks += request.Clicks;
    player.TotalCookiesEarned += earned;
    db.ProcessedClickBatches.Add(new ProcessedClickBatch
    {
        BatchId = batchId,
        PlayerId = authenticatedPlayerId
    });
    await db.SaveChangesAsync();
    await transaction.CommitAsync();
    return Results.Ok(ToDto(player));
});

app.MapPost("/api/game/{playerId}/upgrade/{type}", async (string playerId, string type, HttpContext context, GameDb db) =>
{
    var authenticatedPlayerId = await GetAuthenticatedPlayerId(context, db);
    if (authenticatedPlayerId is null)
        return Results.Unauthorized();
    if (!string.Equals(playerId, authenticatedPlayerId, StringComparison.Ordinal))
        return Results.StatusCode(StatusCodes.Status403Forbidden);

    if (!int.TryParse(authenticatedPlayerId, NumberStyles.None, CultureInfo.InvariantCulture, out var numericPlayerId))
        return Results.Unauthorized();
    var player = await db.Players.FindAsync(numericPlayerId);
    if (player is null)
        return Results.NotFound();

    ApplyPassiveIncome(player);

    if (type == "click")
    {
        var cost = ClickUpgradeCost(player.ClickUpgradeCount);
        if (player.Cookies < cost)
            return Results.BadRequest(new { message = "Не хватает печенек." });

        player.Cookies -= cost;
        player.ClickPower += Math.Pow(2, player.RebirthClickLevel);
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
    else if (type == "grandma")
    {
        var cost = GrandmaUpgradeCost(player.GrandmaCount);
        if (player.Cookies < cost)
            return Results.BadRequest(new { message = "Не хватает печенек." });
        player.Cookies -= cost;
        player.GrandmaCount++;
    }
    else if (type == "farm")
    {
        var cost = FarmUpgradeCost(player.FarmCount);
        if (player.Cookies < cost)
            return Results.BadRequest(new { message = "Не хватает печенек." });
        player.Cookies -= cost;
        player.FarmCount++;
    }
    else
    {
        return Results.BadRequest(new { message = "Неизвестное улучшение." });
    }

    await db.SaveChangesAsync();
    return Results.Ok(ToDto(player));
});

app.MapPost("/api/game/{playerId}/rebirth-shop/{type}", async (string playerId, string type, HttpContext context, GameDb db) =>
{
    var authenticatedPlayerId = await GetAuthenticatedPlayerId(context, db);
    if (authenticatedPlayerId is null) return Results.Unauthorized();
    if (!string.Equals(playerId, authenticatedPlayerId, StringComparison.Ordinal))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    if (!int.TryParse(authenticatedPlayerId, NumberStyles.None, CultureInfo.InvariantCulture, out var numericPlayerId))
        return Results.Unauthorized();
    var player = await db.Players.FindAsync(numericPlayerId);
    if (player is null) return Results.NotFound();

    if (type == "click")
    {
        var cost = RebirthClickCost(player.RebirthClickLevel);
        if (player.RebirthPoints < cost)
            return Results.BadRequest(new { message = "Не хватает очков возвышения." });
        player.RebirthPoints -= cost;
        player.RebirthClickLevel++;
        player.ClickPower *= 2;
    }
    else if (type == "passive")
    {
        var cost = RebirthPassiveCost(player.RebirthPassiveLevel);
        if (player.RebirthPoints < cost)
            return Results.BadRequest(new { message = "Не хватает очков возвышения." });
        player.RebirthPoints -= cost;
        player.RebirthPassiveLevel++;
    }
    else return Results.BadRequest(new { message = "Неизвестное улучшение магазина." });

    await db.SaveChangesAsync();
    return Results.Ok(ToDto(player));
});

app.MapPost("/api/game/{playerId}/rebirth", async (string playerId, HttpContext context, GameDb db) =>
{
    var authenticatedPlayerId = await GetAuthenticatedPlayerId(context, db);
    if (authenticatedPlayerId is null)
        return Results.Unauthorized();
    if (!string.Equals(playerId, authenticatedPlayerId, StringComparison.Ordinal))
        return Results.StatusCode(StatusCodes.Status403Forbidden);

    if (!int.TryParse(authenticatedPlayerId, NumberStyles.None, CultureInfo.InvariantCulture, out var numericPlayerId))
        return Results.Unauthorized();
    var player = await db.Players.FindAsync(numericPlayerId);
    if (player is null)
        return Results.NotFound();

    ApplyPassiveIncome(player);

    // Очки перерождения начисляются за накопленные печеньки.
    var gainedPoints = (int)Math.Floor(Math.Sqrt(player.Cookies / 1000.0));
    if (gainedPoints < 1)
        return Results.BadRequest(new { message = "Нужно минимум 1 000 печенек для возвышения." });

    player.RebirthPoints += gainedPoints;
    player.Rebirths++;
    player.Cookies = 0;
    player.ClickPower = Math.Pow(2, player.RebirthClickLevel);
    player.PassivePerSecond = 0;
    player.ClickUpgradeCount = 0;
    player.PassiveUpgradeCount = 0;
    player.GrandmaCount = 0;
    player.FarmCount = 0;
    player.LastUpdatedUtc = DateTime.UtcNow;

    await db.SaveChangesAsync();
    return Results.Ok(ToDto(player));
});

app.Run();

static async Task<string?> GetAuthenticatedPlayerId(HttpContext context, GameDb db)
{
    var authorization = context.Request.Headers.Authorization.ToString();
    const string bearerPrefix = "Bearer ";
    if (!authorization.StartsWith(bearerPrefix, StringComparison.OrdinalIgnoreCase))
        return null;

    var accessToken = authorization[bearerPrefix.Length..].Trim();
    if (accessToken.Length == 0)
        return null;

    var tokenHash = HashAccessToken(accessToken);
    var session = await db.PlayerSessions.SingleOrDefaultAsync(candidate => candidate.TokenHash == tokenHash);
    if (session is null || session.ExpiresAtUtc <= DateTime.UtcNow)
        return null;

    return session.PlayerId;
}

static bool TryNormalizeUsername(string? input, out string username, out string normalizedUsername, out string error)
{
    if (input is null || input.Length > 128)
    {
        username = "";
        normalizedUsername = "";
        error = "Имя пользователя должно содержать от 1 до 40 символов.";
        return false;
    }

    username = input.Trim().Normalize(NormalizationForm.FormKC);
    normalizedUsername = username.ToUpperInvariant();
    error = "";

    if (string.IsNullOrWhiteSpace(username) || username.Length > 40)
    {
        error = "Имя пользователя должно содержать от 1 до 40 символов.";
        return false;
    }

    return true;
}

static string HashPassword(string password)
{
    const int iterations = 600_000;
    var salt = RandomNumberGenerator.GetBytes(16);
    var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, 32);
    return $"pbkdf2-sha256${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
}

static bool VerifyPassword(string password, string storedHash)
{
    var parts = storedHash.Split('$');
    if (parts.Length != 4 || parts[0] != "pbkdf2-sha256" ||
        !int.TryParse(parts[1], out var iterations) || iterations is < 100_000 or > 1_000_000)
        return false;

    try
    {
        var salt = Convert.FromBase64String(parts[2]);
        var expectedHash = Convert.FromBase64String(parts[3]);
        if (salt.Length != 16 || expectedHash.Length != 32)
            return false;

        var actualHash = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expectedHash.Length);
        return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
    }
    catch (FormatException)
    {
        return false;
    }
}

static (PlayerSession Session, string AccessToken) CreateSession(string playerId)
{
    var randomBytes = RandomNumberGenerator.GetBytes(32);
    var accessToken = Convert.ToBase64String(randomBytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    var session = new PlayerSession
    {
        TokenHash = HashAccessToken(accessToken),
        PlayerId = playerId,
        ExpiresAtUtc = DateTime.UtcNow.AddDays(30)
    };
    return (session, accessToken);
}

static string HashAccessToken(string accessToken) =>
    Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(accessToken)));

static void ApplyPassiveIncome(PlayerState player)
{
    var now = DateTime.UtcNow;
    var seconds = Math.Clamp((now - player.LastUpdatedUtc).TotalSeconds, 0, 60 * 60 * 24);
    var earned = seconds * GetTotalPassivePerSecond(player);
    player.Cookies += earned;
    player.TotalCookiesEarned += earned;
    player.LastUpdatedUtc = now;
}

static double ClickUpgradeCost(int count) => Math.Round(10 * Math.Pow(1.35, count), 0);
static double PassiveUpgradeCost(int count) => Math.Round(25 * Math.Pow(1.35, count), 0);
static int GrandmaUpgradeCost(int count) => (int)Math.Round(100 * Math.Pow(1.35, count), 0);
static int FarmUpgradeCost(int count) => (int)Math.Round(500 * Math.Pow(1.35, count), 0);
static int RebirthClickCost(int level) => 1 + level * 2;
static int RebirthPassiveCost(int level) => 1 + level * 2;
static double GetTotalPassivePerSecond(PlayerState p) =>
    (p.PassivePerSecond + p.GrandmaCount * 5 + p.FarmCount * 10) *
    Math.Pow(2, p.RebirthPassiveLevel);

static GameDto ToDto(PlayerState p)
{
    var achievements = new List<string>();
    if (p.TotalClicks >= 1) achievements.Add("Первый клик");
    if (p.TotalClicks >= 100) achievements.Add("100 кликов");
    if (p.TotalClicks >= 1000) achievements.Add("Ты не устал?");
    if (p.TotalCookiesEarned >= 1000) achievements.Add("Первая тысяча");
    if (GetTotalPassivePerSecond(p) >= 10) achievements.Add("Пассивный доход 10/сек");
    if (p.Rebirths >= 1) achievements.Add("Первое перерождение");
    if (p.Rebirths >= 5) achievements.Add("Пять перерождений");

    return new GameDto(
        p.Id.ToString(CultureInfo.InvariantCulture), p.Cookies, p.ClickPower, GetTotalPassivePerSecond(p),
        p.TotalClicks, p.TotalCookiesEarned, p.ClickUpgradeCount,
        p.PassiveUpgradeCount, p.GrandmaCount, p.FarmCount,
        GrandmaUpgradeCost(p.GrandmaCount), FarmUpgradeCost(p.FarmCount),
        p.RebirthClickLevel, p.RebirthPassiveLevel,
        RebirthClickCost(p.RebirthClickLevel), RebirthPassiveCost(p.RebirthPassiveLevel),
        p.RebirthPoints, p.Rebirths,
        ClickUpgradeCost(p.ClickUpgradeCount),
        PassiveUpgradeCost(p.PassiveUpgradeCount), achievements);
}

public record AuthRequest(string? Username, string? Password);

public record ClickBatchRequest(Guid BatchId, int Clicks);

public record AuthResponse(string PlayerId, string Username, string AccessToken, DateTime ExpiresAtUtc);
