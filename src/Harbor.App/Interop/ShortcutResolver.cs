using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Harbor.App.Interop;

internal sealed record ShortcutInfo(string TargetPath, string Arguments, string WorkingDirectory, string IconPath, int IconIndex);

internal static class ShortcutResolver
{
    private const uint SLR_NO_UI = 0x00000001;
    private const uint SLR_NOSEARCH = 0x00000010;

    public static ShortcutInfo? Resolve(string lnkPath)
    {
        try
        {
            var link = (IShellLinkW)new ShellLink();
            ((IPersistFile)link).Load(lnkPath, 0);
            link.Resolve(nint.Zero, SLR_NO_UI | SLR_NOSEARCH);

            var path = new StringBuilder(1024);
            link.GetPath(path, path.Capacity, nint.Zero, 0);

            var args = new StringBuilder(1024);
            link.GetArguments(args, args.Capacity);

            var workingDirectory = new StringBuilder(1024);
            link.GetWorkingDirectory(workingDirectory, workingDirectory.Capacity);

            var iconPath = new StringBuilder(1024);
            link.GetIconLocation(iconPath, iconPath.Capacity, out var iconIndex);

            var target = path.ToString().Trim();
            if (string.IsNullOrWhiteSpace(target) || !File.Exists(target))
            {
                // Advertised MSI and packaged-app shortcuts have no filesystem target; launching the
                // .lnk through the shell still works.
                target = lnkPath;
            }

            var rawIcon = iconPath.ToString().Trim();
            var resolvedIcon = string.IsNullOrWhiteSpace(rawIcon)
                ? target
                : Environment.ExpandEnvironmentVariables(rawIcon);
            if (!File.Exists(resolvedIcon))
            {
                resolvedIcon = target;
                iconIndex = 0;
            }

            return new ShortcutInfo(
                target,
                args.ToString().Trim(),
                workingDirectory.ToString().Trim(),
                resolvedIcon,
                iconIndex);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
