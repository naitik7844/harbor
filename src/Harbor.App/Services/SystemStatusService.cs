using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Harbor.App.Interop;
using Harbor.Core;

namespace Harbor.App.Services;

/// <summary>
/// Reads the tray-style system indicators (input language, network, volume, battery) and performs
/// the small actions behind the top bar's right-hand buttons. All calls are quick and must be made
/// on the UI thread (the audio COM objects are created there).
/// </summary>
public sealed class SystemStatusService : IDisposable
{
    private readonly AudioService _audio = new();
    private NetworkKind _lastNetwork = NetworkKind.None;

    /// <summary>True when more than one keyboard layout is installed, so clicking the language can switch.</summary>
    public bool CanSwitchInputLanguage => SystemNative.GetKeyboardLayoutList(0, null) > 1;

    /// <summary>
    /// Reads the current indicators. Network enumeration is the slowest part, so callers poll it
    /// less often and pass <paramref name="readNetwork"/> = false to reuse the last result.
    /// </summary>
    public SystemStatusSnapshot Read(nint foregroundWindow, bool readNetwork)
    {
        if (readNetwork)
        {
            _lastNetwork = ReadNetwork();
        }

        var hasAudio = _audio.TryRead(out var volume, out var muted);
        ReadPower(out var hasBattery, out var batteryPercent, out var charging, out var onAcPower, out var lifeSeconds);

        return new SystemStatusSnapshot
        {
            InputLanguage = ReadInputLanguage(foregroundWindow),
            Network = _lastNetwork,
            HasAudio = hasAudio,
            VolumePercent = volume,
            Muted = muted,
            HasBattery = hasBattery,
            BatteryPercent = batteryPercent,
            Charging = charging,
            OnAcPower = onAcPower,
            BatteryLifeSeconds = lifeSeconds,
        };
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

    public void Dispose() => _audio.Dispose();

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

    private static string ReadInputLanguage(nint foregroundWindow)
    {
        var hwnd = GetInputWindow(foregroundWindow);
        if (hwnd == 0)
        {
            return "";
        }

        var thread = NativeMethods.GetWindowThreadProcessId(hwnd, out _);
        if (thread == 0)
        {
            return "";
        }

        var layout = SystemNative.GetKeyboardLayout(thread);
        if (layout == 0)
        {
            return "";
        }

        // The low word of an HKL is the LANGID, which is also a valid LCID for the default sort.
        var lcid = (uint)(layout.ToInt64() & 0xFFFF);
        var language = SystemNative.GetLocaleString(lcid, SystemNative.LOCALE_SISO639LANGNAME);
        var country = SystemNative.GetLocaleString(lcid, SystemNative.LOCALE_SISO3166CTRYNAME);
        return SystemStatus.FormatInputLanguage(language, country);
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
