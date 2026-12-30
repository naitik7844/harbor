using System.IO;
using Microsoft.Win32;

namespace Harbor.App.Interop;

/// <summary>
/// Finds the exact icon Explorer uses for the Recycle Bin: the shell registers it under the
/// Recycle Bin CLSID's DefaultIcon key (Empty / Full values, usually an imageres.dll resource),
/// and we extract that resource at 256 px so the Dock's Trash looks crisp and native.
/// </summary>
internal static class StockIconNative
{
    private const string RecycleBinDefaultIconKey =
        @"CLSID\{645FF040-5081-101B-9F08-00AA002F954E}\DefaultIcon";

    // Fallbacks if the registry entry is missing or unreadable (Windows 10/11 imageres.dll ids).
    private const string ImageresPath = @"%SystemRoot%\System32\imageres.dll";
    private const int EmptyResourceId = -55;
    private const int FullResourceId = -54;

    private static readonly int[] Sizes = [256, 128, 64, 48, 32];

    /// <summary>Returns an HICON the caller must destroy with DestroyIcon, or 0 on failure.</summary>
    public static nint GetRecycleBinIcon(bool full)
    {
        try
        {
            string? location = null;
            using (var key = Registry.ClassesRoot.OpenSubKey(RecycleBinDefaultIconKey))
            {
                location = key?.GetValue(full ? "Full" : "Empty") as string
                    ?? key?.GetValue(null) as string;
            }

            if (TryParseLocation(location, out var path, out var index))
            {
                var icon = Extract(path, index);
                if (icon != nint.Zero)
                {
                    return icon;
                }
            }
        }
        catch (Exception)
        {
            // Fall through to the well-known imageres.dll resources.
        }

        var fallbackPath = Environment.ExpandEnvironmentVariables(ImageresPath);
        if (File.Exists(fallbackPath))
        {
            return Extract(fallbackPath, full ? FullResourceId : EmptyResourceId);
        }

        return nint.Zero;
    }

    private static bool TryParseLocation(string? location, out string path, out int index)
    {
        path = "";
        index = 0;
        if (string.IsNullOrWhiteSpace(location))
        {
            return false;
        }

        var text = location.Trim();
        var comma = text.LastIndexOf(',');
        if (comma <= 0 || !int.TryParse(text[(comma + 1)..].Trim(), out index))
        {
            return false;
        }

        path = Environment.ExpandEnvironmentVariables(text[..comma].Trim().Trim('"'));
        return path.Length > 0 && File.Exists(path);
    }

    private static nint Extract(string path, int index)
    {
        foreach (var size in Sizes)
        {
            try
            {
                var hicons = new nint[1];
                var ids = new uint[1];
                var count = NativeMethods.PrivateExtractIcons(path, index, size, size, hicons, ids, 1, 0);
                if (count > 0 && hicons[0] != nint.Zero)
                {
                    return hicons[0];
                }
            }
            catch (Exception)
            {
                return nint.Zero;
            }
        }

        return nint.Zero;
    }
}
