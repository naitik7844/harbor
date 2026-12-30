using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Harbor.App.Services;
using Harbor.Core;
using Windows.Devices.Radios;

namespace Harbor.App.MenuBar;

/// <summary>
/// The Control Center popup: a connectivity card (Wi-Fi and Bluetooth rows with real switches),
/// tiles for appearance and battery, and sliders for display brightness and volume. Every
/// control is wired to the matching Windows setting.
/// </summary>
internal sealed class ControlCenterPanel : SystemPanel
{
    private const double InnerWidth = 344;
    private const double CardWidth = 178;
    private const double TileWidth = 156;
    private const double TileHeight = 70;
    private const double RowHeight = 68;

    private readonly IPanelActions _actions;

    private readonly Border _wifiRow;
    private readonly Border _bluetoothRow;
    private readonly PanelToggle _wifiToggle;
    private readonly PanelToggle _bluetoothToggle;
    private readonly Ellipse _wifiBadge;
    private readonly Ellipse _bluetoothBadge;
    private readonly TextBlock _wifiSubtitle;
    private readonly TextBlock _bluetoothSubtitle;

    private readonly TextBlock _appearanceSubtitle;
    private readonly PanelIcon _sunIcon;
    private readonly PanelIcon _moonIcon;
    private readonly TextBlock _batterySubtitle;
    private readonly BatteryGlyph _batteryIcon;

    private readonly Border _brightnessCard;
    private readonly PanelSlider _brightnessSlider;
    private readonly TextBlock _brightnessValue;

    private readonly PanelSlider _volumeSlider;
    private readonly TextBlock _volumeValue;
    private readonly SpeakerGlyph _volumeIcon;

    public ControlCenterPanel(ThemeService theme, IPanelActions actions)
        : base(theme)
    {
        _actions = actions;

        _wifiToggle = new PanelToggle(theme);
        _wifiToggle.Toggled += on => _actions.ToggleRadio(RadioKind.WiFi, on);
        var wifiIcon = CreateWifiIcon();
        _wifiRow = CreateConnectivityRow("Wi-Fi", wifiIcon, _wifiToggle, out _wifiBadge, out _wifiSubtitle, () => _actions.OpenPanel(PanelIds.Wifi));

        _bluetoothToggle = new PanelToggle(theme);
        _bluetoothToggle.Toggled += on => _actions.ToggleRadio(RadioKind.Bluetooth, on);
        var bluetoothIcon = new PanelIcon(PanelIcons.Bluetooth, 15, filled: false, thickness: 2.6);
        bluetoothIcon.SetBrush(Brushes.White);
        _bluetoothRow = CreateConnectivityRow("Bluetooth", bluetoothIcon, _bluetoothToggle, out _bluetoothBadge, out _bluetoothSubtitle, () => _actions.OpenPanel(PanelIds.Bluetooth));
        _bluetoothRow.Margin = new Thickness(0, 4, 0, 0);

        var card = new Border
        {
            Width = CardWidth,
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(4),
            VerticalAlignment = VerticalAlignment.Top,
        };
        OnTheme(palette => card.Background = palette.TileBackground);
        var rows = new StackPanel();
        rows.Children.Add(_wifiRow);
        rows.Children.Add(_bluetoothRow);
        card.Child = rows;

        // Appearance tile: the icon and subtitle follow the current Windows app theme.
        _sunIcon = new PanelIcon(PanelIcons.Sun, 18, filled: false, thickness: 2.0);
        _moonIcon = new PanelIcon(PanelIcons.Moon, 18, filled: true);
        var appearanceIcon = new Grid { Width = 24, Height = 22, HorizontalAlignment = HorizontalAlignment.Left };
        appearanceIcon.Children.Add(_sunIcon);
        appearanceIcon.Children.Add(_moonIcon);
        var appearanceTile = CreateTile("Appearance", appearanceIcon, out _appearanceSubtitle, _actions.ToggleAppearance);
        OnTheme(palette =>
        {
            _sunIcon.SetBrush(palette.TextPrimary);
            _moonIcon.SetBrush(palette.TextPrimary);
        });

        // Battery tile: live percentage and state; clicking opens the detailed battery popup.
        _batteryIcon = new BatteryGlyph(theme, 22, 13);
        var batteryIconHost = new Grid { Width = 24, Height = 22, HorizontalAlignment = HorizontalAlignment.Left };
        batteryIconHost.Children.Add(_batteryIcon);
        var batteryTile = CreateTile("Battery", batteryIconHost, out _batterySubtitle, () => _actions.OpenPanel(PanelIds.Battery));
        batteryTile.Margin = new Thickness(0, 8, 0, 0);
        OnTheme(palette => _batteryIcon.ApplyTheme(palette));

        var tiles = new StackPanel { Margin = new Thickness(10, 0, 0, 0) };
        tiles.Children.Add(appearanceTile);
        tiles.Children.Add(batteryTile);

        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.Children.Add(card);
        Grid.SetColumn(tiles, 1);
        top.Children.Add(tiles);

        // Display brightness (only on devices whose panel exposes it through WMI).
        _brightnessSlider = new PanelSlider(theme, 50);
        _brightnessValue = PanelUi.Text("50%", 11.5, FontWeights.Medium, Theme.Palette.TextSecondary);
        var brightnessIcon = new PanelIcon(PanelIcons.Sun, 17, filled: false, thickness: 2.0);
        OnTheme(palette => brightnessIcon.SetBrush(palette.TextPrimary));
        _brightnessCard = CreateSliderCard(brightnessIcon, _brightnessSlider, _brightnessValue, null);
        _brightnessSlider.ValueChanged += value =>
        {
            _brightnessValue.Text = $"{value}%";
            _actions.SetBrightness(value);
        };

        // Sound volume with a mute toggle on the speaker icon.
        _volumeSlider = new PanelSlider(theme, 30);
        _volumeValue = PanelUi.Text("30%", 11.5, FontWeights.Medium, Theme.Palette.TextSecondary);
        _volumeIcon = new SpeakerGlyph(18);
        OnTheme(palette => _volumeIcon.SetBrush(palette.TextPrimary));
        var volumeCard = CreateSliderCard(_volumeIcon, _volumeSlider, _volumeValue, _actions.ToggleMute);
        volumeCard.Margin = new Thickness(0, 8, 0, 0);
        _volumeSlider.ValueChanged += value =>
        {
            _volumeValue.Text = $"{value}%";
            if (value > 0)
            {
                _volumeIcon.SetMuted(false);
            }

            _actions.SetVolume(value);
        };

        var root = new StackPanel
        {
            Width = InnerWidth,
            Margin = new Thickness(12),
        };
        root.Children.Add(top);
        root.Children.Add(_brightnessCard);
        root.Children.Add(volumeCard);
        Content = root;

        OnTheme(palette =>
        {
            _wifiToggle.ApplyTheme(palette);
            _bluetoothToggle.ApplyTheme(palette);
            _appearanceSubtitle.Foreground = palette.TextSecondary;
            _batterySubtitle.Foreground = palette.TextSecondary;
            _brightnessSlider.ApplyTheme(palette);
            _volumeSlider.ApplyTheme(palette);
            _brightnessValue.Foreground = palette.TextSecondary;
            _volumeValue.Foreground = palette.TextSecondary;
        });
    }

    public override void Update(PanelState state)
    {
        var status = state.Status;
        var palette = Theme.Palette;

        // Wi-Fi row
        var wifiOn = IsOn(state.WifiRadio);
        _wifiToggle.SetOn(wifiOn, animate: false);
        _wifiToggle.SetAvailable(state.WifiRadio is not null);
        _wifiBadge.Fill = wifiOn ? palette.Accent : palette.SwitchOff;
        string wifiSubtitle;
        if (IsOff(state.WifiRadio))
        {
            wifiSubtitle = "Off";
        }
        else if (state.Wifi.Connected && state.Wifi.Ssid.Length > 0)
        {
            wifiSubtitle = state.Wifi.Ssid;
        }
        else if (status.Network == NetworkKind.Ethernet)
        {
            wifiSubtitle = "Ethernet";
        }
        else
        {
            wifiSubtitle = "Not connected";
        }

        _wifiSubtitle.Text = wifiSubtitle;
        _wifiRow.ToolTip = wifiSubtitle;

        // Bluetooth row
        var bluetoothOn = IsOn(state.BluetoothRadio);
        _bluetoothToggle.SetOn(bluetoothOn, animate: false);
        _bluetoothToggle.SetAvailable(state.BluetoothRadio is not null);
        _bluetoothBadge.Fill = bluetoothOn ? palette.Accent : palette.SwitchOff;
        var device = state.BluetoothDevices.FirstOrDefault(d => d.Connected);
        var bluetoothSubtitle = IsOff(state.BluetoothRadio)
            ? "Off"
            : device is not null
                ? device.Name
                : bluetoothOn ? "On" : "Not connected";
        _bluetoothSubtitle.Text = bluetoothSubtitle;
        _bluetoothRow.ToolTip = bluetoothSubtitle;

        // Appearance tile
        var dark = state.Theme == AppTheme.Dark;
        _appearanceSubtitle.Text = dark ? "Dark" : "Light";
        _sunIcon.Visibility = dark ? Visibility.Collapsed : Visibility.Visible;
        _moonIcon.Visibility = dark ? Visibility.Visible : Visibility.Collapsed;

        // Battery tile
        _batteryIcon.SetState(status.BatteryPercent, status.Charging, status.HasBattery);
        _batterySubtitle.Text = DescribeBattery(status);

        // Brightness slider (unsupported on desktops and external-only displays)
        _brightnessCard.Visibility = state.Brightness >= 0 ? Visibility.Visible : Visibility.Collapsed;
        if (state.Brightness >= 0)
        {
            if (!_brightnessSlider.IsDragging)
            {
                _brightnessSlider.SetValue(state.Brightness);
                _brightnessValue.Text = $"{state.Brightness}%";
            }
        }

        // Volume slider (leave both the thumb and the label alone while the user is dragging).
        if (status.HasAudio)
        {
            var volume = SystemStatus.ClampPercent(status.VolumePercent);
            if (!_volumeSlider.IsDragging)
            {
                _volumeSlider.SetValue(volume);
                _volumeValue.Text = $"{volume}%";
                _volumeIcon.SetMuted(status.Muted || volume <= 0);
            }
            else
            {
                _volumeIcon.SetMuted(volume <= 0);
            }
        }
    }

    private static string DescribeBattery(SystemStatusSnapshot status)
    {
        if (!status.HasBattery)
        {
            return "No battery";
        }

        var state = status.Charging ? "Charging" : status.OnAcPower ? "Plugged in" : "On battery";
        return status.BatteryPercent >= 0 ? $"{SystemStatus.ClampPercent(status.BatteryPercent)}% · {state}" : state;
    }

    private static FrameworkElement CreateWifiIcon()
    {
        var host = new Grid { Width = 15, Height = 15 };
        var arcs = new PanelIcon(PanelIcons.WifiArcs, 15, filled: false, thickness: 2.4);
        arcs.SetBrush(Brushes.White);
        var dot = new PanelIcon(PanelIcons.WifiDot, 15, filled: true);
        dot.SetBrush(Brushes.White);
        host.Children.Add(arcs);
        host.Children.Add(dot);
        return host;
    }

    private Border CreateConnectivityRow(
        string title,
        FrameworkElement icon,
        PanelToggle toggle,
        out Ellipse badge,
        out TextBlock subtitle,
        Action onClick)
    {
        var row = new Border
        {
            Width = CardWidth - 8,
            Height = RowHeight,
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(6, 0, 6, 0),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
        };
        var hover = false;
        OnTheme(palette => row.Background = hover ? palette.TileHover : Brushes.Transparent);
        row.MouseEnter += (_, _) =>
        {
            hover = true;
            row.Background = Theme.Palette.TileHover;
        };
        row.MouseLeave += (_, _) =>
        {
            hover = false;
            row.Background = Brushes.Transparent;
        };
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var badgeHost = new Grid { Width = 30, Height = 30, VerticalAlignment = VerticalAlignment.Center };
        badge = new Ellipse { Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        badgeHost.Children.Add(badge);
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Margin = new Thickness(6.5, 0, 0, 0);
        badgeHost.Children.Add(icon);
        grid.Children.Add(badgeHost);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0) };
        var titleBlock = PanelUi.Text(title, 12.5, FontWeights.SemiBold, Theme.Palette.TextPrimary);
        titleBlock.TextTrimming = TextTrimming.CharacterEllipsis;
        var subtitleBlock = PanelUi.Text("", 10.5, FontWeights.Normal, Theme.Palette.TextSecondary);
        subtitleBlock.TextTrimming = TextTrimming.CharacterEllipsis;
        subtitleBlock.Margin = new Thickness(0, 1, 0, 0);
        subtitle = subtitleBlock;
        text.Children.Add(titleBlock);
        text.Children.Add(subtitleBlock);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        Grid.SetColumn(toggle, 2);
        grid.Children.Add(toggle);

        OnTheme(palette =>
        {
            titleBlock.Foreground = palette.TextPrimary;
            subtitleBlock.Foreground = palette.TextSecondary;
        });
        row.Child = grid;
        return row;
    }

    private PanelTile CreateTile(string title, FrameworkElement icon, out TextBlock subtitle, Action onClick)
    {
        var tile = new PanelTile(Theme, TileWidth, TileHeight, onClick);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        icon.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(icon);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        var titleBlock = PanelUi.Text(title, 12.5, FontWeights.SemiBold, Theme.Palette.TextPrimary);
        var subtitleBlock = PanelUi.Text("", 10.5, FontWeights.Normal, Theme.Palette.TextSecondary);
        subtitleBlock.TextTrimming = TextTrimming.CharacterEllipsis;
        subtitleBlock.Margin = new Thickness(0, 1, 0, 0);
        subtitle = subtitleBlock;
        text.Children.Add(titleBlock);
        text.Children.Add(subtitleBlock);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        tile.Child = grid;
        OnTheme(palette =>
        {
            tile.ApplyTheme(palette);
            titleBlock.Foreground = palette.TextPrimary;
            subtitleBlock.Foreground = palette.TextSecondary;
        });
        return tile;
    }

    private Border CreateSliderCard(FrameworkElement icon, PanelSlider slider, TextBlock valueText, Action? iconClick)
    {
        var card = new Border
        {
            Height = 44,
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(10, 0, 12, 0),
            Margin = new Thickness(0, 10, 0, 0),
        };
        OnTheme(palette => card.Background = palette.TileBackground);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var host = new Grid
        {
            MinWidth = 22,
            Height = 26,
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent,
        };
        host.Children.Add(icon);
        if (iconClick is not null)
        {
            host.Cursor = Cursors.Hand;
            host.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                iconClick.Invoke();
            };
        }

        grid.Children.Add(host);

        Grid.SetColumn(slider, 1);
        grid.Children.Add(slider);

        valueText.Width = 38;
        valueText.TextAlignment = TextAlignment.Right;
        valueText.Margin = new Thickness(10, 0, 0, 0);
        Grid.SetColumn(valueText, 2);
        grid.Children.Add(valueText);

        card.Child = grid;
        return card;
    }
}
