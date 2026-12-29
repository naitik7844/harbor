using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Harbor.App.Services;
using Harbor.Core;

namespace Harbor.App.MenuBar;

/// <summary>
/// Sound popup: a large volume slider plus a speaker button that toggles mute. The slider writes
/// straight to the default output device; scrolling the mouse wheel over it also steps volume.
/// </summary>
internal sealed class VolumePanel : SystemPanel
{
    private const double TotalWidth = 300;

    private readonly IPanelActions _actions;
    private readonly PanelSlider _slider;
    private readonly TextBlock _value;
    private readonly SpeakerGlyph _icon;
    private readonly Border _muteButton;
    private readonly TextBlock _deviceLabel;

    public VolumePanel(ThemeService theme, IPanelActions actions)
        : base(theme)
    {
        _actions = actions;

        var title = PanelUi.Text("Sound", 14, FontWeights.SemiBold, theme.Palette.TextPrimary);

        _icon = new SpeakerGlyph(19);
        _muteButton = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(17),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Child = _icon,
        };
        _muteButton.MouseEnter += (_, _) => _muteButton.Background = Theme.Palette.TileHover;
        _muteButton.MouseLeave += (_, _) => _muteButton.Background = Brushes.Transparent;
        _muteButton.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            _actions.ToggleMute();
        };

        _slider = new PanelSlider(theme, 30);
        _value = PanelUi.Text("30%", 13, FontWeights.SemiBold, theme.Palette.TextPrimary);
        _value.Width = 44;
        _value.TextAlignment = TextAlignment.Right;
        _slider.ValueChanged += value =>
        {
            _value.Text = $"{value}%";
            if (value > 0)
            {
                _icon.SetMuted(false);
            }

            _actions.SetVolume(value);
        };

        var card = new Border
        {
            Height = 56,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(8, 0, 14, 0),
            Margin = new Thickness(12, 10, 12, 0),
        };
        OnTheme(palette => card.Background = palette.TileBackground);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(_muteButton);
        _slider.Margin = new Thickness(10, 0, 8, 0);
        Grid.SetColumn(_slider, 1);
        grid.Children.Add(_slider);
        Grid.SetColumn(_value, 2);
        grid.Children.Add(_value);
        card.Child = grid;

        _deviceLabel = PanelUi.Text("", 10.5, FontWeights.Normal, theme.Palette.TextSecondary);
        _deviceLabel.Margin = new Thickness(14, 6, 14, 4);
        _deviceLabel.TextTrimming = TextTrimming.CharacterEllipsis;

        var link = new PanelLink(theme, "Sound settings…", () => _actions.OpenUri("ms-settings:sound"));

        var root = new StackPanel { Width = TotalWidth };
        var header = new Border { Padding = new Thickness(14, 12, 14, 0), Child = title };
        root.Children.Add(header);
        root.Children.Add(card);
        root.Children.Add(_deviceLabel);
        root.Children.Add(CreateSeparator());
        root.Children.Add(link);
        Content = root;

        OnTheme(palette =>
        {
            title.Foreground = palette.TextPrimary;
            _value.Foreground = palette.TextPrimary;
            _deviceLabel.Foreground = palette.TextSecondary;
            _icon.SetBrush(palette.TextPrimary);
            _slider.ApplyTheme(palette);
            link.ApplyTheme(palette);
        });
    }

    public override void Update(PanelState state)
    {
        var status = state.Status;
        if (status.HasAudio)
        {
            var volume = SystemStatus.ClampPercent(status.VolumePercent);
            if (!_slider.IsDragging)
            {
                _slider.SetValue(volume);
            }

            _value.Text = $"{volume}%";
            _icon.SetMuted(status.Muted || volume <= 0);
            _deviceLabel.Text = status.Muted ? "Muted" : "Output volume";
        }
        else
        {
            _slider.IsEnabled = false;
            _value.Text = "—";
            _icon.SetMuted(true);
            _deviceLabel.Text = "No audio output device was found.";
        }
    }
}
