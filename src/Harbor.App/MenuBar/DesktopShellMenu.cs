using System.Runtime.InteropServices;
using Harbor.App.Interop;
using Harbor.App.Services;

namespace Harbor.App.MenuBar;

/// <summary>
/// Reads the real desktop background context menu (View, Sort by, Refresh, Paste, New, shell
/// extensions, Display settings, Personalize) from the desktop's IShellView and turns it into
/// Harbor's menu model. Commands are invoked through the same IContextMenu instance that built
/// the menu, so each entry does exactly what the desktop's own context menu does. If the shell
/// cannot provide the menu the caller shows a minimal fallback built from real commands instead.
/// </summary>
internal sealed class DesktopShellMenu : IDisposable
{
    public const string MenuId = "__desktop__";

    private const uint IdCmdFirst = 1;
    private const uint IdCmdLast = 0x7FFF;
    private const int MaxDepth = 4;
    private const int MaxItemsPerLevel = 80;
    private const int TextCapacity = 512;
    private const int SwShowNormal = 1;

    private readonly nint _owner;
    private IShellFolder? _folder;
    private IShellView? _view;
    private IContextMenu? _contextMenu;
    private IContextMenu2? _contextMenu2;
    private bool _disposed;

    private DesktopShellMenu(nint owner)
    {
        _owner = owner;
    }

    /// <summary>
    /// Connects to the desktop folder's background context menu. Returns null when Explorer's
    /// desktop view or its context menu is not available (for example during shell restart).
    /// </summary>
    public static DesktopShellMenu? TryCreate()
    {
        // First choice: the desktop IShellView Explorer is really showing. Its menu reflects the
        // live view state (current icon size, sort field, grid alignment, ...) and lists the same
        // shell and app verbs as right-clicking the desktop.
        var live = TryCreateFromLiveView();
        if (live is not null)
        {
            return live;
        }

        // Fallback: a detached view of the desktop folder created only to obtain its background
        // menu. It still produces the real folder commands (View, Refresh, Paste, New, ...) but
        // cannot see the desktop's live sort/group state.
        return TryCreateFromDetachedView();
    }

    private static DesktopShellMenu? TryCreateFromLiveView()
    {
        DesktopShellMenu? menu = null;
        try
        {
            if (!ShellMenuNative.TryGetDesktopShellView(out var view) || view is null)
            {
                return null;
            }

            var owner = ShellMenuNative.GetDesktopViewWindow();
            if (view.GetWindow(out var viewWindow) >= 0 && viewWindow != nint.Zero)
            {
                owner = viewWindow;
            }

            menu = new DesktopShellMenu(owner) { _view = view };
            var menuIid = typeof(IContextMenu).GUID;
            if (view.GetItemObject(ShellMenuNative.SVGIO_BACKGROUND, ref menuIid, out var contextObject) < 0
                || contextObject is not IContextMenu contextMenu)
            {
                menu.Dispose();
                return null;
            }

            menu._contextMenu = contextMenu;
            menu._contextMenu2 = contextMenu as IContextMenu2;
            return menu;
        }
        catch (Exception ex)
        {
            Log.Warn("The live desktop view could not be used for the desktop menu", ex);
            menu?.Dispose();
            return null;
        }
    }

    private static DesktopShellMenu? TryCreateFromDetachedView()
    {
        DesktopShellMenu? menu = null;
        try
        {
            var owner = ShellMenuNative.GetDesktopViewWindow();
            if (owner == nint.Zero)
            {
                return null;
            }

            if (ShellMenuNative.GetDesktopFolder(out var folder) < 0 || folder is null)
            {
                return null;
            }

            menu = new DesktopShellMenu(owner) { _folder = folder };

            var viewIid = typeof(IShellView).GUID;
            if (folder.CreateViewObject(owner, ref viewIid, out var viewObject) < 0 || viewObject is not IShellView view)
            {
                menu.Dispose();
                return null;
            }

            menu._view = view;

            var menuIid = typeof(IContextMenu).GUID;
            if (view.GetItemObject(ShellMenuNative.SVGIO_BACKGROUND, ref menuIid, out var contextObject) < 0
                || contextObject is not IContextMenu contextMenu)
            {
                menu.Dispose();
                return null;
            }

            menu._contextMenu = contextMenu;
            menu._contextMenu2 = contextMenu as IContextMenu2;
            return menu;
        }
        catch (Exception ex)
        {
            Log.Warn("The desktop shell menu could not be created", ex);
            menu?.Dispose();
            return null;
        }
    }

    /// <summary>
    /// Reads a fresh copy of the desktop menu (checkmarks and enabled states change as the user
    /// switches views or the clipboard changes). Returns an empty list when the shell refuses.
    /// </summary>
    public IReadOnlyList<BarMenuItem> BuildItems()
    {
        if (_disposed || _contextMenu is null)
        {
            return [];
        }

        var hmenu = ShellMenuNative.CreatePopupMenu();
        if (hmenu == nint.Zero)
        {
            return [];
        }

        try
        {
            var hr = _contextMenu.QueryContextMenu(hmenu, 0, IdCmdFirst, IdCmdLast, 0);
            if (hr < 0)
            {
                Log.Warn($"The desktop shell menu could not be built (0x{hr:X8}).");
                return [];
            }

            // Dynamic submenus (New, Send to, ...) are only filled in when the menu receives
            // WM_INITMENUPOPUP. With no native menu loop of our own, hand each submenu the same
            // message the menu manager would have sent when it opens.
            InitSubmenus(hmenu, 0);

            var items = ReadItems(hmenu, 0);
            TrimSeparators(items);
            return items;
        }
        catch (Exception ex)
        {
            Log.Warn("The desktop shell menu could not be read", ex);
            return [];
        }
        finally
        {
            ShellMenuNative.DestroyMenu(hmenu);
        }
    }

    /// <summary>Refreshes the desktop view (the same call as the shell menu's own Refresh).</summary>
    public bool Refresh()
    {
        if (_disposed || _view is null)
        {
            return false;
        }

        try
        {
            return _view.Refresh() >= 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _contextMenu2 = null;
        Release(_contextMenu);
        _contextMenu = null;
        Release(_view);
        _view = null;
        Release(_folder);
        _folder = null;
    }

    private void InitSubmenus(nint menu, int depth)
    {
        if (_contextMenu2 is null || depth >= MaxDepth)
        {
            return;
        }

        var count = Math.Min(MenuNative.GetMenuItemCount(menu), MaxItemsPerLevel);
        for (var i = 0; i < count; i++)
        {
            var sub = MenuNative.GetSubMenu(menu, i);
            if (sub == nint.Zero)
            {
                continue;
            }

            try
            {
                _contextMenu2.HandleMenuMsg(ShellMenuNative.WM_INITMENUPOPUP, sub, (nint)i);
            }
            catch (Exception)
            {
            }

            InitSubmenus(sub, depth + 1);
        }
    }

    private List<BarMenuItem> ReadItems(nint menu, int depth)
    {
        var items = new List<BarMenuItem>();
        if (depth > MaxDepth)
        {
            return items;
        }

        var count = Math.Min(MenuNative.GetMenuItemCount(menu), MaxItemsPerLevel);
        if (count <= 0)
        {
            return items;
        }

        var buffer = Marshal.AllocHGlobal(TextCapacity * 2);
        try
        {
            for (var i = 0; i < count; i++)
            {
                var info = new MENUITEMINFOW
                {
                    cbSize = Marshal.SizeOf<MENUITEMINFOW>(),
                    fMask = MenuNative.MIIM_FTYPE | MenuNative.MIIM_STATE | MenuNative.MIIM_ID
                        | MenuNative.MIIM_SUBMENU | MenuNative.MIIM_STRING,
                    cch = TextCapacity,
                    dwTypeData = buffer,
                };
                Marshal.WriteInt16(buffer, 0);
                if (!MenuNative.GetMenuItemInfoW(menu, (uint)i, true, ref info))
                {
                    continue;
                }

                var raw = Marshal.PtrToStringUni(buffer) ?? "";
                if ((info.fType & MenuNative.MFT_SEPARATOR) != 0)
                {
                    if (items.Count > 0 && !items[^1].IsSeparator)
                    {
                        items.Add(BarMenuItem.Separator());
                    }

                    continue;
                }

                var label = LiveMenuReader.Split(raw);
                if ((info.fType & MenuNative.MFT_OWNERDRAW) != 0 && label.Title.Length == 0)
                {
                    // Owner-drawn rows without text cannot be represented in a text menu.
                    continue;
                }

                var grayed = (info.fState & MenuNative.MFS_GRAYED) != 0;
                var sub = info.hSubMenu;
                if (sub != nint.Zero && depth < MaxDepth)
                {
                    if (label.Title.Length == 0)
                    {
                        continue;
                    }

                    var children = ReadItems(sub, depth + 1);
                    TrimSeparators(children);
                    if (children.Count == 0)
                    {
                        continue;
                    }

                    items.Add(BarMenuItem.Submenu(label.Title, children, grayed));
                    continue;
                }

                if (label.Title.Length == 0 || info.wID == 0)
                {
                    continue;
                }

                var id = info.wID;
                var check = (info.fState & MenuNative.MFS_CHECKED) != 0;
                items.Add(BarMenuItem.Command(
                    label.Title,
                    () => Invoke(id),
                    label.Shortcut,
                    check,
                    grayed));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return items;
    }

    private void Invoke(uint id)
    {
        if (_disposed || _contextMenu is null || id < IdCmdFirst)
        {
            return;
        }

        var offset = id - IdCmdFirst;
        if (offset > 0xFFFF)
        {
            return;
        }

        var info = new CMINVOKECOMMANDINFOEX
        {
            cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(),
            hwnd = _owner,
            lpVerb = (nint)offset,
            nShow = SwShowNormal,
        };
        if (NativeMethods.GetCursorPos(out var cursor))
        {
            info.ptInvoke = cursor;
        }

        var buffer = Marshal.AllocHGlobal(info.cbSize);
        try
        {
            Marshal.StructureToPtr(info, buffer, false);
            var hr = _contextMenu.InvokeCommand(buffer);
            if (hr < 0)
            {
                Log.Warn($"The desktop menu command {id} failed (0x{hr:X8}).");
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"The desktop menu command {id} failed", ex);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static void TrimSeparators(List<BarMenuItem> items)
    {
        while (items.Count > 0 && items[0].IsSeparator)
        {
            items.RemoveAt(0);
        }

        while (items.Count > 0 && items[^1].IsSeparator)
        {
            items.RemoveAt(items.Count - 1);
        }
    }

    private static void Release(object? comObject)
    {
        if (comObject is null)
        {
            return;
        }

        try
        {
            if (Marshal.IsComObject(comObject))
            {
                Marshal.FinalReleaseComObject(comObject);
            }
        }
        catch (Exception)
        {
        }
    }

    /// <summary>Real desktop refresh that does not depend on an existing menu instance.</summary>
    public static bool TryRefreshDesktop()
    {
        try
        {
            if (ShellMenuNative.TryGetDesktopShellView(out var liveView) && liveView is not null)
            {
                try
                {
                    if (liveView.Refresh() >= 0)
                    {
                        return true;
                    }
                }
                finally
                {
                    Release(liveView);
                }
            }

            var owner = ShellMenuNative.GetDesktopViewWindow();
            if (owner == nint.Zero || ShellMenuNative.GetDesktopFolder(out var folder) < 0 || folder is null)
            {
                return false;
            }

            try
            {
                var iid = typeof(IShellView).GUID;
                if (folder.CreateViewObject(owner, ref iid, out var viewObject) < 0 || viewObject is not IShellView view)
                {
                    return false;
                }

                try
                {
                    return view.Refresh() >= 0;
                }
                finally
                {
                    Release(view);
                }
            }
            finally
            {
                Release(folder);
            }
        }
        catch (Exception)
        {
            return false;
        }
    }
}
