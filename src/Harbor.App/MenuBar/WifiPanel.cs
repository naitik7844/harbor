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
/// Wi-Fi popup: the radio switch, the current connection and the nearby networks. Networks with
/// a saved profile connect directly; everything else opens the Windows network flyout so the
/// password can be entered there.
/// </summary>
internal sealed class WifiPanel : SystemPanel
{
    private const int MaxRows = 8;
    private const double TotalWidth = 300;

    private readonly IPanelActions _actions;
    private readonly PanelToggle _toggle;
    private readonly TextBlock _statusTitle;
    private readonly TextBlock _statusDetail;
    private readonly TextBlock _listHeader;
    private readonly Border _listSeparator;
    private readonly StackPanel _listHost;
    private readonly PanelLink _settingsLink;
    private readonly List<NetworkRow> _rows = [];
    private string _signature = "";

    public WifiPanel(ThemeService theme, IPanelActions actions)
        : base(theme)
    {
        _actions = actions;

        _toggle = new PanelToggle(theme);
        _toggle.Toggled += on => _actions.ToggleRadio(RadioKind.WiFi, on);

        var header = new Grid { Margin = new Thickness(14, 12, 12, 2) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = PanelUi.Text("Wi-Fi", 14, FontWeights.SemiBold, Theme.Palette.TextPrimary);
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
        _listHeader = PanelUi.Text("Available Networks", 11, FontWeights.SemiBold, Theme.Palette.PopupMuted);
        _listHeader.Margin = new Thickness(14, 4, 14, 4);
        _listHost = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };

        _settingsLink = new PanelLink(theme, "Wi-Fi settings…", () => _actions.OpenUri("ms-settings:network-wifi"));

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
        var wifiOff = IsOff(state.WifiRadio);
        _toggle.SetOn(IsOn(state.WifiRadio), animate: false);
        _toggle.SetAvailable(state.WifiRadio is not null);

        string title;
        string detail;
        if (wifiOff)
        {
            title = "Wi-Fi is off";
            detail = "Turn on Wi-Fi to see available networks.";
        }
        else if (state.ConnectingSsid is { Length: > 0 } connecting)
        {
            title = $"Connecting to {connecting}…";
            detail = "This may take a few seconds.";
        }
        else if (state.WifiNotice is { Length: > 0 } notice)
        {
            title = notice;
            detail = "Choose a network to try again.";
        }
        else if (state.Wifi.Connected)
        {
            title = state.Wifi.Ssid;
            detail = $"Connected · {(state.Wifi.Secure ? "Secured" : "Open")}";
        }
        else if (state.Status.Network == NetworkKind.Ethernet)
        {
            title = "Wi-Fi not connected";
            detail = "This PC is connected through Ethernet.";
        }
        else
        {
            title = "Not connected";
            detail = "Choose a network below to connect.";
        }

        _statusTitle.Text = title;
        _statusDetail.Text = detail;

        _listSeparator.Visibility = wifiOff ? Visibility.Collapsed : Visibility.Visible;
        _listHeader.Visibility = wifiOff ? Visibility.Collapsed : Visibility.Visible;

        // Rebuild the rows only when something visible actually changed (signal, order, ...).
        var signature = string.Join(
            "\u001f",
            wifiOff,
            state.Wifi.Available,
            state.Wifi.Networks.Count,
            string.Join(
                "\u001e",
                state.Wifi.Networks.Select(n => $"{n.Ssid}\u001d{n.SignalPercent}\u001d{n.Connected}\u001d{n.Secure}\u001d{n.HasProfile}")));
        if (signature != _signature)
        {
            _signature = signature;
            RebuildRows(state, wifiOff);
        }
    }

    private void RebuildRows(PanelState state, bool wifiOff)
    {
        _listHost.Children.Clear();
        _rows.Clear();
        if (wifiOff)
        {
            return;
        }

        if (!state.Wifi.Available)
        {
            _listHost.Children.Add(EmptyRow("Network list isn't available right now."));
            return;
        }

        if (state.Wifi.Networks.Count == 0)
        {
            _listHost.Children.Add(EmptyRow("No networks found."));
            return;
        }

        foreach (var network in state.Wifi.Networks.Take(MaxRows))
        {
            var row = new NetworkRow(Theme, network, _actions.ConnectWifi);
            _rows.Add(row);
            _listHost.Children.Add(row);
        }
    }

    private TextBlock EmptyRow(string text) => new()
    {
        Text = text,
        FontFamily = BarFonts.Ui,
        FontSize = 12,
        Foreground = Theme.Palette.PopupMuted,
        Margin = new Thickness(14, 6, 14, 10),
        TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>Four ascending signal bars, filled up to the network's signal strength.</summary>
    private sealed class SignalBars : Canvas
    {
        private readonly Rectangle[] _bars;

        public SignalBars(int signalPercent)
        {
            Width = 16;
            Height = 14;
            var active = Math.Clamp((int)Math.Ceiling(signalPercent / 25.0), 1, 4);
            double[] heights = [4, 7, 10, 13];
            _bars = new Rectangle[4];
            for (var i = 0; i < 4; i++)
            {
                _bars[i] = new Rectangle
                {
                    Width = 3,
                    Height = heights[i],
                    RadiusX = 1,
                    RadiusY = 1,
                    Opacity = i < active ? 1 : 0.28,
                };
                SetLeft(_bars[i], i * 4.2);
                SetTop(_bars[i], 14 - heights[i]);
                Children.Add(_bars[i]);
            }
        }

        public void SetBrush(Brush brush)
        {
            foreach (var bar in _bars)
            {
                bar.Fill = brush;
            }
        }
    }

    /// <summary>One clickable network row with hover highlight in the accent colour.</summary>
    private sealed class NetworkRow : Border
    {
        private readonly TextBlock _ssid;
        private readonly SignalBars _bars;
        private readonly PanelIcon? _lock;
        private readonly PanelIcon? _check;
        private ThemePalette _palette;
        private bool _hover;

        public NetworkRow(ThemeService theme, WifiNetworkInfo network, Action<WifiNetworkInfo> onClick)
        {
            _palette = theme.Palette;
            Height = 34;
            CornerRadius = new CornerRadius(6);
            Margin = new Thickness(5, 0, 5, 0);
            Padding = new Thickness(9, 0, 10, 0);
            Background = Brushes.Transparent;
            SnapsToDevicePixels = true;
            Cursor = network.Connected ? Cursors.Arrow : Cursors.Hand;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _bars = new SignalBars(network.SignalPercent);
            _bars.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(_bars);

            _ssid = PanelUi.Text(network.Ssid, 12.5, FontWeights.Normal, theme.Palette.TextPrimary);
            _ssid.TextTrimming = TextTrimming.CharacterEllipsis;
            _ssid.Margin = new Thickness(10, 0, 8, 0);
            Grid.SetColumn(_ssid, 1);
            grid.Children.Add(_ssid);

            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (network.Secure)
            {
                _lock = new PanelIcon(PanelIcons.Lock, 11.5, filled: false, thickness: 2.4);
                right.Children.Add(_lock);
            }

            if (network.Connected)
            {
                _check = new PanelIcon(PanelIcons.Check, 11, filled: false, thickness: 2.4);
                _check.Margin = new Thickness(network.Secure ? 8 : 0, 0, 0, 0);
                right.Children.Add(_check);
            }

            Grid.SetColumn(right, 2);
            grid.Children.Add(right);
            Child = grid;
            ApplyTheme(_palette);

            if (!network.Connected)
            {
                MouseEnter += (_, _) =>
                {
                    _hover = true;
                    ApplyTheme(_palette);
                };
                MouseLeave += (_, _) =>
                {
                    _hover = false;
                    ApplyTheme(_palette);
                };
                MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    onClick(network);
                };
            }
        }

        public void ApplyTheme(ThemePalette palette)
        {
            _palette = palette;
            Background = _hover ? palette.Accent : Brushes.Transparent;
            _ssid.Foreground = _hover ? Brushes.White : palette.TextPrimary;
            _bars.SetBrush(_hover ? Brushes.White : palette.TextPrimary);
            _lock?.SetBrush(_hover ? Brushes.White : palette.TextSecondary);
            _check?.SetBrush(_hover ? Brushes.White : palette.Accent);
        }
    }
}
