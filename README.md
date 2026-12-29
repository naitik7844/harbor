# Harbor

A personal, open-source macOS-style shell for Windows 11 — a magnifying dock, a slim top bar, and a Launchpad app grid — built as a native WPF app (.NET 9) that runs alongside the Windows taskbar. No admin rights, no DLL injection, no Explorer patching, no network access.

> Harbor is an independent project. It is not affiliated with, endorsed by, or sponsored by Apple, and it ships no Apple assets or branding.

## Status

**Phase 2 — Top bar, Launchpad, tray, install and auto-start** is implemented, and the top bar now carries tray-style system indicators (input language, network, volume, battery).

| Phase | Scope | Status |
| --- | --- | --- |
| 1 | Solution layout, core layout/filter logic, Dock window alongside the native taskbar, pinned + running apps, settings persistence | Done |
| 2 | Install/uninstall scripts, Start with Windows, tray icon, second-launch handoff, top bar (launcher, active app controls, system indicators, live clock), Launchpad (search, paged grid, keyboard navigation) | Done |
| 3 | Settings UI, CPU / memory status | Planned |
| 4 | Polish, packaging, CI hardening, publish | Planned |
| Later (opt-in) | Hide native taskbar, classic-app menus via UI Automation, tray icon forwarding | Planned |

Everything targets the primary monitor. The Windows taskbar stays visible and untouched, and the Windows key is never hooked.

## Requirements

- Windows 11 (x64)
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) to build; the .NET 9 Desktop Runtime to run a published build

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

### Top bar

A 32 DIP dark bar at the top of the primary monitor's work area — directly under the native taskbar if it is at the top of the screen, or at the top edge if the taskbar is at the bottom.

- **Launcher button** (left, four-square glyph) opens Launchpad.
- **Window controls** come next, macOS-style: **close** first (leftmost, red on hover), then **minimize** and **maximize / restore**. They act on the foreground window, and the bar never takes activation, so clicking them does not pull focus away from the app.
- **Active app** follows the controls: the foreground app's icon and its name only (`Notepad`, `Google Chrome`, `File Explorer`), not the window or tab title (`my.ini - Notepad`). The name comes from the same Start-menu catalogue entry the dock uses, falling back to the executable's friendly description, then the window title when nothing else is available.
- **System indicators** (right, before the date) mirror the useful parts of the Windows system tray:
  - **Input language** (`ENG IN`) shows the foreground app's keyboard layout in the same three-letter style as the tray and follows the focused control. Click it to switch to the next installed layout. Hidden when no layout is available.
  - **Network** shows a Wi-Fi glyph when the active connection is wireless, a wired glyph for Ethernet, and a globe when disconnected. Click it to open Windows' network flyout (`ms-availablenetworks:`).
  - **Volume** shows a speaker glyph for mute and low / medium / high level. Click toggles mute; scrolling the mouse wheel over it steps the volume up or down. The tooltip shows the current percentage.
  - **Battery** shows a battery glyph and the percentage (`87%`), with a charging bolt while plugged in. Click it to open **Settings → System → Power & battery** (`ms-settings:powersleep`), brought to the front. Hidden on machines without a battery.
  - The indicators refresh every second (network adapters every 5 seconds, and the language immediately when the foreground app changes) without taking focus, so the bar still never activates.
- **Clock and date** (right) update on each minute boundary: `HH:mm` and `ddd d MMM` (for example `Tue 29 Dec`).
- The bar hides together with the dock while a fullscreen window covers the primary monitor, and while Launchpad is open.

### Launchpad

A full work-area overlay with a dark scrim, an always-focused search box and a paged grid of apps from the Start menu catalogue.

- **Open** it from the top-bar launcher button, from the tray icon (left click or double click), from the dock background menu's **Open Launchpad**, or by launching `Harbor.exe` again while Harbor is already running.
- **Search** as you type; results are ranked by `AppSearch` (same logic as before, name prefix and word matches rank first). With an empty query every app is listed alphabetically.
- **Navigate** with the arrow keys, `Home` / `End`, `PageUp` / `PageDown`; the mouse wheel flips pages, and the dots at the bottom jump to a page. Hovering a tile selects it.
- **Launch** with `Enter` or a click on a tile; Launchpad closes and the app starts.
- **Close** with `Esc`, a click on the empty backdrop / page background, or by picking another action. Closing Launchpad brings the dock and top bar back.
- Grid geometry adapts to the work area and to the `launcher` settings: 7 columns × 5 rows of 72 DIP icons by default (35 apps per page).

### Tray icon

Harbor adds a notification-area icon (it may live in the Windows 11 overflow flyout depending on your taskbar settings).

- **Left click or double click** opens Launchpad. On Windows 11 a double-click in the overflow flyout arrives as two left clicks; Launchpad ignores backdrop clicks for a moment after opening so the second click does not immediately dismiss it.
- **Right click** opens the menu: **Open Launchpad**, **Show Dock**, **Start with Windows** (checkable), **Exit Harbor**.

### Dock

- **Magnification** — hovering the dock grows icons with a cosine falloff; the pill widens and stays centred.
- **Left-click a pinned app** — launches it if it is not running; brings it forward if it is; minimises it when it is already the active app with one window; cycles windows when the app has several.
- **Left-click an unpinned running app** — same activation behaviour. The app stays unpinned until you choose **Pin to Dock**; it disappears from the dock when its last window closes.
- **Running indicator** — a dot under the icon marks a running app; the dot is brighter for the active window.
- **Right-click an icon** — open a new window, close the window / all windows, pin or unpin, exit.
- **Right-click the dock background** — open Launchpad, reload the app catalogue, open `settings.json`, toggle **Start with Windows**, exit.
- **Fullscreen apps** — the dock hides while a fullscreen window covers the primary monitor and returns afterwards.
- Clicks outside the pill (including the transparent room reserved for magnification) pass through to the window underneath.

Pinned apps are matched to running windows by executable. Packaged apps are handled on a best-effort basis: Store Notepad running from `WindowsApps` matches the System32 alias by image name, and UWP-style apps hosted by `ApplicationFrameHost.exe` (Settings, Calculator, …) are grouped by window title and matched by name.

### Start with Windows

`general.startWithWindows` defaults to **true**. On every launch Harbor reconciles it with the per-user registry value `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Harbor`:

- enabled — the value is set to the quoted path of the running executable (written only when it differs);
- disabled — the value is removed.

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

- `general.startWithWindows` — register Harbor in the current user's `Run` key (default `true`). Settings files from Phase 1 have no `general` section; they inherit the default and are rewritten with the section added on first load.
- `launcher.iconSize` (48–128 DIP) and `launcher.columns` (3–12) size the Launchpad grid.
- `launcher.blurBackdrop` — when `true` the dark scrim is a little more translucent so the desktop shows through; when `false` it is nearly opaque. It is a scrim, not a real blur (see Known limitations).
- Dock geometry and `pinnedApps` work as in Phase 1.

Values are clamped to sane ranges when the file is loaded. Pins created by the dock (for example via **Pin to Dock**) are saved here; edit the file and restart Harbor to change geometry or Launchpad options. Changes made through the menus are written immediately.

## How it works

- `src/Harbor.Core` — pure logic with no Windows dependencies: magnification/arrangement math (`DockLayout`), window filtering and grouping (`WindowFilter`), pin matching (`PinMatcher`), fullscreen detection geometry (`FullscreenDetector`), Launchpad search ranking (`AppSearch`), Launchpad grid paging and navigation (`LaunchpadGrid`), top-bar clock/date and active-window state (`TopBar`), system-indicator formatting, bucketing, tooltips and glyphs (`SystemStatus`), auto-start command formatting/matching (`StartupCommand`), settings JSON (`HarborSettings`). Covered by xUnit tests in `tests/Harbor.Core.Tests`.
- `src/Harbor.App` — WPF shell:
  - `DockWindow` — transparent, borderless, topmost, no-activate layered tool window positioned inside `SystemParameters.WorkArea`; a custom panel (`DockStrip`) arranges icon elements each frame while magnifying. A `WM_NCHITTEST` hook returns `HTTRANSPARENT` outside the pill so transparent pixels pass clicks through.
  - `TopBarWindow` — a 32 DIP layered window at the top of the work area with `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`, so its window buttons (close, minimize, maximize/restore, left of the app icon and name) and system indicators act on the foreground window without activating the bar. It shows the active app's name resolved through the catalogue (`FindForExecutable`/`FindByName`) before falling back to the tracker's friendly executable name. A `DispatcherTimer` is rescheduled to the next minute boundary, a one-second timer refreshes the system indicators, and `SystemParameters.StaticPropertyChanged` repositions it when the work area changes.
  - `SystemStatusService` + `AudioService` — read the keyboard layout of the foreground thread's focused window (`GetGUIThreadInfo`/`GetKeyboardLayout`, switching via `WM_INPUTLANGCHANGEREQUEST`), detect Wi-Fi/Ethernet from `NetworkInterface` adapters that have a default gateway, read battery state with `GetSystemPowerStatus`, and read/toggle/step the default playback device through the Core Audio `IAudioEndpointVolume` COM interface. `ShellLauncher.BringToFront` reuses the Launchpad's attach-to-foreground technique so the Settings page opened from the battery button appears in front of other windows.
  - `LaunchpadWindow` — a full work-area topmost overlay. Tiles are drawn by a lightweight `FrameworkElement` (`LaunchpadTile`) in a `UniformGrid`; selection lives on the window, so the search box keeps keyboard focus while the window-level `PreviewKeyDown` handles arrows, paging, `Enter` and `Esc`.
  - `AppCatalogService` scans Start-menu `.lnk` files and resolves icons via `IShellLink` + `PrivateExtractIcons`/`SHGetFileInfo`; `ShellLauncher` starts apps with `Process.Start` and `UseShellExecute`.
  - `WindowTrackerService` polls top-level windows (`EnumWindows` + DWM cloaking checks) every 750 ms and after actions. It also hands foreground back to the topmost real app window if closing the active window left Windows activating Harbor's own no-activate dock or top bar, and includes window titles in its change signature so dock menus follow document/tab changes.
  - `AutoStartService` reads/writes `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Harbor` (per-user, never elevated).
  - `TrayIconService` uses WinForms `NotifyIcon` for the notification-area icon and a WPF `ContextMenu` styled like the dock for its menu.
- Single instance: named mutex `Local\Harbor.Shell` plus a named event `Local\Harbor.Activate`. The first instance listens on a background thread and opens Launchpad on the UI thread when a second launch signals it.
- No network calls, no telemetry, no background services, no elevation.

## Known limitations

- Only the primary monitor is used; window detection/grouping, fullscreen hiding, the top bar and Launchpad are all primary-monitor oriented.
- Store/UWP app grouping uses window titles as a heuristic; two frame-hosted apps with identical titles would merge into one dock item.
- Start-menu catalogue scans classic `.lnk` files only; pure UWP entries (notably Settings, which is built in) do not appear unless a classic shortcut exists.
- The Launchpad backdrop is a semi-transparent dark scrim, not a live blur of the desktop; `launcher.blurBackdrop` only adjusts its opacity.
- The top bar's active-app controls work on the foreground window. It does not show app menus yet (classic-app menus via UI Automation are a later opt-in phase).
- The top bar and dock both hide in fullscreen and while Launchpad is open.
- The tray icon's position (taskbar vs. overflow flyout) is controlled by Windows, not by Harbor. Left click and double click both open Launchpad because the overflow flyout reports both clicks the same way.
- Window controls target the actual foreground window; when the active app is closed the bar follows whichever real app Windows activates next.
- The top bar's system indicators cover input language, network type, master volume of the default playback device and battery. Per-app volume, media controls, CPU / memory meters and third-party tray icons (sync, updates, overflow) are not shown; a settings UI is planned for Phase 3.
- Network status is a simple "connected over Wi-Fi / Ethernet / not connected" indicator based on adapters with a default gateway; it does not detect captive portals or report the network name. Clicking the network button opens Windows' own flyout for details.
- The battery button finds the Settings window by title on English Windows, or by a newly opened app frame window otherwise; on non-English Windows where Settings is already open in the background, the click still navigates it but may not raise it.

## License

MIT — see [LICENSE](LICENSE).
