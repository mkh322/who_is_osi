using System.Text.Json;

namespace ClickerClient;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        try
        {
            var configPath = Path.Combine(AppContext.BaseDirectory, "config.json");
            var json = File.ReadAllText(configPath);
            var config = JsonSerializer.Deserialize<ClientConfig>(json);
            if (string.IsNullOrWhiteSpace(config?.ServerUrl) ||
                !Uri.TryCreate(config.ServerUrl, UriKind.Absolute, out var serverUri) ||
                (serverUri.Scheme != Uri.UriSchemeHttp && serverUri.Scheme != Uri.UriSchemeHttps) ||
                string.IsNullOrWhiteSpace(serverUri.Host))
            {
                MessageBox.Show(
                    "В файле config.json не указан корректный адрес сервера. Укажите ServerUrl с адресом http:// или https://.",
                    "Ошибка конфигурации", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            Application.Run(new GameForm(serverUri));
        }
        catch (FileNotFoundException)
        {
            MessageBox.Show("Не найден файл config.json рядом с приложением.", "Ошибка конфигурации",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (JsonException)
        {
            MessageBox.Show("Не удалось прочитать config.json: проверьте правильность JSON.", "Ошибка конфигурации",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (IOException)
        {
            MessageBox.Show("Не удалось прочитать файл config.json.", "Ошибка конфигурации",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private sealed class ClientConfig
    {
        public string? ServerUrl { get; set; }
    }
}
