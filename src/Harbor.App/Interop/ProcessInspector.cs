using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Harbor.App.Interop;

internal sealed class ProcessInspector
{
    private readonly Dictionary<int, (string Exe, string Name)> _cache = [];

    public (string Exe, string Name) Get(int pid)
    {
        if (_cache.TryGetValue(pid, out var cached))
        {
            return cached;
        }

        if (_cache.Count > 1024)
        {
            _cache.Clear();
        }

        var exe = QueryExecutablePath(pid);
        var processName = "";
        try
        {
            processName = Process.GetProcessById(pid).ProcessName;
        }
        catch (Exception)
        {
        }

        var name = FriendlyName(exe);
        if (string.IsNullOrWhiteSpace(name))
        {
            name = string.IsNullOrWhiteSpace(processName) ? "Unknown app" : processName;
        }

        var result = (exe, name);
        _cache[pid] = result;
        return result;
    }

    public void Invalidate() => _cache.Clear();

    private static string QueryExecutablePath(int pid)
    {
        var handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (handle == 0)
        {
            return "";
        }

        try
        {
            var buffer = new StringBuilder(1024);
            uint size = (uint)buffer.Capacity;
            if (NativeMethods.QueryFullProcessImageName(handle, 0, buffer, ref size))
            {
                return buffer.ToString(0, (int)size);
            }
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }

        return "";
    }

    private static string? FriendlyName(string exe)
    {
        if (string.IsNullOrWhiteSpace(exe))
        {
            return null;
        }

        try
        {
            var info = FileVersionInfo.GetVersionInfo(exe);
            var description = info.FileDescription?.Trim();
            if (!string.IsNullOrWhiteSpace(description) && description.Length <= 64)
            {
                return description;
            }
        }
        catch (Exception)
        {
        }

        return null;
    }
}
