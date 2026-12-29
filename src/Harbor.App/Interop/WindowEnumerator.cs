using System.Text;
using Harbor.Core;

namespace Harbor.App.Interop;

internal static class WindowEnumerator
{
    public static IReadOnlyList<WindowInfo> Enumerate(int ownProcessId, ProcessInspector inspector)
    {
        var foreground = NativeMethods.GetForegroundWindow();
        var windows = new List<WindowInfo>();

        NativeMethods.EnumWindows(
            (hwnd, _) =>
            {
                if (!NativeMethods.IsWindowVisible(hwnd))
                {
                    return true;
                }

                var exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
                if ((exStyle.ToInt64() & NativeMethods.WS_EX_TOOLWINDOW) != 0 && (exStyle.ToInt64() & NativeMethods.WS_EX_APPWINDOW) == 0)
                {
                    return true;
                }

                if (NativeMethods.IsCloaked(hwnd))
                {
                    return true;
                }

                var titleLength = NativeMethods.GetWindowTextLength(hwnd);
                if (titleLength <= 0)
                {
                    return true;
                }

                var titleBuilder = new StringBuilder(titleLength + 2);
                NativeMethods.GetWindowText(hwnd, titleBuilder, titleBuilder.Capacity);
                var title = titleBuilder.ToString().Trim();
                if (title.Length == 0)
                {
                    return true;
                }

                NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
                if (pid == 0 || pid == (uint)ownProcessId)
                {
                    return true;
                }

                var hasOwner = NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER) != 0;
                var classBuilder = new StringBuilder(256);
                NativeMethods.GetClassName(hwnd, classBuilder, classBuilder.Capacity);

                NativeMethods.TryGetExtendedFrameBounds(hwnd, out var rect);
                var (exe, name) = inspector.Get((int)pid);

                windows.Add(new WindowInfo
                {
                    Handle = hwnd,
                    ProcessId = (int)pid,
                    Title = title,
                    ClassName = classBuilder.ToString(),
                    ExecutablePath = exe,
                    ProcessName = name,
                    IsVisible = true,
                    IsCloaked = false,
                    IsToolWindow = (exStyle.ToInt64() & NativeMethods.WS_EX_TOOLWINDOW) != 0,
                    HasOwner = hasOwner,
                    IsMinimized = NativeMethods.IsIconic(hwnd),
                    IsActive = hwnd == foreground,
                    Bounds = rect.ToPixelRect(),
                });

                return true;
            },
            nint.Zero);

        return windows;
    }
}
