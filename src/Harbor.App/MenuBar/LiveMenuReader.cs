using System.Runtime.InteropServices;
using System.Text;
using Harbor.App.Interop;

namespace Harbor.App.MenuBar;

/// <summary>
/// Reads a classic Win32 menu bar (HMENU) and turns it into Harbor's menu model, so apps like
/// Registry Editor get their real File / Edit / View / ... menus with live checked and disabled
/// states. Commands are invoked by posting WM_COMMAND to the app window, which is exactly what
/// the app's own menu does.
/// </summary>
internal static class LiveMenuReader
{
    private const int MaxMenus = 24;
    private const int MaxDepth = 5;
    private const int MaxItemsPerLevel = 80;
    private const int TextCapacity = 512;

    public static IReadOnlyList<BarMenu>? TryRead(nint hwnd)
    {
        if (hwnd == nint.Zero)
        {
            return null;
        }

        try
        {
            var menu = MenuNative.GetMenu(hwnd);
            if (menu == nint.Zero)
            {
                return null;
            }

            var count = MenuNative.GetMenuItemCount(menu);
            if (count <= 0 || count > MaxMenus)
            {
                return null;
            }

            var visited = new HashSet<nint>();
            var result = new List<BarMenu>();
            for (var i = 0; i < count && result.Count < MaxMenus; i++)
            {
                var label = Split(MenuNative.GetMenuString(menu, i));
                if (label.Title.Length == 0)
                {
                    continue;
                }

                var sub = MenuNative.GetSubMenu(menu, i);
                if (sub == nint.Zero || !visited.Add(sub))
                {
                    continue;
                }

                var items = ReadItems(sub, hwnd, 1, visited);
                TrimSeparators(items);
                if (items.Count == 0)
                {
                    continue;
                }

                result.Add(new BarMenu
                {
                    Id = "live-" + i,
                    Title = label.Title,
                    Items = items,
                    IsLive = true,
                });
            }

            return result.Count > 0 ? result : null;
        }
        catch (Exception)
        {
            // A malformed or vanishing menu must never take the bar down; curated menus take over.
            return null;
        }
    }

    /// <summary>Strip accelerators ("&amp;File" → "File"), split off "\tCtrl+T" and tidy ellipses.</summary>
    public static (string Title, string Shortcut) Split(string raw)
    {
        var title = raw ?? "";
        var shortcut = "";
        var tab = title.LastIndexOf('\t');
        if (tab >= 0)
        {
            shortcut = title[(tab + 1)..].Trim();
            title = title[..tab];
        }

        var builder = new StringBuilder(title.Length);
        for (var i = 0; i < title.Length; i++)
        {
            var c = title[i];
            if (c == '&')
            {
                if (i + 1 < title.Length && title[i + 1] == '&')
                {
                    builder.Append('&');
                    i++;
                }

                continue;
            }

            builder.Append(c);
        }

        var clean = builder.ToString().Trim().Replace("...", "…");
        return (clean, shortcut);
    }

    private static List<BarMenuItem> ReadItems(nint menu, nint hwnd, int depth, HashSet<nint> visited)
    {
        var items = new List<BarMenuItem>();
        if (depth > MaxDepth)
        {
            return items;
        }

        var count = MenuNative.GetMenuItemCount(menu);
        if (count <= 0)
        {
            return items;
        }

        count = Math.Min(count, MaxItemsPerLevel);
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

                var label = Split(raw);
                if ((info.fType & MenuNative.MFT_OWNERDRAW) != 0 && label.Title.Length == 0)
                {
                    // Owner-drawn rows without text (colour pickers, galleries) cannot be shown faithfully.
                    continue;
                }

                var grayed = (info.fState & MenuNative.MFS_GRAYED) != 0;
                var sub = info.hSubMenu;
                if (sub != nint.Zero && depth < MaxDepth)
                {
                    if (label.Title.Length == 0 || !visited.Add(sub))
                    {
                        continue;
                    }

                    var children = ReadItems(sub, hwnd, depth + 1, visited);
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
                var target = hwnd;
                var check = (info.fState & MenuNative.MFS_CHECKED) != 0;
                items.Add(BarMenuItem.Command(
                    label.Title,
                    () => MenuNative.PostCommand(target, id),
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
}
