using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Harbor.App.Services;

/// <summary>
/// Small notification-area icon. Uses WinForms' NotifyIcon for the shell integration and a WPF
/// ContextMenu so the tray menu matches the dock's dark styling.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly System.Windows.Forms.NotifyIcon _icon;
    private readonly Func<ContextMenu> _menuFactory;
    private readonly Action _onActivate;
    private ContextMenu? _openMenu;
    private bool _disposed;

    public TrayIconService(Func<ContextMenu> menuFactory, Action onActivate, string tooltip)
    {
        _menuFactory = menuFactory;
        _onActivate = onActivate;
        _icon = new System.Windows.Forms.NotifyIcon
        {
            Icon = LoadIcon(),
            Text = tooltip.Length > 63 ? tooltip[..63] : tooltip,
            Visible = true,
        };
        _icon.MouseUp += OnMouseUp;
    }

    private static System.Drawing.Icon LoadIcon()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(path))
            {
                var extracted = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (extracted is not null)
                {
                    return extracted;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Could not load the application icon for the tray", ex);
        }

        return System.Drawing.SystemIcons.Application;
    }

    private void OnMouseUp(object? sender, System.Windows.Forms.MouseEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (e.Button == System.Windows.Forms.MouseButtons.Left)
        {
            // A left click opens Launchpad. NotifyIcon's DoubleClick only fires when the shell sends
            // WM_LBUTTONDBLCLK, which the Windows 11 overflow flyout does not do; a double click
            // therefore arrives as two left clicks and still ends up in Launchpad once.
            _onActivate();
            return;
        }

        if (e.Button != System.Windows.Forms.MouseButtons.Right)
        {
            return;
        }

        try
        {
            if (_openMenu is { IsOpen: true })
            {
                _openMenu.IsOpen = false;
            }

            var menu = _menuFactory();
            _openMenu = menu;
            menu.Placement = PlacementMode.MousePoint;
            menu.IsOpen = true;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not open the tray menu", ex);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_openMenu is { IsOpen: true })
        {
            _openMenu.IsOpen = false;
        }

        _icon.MouseUp -= OnMouseUp;
        _icon.Visible = false;
        _icon.Dispose();
    }
}
