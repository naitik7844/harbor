using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace Harbor.App.Interop;

/// <summary>
/// Enumerates the shell's <c>shell:AppsFolder</c>, which contains both classic desktop apps
/// and packaged Store/MSIX apps (Calculator, Paint, Settings, Snipping Tool, Photos, Terminal
/// and friends). Classic Start-menu shortcuts miss the packaged apps entirely.
/// </summary>
internal static class ShellAppsNative
{
    private const uint SigdnNormalDisplay = 0;

    public sealed record ShellApp(string Name, string AppId);

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        void GetImage(SIZE size, int flags, out nint phbm);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int Cx;
        public int Cy;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(
        string pszPath,
        nint pbc,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out object ppv);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint hObject);

    public static IReadOnlyList<ShellApp> Enumerate()
    {
        var apps = new List<ShellApp>();
        var shellType = Type.GetTypeFromProgID("Shell.Application");
        if (shellType is null)
        {
            return apps;
        }

        dynamic? shell = null;
        try
        {
            shell = Activator.CreateInstance(shellType);
            dynamic? folder = shell?.NameSpace("shell:AppsFolder");
            dynamic? items = folder?.Items();
            if (items is null)
            {
                return apps;
            }

            foreach (dynamic item in items)
            {
                try
                {
                    string name = (item.Name ?? "").ToString()?.Trim() ?? "";
                    string path = (item.Path ?? "").ToString()?.Trim() ?? "";
                    if (name.Length == 0 || path.Length == 0)
                    {
                        continue;
                    }

                    apps.Add(new ShellApp(name, path));
                }
                catch (Exception)
                {
                    // Some shell entries (Control Panel items, virtual folders) throw on Name/Path.
                }
            }
        }
        catch (Exception ex)
        {
            Services.Log.Warn("Could not enumerate shell:AppsFolder", ex);
        }
        finally
        {
            if (shell is not null)
            {
                try
                {
                    Marshal.FinalReleaseComObject(shell);
                }
                catch (Exception)
                {
                }
            }
        }

        return apps;
    }

    /// <summary>Loads the shell's 256 px image for a fixed parsing path such as <c>shell:AppsFolder\AUMID</c>.</summary>
    public static BitmapSource? LoadImage(string parsingPath)
    {
        if (string.IsNullOrWhiteSpace(parsingPath))
        {
            return null;
        }

        object? item = null;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            SHCreateItemFromParsingName(parsingPath, nint.Zero, ref iid, out item);
            var factory = (IShellItemImageFactory)item;
            factory.GetImage(new SIZE { Cx = 256, Cy = 256 }, 0, out var hbitmap);
            if (hbitmap == nint.Zero)
            {
                return null;
            }

            try
            {
                var source = Imaging.CreateBitmapSourceFromHBitmap(
                    hbitmap,
                    nint.Zero,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            finally
            {
                DeleteObject(hbitmap);
            }
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            if (item is not null)
            {
                try
                {
                    Marshal.FinalReleaseComObject(item);
                }
                catch (Exception)
                {
                }
            }
        }
    }

    public static bool IsShellAppsPath(string? path)
        => !string.IsNullOrWhiteSpace(path)
           && path.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase);
}
