using System.Runtime.InteropServices;
using System.Text;

namespace Harbor.App.Services;

internal sealed record WifiNetworkInfo
{
    public string Ssid { get; init; } = "";
    public string ProfileName { get; init; } = "";
    public int SignalPercent { get; init; }
    public bool Secure { get; init; }
    public bool Connected { get; init; }
    public bool HasProfile { get; init; }
}

internal sealed record WifiSnapshot
{
    public static readonly WifiSnapshot Empty = new();

    /// <summary>True when the WLAN API answered and at least one wireless adapter exists.</summary>
    public bool Available { get; init; }
    public bool Connected { get; init; }
    public string Ssid { get; init; } = "";
    public int SignalPercent { get; init; }
    public bool Secure { get; init; } = true;
    public IReadOnlyList<WifiNetworkInfo> Networks { get; init; } = [];
}

/// <summary>
/// Reads the wireless adapter's current connection and visible networks through the native WLAN
/// API (wlanapi.dll) and connects to networks that already have a saved profile. Networks without
/// a profile need the Windows network flyout to collect the password, so callers open that instead.
/// </summary>
internal sealed class WifiService
{
    private const int ClientVersion = 2;
    private const int OpcodeCurrentConnection = 7;
    private const int InterfaceConnected = 1;
    private const int AvailableFlags = 3; // include ad-hoc and hidden profiles

    // Structure sizes and field offsets from wlanapi.h. The WLAN structs are plain 4-byte-aligned
    // C structs, so the offsets below are fixed for both 32- and 64-bit processes.
    private const int InterfaceListHeader = 8;
    private const int InterfaceInfoSize = 532; // GUID + description[256] + state
    private const int InterfaceStateOffset = 16 + 512;
    private const int ConnectionSsidLengthOffset = 520;
    private const int ConnectionSsidOffset = 524;
    private const int ConnectionSignalOffset = 576;
    private const int NetworkListHeader = 8;
    private const int NetworkEntrySize = 628;
    private const int NetworkSsidLengthOffset = 512;
    private const int NetworkSsidOffset = 516;
    private const int NetworkSignalOffset = 604;
    private const int NetworkSecureOffset = 608;
    private const int ProfileListHeader = 8;
    private const int ProfileEntrySize = 516; // WLAN_PROFILE_INFO: name[256] + flags

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_CONNECTION_PARAMETERS
    {
        public int WlanConnectionMode;
        [MarshalAs(UnmanagedType.LPWStr)] public string Profile;
        public nint Dot11Ssid;
        public nint DesiredBssidList;
        public int Dot11BssType;
        public uint Flags;
    }

    [DllImport("wlanapi.dll")]
    private static extern int WlanOpenHandle(int clientVersion, nint reserved, out int negotiatedVersion, out nint clientHandle);

    [DllImport("wlanapi.dll")]
    private static extern int WlanCloseHandle(nint clientHandle, nint reserved);

    [DllImport("wlanapi.dll")]
    private static extern int WlanFreeMemory(nint memory);

    [DllImport("wlanapi.dll")]
    private static extern int WlanEnumInterfaces(nint clientHandle, nint reserved, out nint interfaceList);

    [DllImport("wlanapi.dll")]
    private static extern int WlanQueryInterface(
        nint clientHandle,
        ref Guid interfaceGuid,
        int opcode,
        nint reserved,
        out int dataSize,
        out nint data,
        out int opcodeValueType);

    [DllImport("wlanapi.dll")]
    private static extern int WlanGetAvailableNetworkList(
        nint clientHandle,
        ref Guid interfaceGuid,
        int flags,
        nint reserved,
        out nint networkList);

    [DllImport("wlanapi.dll")]
    private static extern int WlanGetProfileList(nint clientHandle, ref Guid interfaceGuid, nint reserved, out nint profileList);

    [DllImport("wlanapi.dll")]
    private static extern int WlanScan(nint clientHandle, ref Guid interfaceGuid, nint ssid, nint ieData, nint reserved);

    [DllImport("wlanapi.dll")]
    private static extern int WlanConnect(nint clientHandle, ref Guid interfaceGuid, ref WLAN_CONNECTION_PARAMETERS parameters, nint reserved);

    /// <summary>Reads the current connection and the list of visible networks (one pass, cached by Windows).</summary>
    public WifiSnapshot Read()
    {
        if (WlanOpenHandle(ClientVersion, nint.Zero, out _, out var handle) != 0 || handle == nint.Zero)
        {
            return WifiSnapshot.Empty;
        }

        try
        {
            if (!TryGetInterface(handle, out var guid))
            {
                return WifiSnapshot.Empty;
            }

            var connected = false;
            var connectedSsid = "";
            var connectedSignal = 0;
            if (WlanQueryInterface(handle, ref guid, OpcodeCurrentConnection, nint.Zero, out _, out var data, out _) == 0 && data != nint.Zero)
            {
                try
                {
                    var state = Marshal.ReadInt32(data);
                    var length = Math.Clamp(Marshal.ReadInt32(data, ConnectionSsidLengthOffset), 0, 32);
                    connectedSsid = ReadSsid(data + ConnectionSsidOffset, length);
                    connectedSignal = Math.Clamp(Marshal.ReadInt32(data, ConnectionSignalOffset), 0, 100);
                    connected = state == InterfaceConnected && connectedSsid.Length > 0;
                }
                finally
                {
                    WlanFreeMemory(data);
                }
            }

            var profiles = ReadProfiles(handle, ref guid);
            var networks = ReadNetworks(handle, ref guid, profiles, connected, connectedSsid);
            var current = networks.FirstOrDefault(n => n.Connected);

            return new WifiSnapshot
            {
                Available = true,
                Connected = connected,
                Ssid = connectedSsid,
                SignalPercent = connectedSignal,
                Secure = current?.Secure ?? true,
                Networks = networks,
            };
        }
        catch (Exception ex)
        {
            Log.Warn("Could not read Wi-Fi state", ex);
            return WifiSnapshot.Empty;
        }
        finally
        {
            WlanCloseHandle(handle, nint.Zero);
        }
    }

    /// <summary>Asks Windows to rescan nearby networks; results arrive asynchronously.</summary>
    public void RequestScan()
    {
        if (WlanOpenHandle(ClientVersion, nint.Zero, out _, out var handle) != 0 || handle == nint.Zero)
        {
            return;
        }

        try
        {
            if (TryGetInterface(handle, out var guid))
            {
                WlanScan(handle, ref guid, nint.Zero, nint.Zero, nint.Zero);
            }
        }
        catch (Exception)
        {
        }
        finally
        {
            WlanCloseHandle(handle, nint.Zero);
        }
    }

    /// <summary>Connects to a network that already has a saved profile with this name.</summary>
    public bool Connect(string profileName)
    {
        if (string.IsNullOrWhiteSpace(profileName))
        {
            return false;
        }

        if (WlanOpenHandle(ClientVersion, nint.Zero, out _, out var handle) != 0 || handle == nint.Zero)
        {
            return false;
        }

        try
        {
            if (!TryGetInterface(handle, out var guid))
            {
                return false;
            }

            var parameters = new WLAN_CONNECTION_PARAMETERS
            {
                WlanConnectionMode = 0, // wlan_connection_mode_profile
                Profile = profileName,
                Dot11BssType = 3,       // dot11_BSS_type_any
            };
            return WlanConnect(handle, ref guid, ref parameters, nint.Zero) == 0;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not connect to the Wi-Fi profile", ex);
            return false;
        }
        finally
        {
            WlanCloseHandle(handle, nint.Zero);
        }
    }

    private static bool TryGetInterface(nint handle, out Guid guid)
    {
        guid = Guid.Empty;
        if (WlanEnumInterfaces(handle, nint.Zero, out var list) != 0 || list == nint.Zero)
        {
            return false;
        }

        try
        {
            var count = Marshal.ReadInt32(list);
            if (count <= 0)
            {
                return false;
            }

            var hasFirst = false;
            for (var i = 0; i < count; i++)
            {
                var item = list + InterfaceListHeader + (i * InterfaceInfoSize);
                var candidate = Marshal.PtrToStructure<Guid>(item);
                var state = Marshal.ReadInt32(item, InterfaceStateOffset);
                if (state == InterfaceConnected)
                {
                    guid = candidate;
                    return true;
                }

                if (!hasFirst)
                {
                    guid = candidate;
                    hasFirst = true;
                }
            }

            return hasFirst;
        }
        finally
        {
            WlanFreeMemory(list);
        }
    }

    /// <summary>Maps SSID to the exact saved profile name (WlanConnect needs the stored casing).</summary>
    private static Dictionary<string, string> ReadProfiles(nint handle, ref Guid guid)
    {
        var profiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (WlanGetProfileList(handle, ref guid, nint.Zero, out var list) != 0 || list == nint.Zero)
        {
            return profiles;
        }

        try
        {
            var count = Marshal.ReadInt32(list);
            for (var i = 0; i < count; i++)
            {
                var entry = list + ProfileListHeader + (i * ProfileEntrySize);
                var name = Marshal.PtrToStringUni(entry) ?? "";
                if (name.Length > 0)
                {
                    profiles[name] = name;
                }
            }
        }
        finally
        {
            WlanFreeMemory(list);
        }

        return profiles;
    }

    private static List<WifiNetworkInfo> ReadNetworks(
        nint handle,
        ref Guid guid,
        Dictionary<string, string> profiles,
        bool connected,
        string connectedSsid)
    {
        var raw = new List<WifiNetworkInfo>();
        if (WlanGetAvailableNetworkList(handle, ref guid, AvailableFlags, nint.Zero, out var list) != 0 || list == nint.Zero)
        {
            return raw;
        }

        try
        {
            var count = Marshal.ReadInt32(list);
            for (var i = 0; i < count; i++)
            {
                var entry = list + NetworkListHeader + (i * NetworkEntrySize);
                var length = Math.Clamp(Marshal.ReadInt32(entry, NetworkSsidLengthOffset), 0, 32);
                var ssid = ReadSsid(entry + NetworkSsidOffset, length);
                if (ssid.Length == 0)
                {
                    continue; // hidden network
                }

                var hasProfile = profiles.TryGetValue(ssid, out var profileName);
                raw.Add(new WifiNetworkInfo
                {
                    Ssid = ssid,
                    ProfileName = hasProfile ? profileName! : "",
                    SignalPercent = Math.Clamp(Marshal.ReadInt32(entry, NetworkSignalOffset), 0, 100),
                    Secure = Marshal.ReadInt32(entry, NetworkSecureOffset) != 0,
                    Connected = connected && string.Equals(ssid, connectedSsid, StringComparison.Ordinal),
                    HasProfile = hasProfile,
                });
            }
        }
        finally
        {
            WlanFreeMemory(list);
        }

        // Several BSSIDs can advertise the same SSID: keep one row per network (connected first,
        // then the strongest signal).
        return raw
            .GroupBy(n => n.Ssid, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(n => n.Connected).ThenByDescending(n => n.SignalPercent).First())
            .OrderByDescending(n => n.Connected)
            .ThenByDescending(n => n.SignalPercent)
            .ThenBy(n => n.Ssid, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string ReadSsid(nint pointer, int length)
    {
        if (length <= 0)
        {
            return "";
        }

        var bytes = new byte[length];
        Marshal.Copy(pointer, bytes, 0, length);
        return Encoding.UTF8.GetString(bytes);
    }
}
