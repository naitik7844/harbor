using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Harbor.App.Services;
using Harbor.Core;

namespace Harbor.App.MenuBar;

/// <summary>
/// Battery popup: a large battery gauge, the charge percentage, what the battery is doing right
/// now and how much time is estimated to be left, with a link to Windows' power settings.
/// </summary>
internal sealed class BatteryPanel : SystemPanel
{
    private const double TotalWidth = 280;

    private readonly BatteryGlyph _gauge;
    private readonly TextBlock _percent;
    private readonly TextBlock _state;
    private readonly TextBlock _remaining;
    private readonly TextBlock _plugNote;
    private bool _low;

    public BatteryPanel(ThemeService theme, IPanelActions actions)
        : base(theme)
    {
        var title = PanelUi.Text("Battery", 14, FontWeights.SemiBold, theme.Palette.TextPrimary);

        _gauge = new BatteryGlyph(theme, 84, 46);
        _percent = PanelUi.Text("—", 30, FontWeights.SemiBold, theme.Palette.TextPrimary);
        _state = PanelUi.Text("", 12.5, FontWeights.Medium, theme.Palette.TextSecondary);
        var reading = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
        reading.Children.Add(_percent);
        reading.Children.Add(_state);
        var gaugeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 12, 16, 4) };
        gaugeRow.Children.Add(_gauge);
        gaugeRow.Children.Add(reading);

        _remaining = PanelUi.Text("", 12.5, FontWeights.Normal, theme.Palette.TextPrimary);
        _remaining.Margin = new Thickness(16, 8, 16, 0);
        _remaining.TextTrimming = TextTrimming.CharacterEllipsis;
        _plugNote = PanelUi.Text("", 10.5, FontWeights.Normal, theme.Palette.TextSecondary);
        _plugNote.Margin = new Thickness(16, 3, 16, 8);
        _plugNote.TextWrapping = TextWrapping.Wrap;

        var link = new PanelLink(theme, "Power & battery settings…", () => actions.OpenUri("ms-settings:powersleep"));

        var root = new StackPanel { Width = TotalWidth };
        root.Children.Add(new Border { Padding = new Thickness(14, 12, 14, 0), Child = title });
        root.Children.Add(gaugeRow);
        root.Children.Add(_remaining);
        root.Children.Add(_plugNote);
        root.Children.Add(CreateSeparator());
        root.Children.Add(link);
        Content = root;

        OnTheme(palette =>
        {
            title.Foreground = palette.TextPrimary;
            _percent.Foreground = palette.TextPrimary;
            _state.Foreground = palette.TextSecondary;
            _remaining.Foreground = _low ? palette.Danger : palette.TextPrimary;
            _plugNote.Foreground = palette.TextSecondary;
            _gauge.ApplyTheme(palette);
            link.ApplyTheme(palette);
        });
    }

    public override void Update(PanelState state)
    {
        var status = state.Status;
        _gauge.SetState(status.BatteryPercent, status.Charging, status.HasBattery);
        if (!status.HasBattery)
        {
            _low = false;
            _percent.Text = "—";
            _state.Text = "No battery";
            _remaining.Text = "This PC runs on AC power.";
            _plugNote.Text = "";
            UpdateRemainingBrush();
            return;
        }

        var percent = SystemStatus.ClampPercent(status.BatteryPercent);
        _low = percent <= 10 && !status.Charging;
        _percent.Text = $"{percent}%";
        _state.Text = status.Charging
            ? "Charging"
            : status.OnAcPower ? "Plugged in, not charging" : "On battery";

        if (status.Charging)
        {
            _remaining.Text = percent >= 100 ? "Fully charged" : "Charging now";
            _plugNote.Text = "The battery is charging while plugged in.";
        }
        else if (status.OnAcPower)
        {
            _remaining.Text = "Using AC power";
            _plugNote.Text = "Unplug the power cable to run on battery.";
        }
        else
        {
            var duration = SystemStatus.FormatBatteryDuration(status.BatteryLifeSeconds);
            _remaining.Text = duration.Length > 0 ? $"{duration} remaining" : "Battery life is being estimated…";
            _plugNote.Text = _low ? "Battery is critically low — connect your charger." : "Estimate based on current usage.";
        }

        UpdateRemainingBrush();
    }

    private void UpdateRemainingBrush()
        => _remaining.Foreground = _low ? Theme.Palette.Danger : Theme.Palette.TextPrimary;
}
