using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Harbor.App.Interop;
using Harbor.Core;

namespace Harbor.App.Services;

/// <summary>Which parts of the system status snapshot a refresh should re-read.</summary>
[Flags]
public enum StatusRefresh
{
    None = 0,
    Language = 1,
    Network = 2,
    Audio = 4,
    Power = 8,
    All = Language | Network | Audio | Power,
}

/// <summary>
/// The single source for the tray-style system indicators (input language, network, volume,
/// battery) behind the top bar and every right-hand panel. Each value is read from the Windows
/// API that owns it and cached in one snapshot, so the bar, Control Center and the detail panels
/// can never disagree. Change notifications (Core Audio callbacks, network events) arrive on
/// background threads and are surfaced through <see cref="Changed"/>; the remaining slow fallback
/// re-reads are driven by the bar so no value is polled more often than it can change.
/// </summary>
public sealed class SystemStatusService : IDisposable
{
    private readonly AudioService _audio = new();
    private SystemStatusSnapshot _snapshot = new();
    private NetworkKind _network = NetworkKind.None;
    private string _language = "";
    private nint _languageWindow;
    private nint _languageHkl;
    private bool _disposed;

    public SystemStatusService()
    {
        _audio.Changed += OnAudioChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
        NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
    }

    /// <summary>
    /// Raised (possibly on a background thread) when Core Audio or Windows networking reports a
    /// change. Callers must marshal to their UI thread before touching any controls.
    /// </summary>
    public event Action<StatusRefresh>? Changed;

    /// <summary>The most recent snapshot handed out by <see cref="Refresh"/>.</summary>
    public SystemStatusSnapshot Snapshot => _snapshot;

    /// <summary>True when more than one keyboard layout is installed, so clicking the language can switch.</summary>
    public bool CanSwitchInputLanguage => SystemNative.GetKeyboardLayoutList(0, null) > 1;

    /// <summary>
    /// Re-reads the requested parts and returns the updated snapshot. Parts that are not requested
    /// keep their cached value, so the caller can refresh just what changed.
    /// </summary>
    public SystemStatusSnapshot Refresh(nint foregroundWindow, StatusRefresh parts)
    {
        if ((parts & StatusRefresh.Language) != 0)
        {
            RefreshLanguage(foregroundWindow);
        }

        if ((parts & StatusRefresh.Network) != 0)
        {
            _network = ReadNetwork();
        }

        var hasAudio = _snapshot.HasAudio;
        var volume = _snapshot.VolumePercent;
        var muted = _snapshot.Muted;
        if ((parts & StatusRefresh.Audio) != 0)
        {
            hasAudio = _audio.TryRead(out volume, out muted);
        }

        var hasBattery = _snapshot.HasBattery;
        var batteryPercent = _snapshot.BatteryPercent;
        var charging = _snapshot.Charging;
        var onAcPower = _snapshot.OnAcPower;
        var lifeSeconds = _snapshot.BatteryLifeSeconds;
        if ((parts & StatusRefresh.Power) != 0)
        {
            ReadPower(out hasBattery, out batteryPercent, out charging, out onAcPower, out lifeSeconds);
        }

        _snapshot = new SystemStatusSnapshot
        {
            InputLanguage = _language,
            Network = _network,
            HasAudio = hasAudio,
            VolumePercent = volume,
            Muted = muted,
            HasBattery = hasBattery,
            BatteryPercent = batteryPercent,
            Charging = charging,
            OnAcPower = onAcPower,
            BatteryLifeSeconds = lifeSeconds,
        };
        return _snapshot;
    }

    /// <summary>
    /// Asks the foreground window's thread to switch to its next keyboard layout (the same
    /// WM_INPUTLANGCHANGEREQUEST that language bar switches send).
    /// </summary>
    public bool SwitchInputLanguage(nint foregroundWindow)
    {
        var hwnd = GetInputWindow(foregroundWindow);
        if (hwnd == 0)
        {
            return false;
        }

        var thread = NativeMethods.GetWindowThreadProcessId(hwnd, out _);
        if (thread == 0)
        {
            return false;
        }

        var count = SystemNative.GetKeyboardLayoutList(0, null);
        if (count <= 1)
        {
            return false;
        }

        var layouts = new nint[count];
        count = SystemNative.GetKeyboardLayoutList(count, layouts);
        if (count <= 1)
        {
            return false;
        }

        var current = SystemNative.GetKeyboardLayout(thread);
        var index = Array.IndexOf(layouts, current, 0, count);
        var next = layouts[(index + 1) % count];
        if (next == current)
        {
            return false;
        }

        return NativeMethods.PostMessage(hwnd, SystemNative.WM_INPUTLANGCHANGEREQUEST, nint.Zero, next);
    }

    public bool ToggleMute() => _audio.ToggleMute();

    public bool StepVolume(bool up) => _audio.Step(up);

    /// <summary>Sets the master volume (0-100); raising it also unmutes.</summary>
    public bool SetVolume(int percent) => _audio.SetVolume(percent);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _audio.Changed -= OnAudioChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
        NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
        _audio.Dispose();
    }

    private void OnAudioChanged()
    {
        if (!_disposed)
        {
            Changed?.Invoke(StatusRefresh.Audio);
        }
    }

    private void OnNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (!_disposed)
        {
            Changed?.Invoke(StatusRefresh.Network);
        }
    }

    private void OnNetworkAddressChanged(object? sender, EventArgs e)
    {
        if (!_disposed)
        {
            Changed?.Invoke(StatusRefresh.Network);
        }
    }

    /// <summary>
    /// Returns the window that actually receives keyboard input: the focused window of the
    /// foreground thread (which may live on another thread, as with Notepad's edit control), or
    /// the foreground window itself when there is no focused child.
    /// </summary>
    private static nint GetInputWindow(nint foregroundWindow)
    {
        var hwnd = foregroundWindow != 0 ? foregroundWindow : NativeMethods.GetForegroundWindow();
        if (hwnd == 0)
        {
            return 0;
        }

        var thread = NativeMethods.GetWindowThreadProcessId(hwnd, out _);
        if (thread != 0)
        {
            var info = new GUITHREADINFO
            {
                cbSize = Marshal.SizeOf<GUITHREADINFO>(),
            };
            if (SystemNative.GetGUIThreadInfo(thread, ref info) && info.hwndFocus != 0)
            {
                return info.hwndFocus;
            }
        }

        return hwnd;
    }

    /// <summary>
    /// Re-reads the keyboard layout only when the input window or its HKL actually changed, so the
    /// bar's language tick is a couple of cheap user32 calls instead of formatting every second.
    /// </summary>
    private void RefreshLanguage(nint foregroundWindow)
    {
        var hwnd = GetInputWindow(foregroundWindow);
        var thread = hwnd != 0 ? NativeMethods.GetWindowThreadProcessId(hwnd, out _) : 0;
        var hkl = thread != 0 ? SystemNative.GetKeyboardLayout(thread) : 0;
        if (hwnd == _languageWindow && hkl == _languageHkl)
        {
            return;
        }

        _languageWindow = hwnd;
        _languageHkl = hkl;
        if (hkl == 0)
        {
            _language = "";
            return;
        }

        // The low word of an HKL is the LANGID, which is also a valid LCID for the default sort.
        var lcid = (uint)(hkl.ToInt64() & 0xFFFF);
        var language = SystemNative.GetLocaleString(lcid, SystemNative.LOCALE_SISO639LANGNAME);
        var country = SystemNative.GetLocaleString(lcid, SystemNative.LOCALE_SISO3166CTRYNAME);
        _language = SystemStatus.FormatInputLanguage(language, country);
    }

    private static NetworkKind ReadNetwork()
    {
        try
        {
            var wifi = false;
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }

                var type = adapter.NetworkInterfaceType;
                if (type is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                // An adapter without a default gateway is not carrying internet traffic
                // (virtual switches, disconnected media, link-local-only adapters).
                var hasGateway = adapter.GetIPProperties().GatewayAddresses
                    .Any(g => !g.Address.Equals(IPAddress.Any) && !g.Address.Equals(IPAddress.IPv6Any));
                if (!hasGateway)
                {
                    continue;
                }

                if (type == NetworkInterfaceType.Wireless80211)
                {
                    wifi = true;
                }
                else
                {
                    return NetworkKind.Ethernet;
                }
            }

            return wifi ? NetworkKind.Wifi : NetworkKind.None;
        }
        catch (Exception)
        {
            return NetworkKind.None;
        }
    }

    private static void ReadPower(out bool hasBattery, out int percent, out bool charging, out bool onAcPower, out int lifeSeconds)
    {
        hasBattery = false;
        percent = -1;
        charging = false;
        onAcPower = false;
        lifeSeconds = -1;

        if (!SystemNative.GetSystemPowerStatus(out var status))
        {
            return;
        }

        onAcPower = status.ACLineStatus == 1;
        hasBattery = (status.BatteryFlag & 128) == 0;
        charging = (status.BatteryFlag & 8) != 0;
        percent = status.BatteryLifePercent <= 100 ? status.BatteryLifePercent : -1;

        // BatteryLifeTime is only meaningful while running on battery (UINT_MAX means unknown).
        if (hasBattery && !onAcPower && status.BatteryLifeTime != uint.MaxValue && status.BatteryLifeTime <= int.MaxValue)
        {
            lifeSeconds = (int)status.BatteryLifeTime;
        }
    }
}
