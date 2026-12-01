using System.Net.Http.Json;

namespace ClickerClient;

public class GameForm : Form
{
    private readonly HttpClient _http;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly TextBox _playerName = new() { Text = "Игрок", Width = 130 };
    private readonly Label _cookiesLabel = new();
    private readonly Label _statsLabel = new();
    private readonly Label _metaLabel = new();
    private readonly Label _statusLabel = new();
    private readonly Button _clickButton = new() { Text = "КЛИК!", Width = 220, Height = 100, Font = new Font("Segoe UI", 22, FontStyle.Bold) };
    private readonly Button _clickUpgradeButton = new() { Width = 250, Height = 55 };
    private readonly Button _passiveUpgradeButton = new() { Width = 250, Height = 55 };
    private readonly Button _rebirthButton = new() { Text = "Перерождение", Width = 250, Height = 45 };
    private readonly ListBox _achievementsList = new() { Width = 250, Height = 150 };
    private readonly ListBox _leaderboardList = new() { Width = 320, Height = 130 };
    private GameState? _state;
    private int? _playerId;
    private string? _registeredUsername;
    private int _pendingClicks;
    private PendingClickBatch? _inFlightBatch;
    private bool _busy;
    private bool _clickFlushBusy;
    private bool _closeAfterFlushRequested;
    private bool _closingAfterFlush;
    private int _leaderboardTicks;

    public GameForm(Uri serverUrl)
    {
        _http = new HttpClient { BaseAddress = serverUrl };
        Text = "who is osi?";
        Width = 800;
        Height = 790;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        BuildInterface();

        _clickButton.Click += (_, _) => QueueClick();
        _clickUpgradeButton.Click += async (_, _) => await SendAction("upgrade/click");
        _passiveUpgradeButton.Click += async (_, _) => await SendAction("upgrade/passive");
        _rebirthButton.Click += async (_, _) => await SendAction("rebirth");
        _timer.Tick += async (_, _) =>
        {
            await FlushPendingClicks();
            if (_closeAfterFlushRequested && _pendingClicks == 0 && _inFlightBatch is null && !_clickFlushBusy)
            {
                _closingAfterFlush = true;
                Close();
                return;
            }
            await RefreshState();
            if (++_leaderboardTicks >= 5)
            {
                _leaderboardTicks = 0;
                await RefreshLeaderboard();
            }
        };
        Shown += async (_, _) =>
        {
            await LoadPlayer();
            await RefreshLeaderboard();
            _timer.Start();
        };
        FormClosing += async (_, e) =>
        {
            if (_closingAfterFlush) return;
            if (_pendingClicks > 0 || _inFlightBatch is not null || _clickFlushBusy)
            {
                e.Cancel = true;
                _closeAfterFlushRequested = true;
                _timer.Stop();
                if (await FlushPendingClicks())
                {
                    _closingAfterFlush = true;
                    Close();
                }
                else
                {
                    _statusLabel.Text = "Ожидаю сохранения кликов на сервере. Окно закроется после восстановления соединения.";
                    _timer.Start();
                }
                return;
            }

            _timer.Stop();
            _http.Dispose();
        };
        FormClosed += (_, _) => { _timer.Stop(); _http.Dispose(); };
    }

    private void BuildInterface()
    {
        var title = new Label
        {
            Text = "who is osi?",
            Font = new Font("Segoe UI", 20, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(25, 15)
        };
        Controls.Add(title);

        Controls.Add(new Label { Text = "Имя игрока:", AutoSize = true, Location = new Point(30, 75) });
        _playerName.Location = new Point(125, 70);
        Controls.Add(_playerName);
        var loadButton = new Button { Text = "Загрузить", Location = new Point(265, 68), Width = 100 };
        loadButton.Click += async (_, _) => await LoadPlayer();
        Controls.Add(loadButton);

        _cookiesLabel.SetBounds(30, 120, 400, 45);
        _cookiesLabel.Font = new Font("Segoe UI", 18, FontStyle.Bold);
        Controls.Add(_cookiesLabel);

        _clickButton.Location = new Point(70, 190);
        Controls.Add(_clickButton);

        _statsLabel.SetBounds(30, 310, 360, 90);
        _statsLabel.Font = new Font("Segoe UI", 10);
        Controls.Add(_statsLabel);

        var upgradesTitle = new Label { Text = "УЛУЧШЕНИЯ", Font = new Font("Segoe UI", 13, FontStyle.Bold), AutoSize = true, Location = new Point(440, 75) };
        Controls.Add(upgradesTitle);
        _clickUpgradeButton.Location = new Point(440, 115);
        Controls.Add(_clickUpgradeButton);
        _passiveUpgradeButton.Location = new Point(440, 180);
        Controls.Add(_passiveUpgradeButton);
        _metaLabel.SetBounds(440, 250, 270, 45);
        _metaLabel.Font = new Font("Segoe UI", 10, FontStyle.Bold);
        Controls.Add(_metaLabel);
        _rebirthButton.Location = new Point(440, 300);
        Controls.Add(_rebirthButton);

        Controls.Add(new Label { Text = "ДОСТИЖЕНИЯ", Font = new Font("Segoe UI", 13, FontStyle.Bold), AutoSize = true, Location = new Point(440, 355) });
        _achievementsList.Location = new Point(440, 385);
        Controls.Add(_achievementsList);

        Controls.Add(new Label { Text = "ТАБЛИЦА ЛИДЕРОВ", Font = new Font("Segoe UI", 13, FontStyle.Bold), AutoSize = true, Location = new Point(30, 440) });
        _leaderboardList.Location = new Point(30, 475);
        Controls.Add(_leaderboardList);
        var leaderboardButton = new Button { Text = "Обновить рейтинг", Location = new Point(370, 475), Width = 150 };
        leaderboardButton.Click += async (_, _) => await RefreshLeaderboard();
        Controls.Add(leaderboardButton);

        _statusLabel.SetBounds(30, 650, 730, 60);
        _statusLabel.ForeColor = Color.DarkSlateGray;
        Controls.Add(_statusLabel);
    }

    private async Task LoadPlayer()
    {
        if (_busy || string.IsNullOrWhiteSpace(_playerName.Text)) return;
        if (_playerId.HasValue && !string.Equals(_registeredUsername, _playerName.Text.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            if (!await FlushPendingClicks())
            {
                _statusLabel.Text = "Не удалось сохранить клики. Проверь сервер перед сменой игрока.";
                return;
            }
            _playerId = null;
            _state = null;
        }

        _busy = true;
        try
        {
            if (!_playerId.HasValue)
            {
                var response = await _http.PostAsJsonAsync("api/players/register", new RegisterRequest(_playerName.Text.Trim()));
                if (!response.IsSuccessStatusCode)
                {
                    _statusLabel.Text = await ReadError(response) ?? "Не удалось зарегистрировать игрока.";
                    return;
                }
                _state = await response.Content.ReadFromJsonAsync<GameState>();
                _playerId = _state?.PlayerId;
                _registeredUsername = _state?.Username;
            }
            else
            {
                _state = await _http.GetFromJsonAsync<GameState>($"api/players/{_playerId.Value}");
            }

            if (_state is not null) ShowState(_state);
            _statusLabel.Text = $"Игрок {_registeredUsername} подключён. ID: {_playerId}. Прогресс хранится на сервере.";
        }
        catch (Exception ex)
        {
            _statusLabel.Text = ConnectionErrorMessage(ex);
        }
        finally { _busy = false; }
    }

    private void QueueClick()
    {
        if (_busy || !_playerId.HasValue || _state is null) return;
        _pendingClicks++;
        RenderState();
        if (_pendingClicks >= 10) _ = FlushPendingClicks();
    }

    private async Task<bool> FlushPendingClicks()
    {
        if (_clickFlushBusy) return false;
        if (!_playerId.HasValue) return _pendingClicks == 0 && _inFlightBatch is null;

        _clickFlushBusy = true;
        try
        {
            while (_pendingClicks > 0 || _inFlightBatch is not null)
            {
                if (_inFlightBatch is null)
                {
                    var count = Math.Min(_pendingClicks, 10_000);
                    _pendingClicks -= count;
                    _inFlightBatch = new PendingClickBatch(_playerId.Value, count, Guid.NewGuid());
                    RenderState();
                }

                var batch = _inFlightBatch;
                try
                {
                    var response = await _http.PostAsJsonAsync($"api/players/{batch.PlayerId}/click",
                        new ClickBatchRequest(batch.OperationId, batch.ClickCount));
                    if (!response.IsSuccessStatusCode)
                    {
                        _statusLabel.Text = await ReadError(response) ?? "Не удалось сохранить клики.";
                        RenderState();
                        return false;
                    }

                    var state = await response.Content.ReadFromJsonAsync<GameState>();
                    _inFlightBatch = null;
                    if (state is not null) ShowState(state);
                }
                catch (Exception)
                {
                    // Keep the same operation ID so a retry cannot award the batch twice.
                    _statusLabel.Text = "Не удалось связаться с сервером. Клики ожидают отправки; проверьте соединение и повторите попытку.";
                    RenderState();
                    return false;
                }
            }
            return true;
        }
        finally { _clickFlushBusy = false; }
    }

    private async Task RefreshState()
    {
        if (_busy || !_playerId.HasValue) return;
        try
        {
            var state = await _http.GetFromJsonAsync<GameState>($"api/game/{_playerId.Value}");
            if (state is not null) ShowState(state);
        }
        catch (Exception ex)
        {
            _statusLabel.Text = ConnectionErrorMessage(ex);
        }
    }

    private async Task SendAction(string action)
    {
        if (_busy || !_playerId.HasValue) return;
        if (!await FlushPendingClicks()) return;

        _busy = true;
        _clickButton.Enabled = false;
        try
        {
            var response = await _http.PostAsync($"api/game/{_playerId.Value}/{action}", null);
            if (!response.IsSuccessStatusCode)
            {
                _statusLabel.Text = await ReadError(response) ?? "Не удалось выполнить действие.";
                return;
            }

            var state = await response.Content.ReadFromJsonAsync<GameState>();
            if (state is not null) ShowState(state);
            _statusLabel.Text = "Данные сохранены на сервере.";
        }
        catch (Exception ex)
        {
            _statusLabel.Text = ConnectionErrorMessage(ex);
        }
        finally
        {
            _busy = false;
            _clickButton.Enabled = true;
        }
    }

    private async Task RefreshLeaderboard()
    {
        try
        {
            var leaders = await _http.GetFromJsonAsync<List<LeaderboardEntry>>("api/leaderboard?limit=10");
            _leaderboardList.BeginUpdate();
            _leaderboardList.Items.Clear();
            if (leaders is not null)
            {
                for (var i = 0; i < leaders.Count; i++)
                    _leaderboardList.Items.Add($"{i + 1}. {leaders[i].Username} — {leaders[i].TotalClicks:N0} кликов");
            }
            if (_leaderboardList.Items.Count == 0) _leaderboardList.Items.Add("Пока нет игроков.");
            _leaderboardList.EndUpdate();
        }
        catch (Exception)
        {
            _leaderboardList.Items.Clear();
            _leaderboardList.Items.Add("Рейтинг недоступен. Проверьте соединение с сервером.");
        }
    }

    private static async Task<string?> ReadError(HttpResponseMessage response)
    {
        try
        {
            var error = await response.Content.ReadFromJsonAsync<ErrorResponse>();
            return error?.Message;
        }
        catch { return null; }
    }

    private static string ConnectionErrorMessage(Exception exception) =>
        exception is HttpRequestException or TaskCanceledException
            ? "Не удалось связаться с сервером. Проверьте его доступность и адрес в config.json."
            : "Не удалось обработать ответ сервера. Повторите попытку позже.";

    private void ShowState(GameState state)
    {
        _state = state;
        _playerId = state.PlayerId;
        _registeredUsername = state.Username;
        RenderState();
    }

    private void RenderState()
    {
        if (_state is not { } s) return;
        var optimisticClicks = (long)_pendingClicks + (_inFlightBatch?.ClickCount ?? 0);
        _cookiesLabel.Text = $"Печеньки: {s.Cookies + optimisticClicks * s.ClickPower:N0}";
        _statsLabel.Text = $"За клик: {s.ClickPower:N0}\nПассивный доход: {s.PassivePerSecond:N1} / сек\nВсего кликов: {s.TotalClicks + optimisticClicks:N0}\nВсего заработано: {s.TotalCookiesEarned + optimisticClicks * s.ClickPower:N0}";
        _clickUpgradeButton.Text = $"Улучшить клик (+1)\nЦена: {s.ClickUpgradeCost:N0}";
        _passiveUpgradeButton.Text = $"Пассивный доход (+1/сек)\nЦена: {s.PassiveUpgradeCost:N0}";
        _metaLabel.Text = $"Очки перерождения: {s.RebirthPoints}\nПерерождений: {s.Rebirths}";
        _rebirthButton.Enabled = s.Cookies >= 10000;

        _achievementsList.Items.Clear();
        var all = new[] { "Первый клик", "100 кликов", "Ты не устал?", "Первая тысяча", "Пассивный доход 10/сек", "Первое перерождение", "Пять перерождений" };
        foreach (var achievement in all)
            _achievementsList.Items.Add((s.Achievements ?? new List<string>()).Contains(achievement) ? "✓ " + achievement : "🔒 " + achievement);
    }

    private record RegisterRequest(string Username);
    private record ClickBatchRequest(Guid OperationId, int ClickCount);
    private record PendingClickBatch(int PlayerId, int ClickCount, Guid OperationId);

    private class GameState
    {
        public int PlayerId { get; set; }
        public string Username { get; set; } = "";
        public double Cookies { get; set; }
        public double ClickPower { get; set; }
        public double PassivePerSecond { get; set; }
        public long TotalClicks { get; set; }
        public double TotalCookiesEarned { get; set; }
        public int ClickUpgradeCount { get; set; }
        public int PassiveUpgradeCount { get; set; }
        public int RebirthPoints { get; set; }
        public int Rebirths { get; set; }
        public double ClickUpgradeCost { get; set; }
        public double PassiveUpgradeCost { get; set; }
        public List<string>? Achievements { get; set; }
    }

    private class LeaderboardEntry
    {
        public int PlayerId { get; set; }
        public string Username { get; set; } = "";
        public long TotalClicks { get; set; }
        public DateTime CreatedAtUtc { get; set; }
    }

    private class ErrorResponse { public string? Message { get; set; } }
}
