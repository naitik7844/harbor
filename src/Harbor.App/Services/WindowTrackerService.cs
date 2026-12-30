using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using Harbor.App.Interop;
using Harbor.Core;

namespace Harbor.App.Services;

/// <summary>Polls top-level windows, groups them per app and drives activation logic.</summary>
public sealed class WindowTrackerService
{
    private const int SW_MINIMIZE = 6;

    private static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow",
        "ApplicationManager_DesktopShellWindow",
        "MultitaskingViewFrame",
    };

    private readonly int _ownProcessId = Environment.ProcessId;
    private readonly ProcessInspector _inspector = new();
    private readonly DispatcherTimer _pollTimer;
    private readonly DispatcherTimer _refreshTimer;
    private readonly Dictionary<string, nint> _lastActive = new(StringComparer.OrdinalIgnoreCase);
    private string _signature = "";

    public WindowTrackerService()
    {
        _pollTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(750),
        };
        _pollTimer.Tick += (_, _) => Refresh();

        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(160),
        };
        _refreshTimer.Tick += (_, _) =>
        {
            _refreshTimer.Stop();
            Refresh();
        };
    }

    public IReadOnlyList<AppWindowGroup> Groups { get; private set; } = [];
    public bool IsFullscreen { get; private set; }
    public bool HideOnFullscreen { get; set; } = true;
    public event Action? Changed;

    /// <summary>The foreground window among the tracked groups, or null when none is active.</summary>
    public WindowInfo? ActiveWindow
        => Groups.Select(g => g.ActiveWindow).FirstOrDefault(w => w is not null);

    public void Start()
    {
        Refresh();
        _pollTimer.Start();
    }

    public void Stop()
    {
        _pollTimer.Stop();
        _refreshTimer.Stop();
    }

    public void Refresh()
    {
        ReclaimForegroundIfStranded();

        var windows = WindowEnumerator.Enumerate(_ownProcessId, _inspector);
        var groups = WindowFilter.Group(windows, _ownProcessId);

        foreach (var group in groups)
        {
            if (group.ActiveWindow is { } active)
            {
                _lastActive[group.Key] = active.Handle;
            }
        }

        foreach (var stale in _lastActive.Keys.Where(k => groups.All(g => !g.Key.Equals(k, StringComparison.OrdinalIgnoreCase))).ToList())
        {
            _lastActive.Remove(stale);
        }

        var fullscreen = HideOnFullscreen && DetectFullscreen();
        var signature = BuildSignature(groups, fullscreen);
        Groups = groups;
        IsFullscreen = fullscreen;

        if (!signature.Equals(_signature, StringComparison.Ordinal))
        {
            _signature = signature;
            Changed?.Invoke();
        }
    }

    public nint GetTargetHandle(AppWindowGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);

        if (group.ActiveWindow is { } active)
        {
            return active.Handle;
        }

        if (_lastActive.TryGetValue(group.Key, out var last) && group.Windows.Any(w => w.Handle == last))
        {
            return last;
        }

        return group.Windows.Count > 0 ? group.Windows[0].Handle : nint.Zero;
    }

    /// <summary>
    /// macOS-like click: bring the app forward, minimise it if it is already active with one
    /// window, or cycle to the next window when it has several.
    /// </summary>
    public void ActivateOrToggle(AppWindowGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (group.Windows.Count == 0)
        {
            return;
        }

        var active = group.ActiveWindow;
        if (active is not null)
        {
            if (group.Windows.Count == 1)
            {
                NativeMethods.ShowWindow(active.Handle, SW_MINIMIZE);
            }
            else
            {
                var index = 0;
                for (var i = 0; i < group.Windows.Count; i++)
                {
                    if (group.Windows[i].Handle == active.Handle)
                    {
                        index = i;
                        break;
                    }
                }

                var next = group.Windows[(index + 1) % group.Windows.Count];
                ActivateWindow(next.Handle);
            }
        }
        else
        {
            ActivateWindow(GetTargetHandle(group));
        }

        RefreshSoon();
    }

    public void ActivateWindow(nint hwnd)
    {
        if (hwnd == nint.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return;
        }

        if (NativeMethods.IsIconic(hwnd))
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
        }
        else
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOW);
        }

        var foreground = NativeMethods.GetForegroundWindow();
        var currentThread = NativeMethods.GetCurrentThreadId();
        var foregroundThread = foreground != nint.Zero
            ? NativeMethods.GetWindowThreadProcessId(foreground, out _)
            : 0;

        var attached = false;
        if (foregroundThread != 0 && foregroundThread != currentThread)
        {
            attached = NativeMethods.AttachThreadInput(currentThread, foregroundThread, true);
        }

        try
        {
            NativeMethods.BringWindowToTop(hwnd);
            NativeMethods.SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached)
            {
                NativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
            }
        }

        if (NativeMethods.GetForegroundWindow() != hwnd)
        {
            NativeMethods.SwitchToThisWindow(hwnd, true);
        }
    }

    public void MinimizeWindow(nint hwnd)
    {
        if (hwnd != nint.Zero && NativeMethods.IsWindow(hwnd))
        {
            NativeMethods.ShowWindow(hwnd, SW_MINIMIZE);
            RefreshSoon();
        }
    }

    public void ToggleMaximize(nint hwnd)
    {
        if (hwnd == nint.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return;
        }

        var command = NativeMethods.IsZoomed(hwnd) ? NativeMethods.SW_RESTORE : NativeMethods.SW_MAXIMIZE;
        NativeMethods.ShowWindow(hwnd, command);
        RefreshSoon();
    }

    public void CloseWindow(nint hwnd)
    {
        if (hwnd != nint.Zero && NativeMethods.IsWindow(hwnd))
        {
            NativeMethods.PostMessage(hwnd, NativeMethods.WM_CLOSE, nint.Zero, nint.Zero);
            RefreshSoon();
        }
    }

    /// <summary>Re-poll immediately and once more shortly after, to catch windows that are still changing state.</summary>
    public void RequestRefresh() => RefreshSoon();

    private void RefreshSoon()
    {
        Refresh();
        _refreshTimer.Stop();
        _refreshTimer.Start();
    }

    /// <summary>
    /// When the active app's window closes, the shell hands activation to the next window in
    /// z-order - which is Harbor's own topmost, no-activate dock or top bar. Hand activation on
    /// to the topmost real app window instead so the top bar does not go blank and keyboard
    /// focus is not stranded. Launchpad and open popup menus are foreground by design and are
    /// not matched here (only the dock and top bar titles are).
    /// </summary>
    private void ReclaimForegroundIfStranded()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == nint.Zero)
        {
            return;
        }

        NativeMethods.GetWindowThreadProcessId(foreground, out var pid);
        if (pid != (uint)_ownProcessId)
        {
            return;
        }

        var title = new StringBuilder(64);
        NativeMethods.GetWindowText(foreground, title, title.Capacity);
        var name = title.ToString();
        if (!name.Equals("Harbor Dock", StringComparison.Ordinal)
            && !name.Equals("Harbor Bar", StringComparison.Ordinal))
        {
            return;
        }

        var windows = WindowEnumerator.Enumerate(_ownProcessId, _inspector)
            .Where(w => w.IsVisible && WindowFilter.IsDockable(w, _ownProcessId))
            .ToList();
        var next = windows.FirstOrDefault(w => !w.IsMinimized) ?? windows.FirstOrDefault();
        if (next is not null)
        {
            ActivateWindow(next.Handle);
        }
    }

    private bool DetectFullscreen()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == nint.Zero || !NativeMethods.IsWindowVisible(foreground) || NativeMethods.IsIconic(foreground))
        {
            return false;
        }

        NativeMethods.GetWindowThreadProcessId(foreground, out var pid);
        if (pid == (uint)_ownProcessId)
        {
            return false;
        }

        var classBuilder = new StringBuilder(256);
        NativeMethods.GetClassName(foreground, classBuilder, classBuilder.Capacity);
        if (ShellClasses.Contains(classBuilder.ToString()))
        {
            return false;
        }

        if (!NativeMethods.GetWindowRect(foreground, out var rect))
        {
            return false;
        }

        var primary = NativeMethods.GetPrimaryMonitorBounds();
        return FullscreenDetector.CoversMonitor(rect.ToPixelRect(), primary.ToPixelRect());
    }

    private static string BuildSignature(IReadOnlyList<AppWindowGroup> groups, bool fullscreen)
    {
        var builder = new StringBuilder();
        builder.Append(fullscreen ? 'F' : 'n');
        foreach (var group in groups)
        {
            builder.Append('|').Append(group.Key).Append('=').Append(group.DisplayName);
            foreach (var window in group.Windows)
            {
                // Titles are part of the signature so the top bar follows document/tab changes
                // (for example a browser navigating or Notepad restoring a tab) on the same window.
                builder.Append(',').Append(window.Handle)
                    .Append(window.IsActive ? 'A' : 'a')
                    .Append(window.IsMinimized ? 'M' : 'm')
                    .Append('[').Append(window.Title).Append(']');
            }
        }

        return builder.ToString();
    }
}
