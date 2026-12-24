namespace ClickerClient;

internal sealed class SettingsForm : Form
{
    private readonly ComboBox _skinSelector = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        Width = 250
    };
    private readonly TrackBar _volumeSlider = new()
    {
        Minimum = 0,
        Maximum = 100,
        TickFrequency = 10,
        LargeChange = 10,
        SmallChange = 1,
        Width = 250
    };
    private readonly Label _volumeValue = new()
    {
        AutoSize = true
    };

    public string SelectedSkin =>
        (_skinSelector.SelectedItem as SkinChoice)?.Key ?? "osi";

    public int SelectedVolume => _volumeSlider.Value;

    public SettingsForm(
        IReadOnlyList<(string Key, string Label)> availableSkins,
        string selectedSkin,
        int volume)
    {
        Text = "Настройки";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(340, 235);

        Controls.Add(new Label
        {
            Text = "Громкость звука:",
            AutoSize = true,
            Location = new Point(20, 20)
        });

        _volumeSlider.Location = new Point(20, 45);
        _volumeSlider.Value = Math.Clamp(volume, 0, 100);
        _volumeSlider.ValueChanged += (_, _) =>
            _volumeValue.Text = $"{_volumeSlider.Value}%";
        Controls.Add(_volumeSlider);

        _volumeValue.Location = new Point(280, 53);
        _volumeValue.Text = $"{_volumeSlider.Value}%";
        Controls.Add(_volumeValue);

        Controls.Add(new Label
        {
            Text = "Скин основной кнопки:",
            AutoSize = true,
            Location = new Point(20, 105)
        });

        foreach (var option in availableSkins)
            _skinSelector.Items.Add(new SkinChoice(option.Key, option.Label));

        _skinSelector.Location = new Point(20, 130);
        var selectedIndex = -1;
        for (var i = 0; i < _skinSelector.Items.Count; i++)
        {
            if (_skinSelector.Items[i] is SkinChoice choice && choice.Key == selectedSkin)
            {
                selectedIndex = i;
                break;
            }
        }
        _skinSelector.SelectedIndex = selectedIndex >= 0 ? selectedIndex : 0;
        Controls.Add(_skinSelector);

        var okButton = new Button
        {
            Text = "Сохранить",
            DialogResult = DialogResult.OK,
            Location = new Point(175, 185),
            Width = 145
        };
        var cancelButton = new Button
        {
            Text = "Отмена",
            DialogResult = DialogResult.Cancel,
            Location = new Point(20, 185),
            Width = 110
        };
        Controls.Add(okButton);
        Controls.Add(cancelButton);
        AcceptButton = okButton;
        CancelButton = cancelButton;
    }

    private sealed class SkinChoice
    {
        public string Key { get; }
        public string Label { get; }

        public SkinChoice(string key, string label)
        {
            Key = key;
            Label = label;
        }

        public override string ToString() => Label;
    }
}
