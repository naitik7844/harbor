using System.Runtime.InteropServices;
using Harbor.App.Interop;

namespace Harbor.App.Services;

/// <summary>Small wrapper around the shell's Recycle Bin APIs for the Dock's Trash item.</summary>
internal static class RecycleBinService
{
    // NOCONFIRMATION | NOPROGRESSUI | NOSOUND: Harbor asks for confirmation with its own themed card.
    private const uint EmptyFlags = 0x1 | 0x2 | 0x4;

    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(nint hwnd, string? pszRootPath, uint dwFlags);

    public static bool HasItems()
    {
        try
        {
            var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
            return SHQueryRecycleBin(null, ref info) == 0 && info.i64NumItems > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static void Open() => ShellLauncher.Launch(ShellLauncher.WindowsTool("explorer.exe"), "shell:RecycleBinFolder", null);

    public static bool Empty()
    {
        try
        {
            return SHEmptyRecycleBin(nint.Zero, null, EmptyFlags) == 0;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not empty the Recycle Bin", ex);
            return false;
        }
    }
}
