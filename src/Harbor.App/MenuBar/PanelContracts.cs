using Harbor.App.Services;
using Harbor.Core;
using Windows.Devices.Radios;

namespace Harbor.App.MenuBar;

/// <summary>Identifiers of the popups behind the right-hand icons of the menu bar.</summary>
internal static class PanelIds
{
    public const string ControlCenter = "__cc__";
    public const string Wifi = "__wifi__";
    public const string Bluetooth = "__bluetooth__";
    public const string Volume = "__volume__";
    public const string Battery = "__battery__";
}

/// <summary>What the right-hand panels can ask the menu bar to do.</summary>
internal interface IPanelActions
{
    void ToggleRadio(RadioKind kind, bool on);

    /// <summary>Switch directly to another right-hand panel (Control Center tiles and rows).</summary>
    void OpenPanel(string panelId);

    void ConnectWifi(WifiNetworkInfo network);

    /// <summary>Open the Windows network flyout for networks that need a password or other input.</summary>
    void OpenNetworkFlyout();

    void OpenUri(string uri);

    void SetVolume(int percent);

    void ToggleMute();

    void SetBrightness(int percent);

    void ToggleAppearance();
}

/// <summary>Snapshot of everything the right-hand panels display, rebuilt on every refresh.</summary>
internal sealed record PanelState
{
    public SystemStatusSnapshot Status { get; init; } = new();
    public AppTheme Theme { get; init; }
    public RadioState? WifiRadio { get; init; }
    public RadioState? BluetoothRadio { get; init; }
    public bool RadiosAvailable { get; init; }
    public WifiSnapshot Wifi { get; init; } = WifiSnapshot.Empty;
    public IReadOnlyList<BluetoothDeviceInfo> BluetoothDevices { get; init; } = [];
    public int Brightness { get; init; } = -1;
    public string? ConnectingSsid { get; init; }
    public string? WifiNotice { get; init; }
}
