using System.Management;

namespace Harbor.App.Services;

/// <summary>
/// Reads and sets the built-in display's brightness through the WMI classes Windows exposes for
/// laptop panels (root\WMI: WmiMonitorBrightness / WmiMonitorBrightnessMethods). External monitors
/// and desktops do not expose them, so every method fails soft.
/// </summary>
internal sealed class BrightnessService
{
    private const string Scope = @"root\WMI";

    public int Read()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(Scope, "SELECT CurrentBrightness FROM WmiMonitorBrightness");
            foreach (ManagementBaseObject item in searcher.Get())
            {
                using (item)
                {
                    var value = item["CurrentBrightness"];
                    if (value is not null)
                    {
                        return Math.Clamp(Convert.ToInt32(value), 0, 100);
                    }
                }
            }
        }
        catch (Exception)
        {
            // No adjustable internal display.
        }

        return -1;
    }

    public bool Set(int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        try
        {
            using var monitors = new ManagementClass(Scope, "WmiMonitorBrightnessMethods", null);
            foreach (ManagementObject item in monitors.GetInstances())
            {
                using (item)
                using (var args = item.GetMethodParameters("WmiSetBrightness"))
                {
                    // Timeout 0 applies the change immediately.
                    args["Timeout"] = 0u;
                    args["Brightness"] = (byte)percent;
                    using var result = item.InvokeMethod("WmiSetBrightness", args, null);
                    if (result is not null)
                    {
                        return true;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Could not set display brightness", ex);
        }

        return false;
    }
}
