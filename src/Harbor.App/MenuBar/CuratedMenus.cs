using Harbor.Core;
using static Harbor.App.MenuBar.WindowCommands;

namespace Harbor.App.MenuBar;

/// <summary>
/// Curated menus for apps that draw their own title bar and expose no classic Win32 menu. Every
/// entry is a real command: verified keyboard shortcuts sent to the foreground app, or window
/// commands (minimize / zoom / close) applied to the app window itself.
/// </summary>
internal static class CuratedMenus
{
    public static IReadOnlyList<BarMenu> Build(AppMenuProfile profile, nint hwnd, string appName, Action showAboutHarbor)
    {
        return profile switch
        {
            AppMenuProfile.Chrome => Chromium("Chrome", hwnd),
            AppMenuProfile.Edge => Chromium("Microsoft Edge", hwnd),
            AppMenuProfile.Brave => Chromium("Brave", hwnd),
            AppMenuProfile.Vivaldi => Chromium("Vivaldi", hwnd),
            AppMenuProfile.Opera => Chromium("Opera", hwnd),
            AppMenuProfile.Explorer => Explorer(hwnd),
            AppMenuProfile.Notepad => Notepad(hwnd),
            _ => Generic(hwnd, showAboutHarbor),
        };
    }

    private static IReadOnlyList<BarMenu> Chromium(string brand, nint hwnd) =>
    [
        Menu("file", "File",
            Chord("New Tab", "Ctrl+T", "Ctrl+T"),
            Chord("New Window", "Ctrl+N", "Ctrl+N"),
            Chord("New Incognito Window", "Ctrl+Shift+N", "Ctrl+Shift+N"),
            BarMenuItem.Separator(),
            Chord("Close Tab", "Ctrl+W", "Ctrl+W"),
            CloseItem(hwnd),
            BarMenuItem.Separator(),
            Chord("Print…", "Ctrl+P", "Ctrl+P")),
        Menu("edit", "Edit",
            Chord("Undo", "Ctrl+Z", "Ctrl+Z"),
            Chord("Redo", "Ctrl+Y", "Ctrl+Y"),
            BarMenuItem.Separator(),
            Chord("Cut", "Ctrl+X", "Ctrl+X"),
            Chord("Copy", "Ctrl+C", "Ctrl+C"),
            Chord("Paste", "Ctrl+V", "Ctrl+V"),
            Chord("Select All", "Ctrl+A", "Ctrl+A"),
            BarMenuItem.Separator(),
            Chord("Find…", "Ctrl+F", "Ctrl+F"),
            Chord("Find Next", "Ctrl+G", "Ctrl+G"),
            Chord("Find Previous", "Ctrl+Shift+G", "Ctrl+Shift+G")),
        Menu("view", "View",
            Chord("Reload", "Ctrl+R", "Ctrl+R"),
            Chord("Force Reload", "Ctrl+Shift+R", "Ctrl+Shift+R"),
            BarMenuItem.Separator(),
            Chord("Zoom In", "Ctrl+=", "Ctrl+="),
            Chord("Zoom Out", "Ctrl+-", "Ctrl+-"),
            Chord("Reset Zoom", "Ctrl+0", "Ctrl+0"),
            BarMenuItem.Separator(),
            Chord("Full Screen", "F11", "F11"),
            Chord("Developer Tools", "F12", "F12")),
        Menu("history", "History",
            Chord("Back", "Alt+Left", "Alt+Left"),
            Chord("Forward", "Alt+Right", "Alt+Right"),
            BarMenuItem.Separator(),
            Chord("Show History", "Ctrl+H", "Ctrl+H"),
            Chord("Show Downloads", "Ctrl+J", "Ctrl+J")),
        Menu("bookmarks", "Bookmarks",
            Chord("Bookmark This Page", "Ctrl+D", "Ctrl+D"),
            Chord("Show Bookmarks Bar", "Ctrl+Shift+B", "Ctrl+Shift+B"),
            Chord("Bookmark Manager", "Ctrl+Shift+O", "Ctrl+Shift+O")),
        Menu("window", "Window",
            MinimizeItem(hwnd),
            ZoomItem(hwnd),
            BarMenuItem.Separator(),
            CloseItem(hwnd)),
        Menu("help", "Help",
            Chord($"{brand} Help", "F1", "F1")),
    ];

    private static IReadOnlyList<BarMenu> Explorer(nint hwnd) =>
    [
        Menu("file", "File",
            Chord("New Window", "Ctrl+N", "Ctrl+N"),
            Chord("New Tab", "Ctrl+T", "Ctrl+T"),
            BarMenuItem.Separator(),
            Chord("New Folder", "Ctrl+Shift+N", "Ctrl+Shift+N"),
            BarMenuItem.Separator(),
            CloseItem(hwnd)),
        Menu("edit", "Edit",
            Chord("Undo", "Ctrl+Z", "Ctrl+Z"),
            BarMenuItem.Separator(),
            Chord("Cut", "Ctrl+X", "Ctrl+X"),
            Chord("Copy", "Ctrl+C", "Ctrl+C"),
            Chord("Paste", "Ctrl+V", "Ctrl+V"),
            BarMenuItem.Separator(),
            Chord("Select All", "Ctrl+A", "Ctrl+A"),
            Chord("Rename", "F2", "F2")),
        Menu("view", "View",
            Chord("Refresh", "F5", "F5"),
            BarMenuItem.Separator(),
            Chord("Address Bar", "Ctrl+L", "Ctrl+L"),
            Chord("Search", "Ctrl+F", "Ctrl+F"),
            BarMenuItem.Separator(),
            Chord("Preview Pane", "Alt+P", "Alt+P"),
            Chord("Full Screen", "F11", "F11")),
        Menu("go", "Go",
            Chord("Back", "Alt+Left", "Alt+Left"),
            Chord("Forward", "Alt+Right", "Alt+Right"),
            Chord("Up", "Alt+Up", "Alt+Up")),
        Menu("window", "Window",
            MinimizeItem(hwnd),
            ZoomItem(hwnd),
            BarMenuItem.Separator(),
            CloseItem(hwnd)),
        Menu("help", "Help",
            AboutWindows()),
    ];

    private static IReadOnlyList<BarMenu> Notepad(nint hwnd) =>
    [
        Menu("file", "File",
            Chord("New Tab", "Ctrl+N", "Ctrl+N"),
            Chord("New Window", "Ctrl+Shift+N", "Ctrl+Shift+N"),
            BarMenuItem.Separator(),
            Chord("Open…", "Ctrl+O", "Ctrl+O"),
            Chord("Save", "Ctrl+S", "Ctrl+S"),
            Chord("Save As…", "Ctrl+Shift+S", "Ctrl+Shift+S"),
            BarMenuItem.Separator(),
            Chord("Print…", "Ctrl+P", "Ctrl+P"),
            Chord("Close Tab", "Ctrl+W", "Ctrl+W"),
            CloseItem(hwnd)),
        Menu("edit", "Edit",
            Chord("Undo", "Ctrl+Z", "Ctrl+Z"),
            Chord("Redo", "Ctrl+Y", "Ctrl+Y"),
            BarMenuItem.Separator(),
            Chord("Cut", "Ctrl+X", "Ctrl+X"),
            Chord("Copy", "Ctrl+C", "Ctrl+C"),
            Chord("Paste", "Ctrl+V", "Ctrl+V"),
            BarMenuItem.Separator(),
            Chord("Find…", "Ctrl+F", "Ctrl+F"),
            Chord("Find Next", "F3", "F3"),
            Chord("Replace…", "Ctrl+H", "Ctrl+H"),
            Chord("Select All", "Ctrl+A", "Ctrl+A"),
            BarMenuItem.Separator(),
            Chord("Time/Date", "F5", "F5")),
        Menu("view", "View",
            Chord("Zoom In", "Ctrl+=", "Ctrl+="),
            Chord("Zoom Out", "Ctrl+-", "Ctrl+-"),
            Chord("Restore Default Zoom", "Ctrl+0", "Ctrl+0"),
            BarMenuItem.Separator(),
            Chord("Full Screen", "F11", "F11")),
        Menu("window", "Window",
            MinimizeItem(hwnd),
            ZoomItem(hwnd),
            BarMenuItem.Separator(),
            CloseItem(hwnd)),
        Menu("help", "Help",
            AboutWindows()),
    ];

    // Apps with no classic menu and no verified shortcut profile only get commands Harbor can
    // really perform on their window plus Help. Guessed shortcuts (Ctrl+N/O/S, F11, zoom keys)
    // are deliberately absent: they would pretend to control an app whose bindings are unknown.
    private static IReadOnlyList<BarMenu> Generic(nint hwnd, Action showAboutHarbor) =>
    [
        Menu("window", "Window",
            MinimizeItem(hwnd),
            ZoomItem(hwnd),
            BarMenuItem.Separator(),
            CloseItem(hwnd)),
        Menu("help", "Help",
            BarMenuItem.Command("About Harbor", showAboutHarbor),
            AboutWindows()),
    ];

    private static BarMenu Menu(string id, string title, params BarMenuItem[] items)
        => new() { Id = id, Title = title, Items = items };
}
