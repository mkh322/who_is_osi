using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Media;
using System.Text.Json;

namespace ClickerClient;

public class GameForm : Form
{
    private readonly HttpClient _http;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly TextBox _username = new() { Width = 130 };
    private readonly TextBox _password = new() { Width = 130, UseSystemPasswordChar = true };
    private readonly Button _loginButton = new() { Text = "Войти", Width = 90 };
    private readonly Button _registerButton = new() { Text = "Регистрация", Width = 100 };
    private readonly Button _logoutButton = new() { Text = "Выйти", Width = 75, Enabled = false };
    private readonly Button _settingsButton = new() { Text = "Настройки", Width = 100 };
    private readonly Label _cookiesLabel = new();
    private readonly Label _statsLabel = new();
    private readonly Label _metaLabel = new();
    private readonly Label _statusLabel = new();
    private readonly Button _clickButton = new() { Text = "КЛИК!", Width = 220, Height = 100, Font = new Font("Segoe UI", 22, FontStyle.Bold) };
    private readonly Button _clickUpgradeButton = new() { Width = 250, Height = 55 };
    private readonly Button _passiveUpgradeButton = new() { Width = 250, Height = 55 };
    private readonly Button _grandmaUpgradeButton = new() { Width = 250, Height = 55 };
    private readonly Button _farmUpgradeButton = new() { Width = 250, Height = 55 };
    private readonly Button _rebirthClickShopButton = new() { Width = 250, Height = 55 };
    private readonly Button _rebirthPassiveShopButton = new() { Width = 250, Height = 55 };
    private readonly Button _rebirthButton = new() { Text = "Перерождение", Width = 250, Height = 45 };
    private readonly ListBox _achievementsList = new() { Width = 250, Height = 180 };
    private readonly ListBox _leaderboardList = new() { HorizontalScrollbar = true };
    private readonly Button _leaderboardRefreshButton = new() { Text = "Обновить рейтинг", Width = 145 };
    private string? _playerId;
    private string? _accessToken;
    private bool _canRebirth;
    private bool _busy;
    private bool _syncing;
    private int _leaderboardTicks;
    private int _pendingClicks;
    private Guid? _pendingBatchId;
    private double _displayCookies;
    private double _clickPower = 1;
    private long _displayTotalClicks;
    private double _displayTotalCookiesEarned;
    private GameState? _serverState;
    private readonly Dictionary<string, Image> _skinImages = new();
    private readonly Dictionary<string, string> _skinSoundFiles = new()
    {
        ["osi"] = "s_osi.wav",
        ["osi_d"] = "s_osi_d.wav",
        ["osi_r"] = "s_osi_r.wav",
        ["osi_m"] = "s_osi_m.wav"
    };
    private readonly List<string> _availableSkins = new() { "osi" };
    private string _selectedSkin = "osi";
    private int _soundVolume = 80;
    private SoundPlayer? _clickSoundPlayer;
    private MemoryStream? _clickSoundStream;
    private string? _loadedSoundSkin;
    private int _loadedSoundVolume = -1;

    public GameForm(Uri serverUri)
    {
        _http = new HttpClient { BaseAddress = serverUri };
        Text = "who is osi?";
        Width = 790;
        Height = 850;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        BuildInterface();
        LoadSkinImages();
        LoadUserSettings();
        ApplySelectedSkin();
        SetGameplayEnabled(false);

        _clickButton.Click += (_, _) =>
        {
            PlayClickSound();
            RegisterLocalClick();
        };
        _settingsButton.Click += (_, _) => OpenSettings();
        _clickUpgradeButton.Click += async (_, _) => await SendAction("upgrade/click");
        _passiveUpgradeButton.Click += async (_, _) => await SendAction("upgrade/passive");
        _grandmaUpgradeButton.Click += async (_, _) => await SendAction("upgrade/grandma");
        _farmUpgradeButton.Click += async (_, _) => await SendAction("upgrade/farm");
        _rebirthClickShopButton.Click += async (_, _) => await SendAction("rebirth-shop/click");
        _rebirthPassiveShopButton.Click += async (_, _) => await SendAction("rebirth-shop/passive");
        _rebirthButton.Click += async (_, _) => await SendAction("rebirth");
        _loginButton.Click += async (_, _) => await Authenticate("login");
        _registerButton.Click += async (_, _) => await Authenticate("register");
        _logoutButton.Click += (_, _) => Logout();
        _leaderboardRefreshButton.Click += async (_, _) => await RefreshLeaderboard();
        _timer.Tick += async (_, _) =>
        {
            if (_pendingClicks > 0)
                await FlushClicks();
            else
                await RefreshState();

            if (++_leaderboardTicks >= 5)
            {
                _leaderboardTicks = 0;
                await RefreshLeaderboard();
            }
        };
        Shown += async (_, _) =>
        {
            _statusLabel.Text = "Войдите или зарегистрируйтесь, чтобы начать.";
            await RefreshLeaderboard();
        };
        FormClosed += (_, _) =>
        {
            _timer.Stop();
            _clickSoundPlayer?.Stop();
            _clickSoundPlayer?.Dispose();
            _clickSoundStream?.Dispose();
            foreach (var image in _skinImages.Values) image.Dispose();
            _http.Dispose();
        };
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
        _settingsButton.Location = new Point(650, 20);
        Controls.Add(_settingsButton);

        Controls.Add(new Label { Text = "Имя пользователя:", AutoSize = true, Location = new Point(20, 75) });
        _username.Location = new Point(135, 70);
        Controls.Add(_username);

        Controls.Add(new Label { Text = "Пароль:", AutoSize = true, Location = new Point(275, 75) });
        _password.Location = new Point(330, 70);
        Controls.Add(_password);

        _loginButton.Location = new Point(470, 68);
        Controls.Add(_loginButton);
        _registerButton.Location = new Point(565, 68);
        Controls.Add(_registerButton);
        _logoutButton.Location = new Point(670, 68);
        Controls.Add(_logoutButton);

        _cookiesLabel.SetBounds(30, 120, 400, 45);
        _cookiesLabel.Font = new Font("Segoe UI", 18, FontStyle.Bold);
        Controls.Add(_cookiesLabel);

        _clickButton.Location = new Point(70, 180);
        _clickButton.Width = 240;
        _clickButton.Height = 140;
        _clickButton.Text = "";
        _clickButton.FlatStyle = FlatStyle.Flat;
        _clickButton.FlatAppearance.BorderSize = 0;
        _clickButton.BackgroundImageLayout = ImageLayout.Zoom;
        Controls.Add(_clickButton);

        _statsLabel.SetBounds(30, 335, 360, 90);
        _statsLabel.Font = new Font("Segoe UI", 10);
        Controls.Add(_statsLabel);

        var upgradesTitle = new Label { Text = "УЛУЧШЕНИЯ", Font = new Font("Segoe UI", 13, FontStyle.Bold), AutoSize = true, Location = new Point(440, 105) };
        Controls.Add(upgradesTitle);
        _clickUpgradeButton.Location = new Point(440, 140);
        Controls.Add(_clickUpgradeButton);
        _passiveUpgradeButton.Location = new Point(440, 205);
        Controls.Add(_passiveUpgradeButton);
        _grandmaUpgradeButton.Location = new Point(440, 270);
        Controls.Add(_grandmaUpgradeButton);
        _farmUpgradeButton.Location = new Point(440, 335);
        Controls.Add(_farmUpgradeButton);
        _metaLabel.SetBounds(440, 405, 300, 45);
        _metaLabel.Font = new Font("Segoe UI", 10, FontStyle.Bold);
        Controls.Add(_metaLabel);
        _rebirthButton.Location = new Point(440, 455);
        Controls.Add(_rebirthButton);
        Controls.Add(new Label { Text = "МАГАЗИН ВОЗВЫШЕНИЯ", Font = new Font("Segoe UI", 12, FontStyle.Bold), AutoSize = true, Location = new Point(440, 510) });
        _rebirthClickShopButton.Location = new Point(440, 540);
        Controls.Add(_rebirthClickShopButton);
        _rebirthPassiveShopButton.Location = new Point(440, 605);
        Controls.Add(_rebirthPassiveShopButton);

        Controls.Add(new Label { Text = "ДОСТИЖЕНИЯ", Font = new Font("Segoe UI", 13, FontStyle.Bold), AutoSize = true, Location = new Point(440, 675) });
        _achievementsList.SetBounds(440, 705, 250, 90);
        Controls.Add(_achievementsList);

        Controls.Add(new Label { Text = "ТАБЛИЦА ЛИДЕРОВ", Font = new Font("Segoe UI", 13, FontStyle.Bold), AutoSize = true, Location = new Point(30, 425) });
        _leaderboardList.SetBounds(30, 460, 390, 250);
        Controls.Add(_leaderboardList);
        _leaderboardRefreshButton.Location = new Point(30, 720);
        Controls.Add(_leaderboardRefreshButton);

        _statusLabel.SetBounds(190, 720, 525, 45);
        _statusLabel.ForeColor = Color.DarkSlateGray;
        Controls.Add(_statusLabel);
    }


    private string AssetsDirectory => Path.Combine(AppContext.BaseDirectory, "Assets");
    private string SettingsFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WhoIsOsi", "settings.json");

    private void LoadSkinImages()
    {
        foreach (var skin in new[] { "osi", "osi_d", "osi_r", "osi_m" })
        {
            var path = Path.Combine(AssetsDirectory, skin + ".png");
            if (File.Exists(path))
            {
                using var source = Image.FromFile(path);
                _skinImages[skin] = new Bitmap(source);
            }
        }
    }

    private void LoadUserSettings()
    {
        try
        {
            if (!File.Exists(SettingsFilePath)) return;
            var settings = JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(SettingsFilePath));
            if (settings is null) return;
            _soundVolume = Math.Clamp(settings.Volume, 0, 100);
            if (_skinImages.ContainsKey(settings.SelectedSkin))
                _selectedSkin = settings.SelectedSkin;
        }
        catch
        {
            _soundVolume = 80;
            _selectedSkin = "osi";
        }
    }

    private void SaveUserSettings()
    {
        try
        {
            var directory = Path.GetDirectoryName(SettingsFilePath)!;
            Directory.CreateDirectory(directory);
            var settings = new UserSettings { Volume = _soundVolume, SelectedSkin = _selectedSkin };
            File.WriteAllText(SettingsFilePath, JsonSerializer.Serialize(settings));
        }
        catch (Exception ex)
        {
            _statusLabel.Text = "Не удалось сохранить настройки: " + ex.Message;
        }
    }

    private void ApplySelectedSkin()
    {
        if (_skinImages.TryGetValue(_selectedSkin, out var image))
        {
            _clickButton.BackgroundImage = image;
            _clickButton.Text = "";
        }
        else
        {
            _clickButton.BackgroundImage = null;
            _clickButton.Text = _selectedSkin;
        }
    }

    private void SetSelectedSkin(string skin)
    {
        if (!_availableSkins.Contains(skin) || !_skinImages.ContainsKey(skin)) return;
        _selectedSkin = skin;
        ApplySelectedSkin();
        SaveUserSettings();
    }

    private void RefreshAvailableSkins(GameState state)
    {
        _availableSkins.Clear();
        _availableSkins.Add("osi");
        if (state.PassiveUpgradeCount > 0) _availableSkins.Add("osi_d");
        if (state.GrandmaCount > 0) _availableSkins.Add("osi_r");
        if (state.FarmCount > 0) _availableSkins.Add("osi_m");

        if (!_availableSkins.Contains(_selectedSkin))
        {
            _selectedSkin = "osi";
            ApplySelectedSkin();
            SaveUserSettings();
        }
    }

    private void OpenSettings()
    {
        var names = new Dictionary<string, string>
        {
            ["osi"] = "Обычный (osi)",
            ["osi_d"] = "Д-Ось (osi_d)",
            ["osi_r"] = "Р-Ось (osi_r)",
            ["osi_m"] = "М-Ось (osi_m)"
        };
        var options = _availableSkins
            .Where(skin => _skinImages.ContainsKey(skin))
            .Select(skin => (skin, names[skin]))
            .ToList();

        using var dialog = new SettingsForm(options, _selectedSkin, _soundVolume);
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _soundVolume = dialog.SelectedVolume;
            SetSelectedSkin(dialog.SelectedSkin);
            SaveUserSettings();
        }
    }

    private void PlayClickSound()
    {
        if (_soundVolume <= 0 || !_skinSoundFiles.TryGetValue(_selectedSkin, out var fileName))
            return;

        var path = Path.Combine(AssetsDirectory, fileName);
        if (!File.Exists(path))
        {
            _statusLabel.Text = $"Не найден звук: {path}";
            return;
        }

        try
        {
            // Cache the prepared sound until the skin or volume changes.
            if (_clickSoundPlayer is null ||
                _loadedSoundSkin != _selectedSkin ||
                _loadedSoundVolume != _soundVolume)
            {
                _clickSoundPlayer?.Stop();
                _clickSoundPlayer?.Dispose();
                _clickSoundStream?.Dispose();

                var wavBytes = File.ReadAllBytes(path);
                ScalePcmWavVolume(wavBytes, _soundVolume);
                _clickSoundStream = new MemoryStream(wavBytes, writable: false);
                _clickSoundPlayer = new SoundPlayer(_clickSoundStream);
                _clickSoundPlayer.Load();

                _loadedSoundSkin = _selectedSkin;
                _loadedSoundVolume = _soundVolume;
            }

            _clickSoundPlayer.Play();
        }
        catch (Exception ex)
        {
            _statusLabel.Text = "Не удалось воспроизвести звук: " + ex.Message;
        }
    }

    private static void ScalePcmWavVolume(byte[] wav, int volume)
    {
        // The supplied sounds are standard 16-bit PCM WAV files.
        if (wav.Length < 44 ||
            System.Text.Encoding.ASCII.GetString(wav, 0, 4) != "RIFF" ||
            System.Text.Encoding.ASCII.GetString(wav, 8, 4) != "WAVE")
            throw new InvalidDataException("Неверный формат WAV.");

        var offset = 12;
        var dataOffset = -1;
        var dataLength = 0;
        var isPcm16 = false;

        while (offset + 8 <= wav.Length)
        {
            var chunkId = System.Text.Encoding.ASCII.GetString(wav, offset, 4);
            var chunkLength = BitConverter.ToInt32(wav, offset + 4);
            var chunkData = offset + 8;
            if (chunkLength < 0 || chunkData + chunkLength > wav.Length)
                throw new InvalidDataException("Повреждён WAV-файл.");

            if (chunkId == "fmt " && chunkLength >= 16)
            {
                var format = BitConverter.ToInt16(wav, chunkData);
                var bitsPerSample = BitConverter.ToInt16(wav, chunkData + 14);
                isPcm16 = format == 1 && bitsPerSample == 16;
            }
            else if (chunkId == "data")
            {
                dataOffset = chunkData;
                dataLength = chunkLength;
                break;
            }

            offset = chunkData + chunkLength + (chunkLength & 1);
        }

        if (!isPcm16 || dataOffset < 0)
            throw new InvalidDataException("Поддерживаются только WAV PCM 16-bit.");

        var gain = Math.Clamp(volume, 0, 100) / 100.0;
        for (var i = dataOffset; i + 1 < dataOffset + dataLength; i += 2)
        {
            var sample = BitConverter.ToInt16(wav, i);
            var scaled = (short)Math.Clamp((int)Math.Round(sample * gain), short.MinValue, short.MaxValue);
            var bytes = BitConverter.GetBytes(scaled);
            wav[i] = bytes[0];
            wav[i + 1] = bytes[1];
        }
    }

    private sealed class UserSettings
    {
        public int Volume { get; set; } = 80;
        public string SelectedSkin { get; set; } = "osi";
    }

    private string PlayerId => Uri.EscapeDataString(_playerId ?? "");

    private async Task Authenticate(string endpoint)
    {
        if (_busy) return;
        if (string.IsNullOrWhiteSpace(_username.Text) || string.IsNullOrEmpty(_password.Text))
        {
            _statusLabel.Text = "Введите имя пользователя и пароль.";
            return;
        }

        _busy = true;
        var authenticated = false;
        try
        {
            using var response = await _http.PostAsJsonAsync($"api/auth/{endpoint}", new AuthRequest(_username.Text, _password.Text));
            if (!response.IsSuccessStatusCode)
            {
                _statusLabel.Text = await GetErrorMessage(response);
                return;
            }

            var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
            if (auth is null || string.IsNullOrEmpty(auth.AccessToken) || string.IsNullOrEmpty(auth.PlayerId))
            {
                _statusLabel.Text = "Сервер вернул неполные данные входа.";
                return;
            }

            _playerId = auth.PlayerId;
            _accessToken = auth.AccessToken;
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
            _username.Enabled = false;
            _password.Enabled = false;
            _password.Clear();
            _loginButton.Enabled = false;
            _registerButton.Enabled = false;
            _logoutButton.Enabled = true;
            SetGameplayEnabled(true);
            _statusLabel.Text = $"Вход выполнен. Ваш уникальный ID: {auth.PlayerId}";
            _pendingClicks = 0;
            _timer.Start();
            authenticated = true;
        }
        catch (Exception ex)
        {
            _statusLabel.Text = "Ошибка соединения: " + ex.Message;
        }
        finally
        {
            _busy = false;
        }

        if (authenticated)
        {
            await RefreshState();
            await RefreshLeaderboard();
        }
    }

    private async Task RefreshState()
    {
        if (_busy || _playerId is null || _accessToken is null) return;
        _busy = true;
        try
        {
            using var response = await _http.GetAsync($"api/game/{PlayerId}");
            if (!response.IsSuccessStatusCode)
            {
                _statusLabel.Text = await GetErrorMessage(response);
                return;
            }

            var state = await response.Content.ReadFromJsonAsync<GameState>();
            if (state != null)
            {
                _serverState = state;
                _clickPower = state.ClickPower;
                ShowStateWithPendingClicks();
            }
            _statusLabel.Text = $"Подключено. ID игрока: {_playerId}. Прогресс хранится в SQLite на сервере.";
        }
        catch (Exception ex)
        {
            _statusLabel.Text = "Нет соединения с сервером. Запусти ClickerServer. " + ex.Message;
        }
        finally { _busy = false; }
    }

    private async Task RefreshLeaderboard()
    {
        try
        {
            var leaders = await _http.GetFromJsonAsync<List<LeaderboardEntry>>("api/leaderboard");
            _leaderboardList.BeginUpdate();
            try
            {
                _leaderboardList.Items.Clear();
                if (leaders is not null)
                {
                    foreach (var leader in leaders)
                        _leaderboardList.Items.Add($"{leader.Rank}. {leader.Username} — {leader.TotalClicks:N0} кликов — перерождений: {leader.Rebirths}");
                }
                if (_leaderboardList.Items.Count == 0)
                    _leaderboardList.Items.Add("Пока нет зарегистрированных игроков.");
            }
            finally { _leaderboardList.EndUpdate(); }
        }
        catch (Exception)
        {
            _leaderboardList.Items.Clear();
            _leaderboardList.Items.Add("Рейтинг недоступен. Проверьте соединение с сервером.");
        }
    }

    private void RegisterLocalClick()
    {
        if (_playerId is null || _serverState is null) return;

        _pendingClicks++;
        _displayCookies += _clickPower;
        _displayTotalClicks++;
        _displayTotalCookiesEarned += _clickPower;
        ShowStateWithPendingClicks();
    }

    private async Task FlushClicks()
    {
        if (_syncing || _pendingClicks <= 0 || _playerId is null || _accessToken is null)
            return;

        _syncing = true;
        int clicksToSend = _pendingClicks;
        _pendingBatchId ??= Guid.NewGuid();
        var batchId = _pendingBatchId.Value;
        try
        {
            using var response = await _http.PostAsJsonAsync(
                $"api/game/{PlayerId}/clicks",
                new ClickBatchRequest(batchId, clicksToSend));

            if (!response.IsSuccessStatusCode)
            {
                _statusLabel.Text = await GetErrorMessage(response);
                return;
            }

            var state = await response.Content.ReadFromJsonAsync<GameState>();
            _pendingClicks -= clicksToSend;
            _pendingBatchId = null;
            if (state != null)
            {
                _serverState = state;
                _clickPower = state.ClickPower;
                ShowStateWithPendingClicks();
            }
            _statusLabel.Text = "Клики сохранены на сервере.";
        }
        catch (Exception ex)
        {
            _statusLabel.Text = "Не удалось отправить клики. Повторим позже: " + ex.Message;
        }
        finally
        {
            _syncing = false;
        }
    }

    private async Task SendAction(string action)
    {
        if (_busy || _playerId is null || _accessToken is null) return;

        _busy = true;
        _clickButton.Enabled = false;
        try
        {
            // Сначала отправляем все накопленные клики, чтобы сервер проверял актуальный баланс.
            if (_pendingClicks > 0)
            {
                await FlushClicks();
                if (_pendingClicks > 0)
                {
                    _statusLabel.Text = "Не удалось синхронизировать клики. Повторите действие.";
                    return;
                }
            }

            using var response = await _http.PostAsync($"api/game/{PlayerId}/{action}", null);
            if (!response.IsSuccessStatusCode)
            {
                _statusLabel.Text = await GetErrorMessage(response);
                return;
            }

            var state = await response.Content.ReadFromJsonAsync<GameState>();
            if (state != null)
            {
                _serverState = state;
                _clickPower = state.ClickPower;
                RefreshAvailableSkins(state);
                if (action == "upgrade/passive" && state.PassiveUpgradeCount == 1)
                    SetSelectedSkin("osi_d");
                else if (action == "upgrade/grandma" && state.GrandmaCount == 1)
                    SetSelectedSkin("osi_r");
                else if (action == "upgrade/farm" && state.FarmCount == 1)
                    SetSelectedSkin("osi_m");
                ShowStateWithPendingClicks();
                if (action == "rebirth")
                    await RefreshLeaderboard();
            }
            _statusLabel.Text = "Данные сохранены на сервере.";
        }
        catch (Exception ex)
        {
            _statusLabel.Text = "Ошибка соединения: " + ex.Message;
        }
        finally
        {
            _busy = false;
            _clickButton.Enabled = _playerId is not null;
        }
    }

    private void Logout()
    {
        _timer.Stop();
        _http.DefaultRequestHeaders.Authorization = null;
        _playerId = null;
        _accessToken = null;
        _username.Enabled = true;
        _password.Enabled = true;
        _password.Clear();
        _loginButton.Enabled = true;
        _registerButton.Enabled = true;
        _logoutButton.Enabled = false;
        _canRebirth = false;
        _pendingClicks = 0;
        _pendingBatchId = null;
        _serverState = null;
        _displayCookies = 0;
        _displayTotalClicks = 0;
        _displayTotalCookiesEarned = 0;
        _clickPower = 1;
        SetGameplayEnabled(false);
        _cookiesLabel.Text = "Войдите, чтобы загрузить прогресс.";
        _statsLabel.Text = "";
        _metaLabel.Text = "";
        _achievementsList.Items.Clear();
        _statusLabel.Text = "Вы вышли из аккаунта.";
    }

    private void SetGameplayEnabled(bool enabled)
    {
        _clickButton.Enabled = enabled;
        _clickUpgradeButton.Enabled = enabled;
        _passiveUpgradeButton.Enabled = enabled;
        _grandmaUpgradeButton.Enabled = enabled;
        _farmUpgradeButton.Enabled = enabled;
        _rebirthClickShopButton.Enabled = enabled;
        _rebirthPassiveShopButton.Enabled = enabled;
        _rebirthButton.Enabled = enabled && _canRebirth;
    }

    private static async Task<string> GetErrorMessage(HttpResponseMessage response)
    {
        try
        {
            var error = await response.Content.ReadFromJsonAsync<ErrorResponse>();
            var message = error?.Message ?? error?.Detail ?? error?.Title;
            if (!string.IsNullOrWhiteSpace(message))
                return message;
        }
        catch (System.Text.Json.JsonException) { }

        if (response.StatusCode == HttpStatusCode.Unauthorized)
            return "Неверное имя или пароль либо срок входа истёк.";
        if (response.StatusCode == HttpStatusCode.NotFound)
            return "Сервер вернул 404: в запущенной версии нет такого API-маршрута. Пересоберите и перезапустите ClickerServer из этой папки.";

        return $"Сервер ответил ошибкой HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).";
    }

    private void ShowStateWithPendingClicks()
    {
        if (_serverState is null) return;
        var s = _serverState;
        RefreshAvailableSkins(s);
        _displayCookies = s.Cookies + (_pendingClicks * _clickPower);
        _displayTotalClicks = s.TotalClicks + _pendingClicks;
        _displayTotalCookiesEarned = s.TotalCookiesEarned + (_pendingClicks * _clickPower);
        _cookiesLabel.Text = $"Печеньки: {_displayCookies:N0}";
        _statsLabel.Text = $"За клик: {_clickPower:N0}\nПассивный доход: {s.PassivePerSecond:N1} / сек\nВсего кликов: {_displayTotalClicks:N0}\nВсего заработано: {_displayTotalCookiesEarned:N0}";
        _clickUpgradeButton.Text = $"Улучшить Ось (+1 к силе)\nЦена: {s.ClickUpgradeCost:N0} печенек";
        _passiveUpgradeButton.Text = $"Д-Ось ({s.PassiveUpgradeCount} ур.)\n+1 печенька/сек | Цена: {s.PassiveUpgradeCost:N0} печенек";
        _grandmaUpgradeButton.Text = $"Р-Ось ({s.GrandmaCount} ур.)\n+5 печенек/сек | Цена: {s.GrandmaUpgradeCost:N0}";
        _farmUpgradeButton.Text = $"М-Ось ({s.FarmCount} ур.)\n+10 печенек/сек | Цена: {s.FarmUpgradeCost:N0}";
        _metaLabel.Text = $"Очки возвышения: {s.RebirthPoints}\nВозвышений: {s.Rebirths}";
        _rebirthClickShopButton.Text = $"Усиление клика (ур. {s.RebirthClickLevel})\nx2 к клику | Цена: {s.RebirthClickCost} очк.";
        _rebirthPassiveShopButton.Text = $"Усиление пассивного дохода (ур. {s.RebirthPassiveLevel})\nx2 к пассивному доходу | Цена: {s.RebirthPassiveCost} очк.";
        _canRebirth = s.Cookies >= 1000;
        _rebirthButton.Text = _canRebirth
            ? "Возвыситься (получить очки)"
            : $"Возвышение: нужно ещё {Math.Max(0, 1000 - s.Cookies):N0} печенек";
        _rebirthButton.Enabled = _playerId is not null && _canRebirth;

        _achievementsList.Items.Clear();
        var all = new[] { "Первый клик", "100 кликов", "Ты не устал?", "Первая тысяча", "Пассивный доход 10/сек", "Первое перерождение", "Пять перерождений" };
        foreach (var achievement in all)
            _achievementsList.Items.Add((s.Achievements ?? new List<string>()).Contains(achievement) ? "✓ " + achievement : "🔒 " + achievement);
    }

    private sealed record AuthRequest(string Username, string Password);
    private sealed record ClickBatchRequest(Guid BatchId, int Clicks);

    private sealed class AuthResponse
    {
        public string PlayerId { get; set; } = "";
        public string Username { get; set; } = "";
        public string AccessToken { get; set; } = "";
        public DateTime ExpiresAtUtc { get; set; }
    }

    private sealed class GameState
    {
        public string PlayerId { get; set; } = "";
        public double Cookies { get; set; }
        public double ClickPower { get; set; }
        public double PassivePerSecond { get; set; }
        public long TotalClicks { get; set; }
        public double TotalCookiesEarned { get; set; }
        public int ClickUpgradeCount { get; set; }
        public int PassiveUpgradeCount { get; set; }
        public int GrandmaCount { get; set; }
        public int FarmCount { get; set; }
        public int GrandmaUpgradeCost { get; set; }
        public int FarmUpgradeCost { get; set; }
        public int RebirthClickLevel { get; set; }
        public int RebirthPassiveLevel { get; set; }
        public int RebirthClickCost { get; set; }
        public int RebirthPassiveCost { get; set; }
        public int RebirthPoints { get; set; }
        public int Rebirths { get; set; }
        public double ClickUpgradeCost { get; set; }
        public double PassiveUpgradeCost { get; set; }
        public List<string>? Achievements { get; set; }
    }

    private sealed class LeaderboardEntry
    {
        public int Rank { get; set; }
        public string Username { get; set; } = "";
        public long TotalClicks { get; set; }
        public int Rebirths { get; set; }
    }

    private class ErrorResponse
    {
        public string? Message { get; set; }
        public string? Title { get; set; }
        public string? Detail { get; set; }
    }
}
