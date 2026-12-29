# Harbor

A personal, open-source macOS-style shell for Windows 11 - a translucent menu bar with app menus and Control Center, a magnifying dock, and a Launchpad app grid - built as a native WPF app (.NET 9) that runs alongside the Windows taskbar. No admin rights, no DLL injection, no Explorer patching, no network access.

> Harbor is an independent project. It is not affiliated with, endorsed by, or sponsored by Apple.

## Status

**Version 0.3.0** - the macOS-style menu bar is complete: logo menu, live/curated app menus, Control Center and the Wi-Fi, Bluetooth, Sound and Battery panels, and an optional traffic-light overlay on the foreground window.

| Phase | Scope | Status |
| --- | --- | --- |
| 1 | Solution layout, core layout/filter logic, Dock window alongside the native taskbar, pinned + running apps, settings persistence | Done |
| 2 | Install/uninstall scripts, Start with Windows, tray icon, second-launch handoff, Launchpad (search, paged grid, keyboard navigation) | Done |
| 3 | Menu bar shell (30 DIP acrylic bar, light/dark themes, Inter typography), popup engine, logo menu and dynamic app menus (live Win32 menus + curated profiles) | Done |
| 4 | Control Center, Wi-Fi, Bluetooth, Sound and Battery panels with live bar indicators | Done |
| 5 | Window traffic lights overlay with tray toggle, tests, README, Release packaging | Done |
| Later (opt-in) | Settings UI, CPU / memory and media tiles, tray icon forwarding, hiding the native taskbar | Planned |

Everything targets the primary monitor. The Windows taskbar stays visible and untouched, and the Windows key is never hooked.

## Requirements

- Windows 11 (x64)
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) to build; the .NET 9 Desktop Runtime to run a published build
- Wi-Fi, Bluetooth and brightness controls use the standard Windows APIs, so they work with the hardware Windows itself supports (see Known limitations)

## Install (per user, no admin)

From a PowerShell window at the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\install.ps1
```

The script:

1. Publishes a Release single-file `win-x64` build (framework-dependent) to `artifacts\publish\win-x64`.
2. Stops any running `Harbor.exe` and copies the executable to `%LOCALAPPDATA%\Harbor\Harbor.exe`.
3. Registers `"<install path>\Harbor.exe"` under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Harbor` so Harbor starts at sign-in.
4. Adds a Start menu shortcut (`%APPDATA%\Microsoft\Windows\Start Menu\Programs\Harbor.lnk`).
5. Starts the installed copy.

Switches: `-SkipPublish` (reuse the last publish output), `-NoStartMenu`, `-NoLaunch`.

To remove it:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\uninstall.ps1
```

Uninstall stops Harbor, deletes the `Run` value and the Start menu shortcut, and removes `%LOCALAPPDATA%\Harbor`. Settings and the log in `%APPDATA%\Harbor` are kept unless you pass `-RemoveSettings`; pass `-KeepFiles` to leave the executable in place.

To update later, run `install.ps1` again.

## Build, run, test

```powershell
# from the repository root
dotnet test
dotnet run --project src\Harbor.App
```

Manual single-file publish:

```powershell
dotnet publish src\Harbor.App\Harbor.App.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
```

## Using Harbor

### Menu bar

A 30 DIP tall translucent bar spans the full width of the primary monitor at the top of the work area - directly beneath the native taskbar when the taskbar is docked at the top, or at the top edge of the screen otherwise. It has a real backdrop blur (acrylic) behind a subtle glass tint and a 1 DIP hairline, Inter typography (embedded, SIL OFL), and follows the Windows light/dark app theme live. Like the dock, the bar is a no-activate tool window: clicking it never pulls focus away from the app you are using.

**Left cluster - `[ logo ] [ active app name ] [ app menus ]`**

- **Logo menu.** The Apple silhouette (drawn as vector shapes in XAML) opens the Harbor menu:
  - **About This PC** - a themed dialog showing Harbor's version next to the real Windows edition, version and build.
  - **Launchpad** - opens Launchpad.
  - **System Settings…** - opens Windows Settings in front of other windows.
  - **Force Quit…** - opens Task Manager (brought to the front).
  - **Sleep**, **Restart…**, **Shut Down…**, **Lock Screen** (`Win+L`), **Sign Out…** - real session and power actions. Restart, Shut Down and Sign Out ask for confirmation first; the confirm dialog's default button is Cancel, `Esc` cancels and `Enter` confirms.
- **Active app name.** The foreground app's name only (`Google Chrome`, `File Explorer`, `Notepad`) - not the window or tab title. It reads `Desktop` when no app window is focused and `Launchpad` while Launchpad is open. Names come from the same Start-menu catalogue the dock uses, falling back to the executable's friendly name, then the window title.
- **Dynamic app menus** follow the active app and change when you switch apps:
  - **Classic Win32 apps** (any window that owns a real `HMENU`, e.g. older Win32 programs, MMC consoles, Control Panel applets) get their *live* menus: titles, items, submenus, separators, shortcuts, checkmarks, radio dots and disabled states are read from the window's own menu. The menu is re-read each time you open it, so checkmarks and enabled states are current, and picking an item sends the window its own command ID.
  - **Apps that draw their own title bar** keep no `HMENU`, so Harbor maps them to curated menus built only from real commands - verified keyboard shortcuts sent to the foreground app, plus window commands applied to the active window itself:
    - *Chrome / Chromium, Edge, Brave, Vivaldi, Opera*: **File** (new tab/window/incognito, close tab, close window, print), **Edit** (undo/redo, cut/copy/paste, select all, find, find next/previous), **View** (reload, force reload, zoom in/out/reset, full screen, developer tools), **History** (back, forward, show history, downloads), **Bookmarks** (bookmark page, bookmarks bar, bookmark manager), **Window** (minimize, zoom, close), **Help** (browser help).
    - *File Explorer*: **File** (new window/tab/folder, close), **Edit** (undo, cut/copy/paste, select all, rename), **View** (refresh, address bar, search, preview pane, full screen), **Go** (back, forward, up), **Window** (minimize, zoom, close), **Help** (About Windows).
    - *Notepad*: **File** (new tab/window, open, save, save as, print, close tab, close), **Edit** (undo/redo, cut/copy/paste, find, find next, replace, select all, time/date), **View** (zoom in/out, restore default zoom, full screen), **Window** (minimize, zoom, close), **Help** (About Windows).
    - *Everything else*: a generic **File / Edit / View / Window / Help** set of the same kind of real shortcut commands, with **About Harbor** and **About Windows** under Help.
- **Behaviour.** Clicking a title opens its menu; clicking the open title again closes it. While a menu is open, hovering another title switches to that menu immediately. `Esc`, a click outside, or switching to another app dismisses it. Popups are rounded, shadowed acrylic cards that fade and slide in, anchored under their title.

**Right cluster - `[ ENG IN ] [ Control Center ] [ Wi-Fi ] [ Bluetooth ] [ Volume ] [ Battery % ] [ date time ]`**

- **Input language** (`ENG IN`) shows the foreground app's keyboard layout in the tray's three-letter style, follows the focused control, and switches to the next installed layout when clicked.
- **Control Center** opens the Control Center panel.
- **Wi-Fi** opens the Wi-Fi panel. The glyph is slashed when Wi-Fi is off or when there is no connection, and dimmed while the Wi-Fi radio is off.
- **Bluetooth** opens the Bluetooth panel. The glyph is slashed and dimmed while the Bluetooth radio is off.
- **Volume** opens the Sound panel; scrolling the mouse wheel over it steps the volume up or down. The glyph reflects mute and the low / medium / high level.
- **Battery** shows the battery glyph, fill level and percentage (`46%`), with a charging bolt while plugged in and a warning colour when low. Clicking it opens the Battery panel. Hidden on machines without a battery.
- **Clock and date** update on each minute boundary: `HH:mm` followed by `ddd d MMM` (for example `14:09 Tue 29 Dec` - displayed as `Tue 29 Dec 14:09`).

The icons refresh every second while a panel refreshes its own data every few seconds, without taking focus. Only one surface is open at a time: opening a menu closes an open panel and vice versa.

### Control Center and system panels

The right-hand panels appear in one shared acrylic popup that re-anchors and re-fits itself when you switch between them (from the bar icons, or from the tiles and rows inside Control Center). They restore fresh system state each time they open, and dismiss on `Esc`, an outside click, or when the foreground changes.

- **Control Center**
  - *Wi-Fi row* - toggle switch and the current state: the connected network's name, `Off`, `Ethernet` or `Not connected`. Clicking the row opens the Wi-Fi panel.
  - *Bluetooth row* - toggle switch and the state: the name of the connected device when there is one, otherwise `On`, `Off` or `Not connected`. Clicking the row opens the Bluetooth panel.
  - *Battery tile* - percentage with `Charging` / `Plugged in` / `On battery`; click to open the Battery panel.
  - *Appearance tile* - `Dark` or `Light` with a switch. Toggling it flips Windows' own app and system light/dark theme (`AppsUseLightTheme` / `SystemUsesLightTheme`), broadcasts the change so open apps follow, and re-themes the bar and the open panel. The bar's default is whatever Windows is set to.
  - *Display brightness slider* - reads and sets the brightness of the primary display through WMI (`WmiMonitorBrightness` / `WmiSetBrightness`), with live percentage. Shown as unavailable on displays that do not expose it (most external monitors).
  - *Sound slider* - master volume of the default playback device, 0-100%.
- **Wi-Fi** - a radio toggle, the connected network (or `Not connected` / Ethernet note), and the list of available networks with signal bars, a lock glyph on secured networks, a checkmark on the connected one and an accent hover highlight. Clicking a network with a saved profile connects to it and shows progress until it joins; clicking any other network opens the Windows network flyout so Windows can ask for the password or accept terms. A **Wi-Fi settings…** link opens `ms-settings:network-wifi`. When the radio is off the panel says so, and the bar icon reflects it.
- **Bluetooth** - a radio toggle, a summary (`N devices connected`, `No devices connected`), and the list of paired Bluetooth devices with `Connected` / `Not connected` state, connected devices first. A **Manage devices…** link opens `ms-settings:bluetooth` to pair new devices.
- **Sound** - output volume slider, percentage, a mute button, and a **Sound settings…** link (`ms-settings:sound`).
- **Battery** - large percentage, state (`Charging`, `Plugged in, not charging`, `On battery`, `Fully charged`, `No battery`), remaining-time estimate when Windows provides one (`1 h 20 min remaining` - otherwise it says the estimate is still being calculated), and a **Power & battery settings…** link (`ms-settings:powersleep`).

Real backing services: `wlanapi.dll` for scanning, listing and connecting saved Wi-Fi profiles; WinRT `Radio` for the Wi-Fi and Bluetooth radio states and toggles; WinRT `BluetoothDevice` for paired devices; Core Audio (`IAudioEndpointVolume`) for volume and mute; WMI for brightness; `GetSystemPowerStatus` for battery; and the `Personalize` registry keys for the appearance switch.

### Window traffic lights

For the foreground window Harbor can draw macOS-style **Close**, **Minimize** and **Zoom** buttons over the top-left of its caption, as a tiny layered, no-activate, topmost overlay that never takes focus:

- Three circles (red, yellow, green). Hovering the group reveals the `×`, `−` and diagonal-arrows glyphs; each has a tooltip (`Close`, `Minimize`, `Zoom` / `Restore`).
- Clicking posts `WM_SYSCOMMAND` (`SC_CLOSE`, `SC_MINIMIZE`, `SC_MAXIMIZE` / `SC_RESTORE`) to the foreground window, so the buttons behave like its caption buttons. Dialogs without minimize or maximize show those two lights dimmed and inactive; the close light still works.
- The overlay only appears when the foreground window has a **genuine native caption** (it is measured: classic Windows title bars qualify). Apps that draw their own title bar - Chrome, Edge, File Explorer, Notepad, Settings, Windows Terminal and other modern apps - are skipped automatically, and Harbor's own windows and surfaces never get buttons.
- It also hides for maximized windows tucked under the menu bar, for elevated (administrator) windows whose commands a standard-privilege Harbor cannot post to, for windows not on the primary monitor, while Launchpad, a menu or a panel is open, and whenever the setting is off.
- Toggle it from the tray menu (**Window Traffic Lights**) or with `menuBar.showWindowTrafficLights`; the choice is saved immediately.

### Launchpad

A full work-area overlay with a dark scrim, an always-focused search box and a paged grid of apps from the Start menu catalogue.

- **Open** it from the logo menu (**Launchpad**), the tray icon (left click or double click), the dock background menu's **Open Launchpad**, or by launching `Harbor.exe` again while Harbor is already running.
- **Search** as you type; results are ranked by `AppSearch` (name prefix and word matches rank first). With an empty query every app is listed alphabetically.
- **Navigate** with the arrow keys, `Home` / `End`, `PageUp` / `PageDown`; the mouse wheel flips pages, and the dots at the bottom jump to a page. Hovering a tile selects it.
- **Launch** with `Enter` or a click on a tile; Launchpad closes and the app starts.
- **Close** with `Esc`, a click on the empty backdrop / page background, or by picking another action. Closing Launchpad brings the dock back and returns the menu bar to the active app.
- Grid geometry adapts to the work area and to the `launcher` settings: 7 columns x 5 rows of 72 DIP icons by default (35 apps per page).

### Tray icon

Harbor adds a notification-area icon (it may live in the Windows 11 overflow flyout depending on your taskbar settings).

- **Left click or double click** opens Launchpad. On Windows 11 a double-click in the overflow flyout arrives as two left clicks; Launchpad ignores backdrop clicks for a moment after opening so the second click does not immediately dismiss it.
- **Right click** opens the menu: **Open Launchpad**, **Show Dock**, **Start with Windows** (checkable), **Window Traffic Lights** (checkable), **Exit Harbor**.

### Dock

- **Magnification** - hovering the dock grows icons with a cosine falloff; the pill widens and stays centred.
- **Left-click a pinned app** - launches it if it is not running; brings it forward if it is; minimises it when it is already the active app with one window; cycles windows when the app has several.
- **Left-click an unpinned running app** - same activation behaviour. The app stays unpinned until you choose **Pin to Dock**; it disappears from the dock when its last window closes.
- **Running indicator** - a dot under the icon marks a running app; the dot is brighter for the active window.
- **Right-click an icon** - open a new window, close the window / all windows, pin or unpin, exit.
- **Right-click the dock background** - open Launchpad, reload the app catalogue, open `settings.json`, toggle **Start with Windows**, exit.
- **Fullscreen apps** - the dock hides while a fullscreen window covers the primary monitor and returns afterwards.
- Clicks outside the pill (including the transparent room reserved for magnification) pass through to the window underneath.

Pinned apps are matched to running windows by executable. Packaged apps are handled on a best-effort basis: Store Notepad running from `WindowsApps` matches the System32 alias by image name, and UWP-style apps hosted by `ApplicationFrameHost.exe` (Settings, Calculator, ...) are grouped by window title and matched by name.

### Start with Windows

`general.startWithWindows` defaults to **true**. On every launch Harbor reconciles it with the per-user registry value `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Harbor`:

- enabled - the value is set to the quoted path of the running executable (written only when it differs);
- disabled - the value is removed.

Toggling **Start with Windows** in the tray menu or dock background menu saves the setting and updates the registry immediately. Because Harbor registers whatever executable is running, a development build started with `dotnet run` would point Windows at the `bin\...` executable until you run the installed copy again (or install with `scripts\install.ps1`). `scripts\install.ps1` registers the installed `%LOCALAPPDATA%\Harbor\Harbor.exe` directly.

### Second launch

Harbor is single-instance per Windows session (named mutex `Local\Harbor.Shell`). Starting `Harbor.exe` while it is already running does not open a second dock: the new process signals a named event (`Local\Harbor.Activate`) and exits; the running instance brings Launchpad to the foreground.

## Settings

On first run Harbor writes `%APPDATA%\Harbor\settings.json`; a log is kept at `%APPDATA%\Harbor\harbor.log`.

```json
{
  "general": {
    "startWithWindows": true
  },
  "menuBar": {
    "showWindowTrafficLights": true
  },
  "dock": {
    "iconSize": 52,
    "maxScale": 1.6,
    "spacing": 10,
    "padding": 10,
    "cornerRadius": 22,
    "bottomMargin": 8,
    "influenceRadiusMultiplier": 2.2,
    "hideOnFullscreen": true
  },
  "launcher": {
    "iconSize": 72,
    "columns": 7,
    "blurBackdrop": true
  },
  "pinnedApps": [ ... ]
}
```

- `general.startWithWindows` - register Harbor in the current user's `Run` key (default `true`). Settings files from Phase 1 have no `general` section; they inherit the default and are rewritten with the section added on first load.
- `menuBar.showWindowTrafficLights` - draw the Close / Minimize / Zoom overlay over the foreground window's native caption (default `true`). Settings files that predate the menu bar have no `menuBar` section; they inherit the default and are rewritten with the section added. The tray menu toggle writes this value.
- `launcher.iconSize` (48-128 DIP) and `launcher.columns` (3-12) size the Launchpad grid.
- `launcher.blurBackdrop` - when `true` the dark scrim is a little more translucent so the desktop shows through; when `false` it is nearly opaque. It is a scrim, not a real blur (see Known limitations).
- Dock geometry and `pinnedApps` work as in Phase 1.

Values are clamped to sane ranges when the file is loaded. Pins created by the dock (for example via **Pin to Dock**) are saved here; edit the file and restart Harbor to change geometry or Launchpad options. Changes made through the menus are written immediately. The menu bar always follows the Windows light/dark theme and does not need an entry here.

## How it works

- `src/Harbor.Core` - pure logic with no Windows dependencies: magnification/arrangement math (`DockLayout`), window filtering and grouping (`WindowFilter`), pin matching (`PinMatcher`), fullscreen detection geometry (`FullscreenDetector`), Launchpad search ranking (`AppSearch`), Launchpad grid paging and navigation (`LaunchpadGrid`), top-bar clock/date and active-window state (`TopBar`), system-indicator formatting, bucketing, tooltips and glyphs (`SystemStatus`), menu profile selection (`AppMenuProfiles`), traffic-light eligibility rules (`TrafficLightPolicy`), auto-start command formatting/matching (`StartupCommand`), settings JSON (`HarborSettings`). Covered by xUnit tests in `tests/Harbor.Core.Tests`.
- `src/Harbor.App` - WPF shell:
  - `TopBarWindow` - the 30 DIP layered menu bar (`WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`) at the top of the work area. It owns the left menu buttons and right indicators, opens the shared menu popup (`BarMenuPopup`) and panel popup (`BarPopup`), runs the one-second status timer and panel refresh timers, and repositions itself when the work area changes. `IsOverlaySuppressed` tells the traffic-light overlay when a Harbor surface is open.
  - `MenuBar/` - `BarPopup` is the acrylic popup engine: an exact-card layered window with rounded region (`BackdropNative.ApplyRoundedRegion`), a separate click-through shadow window (`BarShadowWindow`), fade/slide animations, anchor alignment, `Refit` while content changes size, press-exempt anchors, and a 45 ms dismissal poll for `Esc`, outside presses and deactivation. `BarMenuPopup` + `MenuListView` render menu items (glyphs, shortcuts, checkmarks, radio dots, submenus, disabled rows, hover tracking) and `AppleMenuBuilder` / `CuratedMenus` / `LiveMenuReader` supply the items. `WindowCommands` posts window commands and sends verified shortcuts to the foreground app. `ControlCenterPanel`, `WifiPanel`, `BluetoothPanel`, `VolumePanel` and `BatteryPanel` are code-built panels over shared `PanelUi` helpers, driven by `PanelState`. `TrafficLightsWindow` is the foreground-window overlay described above.
  - `Interop/` - P/Invoke: `NativeMethods` (windows, DWM bounds/cloaking, DPI, `WM_SYSCOMMAND`, token elevation, input language messages, power status), `BackdropNative` (`SetWindowCompositionAttribute` acrylic + rounded window regions), `MenuNative` (menu reading, `WM_COMMAND`), `AudioInterop` (Core Audio COM), `WindowEnumerator` / `ProcessInspector` / `ShortcutResolver`.
  - `Services/` - `ThemeService` follows and toggles Windows' light/dark app theme and broadcasts `WM_SETTINGCHANGE`; `SystemStatusService` + `AudioService` read the foreground keyboard layout, detect Wi-Fi/Ethernet from adapters with a default gateway, read battery state and read/set/step/mute the default playback device; `RadioService` wraps WinRT `Radio`; `WifiService` wraps `wlanapi.dll` (scan, query connected SSID, profile list, connect); `BluetoothService` enumerates paired WinRT `BluetoothDevice`s; `BrightnessService` uses WMI; `SystemActions` runs sleep / lock / shutdown commands. `AppCatalogService` scans Start-menu `.lnk` files and resolves icons via `IShellLink` + `PrivateExtractIcons`/`SHGetFileInfo`; `ShellLauncher` starts apps with `Process.Start` and `UseShellExecute` and brings Settings to the front.
  - `Dialogs/` - `HarborDialog` (shared themed modal window: restores foreground to the previous app, `Esc`/`Enter` handling), `AboutDialog` ("About This PC") and `ConfirmDialog` (destructive confirmations, Cancel by default).
  - `DockWindow` - transparent, borderless, topmost, no-activate layered tool window positioned inside `SystemParameters.WorkArea`; a custom panel (`DockStrip`) arranges icon elements each frame while magnifying. A `WM_NCHITTEST` hook returns `HTTRANSPARENT` outside the pill so transparent pixels pass clicks through.
  - `LaunchpadWindow` - a full work-area topmost overlay. Tiles are drawn by a lightweight `FrameworkElement` (`LaunchpadTile`) in a `UniformGrid`; selection lives on the window, so the search box keeps keyboard focus while the window-level `PreviewKeyDown` handles arrows, paging, `Enter` and `Esc`.
  - `WindowTrackerService` polls top-level windows (`EnumWindows` + DWM cloaking checks) every 750 ms and after actions. It also hands foreground back to the topmost real app window if closing the active window left Windows activating Harbor's own no-activate dock or top bar, and includes window titles in its change signature so dock menus follow document/tab changes.
  - `AutoStartService` reads/writes `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Harbor` (per-user, never elevated). `SettingsStore` loads/saves `settings.json`. `TrayIconService` uses WinForms `NotifyIcon` for the notification-area icon and a WPF `ContextMenu` styled like the dock for its menu.
  - `Assets/Fonts/` - embedded Inter Regular / Medium / SemiBold (SIL Open Font License 1.1). `Themes/MenuBarIcons.xaml` - the monochrome bar icons and the Apple logo silhouette.
- Single instance: named mutex `Local\Harbor.Shell` plus a named event `Local\Harbor.Activate`. The first instance listens on a background thread and opens Launchpad on the UI thread when a second launch signals it.
- No network calls, no telemetry, no background services, no elevation.

## Known limitations

- Only the primary monitor is used; window detection/grouping, fullscreen hiding, the menu bar, the traffic-light overlay and Launchpad are all primary-monitor oriented.
- Store/UWP app grouping uses window titles as a heuristic; two frame-hosted apps with identical titles would merge into one dock item.
- Start-menu catalogue scans classic `.lnk` files only; pure UWP entries (notably Settings, which is built in) do not appear unless a classic shortcut exists.
- The Launchpad backdrop is a semi-transparent dark scrim, not a live blur of the desktop; `launcher.blurBackdrop` only adjusts its opacity.
- Live app menus cover classic Win32 `HMENU` windows. Modern apps that draw their own title bar show the curated menus instead: real shortcuts and window commands, not the app's full internal menu tree (for example there is no Chromium "Profiles" or "Extensions" menu, and items that depend on app state are always enabled). The generic fallback sends standard shortcuts, which an app may ignore.
- The traffic-light overlay only targets windows with a native caption and skips custom-title-bar apps, elevated windows, maximized windows under the menu bar, and windows on other monitors. It sits over the left end of the caption, so it covers the target window's small icon and, on dialogs with short captions, the first letters of the title. Turning it off is one click in the tray menu.
- Wi-Fi can join networks that already have a saved profile; any other network hands off to the Windows network flyout for the password or terms. The Wi-Fi list is whatever Windows reports after a scan and can take a few seconds to settle.
- Bluetooth lists paired devices only; pairing, unpairing and connecting new devices happen in Settings (`Manage devices…`).
- Brightness works only on displays that expose WMI brightness controls (typically laptop panels); on other displays the slider is hidden.
- The appearance switch in Control Center flips the Windows app + system light/dark theme, not just Harbor, because Harbor follows the Windows theme.
- Battery life estimates come from Windows (`GetSystemPowerStatus`) and are often unavailable while the estimate is still being calculated, for example right after unplugging or during heavy use.
- The top bar and dock both hide in fullscreen and the dock hides while Launchpad is open; the bar stays visible over Launchpad.
- The tray icon's position (taskbar vs. overflow flyout) is controlled by Windows, not by Harbor. Left click and double click both open Launchpad because the overflow flyout reports both clicks the same way.
- Menus and panels dismiss when the foreground changes, so they close if another app (or a tool that activates windows) takes focus.
- Per-app volume, media controls, CPU / memory meters, a settings window and third-party tray icons (sync, updates, overflow) are not shown yet.

## License

MIT - see [LICENSE](LICENSE).
