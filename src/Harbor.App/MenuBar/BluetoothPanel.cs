using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Harbor.App.Services;
using Windows.Devices.Radios;

namespace Harbor.App.MenuBar;

/// <summary>
/// Bluetooth popup: the radio switch, the paired devices with their live connection state and a
/// shortcut to Windows' device management page. Devices that are connected are listed first.
/// </summary>
internal sealed class BluetoothPanel : SystemPanel
{
    private const int MaxRows = 7;
    private const double TotalWidth = 300;

    private readonly IPanelActions _actions;
    private readonly PanelToggle _toggle;
    private readonly TextBlock _statusTitle;
    private readonly TextBlock _statusDetail;
    private readonly TextBlock _listHeader;
    private readonly Border _listSeparator;
    private readonly StackPanel _listHost;
    private readonly PanelLink _settingsLink;
    private readonly List<DeviceRow> _rows = [];
    private string _signature = "";

    public BluetoothPanel(ThemeService theme, IPanelActions actions)
        : base(theme)
    {
        _actions = actions;

        _toggle = new PanelToggle(theme);
        _toggle.Toggled += on => _actions.ToggleRadio(RadioKind.Bluetooth, on);

        var header = new Grid { Margin = new Thickness(14, 12, 12, 2) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = PanelUi.Text("Bluetooth", 14, FontWeights.SemiBold, Theme.Palette.TextPrimary);
        header.Children.Add(title);
        Grid.SetColumn(_toggle, 1);
        header.Children.Add(_toggle);

        _statusTitle = PanelUi.Text("", 12.5, FontWeights.SemiBold, Theme.Palette.TextPrimary);
        _statusTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        _statusDetail = PanelUi.Text("", 10.5, FontWeights.Normal, Theme.Palette.TextSecondary);
        _statusDetail.TextWrapping = TextWrapping.Wrap;
        _statusDetail.Margin = new Thickness(0, 2, 0, 0);
        var status = new StackPanel { Margin = new Thickness(14, 2, 14, 8) };
        status.Children.Add(_statusTitle);
        status.Children.Add(_statusDetail);

        _listSeparator = CreateSeparator();
        _listHeader = PanelUi.Text("Devices", 11, FontWeights.SemiBold, Theme.Palette.PopupMuted);
        _listHeader.Margin = new Thickness(14, 4, 14, 4);
        _listHost = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };

        _settingsLink = new PanelLink(theme, "Manage devices…", () => _actions.OpenUri("ms-settings:bluetooth"));

        var root = new StackPanel { Width = TotalWidth };
        root.Children.Add(header);
        root.Children.Add(status);
        root.Children.Add(_listSeparator);
        root.Children.Add(_listHeader);
        root.Children.Add(_listHost);
        root.Children.Add(CreateSeparator());
        root.Children.Add(_settingsLink);
        Content = root;

        OnTheme(palette =>
        {
            title.Foreground = palette.TextPrimary;
            _statusTitle.Foreground = palette.TextPrimary;
            _statusDetail.Foreground = palette.TextSecondary;
            _listHeader.Foreground = palette.PopupMuted;
            _toggle.ApplyTheme(palette);
            _settingsLink.ApplyTheme(palette);
        });
    }

    public override void ApplyTheme(ThemePalette palette)
    {
        base.ApplyTheme(palette);
        foreach (var child in _listHost.Children)
        {
            if (child is TextBlock note)
            {
                note.Foreground = palette.PopupMuted;
            }
        }

        foreach (var row in _rows)
        {
            row.ApplyTheme(palette);
        }
    }

    public override void Update(PanelState state)
    {
        var bluetoothOff = IsOff(state.BluetoothRadio);
        _toggle.SetOn(IsOn(state.BluetoothRadio), animate: false);
        _toggle.SetAvailable(state.BluetoothRadio is not null);

        var connected = state.BluetoothDevices.Count(d => d.Connected);
        string title;
        string detail;
        if (bluetoothOff)
        {
            title = "Bluetooth is off";
            detail = "Turn on Bluetooth to connect to your devices.";
        }
        else if (!state.RadiosAvailable || state.BluetoothRadio is null)
        {
            title = "Bluetooth isn't available";
            detail = "No Bluetooth radio was found on this PC.";
        }
        else if (connected > 0)
        {
            title = connected == 1 ? "1 device connected" : $"{connected} devices connected";
            detail = "Paired devices reconnect automatically.";
        }
        else
        {
            title = "No devices connected";
            detail = state.BluetoothDevices.Count > 0
                ? "Paired devices appear below."
                : "Pair a device in Settings to see it here.";
        }

        _statusTitle.Text = title;
        _statusDetail.Text = detail;

        _listSeparator.Visibility = bluetoothOff ? Visibility.Collapsed : Visibility.Visible;
        _listHeader.Visibility = bluetoothOff ? Visibility.Collapsed : Visibility.Visible;

        var signature = string.Join(
            "\u001f",
            bluetoothOff,
            string.Join("\u001e", state.BluetoothDevices.Select(d => $"{d.Name}\u001d{d.Connected}")));
        if (signature != _signature)
        {
            _signature = signature;
            RebuildRows(state, bluetoothOff);
        }
    }

    private void RebuildRows(PanelState state, bool bluetoothOff)
    {
        _listHost.Children.Clear();
        _rows.Clear();
        if (bluetoothOff)
        {
            return;
        }

        if (!state.RadiosAvailable)
        {
            return;
        }

        if (state.BluetoothDevices.Count == 0)
        {
            _listHost.Children.Add(new TextBlock
            {
                Text = "No paired devices.",
                FontFamily = BarFonts.Ui,
                FontSize = 12,
                Foreground = Theme.Palette.PopupMuted,
                Margin = new Thickness(14, 6, 14, 10),
                TextWrapping = TextWrapping.Wrap,
            });
            return;
        }

        foreach (var device in state.BluetoothDevices.Take(MaxRows))
        {
            var row = new DeviceRow(Theme, device);
            _rows.Add(row);
            _listHost.Children.Add(row);
        }
    }

    /// <summary>One paired device: rune badge, name and connection state.</summary>
    private sealed class DeviceRow : Border
    {
        private readonly Ellipse _badge;
        private readonly PanelIcon _icon;
        private readonly TextBlock _name;
        private readonly TextBlock _status;
        private readonly bool _connected;

        public DeviceRow(ThemeService theme, BluetoothDeviceInfo device)
        {
            _connected = device.Connected;
            Height = 40;
            CornerRadius = new CornerRadius(9);
            Margin = new Thickness(5, 1, 5, 1);
            Padding = new Thickness(9, 0, 10, 0);
            Background = Brushes.Transparent;
            SnapsToDevicePixels = true;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var badgeHost = new Grid { Width = 26, Height = 26, VerticalAlignment = VerticalAlignment.Center };
            _badge = new Ellipse { Width = 26, Height = 26 };
            badgeHost.Children.Add(_badge);
            _icon = new PanelIcon(PanelIcons.Bluetooth, 11.5, filled: false, thickness: 2.6);
            _icon.HorizontalAlignment = HorizontalAlignment.Center;
            _icon.Margin = new Thickness(0);
            badgeHost.Children.Add(_icon);
            grid.Children.Add(badgeHost);

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0) };
            _name = PanelUi.Text(device.Name, 12.5, FontWeights.Medium, theme.Palette.TextPrimary);
            _name.TextTrimming = TextTrimming.CharacterEllipsis;
            _status = PanelUi.Text(device.Connected ? "Connected" : "Not connected", 10.5, FontWeights.Normal, theme.Palette.TextSecondary);
            _status.Margin = new Thickness(0, 1, 0, 0);
            text.Children.Add(_name);
            text.Children.Add(_status);
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);

            Child = grid;
            ApplyTheme(theme.Palette);
        }

        public void ApplyTheme(ThemePalette palette)
        {
            _badge.Fill = _connected ? palette.Accent : palette.TileBackground;
            _icon.SetBrush(_connected ? Brushes.White : palette.TextSecondary);
            _name.Foreground = palette.TextPrimary;
            _status.Foreground = _connected ? palette.Accent : palette.TextSecondary;
        }
    }
}
