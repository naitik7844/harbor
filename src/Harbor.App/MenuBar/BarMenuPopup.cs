using System.Windows;
using System.Windows.Threading;
using Harbor.App.Services;

namespace Harbor.App.MenuBar;

/// <summary>
/// Dropdown menu controller: one reusable root popup plus transient submenu popups stacked to
/// the right. Hovering a row with children opens its submenu after a short dwell; hovering a
/// plain row closes deeper levels; clicking a command runs it and dismisses the menu.
/// </summary>
public sealed class BarMenuPopup : IDisposable
{
    private sealed class Level
    {
        public required BarPopup Popup { get; init; }
        public required MenuListView List { get; init; }
        public MenuRow? ParentRow { get; init; }
    }

    private readonly ThemeService _theme;
    private readonly List<Level> _levels = [];
    private readonly DispatcherTimer _hoverTimer;
    private MenuRow? _pendingRow;
    private int _pendingLevel = -1;
    private bool _disposed;

    public BarMenuPopup(ThemeService theme)
    {
        _theme = theme;
        _hoverTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(130),
        };
        _hoverTimer.Tick += (_, _) =>
        {
            _hoverTimer.Stop();
            var row = _pendingRow;
            var level = _pendingLevel;
            _pendingRow = null;
            _pendingLevel = -1;
            if (row is not null && level >= 0 && level < _levels.Count)
            {
                OpenChild(level, row);
            }
        };
        _theme.Changed += OnThemeChanged;
    }

    public event Action? Dismissed;

    public bool IsOpen => _levels.Count > 0 && _levels[0].Popup.IsOpen;

    public FrameworkElement? AnchorVisual => _levels.Count > 0 ? _levels[0].Popup.AnchorVisual : null;

    public void Open(IReadOnlyList<BarMenuItem> items, FrameworkElement anchor, PopupAlign align, double offsetX, double offsetY, double minWidth = 208, bool animate = true)
    {
        if (_disposed)
        {
            return;
        }

        _hoverTimer.Stop();
        _pendingRow = null;
        _pendingLevel = -1;

        if (_levels.Count > 0 && !_levels[0].Popup.IsOpen)
        {
            // The previous popup is fading out: drop it and start fresh, so its fade cannot hide
            // (or dismiss) the menu that is opening now.
            _levels[0].Popup.Dismissed -= OnRootDismissed;
            CloseLevelsFrom(0);
        }

        CloseLevelsFrom(1);

        if (_levels.Count == 0)
        {
            var popup = new BarPopup(_theme) { CloseOnDeactivate = true };
            popup.Dismissed += OnRootDismissed;
            _levels.Add(new Level { Popup = popup, List = CreateList(items, minWidth, 0) });
        }
        else
        {
            var top = _levels[0];
            var list = CreateList(items, minWidth, 0);
            var old = top.List;
            _levels[0] = new Level { Popup = top.Popup, List = list };
            old.SetSubmenuRow(null);
        }

        var root = _levels[0];
        root.Popup.SetContent(root.List, 10);
        root.Popup.ShowFor(anchor, align, offsetX, offsetY, animate);
    }

    public void Dismiss()
    {
        _hoverTimer.Stop();
        _pendingRow = null;
        _pendingLevel = -1;
        if (_levels.Count == 0)
        {
            return;
        }

        CloseLevelsFrom(1);
        _levels[0].Popup.Dismiss();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _hoverTimer.Stop();
        _theme.Changed -= OnThemeChanged;
        if (_levels.Count > 0)
        {
            _levels[0].Popup.Dismissed -= OnRootDismissed;
        }

        CloseLevelsFrom(0);
        GC.SuppressFinalize(this);
    }

    private MenuListView CreateList(IReadOnlyList<BarMenuItem> items, double minWidth, int level)
    {
        var list = new MenuListView(_theme, items, minWidth);
        list.RowHovered += row => OnRowHovered(level, row);
        list.RowClicked += row => OnRowClicked(level, row);
        return list;
    }

    private void OnRootDismissed()
    {
        CloseLevelsFrom(1);
        Dismissed?.Invoke();

        // The root popup has finished fading out: release its layered window now instead of
        // keeping a hidden one around until the next Open.
        CloseLevelsFrom(0);
    }

    private void OnThemeChanged()
    {
        if (_disposed)
        {
            return;
        }

        foreach (var level in _levels)
        {
            level.List.ApplyTheme();
        }
    }

    private void OnRowHovered(int level, MenuRow row)
    {
        if (level < 0 || level >= _levels.Count || row.Item.IsDisabled)
        {
            return;
        }

        if (row.Item.HasSubmenu)
        {
            _hoverTimer.Stop();
            if (level + 1 < _levels.Count && ReferenceEquals(_levels[level + 1].ParentRow, row))
            {
                return;
            }

            _pendingRow = row;
            _pendingLevel = level;
            _hoverTimer.Start();
        }
        else
        {
            _hoverTimer.Stop();
            _pendingRow = null;
            _pendingLevel = -1;
            if (level + 1 < _levels.Count)
            {
                CloseLevelsFrom(level + 1);
            }
        }
    }

    private void OnRowClicked(int level, MenuRow row)
    {
        if (level < 0 || level >= _levels.Count || row.Item.IsDisabled)
        {
            return;
        }

        if (row.Item.HasSubmenu)
        {
            _hoverTimer.Stop();
            _pendingRow = null;
            _pendingLevel = -1;
            OpenChild(level, row);
            return;
        }

        var action = row.Item.Invoke;
        Dismiss();
        if (action is not null)
        {
            // Run after the click handler returns so dialogs open on a clean stack.
            Dispatcher.CurrentDispatcher.BeginInvoke(action, DispatcherPriority.Input);
        }
    }

    private void OpenChild(int level, MenuRow row)
    {
        if (_disposed || level < 0 || level >= _levels.Count || row.Item.Children.Count == 0)
        {
            return;
        }

        if (level + 1 < _levels.Count && ReferenceEquals(_levels[level + 1].ParentRow, row))
        {
            return;
        }

        CloseLevelsFrom(level + 1);
        var popup = new BarPopup(_theme) { CloseOnDeactivate = false };
        var list = CreateList(row.Item.Children, 185, level + 1);
        popup.SetContent(list, 10);
        var child = new Level { Popup = popup, List = list, ParentRow = row };
        _levels.Add(child);
        popup.Dismissed += () => OnChildDismissed(child);
        RefreshSubmenuHighlights();
        popup.ShowBeside(row, overlap: 4, topInset: 5);
    }

    private void OnChildDismissed(Level child)
    {
        if (_disposed)
        {
            return;
        }

        var index = _levels.IndexOf(child);
        if (index <= 0)
        {
            return;
        }

        CloseLevelsFrom(index);
    }

    private void CloseLevelsFrom(int start)
    {
        if (start < 0)
        {
            start = 0;
        }

        for (var i = _levels.Count - 1; i >= start; i--)
        {
            var level = _levels[i];
            _levels.RemoveAt(i);
            if (i == 0)
            {
                level.Popup.Dismissed -= OnRootDismissed;
            }

            level.Popup.Dispose();
        }

        RefreshSubmenuHighlights();
    }

    private void RefreshSubmenuHighlights()
    {
        for (var i = 0; i < _levels.Count; i++)
        {
            var nextRow = i + 1 < _levels.Count ? _levels[i + 1].ParentRow : null;
            _levels[i].List.SetSubmenuRow(nextRow);
        }
    }
}
