using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ClickerClient;

public class GameForm : Form
{
    private readonly HttpClient _http = new() { BaseAddress = new Uri("http://localhost:5080") };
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
    private readonly ListBox _achievementsList = new() { Width = 250, Height = 180 };
    private GameState? _state;
    private bool _busy;

    public GameForm()
    {
        Text = "who is osi?";
        Width = 760;
        Height = 570;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        BuildInterface();

        _clickButton.Click += async (_, _) => await SendAction("click");
        _clickUpgradeButton.Click += async (_, _) => await SendAction("upgrade/click");
        _passiveUpgradeButton.Click += async (_, _) => await SendAction("upgrade/passive");
        _rebirthButton.Click += async (_, _) => await SendAction("rebirth");
        _timer.Tick += async (_, _) => await RefreshState();
        Shown += async (_, _) =>
        {
            await RefreshState();
            _timer.Start();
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
        loadButton.Click += async (_, _) => await RefreshState();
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

        Controls.Add(new Label { Text = "ДОСТИЖЕНИЯ", Font = new Font("Segoe UI", 13, FontStyle.Bold), AutoSize = true, Location = new Point(440, 365) });
        _achievementsList.Location = new Point(440, 395);
        Controls.Add(_achievementsList);

        _statusLabel.SetBounds(30, 470, 680, 35);
        _statusLabel.ForeColor = Color.DarkSlateGray;
        Controls.Add(_statusLabel);
    }

    private string PlayerId => Uri.EscapeDataString(_playerName.Text.Trim());

    private async Task RefreshState()
    {
        if (_busy || string.IsNullOrWhiteSpace(_playerName.Text)) return;
        _busy = true;
        try
        {
            var state = await _http.GetFromJsonAsync<GameState>($"api/game/{PlayerId}");
            if (state != null) ShowState(state);
            _statusLabel.Text = "Подключено к серверу. Прогресс хранится в SQLite на стороне сервера.";
        }
        catch (Exception ex)
        {
            _statusLabel.Text = "Нет соединения с сервером. Запусти ClickerServer. " + ex.Message;
        }
        finally { _busy = false; }
    }

    private async Task SendAction(string action)
    {
        if (_busy || string.IsNullOrWhiteSpace(_playerName.Text)) return;
        _busy = true;
        try
        {
            var response = await _http.PostAsync($"api/game/{PlayerId}/{action}", null);
            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadFromJsonAsync<ErrorResponse>();
                _statusLabel.Text = error?.Message ?? "Не удалось выполнить действие.";
                return;
            }

            var state = await response.Content.ReadFromJsonAsync<GameState>();
            if (state != null) ShowState(state);
            _statusLabel.Text = "Данные сохранены на сервере.";
        }
        catch (Exception ex)
        {
            _statusLabel.Text = "Ошибка соединения: " + ex.Message;
        }
        finally { _busy = false; }
    }

    private void ShowState(GameState s)
    {
        _state = s;
        _cookiesLabel.Text = $"Печеньки: {s.Cookies:N0}";
        _statsLabel.Text = $"За клик: {s.ClickPower:N0}\nПассивный доход: {s.PassivePerSecond:N1} / сек\nВсего кликов: {s.TotalClicks:N0}\nВсего заработано: {s.TotalCookiesEarned:N0}";
        _clickUpgradeButton.Text = $"Улучшить клик (+1)\nЦена: {s.ClickUpgradeCost:N0}";
        _passiveUpgradeButton.Text = $"Пассивный доход (+1/сек)\nЦена: {s.PassiveUpgradeCost:N0}";
        _metaLabel.Text = $"Очки перерождения: {s.RebirthPoints}\nПерерождений: {s.Rebirths}";
        _rebirthButton.Enabled = s.Cookies >= 10000;

        _achievementsList.Items.Clear();
        var all = new[] { "Первый клик", "100 кликов", "Ты не устал?", "Первая тысяча", "Пассивный доход 10/сек", "Первое перерождение", "Пять перерождений" };
        foreach (var achievement in all)
            _achievementsList.Items.Add((s.Achievements ?? new List<string>()).Contains(achievement) ? "✓ " + achievement : "🔒 " + achievement);
    }

    private class GameState
    {
        public string PlayerId { get; set; } = "";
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

    private class ErrorResponse { public string? Message { get; set; } }
}
