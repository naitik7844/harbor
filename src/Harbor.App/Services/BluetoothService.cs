using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace Harbor.App.Services;

internal sealed record BluetoothDeviceInfo(string Name, bool Connected);

/// <summary>Lists paired Bluetooth devices and whether each one is currently connected.</summary>
internal static class BluetoothService
{
    public static async Task<IReadOnlyList<BluetoothDeviceInfo>> GetPairedDevicesAsync()
    {
        var devices = new List<BluetoothDeviceInfo>();
        try
        {
            var selector = BluetoothDevice.GetDeviceSelectorFromPairingState(true);
            var found = await DeviceInformation.FindAllAsync(selector);
            foreach (var info in found)
            {
                var connected = false;
                try
                {
                    var device = await BluetoothDevice.FromIdAsync(info.Id);
                    if (device is not null)
                    {
                        connected = device.ConnectionStatus == BluetoothConnectionStatus.Connected;
                        device.Dispose();
                    }
                }
                catch (Exception)
                {
                    // The device may have been removed while it was being queried.
                }

                var name = string.IsNullOrWhiteSpace(info.Name) ? "Unknown device" : info.Name.Trim();
                devices.Add(new BluetoothDeviceInfo(name, connected));
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Could not list Bluetooth devices", ex);
            return [];
        }

        return devices
            .OrderByDescending(d => d.Connected)
            .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
