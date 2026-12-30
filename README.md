# Harbor

A personal, open-source macOS-style shell for Windows 11 - a translucent menu bar with the animated Harbor Living Orb, app menus and Control Center, a tidy desktop grid, a glass Dock and a Launchpad app grid - built as a native WPF app (.NET 9). No admin rights, no DLL injection, no Explorer patching, no network access.

> Harbor is an independent project. It is not affiliated with, endorsed by, or sponsored by Apple.

## Status

**Version 0.6.3** - reliability and recovery hardening on top of the 0.6.2 security release. Taskbar backups are now protected against capturing Harbor's own modified state, validated field-by-field (including `StuckRects` consistency), written through a flushed temporary file, and recovered from a valid `.tmp` sibling after an interrupted write; damaged files are preserved as timestamped `.corrupt-<UTC timestamp>` archives so repeated corruption never overwrites earlier evidence. Emergency recovery (`Harbor.exe --restore-taskbar`, `scripts\restore-harbor.ps1`, and the **Restore Harbor** Start menu shortcut) restores the backup or, when the taskbar is hidden or the backup is missing/damaged, falls back to a safe bottom/auto-hide-off taskbar instead of leaving it hidden. Appearance changes made from Harbor record the original Windows light/dark values and restore them on exit, sign-out, crash recovery or uninstall without overwriting values the user changed in the meantime. Desktop-icon backups are validated, use flushed atomic writes and `.tmp` recovery, and a damaged icon backup is never silently replaced. The 800 ms taskbar watchdog validates cached taskbar handles and only re-enumerates windows when needed. Startup remains opt-in (off by default; installer never writes the Run key). Built-in Windows tools still use absolute paths on Windows. The 0.6.2, 0.6.1 and 0.6.0 feature set is kept: compact right-side status cluster, the animated vector **Harbor Living Orb** menu, Light/Dark appearance switch, checkable **macOS Desktop Mode**, and the live frosted-glass Dock.

| Phase | Scope | Status |
| --- | --- | --- |
| 1 | Solution layout, core layout/filter logic, Dock window, pinned + running apps, settings persistence | Done |
| 2 | Install/uninstall scripts, Start with Windows, tray icon, second-launch handoff, Launchpad (search, paged grid, keyboard navigation) | Done |
| 3 | Menu bar shell (30 DIP bar, light/dark themes, Inter typography), popup engine, Harbor menu and dynamic app menus (live Win32 menus + curated profiles) | Done |
| 4 | Control Center, Wi-Fi, Bluetooth, Sound and Battery panels with live bar indicators | Done |
| 5 | Window traffic lights overlay with tray toggle, tests, README, Release packaging | Done |
| 6 | Single top bar: AppBar top strip, native taskbar moved to the bottom and auto-hidden with backup/restore, watchdog and tray toggle | Done |
| 7 | One event-driven system-status snapshot for battery, Wi-Fi/Ethernet, Bluetooth, volume, clock and input language | Done |
| 8 | Real desktop shell context menu and trimmed app menus (real commands only, no invented shortcuts) | Done |
| 9 | Tidy desktop icons on the shell grid, one-time layout backup, restore, Dock area reserved, DPI/work-area aware | Done |
| 10 | Dock refinement: acrylic backplate, soft shadow, themed border, running dots and placement above the work area | Done |
| 11 | Hide the native taskbar window completely (watchdog, orb-menu recovery), macOS-style Dock (Trash + divider, tooltip bubbles, launch bounce, glass sheen) | Done |
| 12 | Slim macOS-style Dock matching the reference height, blue-tinted translucent glass, fixed Finder and Launcher icons, preset migration | Done |
| 13 | Longer balanced Dock pill (`dock.minWidth`), frame-rate independent magnification, tooltip fade/slide, press feedback and hover-state bug fixes | Done |
| 14 | Smooth frosted-glass Dock: live blurred backdrop sampled with the Magnification API, software blur pipeline, anti-aliased rounded corners and opaque fallback | Done |
| 15 | Harbor Living Orb: animated vector liquid-glass orb menu, orb motion curves, reduced-motion and visibility-aware animation, quick-menu appearance switch and macOS Desktop Mode toggle | Done |
| Later (opt-in) | Settings UI, CPU / memory and media tiles, tray icon forwarding | Planned |

Everything targets the primary monitor, and the Windows key is never hooked.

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
2. Asks any running Harbor to quit cleanly (so it restores the native taskbar and appearance; if a stop is unavoidable it restores the saved backups directly) and copies the executable plus `restore-harbor.ps1` / `harbor-recovery.ps1` to `%LOCALAPPDATA%\Harbor`.
3. Adds Start menu shortcuts for Harbor (`%APPDATA%\Microsoft\Windows\Start Menu\Programs\Harbor.lnk`) and emergency recovery (`Restore Harbor.lnk`).
4. Starts the installed copy.

Start with Windows is opt-in: the installer does not write `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Harbor`; enable **Start with Windows** in Harbor's tray/dock menu or set `general.startWithWindows` to `true`.

Switches: `-SkipPublish` (reuse the last publish output), `-NoStartMenu`, `-NoLaunch`.

To remove it:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\uninstall.ps1
```

Uninstall asks Harbor to quit cleanly (restoring the taskbar and appearance, with the same backup fallback if it has to be force-stopped), deletes the `Run` value and both Start menu shortcuts, and removes `%LOCALAPPDATA%\Harbor`. Settings and the log in `%APPDATA%\Harbor` are kept unless you pass `-RemoveSettings`; pass `-KeepFiles` to leave the executable in place. If taskbar or appearance recovery is still pending, install and uninstall stop before replacing or deleting the recovery scripts, shortcuts or backups so recovery remains available.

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

A 30 DIP tall translucent bar spans the full width of the primary monitor at the **actual top edge**. It claims that strip as a docked AppBar so windows start below it, and on startup Harbor hides the native Windows taskbar (moved to the bottom, auto-hidden and its window hidden; see *Native taskbar* below) so Harbor's bar is the only bar. It has a real backdrop blur (acrylic) behind a subtle glass tint and a 1 DIP hairline, Inter typography (embedded, SIL OFL), and follows the Windows light/dark app theme live. Like the dock, the bar is a no-activate tool window: clicking it never pulls focus away from the app you are using. If the native taskbar is restored (**macOS Desktop Mode** turned off in the orb menu, or the tray toggle off), the bar sits directly beneath it rather than overlapping.

**Left cluster - `[ orb ] [ active app name ] [ app menus ]`**

- **Harbor Living Orb.** The menu bar's left end is the Harbor Living Orb: a 24 DIP perfect circle, an electric-blue/cyan/aqua liquid-glass sphere with a soft cyan-blue glow, luminous rim and glass highlight, drawn entirely with cached WPF vectors (no bitmaps, blur effects or extra libraries) on a transparent background. It has no wordmark; hovering shows the tooltip **Harbor**.
  - *Motion:* slow breathing and brightness shifts, drifting internal colour blobs and two flowing light streams. Hovering grows the orb slightly, brightens its glow and speeds the flow; clicking gives a small press/settle pulse and opens the menu; when **macOS Desktop Mode** is off the orb dims to a quiet navy sphere and restores when it is turned back on. The animation pauses when the bar is not visible, runs at a calm 15 fps idle (about 30 fps while hovered/pressed) and respects Windows' reduced-motion setting (**Settings > Accessibility > Visual effects > Animation effects** off), showing a single still frame. No layout shifts occur; its glow never bleeds neon into the bar.
  - Clicking the orb opens the Harbor menu:
    - **About This PC** - a themed dialog showing Harbor's version next to the real Windows edition, version and build.
    - **Launchpad** - opens Launchpad.
    - **Switch to Light Appearance / Switch to Dark Appearance** - switches Windows' app and system light/dark theme immediately (the same action as the Control Center appearance tile); the label reflects the current theme. Harbor records the original Windows values before its first switch and restores them when it exits (or on crash recovery/uninstall) if Windows still has the value Harbor wrote; a theme you changed yourself in Windows Settings in the meantime is left alone.
    - **macOS Desktop Mode** (checkable, on by default) - hides the native taskbar while checked; unchecking deactivates Harbor's macOS desktop mode, showing the Windows taskbar again and restoring its saved original location, auto-hide state and work area (the orb dims to show Harbor is no longer managing the desktop). Turning it back on hides the taskbar again and restores the orb. Together with **Quit Harbor** this is the recovery route while the taskbar (and the tray icon that lives on it) is hidden.
    - **Tidy Desktop Icons** (checkable) - toggles automatic desktop-icon tidying and tidies immediately when enabled.
    - **Restore Icon Layout** - puts the desktop icons back where they were before Harbor's first tidy and turns automatic tidying off; disabled until a backup exists.
    - **Open Settings File** - opens `%APPDATA%\Harbor\settings.json` in the default editor.
    - **System Settings…** - opens Windows Settings in front of other windows.
    - **Force Quit…** - opens Task Manager (brought to the front).
    - **Sleep**, **Restart…**, **Shut Down…**, **Lock Screen** (`Win+L`), **Sign Out…** - real session and power actions. Restart, Shut Down and Sign Out ask for confirmation first; the confirm dialog's default button is Cancel, `Esc` cancels and `Enter` confirms.
    - **Quit Harbor** - exits Harbor safely and restores the original taskbar on the way out.
- **Active app name.** The foreground app's name only (`Google Chrome`, `File Explorer`, `Notepad`) - not the window or tab title. It reads `Desktop` when no app window is focused and `Launchpad` while Launchpad is open. Names come from the same Start-menu catalogue the dock uses, falling back to the executable's friendly name, then the window title.
- **Dynamic app menus** follow the active app and change when you switch apps:
  - **Classic Win32 apps** (any window that owns a real `HMENU`, e.g. older Win32 programs, MMC consoles, Control Panel applets) get their *live* menus: titles, items, submenus, separators, shortcuts, checkmarks, radio dots and disabled states are read from the window's own menu. The menu is re-read each time you open it, so checkmarks and enabled states are current, and picking an item sends the window its own command ID.
  - **Apps that draw their own title bar** keep no `HMENU`, so Harbor maps them to curated menus built only from real commands - verified keyboard shortcuts sent to the foreground app, plus window commands applied to the active window itself:
    - *Chrome / Chromium, Edge, Brave, Vivaldi, Opera*: **File** (new tab/window/incognito, close tab, close window, print), **Edit** (undo/redo, cut/copy/paste, select all, find, find next/previous), **View** (reload, force reload, zoom in/out/reset, full screen, developer tools), **History** (back, forward, show history, downloads), **Bookmarks** (bookmark page, bookmarks bar, bookmark manager), **Window** (minimize, zoom, close), **Help** (browser help).
    - *File Explorer*: **File** (new window/tab/folder, close), **Edit** (undo, cut/copy/paste, select all, rename), **View** (refresh, address bar, search, preview pane, full screen), **Go** (back, forward, up), **Window** (minimize, zoom, close), **Help** (About Windows).
    - *Notepad*: **File** (new tab/window, open, save, save as, print, close tab, close), **Edit** (undo/redo, cut/copy/paste, find, find next, replace, select all, time/date), **View** (zoom in/out, restore default zoom, full screen), **Window** (minimize, zoom, close), **Help** (About Windows).
    - *Desktop* (no app focused): the **real desktop shell menu** read live from the desktop's `IShellView` - the same **File Explorer** and **Desktop** menus Windows shows on a desktop right-click (New, View, Sort by, Refresh, ...), with checked/enabled state and command IDs. If Explorer's desktop view is unavailable, a minimal real fallback offers **Refresh**, **Open File Explorer** and **About Harbor**.
    - *Everything else*: only real window commands that Harbor applies itself - **Window** (minimize, zoom, close) and **Help** (About Harbor, About Windows). No guessed shortcuts or fake app menus.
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

- **Open** it from the orb menu (**Launchpad**), the tray icon (left click or double click), the dock background menu's **Open Launchpad**, or by launching `Harbor.exe` again while Harbor is already running.
- **Search** as you type; results are ranked by `AppSearch` (name prefix and word matches rank first). With an empty query every app is listed alphabetically.
- **Navigate** with the arrow keys, `Home` / `End`, `PageUp` / `PageDown`; the mouse wheel flips pages, and the dots at the bottom jump to a page. Hovering a tile selects it.
- **Launch** with `Enter` or a click on a tile; Launchpad closes and the app starts.
- **Close** with `Esc`, a click on the empty backdrop / page background, or by picking another action. Closing Launchpad brings the dock back and returns the menu bar to the active app.
- Grid geometry adapts to the work area and to the `launcher` settings: 7 columns x 5 rows of 72 DIP icons by default (35 apps per page).

### Tray icon

Harbor adds a notification-area icon (it may live in the Windows 11 overflow flyout depending on your taskbar settings). While the native taskbar is hidden the tray icon is hidden with it; the orb menu carries **Switch to Light/Dark Appearance**, **macOS Desktop Mode**, **Tidy Desktop Icons**, **Restore Icon Layout**, **Open Settings File** and **Quit Harbor** in the meantime.

- **Left click or double click** opens Launchpad. On Windows 11 a double-click in the overflow flyout arrives as two left clicks; Launchpad ignores backdrop clicks for a moment after opening so the second click does not immediately dismiss it.
- **Right click** opens the menu: **Open Launchpad**, **Show Dock**, **Start with Windows** (checkable), **Window Traffic Lights** (checkable), **macOS Desktop Mode** (checkable), **Tidy Desktop Icons** (checkable), **Restore Icon Layout**, **Exit Harbor**.

### Native taskbar

On startup (when `taskbar.autoHideNative` is true, the default) Harbor hides the native taskbar and gives the top edge to its own bar:

- The first time it runs, Harbor saves the taskbar's current location, auto-hide flag and `StuckRects3` bytes to `%APPDATA%\Harbor\taskbar-backup.json`. While Harbor keeps the taskbar hidden the backup is never overwritten; it is kept until Harbor restores the original setup (on exit or when the option is turned off). If the backup is missing or damaged while the registry already carries Harbor's own layout (bottom edge, auto-hide on), Harbor never saves that modified state as the "original": it records a safe default target (`fallback: true`) instead. Damaged backups are moved aside as timestamped `taskbar-backup.json.corrupt-<UTC timestamp>` archives rather than silently discarded or overwritten by a later damaged copy, and a valid `.tmp` sibling left by an interrupted write is promoted when the main file is missing or unreadable (preserving an unreadable main file first). The file is written through a flushed temporary file and atomic rename.
- It moves the native taskbar to the bottom of the primary monitor and enables auto-hide through the documented `StuckRects3` settings / `TaskbarLocation` value plus an `SHAppBarMessage` work-area change, then hides the taskbar window itself (`Shell_TrayWnd` and any `Shell_SecondaryTrayWnd`) with `ShowWindow(SW_HIDE)`. Explorer is never terminated, patched or injected. A lightweight 800 ms watchdog re-hides the taskbar window if the shell shows it again; it validates cached taskbar handles and only enumerates top-level windows again when a handle is gone (for example after an Explorer restart) or periodically to pick up new secondary taskbars.
- While hidden the taskbar does not slide up when the pointer touches the bottom edge, and the bottom edge stays free for the Dock. The Windows key is never hooked, so `Win` still opens the normal Start menu; `Win+T` has no visible effect because the taskbar is hidden.
- **Recovery:** turn off **macOS Desktop Mode** in the orb menu (or the tray menu when the taskbar is visible) to show the taskbar again and restore its original location, auto-hide flag and work area immediately (the orb dims while desktop mode is off); turning it back on hides it again and restores the orb. **Quit Harbor** in the orb menu, or exiting Harbor normally, also restores the original taskbar and appearance. If the interface cannot start or the taskbar is left hidden after a crash, run `Harbor.exe --restore-taskbar`, `scripts\restore-harbor.ps1` (or the installed **Restore Harbor** Start menu shortcut). These use the backup when valid; if the backup is missing or unreadable while the taskbar is hidden (or a damaged/partial backup file exists), they show the taskbar and reset it to a safe bottom, auto-hide-off layout. A healthy, visible taskbar with no backup is left untouched.
- The `StuckRects3` / `TaskbarLocation` values persist, so after a sign-in, a reboot or an Explorer restart Windows brings the taskbar back at the bottom (auto-hidden) until Harbor hides it again; Harbor also re-registers its AppBar strip when Explorer broadcasts `TaskbarCreated`.
- Toggling the taskbar changes the work area: the bar's AppBar strip, the Dock placement and the desktop-icon layout update to match.

### Dock

- **Glass pill** - the pill is a slim, low-profile blue-tinted frosted glass bar with smooth, anti-aliased rounded corners. The Dock renders the blur itself: a hidden, fully transparent, click-through magnifier control on a dedicated capture thread samples the screen behind the pill (excluding the Dock window, so icons never smear into the glass), a software three-pass box blur with a slight saturation lift (`DockBlur`) feeds a live blurred bitmap, and a tinted glass gradient sits over it; the pill's WPF border clips both to its anti-aliased rounded outline, so there is no 1-bit window region or separate backplate window. Sampling runs a few times a second while the pixels behind the Dock are changing, backs off to a slow poll when they are static, pauses while the Dock is hidden, and never hides Harbor's windows from screen capture. The Dock window also draws the icons, a 1 DIP themed hairline border and a soft shadow ring around the pill (the pill's interior is clipped out of the shadow so the glass stays crisp). With Windows transparency effects off, or if screen sampling is unavailable, the Dock paints an opaque themed pill instead. Both themes have their own Dock glass tint, border, sheen, shadow strength and running-dot colours.
- **Finder and Launcher** - fixed at the left end like macOS and drawn with built-in vector icons. **Finder** is the Dock's File Explorer entry: it shows the running dot when Explorer windows exist, activates/cycles them (or opens a new window with a launch bounce when none is open), and its context menu offers **Open new Finder window**, **Close window** and **Close all windows**. **Launcher** opens Launchpad (also available from its context menu). An old `builtin:explorer` pin is hidden from the row so File Explorer never appears twice.
- **Divider and Trash** - a hairline divider separates the apps from the Trash at the right end, like macOS. The Trash shows Windows' own Recycle Bin icon (empty or full, read from the shell's icon registration at 256 px and refreshed every couple of seconds). Left-click opens the Recycle Bin; right-click offers **Open Recycle Bin** and **Empty Recycle Bin** (confirmed with Harbor's themed dialog and cleared through the shell without Explorer's own confirmation).
- **Magnification** - hovering the dock grows icons with a cosine falloff inside the centred pill; the live backdrop re-samples whenever the pill's rectangle changes. The easing is time-based (`DockMotion`), so the settle speed is identical at 60 Hz, 120 Hz and 144 Hz, and pressing an icon gives a small inward press cue.
- **Tooltip bubble** - hovering an icon for about 280 ms shows a macOS-style rounded name bubble with a small pointer above the icon, drawn inside the Dock's own layered window with a quick fade and upward slide. It follows the hovered icon while the row magnifies, does not take clicks, and follows the light/dark palette. Opening a context menu or hiding the Dock clears the tooltip and returns the row to rest.
- **Launch bounce** - clicking a pinned app or Finder that is not running makes its icon hop twice on a decaying curve (`DockBounce`) while the app starts.
- **Balanced length** - the pill has a configurable minimum width (`dock.minWidth`, default 480 DIP) so it keeps a long, professional silhouette; when fewer icons are present the gaps open up gently (capped) instead of leaving a short pill.
- **Left-click a pinned app** - launches it if it is not running; brings it forward if it is; minimises it when it is already the active app with one window; cycles windows when the app has several.
- **Left-click an unpinned running app** - same activation behaviour. The app stays unpinned until you choose **Pin to Dock**; it disappears from the dock when its last window closes.
- **Running indicator** - a dot under the icon marks a running app; the dot is brighter for the active window. Apps with several open windows show one dot per window (up to three) and their tooltip reads `App · N windows`.
- **Hover previews** - keep the pointer on a running app for a moment after its tooltip appears and a row of window cards floats above the Dock, one per open window, each with a live DWM thumbnail (`DwmRegisterThumbnail`), the window title, a close button and click-to-switch. Minimised windows show the app icon with a **Minimized** label, fail-safe placeholders appear when a thumbnail is unavailable, and the preview refreshes as windows open or close while the pointer stays on it.
- **Drag to reorder** - drag a pinned or running app icon along the Dock to rearrange it; the icon lifts with a slight scale and shadow, neighbours slide to make room, and dropping saves the new order to `settings.json`. Pressing `Esc` or losing capture cancels and restores the original order. Unpinned running apps dropped in a new slot become pinned there, and hidden pins keep their relative order.
- **Right-click an icon** - the context menu lists the app's open windows (active window checked, minimised windows marked) for one-click switching, followed by open a new window, close the window / all windows, pin or unpin, exit.
- **Right-click the dock background** - open Launchpad, reload the app catalogue, open `settings.json`, toggle **Start with Windows**, exit.
- **Fullscreen apps** - the dock hides while a fullscreen window covers the primary monitor and returns afterwards.
- Clicks outside the pill (including the transparent room reserved for magnification, tooltips and the shadow) pass through to the window underneath.
- **Placement** - centred horizontally on the work area with the pill's bottom edge `dock.bottomMargin` above the work area bottom; it re-centres when the work area changes (taskbar toggle, resolution or display-scaling change).
- Context menus (including the Trash menu) follow the same light/dark palette as the bar and Dock.

Pinned apps are matched to running windows by executable. Packaged apps are handled on a best-effort basis: Store Notepad running from `WindowsApps` matches the System32 alias by image name, and UWP-style apps hosted by `ApplicationFrameHost.exe` (Settings, Calculator, ...) are grouped by window title and matched by name.

### Desktop icons

When `desktop.autoTidyIcons` is true (the default), Harbor arranges the desktop icons on the shell's own grid about 1.5 seconds after startup (and again after a display or taskbar work-area change):

- It talks to the desktop's real `IFolderView` through COM interop: it reads Explorer's own icon spacing and the current grid phase (for example 95 x 102 px at 125% scaling; the fallback is 76 x 82 DIP scaled by the window DPI), plans a clean column-major grid on that spacing, keeps the existing grid anchor, skips cells that intersect the rectangle the Dock and its hover room occupy, and applies positions with `SelectAndPositionItems`. The result is read back and logged. It works with the desktop's existing icon view mode rather than changing it.
- Before the first tidy, the original positions of every icon are saved once to `%APPDATA%\Harbor\desktop-icons-backup.json` (keyed by the shell's parsing name, falling back to the display name). The backup is written through a flushed temporary file with atomic rename and validated when read (including `.tmp` recovery); a valid existing backup is never overwritten, so repeated launches and toggles stay idempotent. A damaged backup is preserved as a timestamped `desktop-icons-backup.json.corrupt-<UTC timestamp>` archive and the tidy that detects it leaves the icons untouched instead of overwriting it or arranging the desktop.
- It only changes icon presentation positions. It never deletes, renames, moves or modifies files or shortcuts, and it never hides desktop icons.
- **Restore Icon Layout** in the orb menu or tray menu puts every icon back where it was before Harbor's first tidy and turns `desktop.autoTidyIcons` off. The backup stays in place so the layout can be restored again, and icons are clamped to the current work area if the display became smaller. If the backup is unreadable, restore reports that no usable backup was found rather than guessing. **Tidy Desktop Icons** toggles the automatic tidy (and tidies immediately when enabled).
- The grid is planned around the current work area (below the menu bar's AppBar strip) and the Dock's reserved rectangle, so icons never overlap either; when the layout changes, icons are re-planned and the Dock area is left clear.

### Start with Windows

`general.startWithWindows` defaults to **false** (opt-in). On every launch Harbor reconciles it with the per-user registry value `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Harbor`:

- enabled - the value is set to the quoted path of the running executable (written only when it differs);
- disabled - the value is removed.

`scripts\install.ps1` does not write the Run key. Toggling **Start with Windows** in the tray menu or dock background menu (or setting `"startWithWindows": true` in `settings.json`) saves the setting and updates the registry on the next launch or immediately from the menu. Existing settings files that already contain `"startWithWindows": true` keep starting with Windows. Because Harbor registers whatever executable is running, a development build started with `dotnet run` would point Windows at the `bin\...` executable until you run the installed copy again.

### Second launch

Harbor is single-instance per Windows session (named mutex `Local\Harbor.Shell`). Starting `Harbor.exe` while it is already running does not open a second dock: the new process signals a named event (`Local\Harbor.Activate`) and exits; the running instance brings Launchpad to the foreground.

## Settings

On first run Harbor writes `%APPDATA%\Harbor\settings.json`; a log is kept at `%APPDATA%\Harbor\harbor.log`. Three backup files can live next to them: `taskbar-backup.json` (the native taskbar setup before Harbor first moved it), `desktop-icons-backup.json` (the desktop icon positions before Harbor first tidied them) and `appearance-backup.json` (the original Windows app/system light/dark values while a Harbor appearance switch is pending; removed when restored on exit or recovery). A small `taskbar-applied.marker` exists only while Harbor has the taskbar modified and backs up recovery evidence if the backup file is deleted while Harbor runs; it is removed on restore. Settings, taskbar and icon backups are written atomically through a flushed `.tmp` sibling; damaged files are kept as timestamped `*.corrupt-<UTC timestamp>` archives for inspection without overwriting older damaged copies.

```json
{
  "general": {
    "startWithWindows": false
  },
  "taskbar": {
    "autoHideNative": true
  },
  "menuBar": {
    "showWindowTrafficLights": true
  },
  "dock": {
    "styleVersion": 4,
    "iconSize": 32,
    "maxScale": 1.55,
    "spacing": 10,
    "padding": 12,
    "cornerRadius": 12,
    "bottomMargin": 2,
    "influenceRadiusMultiplier": 2.2,
    "hideOnFullscreen": true,
    "minWidth": 480
  },
  "launcher": {
    "iconSize": 72,
    "columns": 7,
    "blurBackdrop": true
  },
  "desktop": {
    "autoTidyIcons": true
  },
  "pinnedApps": [ ... ]
}
```

- `general.startWithWindows` - register Harbor in the current user's `Run` key (default `false`, opt-in). Settings files from Phase 1 have no `general` section; they inherit the default and are rewritten with the section added on first load.
- `taskbar.autoHideNative` - hide the native taskbar while Harbor runs: it is moved to the bottom edge, auto-hidden and its window is hidden so Harbor's bar owns the top edge (default `true`). Files without a `taskbar` section inherit `true`. The **macOS Desktop Mode** checkbox in the orb menu and tray menu writes this value; turning it off deactivates macOS desktop mode, shows the taskbar again and restores its original location, auto-hide state and work area, and dims the Living Orb until desktop mode is turned back on.
- `menuBar.showWindowTrafficLights` - draw the Close / Minimize / Zoom overlay over the foreground window's native caption (default `true`). Settings files that predate the menu bar have no `menuBar` section; they inherit the default and are rewritten with the section added. The tray menu toggle writes this value.
- `launcher.iconSize` (48-128 DIP) and `launcher.columns` (3-12) size the Launchpad grid.
- `launcher.blurBackdrop` - when `true` the dark scrim is a little more translucent so the desktop shows through; when `false` it is nearly opaque. It is a scrim, not a real blur (see Known limitations).
- `desktop.autoTidyIcons` - tidy the desktop icons on startup and after display/work-area changes (default `true`). Files without a `desktop` section inherit `true`. **Restore Icon Layout** sets it to `false`.
- `dock` geometry - the default layout is a slim, long macOS-style pill that sits almost on the bottom edge: 32 DIP icons (about 41 DIP pill height), 10 DIP base spacing, 12 DIP side padding, 12 DIP corners, 1.55 hover scale, a 2 DIP bottom margin and a 480 DIP minimum pill width (`minWidth`; 0 fits content), with tight vertical padding and a small running-dot strip. `minWidth` opens the gaps between icons (up to base spacing + 8 DIP) before leaving side room, so the row stays balanced. Settings files written before `dock.styleVersion` existed keep custom values, while a file still carrying an old default preset (52 icons / 10 spacing / 10 padding / 22 radius / 8 margin, 44 icons / 8 spacing / 8 padding / 18 radius / 4 margin, or 32 icons / 6 spacing / 7 padding / 12 radius / 2 margin) is migrated once to the current defaults; custom geometry is preserved. `pinnedApps` work as in Phase 1; File Explorer is built into the Dock as **Finder**.

Values are clamped to sane ranges when the file is loaded. Pins created by the dock (for example via **Pin to Dock**) are saved here; edit the file and restart Harbor to change geometry or Launchpad options. Changes made through the menus are written immediately. The menu bar always follows the Windows light/dark theme and does not need an entry here.

## How it works

- `src/Harbor.Core` - pure logic with no Windows dependencies: magnification/arrangement math (`DockLayout`), Dock motion easing (`DockMotion`), launch-bounce curve (`DockBounce`), Dock pin reorder merge (`DockOrder`), window-preview aspect fitting (`PreviewLayout`), Living Orb breathing/glow/flow/dim curves (`OrbMotion`), software frosted-glass blur (`DockBlur`), desktop icon grid planning (`DesktopIconLayout`, `GridRect`, `IconCell`), window filtering and grouping (`WindowFilter`), pin matching (`PinMatcher`), fullscreen detection geometry (`FullscreenDetector`), Launchpad search ranking (`AppSearch`), Launchpad grid paging and navigation (`LaunchpadGrid`), top-bar clock/date and active-window state (`TopBar`), system-indicator formatting, bucketing, tooltips and glyphs (`SystemStatus`), menu profile selection (`AppMenuProfiles`), traffic-light eligibility rules (`TrafficLightPolicy`), auto-start command formatting/matching (`StartupCommand`), settings JSON (`HarborSettings`), taskbar backup capture/validation/applied-state policy (`TaskbarBackup`), and timestamped corrupt-backup archive naming (`BackupArchive`). Covered by xUnit tests in `tests/Harbor.Core.Tests`.
- `src/Harbor.App` - WPF shell:
  - `TopBarWindow` - the 30 DIP layered menu bar (`WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`) at the top edge. It claims the top strip as an AppBar (`AppBarNative`), hosts the Living Orb button and Harbor menu at the left with the active app name and app menus, owns the right indicators, opens the shared menu popup (`BarMenuPopup`) and panel popup (`BarPopup`), and repaints its indicators from the shared `SystemStatusService` snapshot on timer/power/theme events. It feeds the orb its hover/press state, active (desktop-mode) state and light/dark theme, and forwards `WM_SETTINGCHANGE` so reduced-motion changes apply live. `IsOverlaySuppressed` tells the traffic-light overlay when a Harbor surface is open.
  - `Controls/HarborLivingOrb` - the vector-drawn Living Orb (`FrameworkElement`). `OnRender` paints a 24 DIP glass sphere from cached, frozen brushes and pens: a radial base, an outer glow gradient, three drifting translucent colour blobs, two flowing Bezier streams, a rotated glass highlight, a crisp specular dot, a dark inactive wash and a luminous gradient rim, all clipped to the sphere - no bitmaps, blur effects or extra dependencies. A render-priority `DispatcherTimer` advances the motion phase at 15 fps idle (about 30 fps while hovered, pressed or pulsing) using `OrbMotion` + `DockMotion` easing; it stops when the element is unloaded or not visible. When Windows' "Animation effects" setting is off (read live through `SPI_GETCLIENTAREAANIMATION` and high-contrast state), it snaps hover/press/active and draws one still frame (`OrbMotion.StaticTime`). Hover does not change layout size; it only scales the drawing inside the fixed 24 DIP slot.
  - `MenuBar/` - `BarPopup` is the acrylic popup engine: an exact-card layered window with rounded region (`BackdropNative.ApplyRoundedRegion`), a separate click-through shadow window (`BarShadowWindow`), fade/slide animations, anchor alignment, `Refit` while content changes size, press-exempt anchors, and a 45 ms dismissal poll for `Esc`, outside presses and deactivation. `BarMenuPopup` + `MenuListView` render menu items (glyphs, shortcuts, checkmarks, radio dots, submenus, disabled rows, hover tracking); `HarborMenuBuilder` (the orb menu: About This PC, Launchpad, Switch to Light/Dark Appearance, macOS Desktop Mode, Tidy Desktop Icons, Restore Icon Layout, Open Settings File, system/power actions and Quit Harbor) / `CuratedMenus` / `LiveMenuReader` / `DesktopShellMenu` supply the items (`DesktopShellMenu` reads the desktop's real `IContextMenu` asynchronously and falls back to Refresh / Open File Explorer / About Harbor). `WindowCommands` posts window commands and sends verified shortcuts to the foreground app. `ControlCenterPanel`, `WifiPanel`, `BluetoothPanel`, `VolumePanel` and `BatteryPanel` are code-built panels over shared `PanelUi` helpers, driven by `PanelState`. `TrafficLightsWindow` is the foreground-window overlay described above.
  - `Interop/` - P/Invoke: `NativeMethods` (windows, DWM bounds/cloaking, DPI, `WM_SYSCOMMAND`, token elevation, input language messages, power status, primary work area), `DwmThumbnailNative` (live DWM window thumbnails for Dock hover previews), `AppBarNative` (top-strip AppBar registration), `DesktopIconNative` (`IFolderView`, `IEnumIDList`, `ILClone`, `SHGetNameFromIDList`), `BackdropNative` (`SetWindowCompositionAttribute` acrylic + rounded window regions), `MagnifierNative` (hidden Magnification API capture control), `MenuNative` (menu reading, `WM_COMMAND`), `ShellMenuNative` (desktop `IShellView`/`IContextMenu`), `StockIconNative` (Recycle Bin icon extraction), `AudioInterop` (Core Audio COM), `WindowEnumerator` / `ProcessInspector` / `ShortcutResolver`.
  - `Services/` - `ThemeService` follows and toggles Windows' light/dark app theme, broadcasts `WM_SETTINGCHANGE` and keeps the application-level tooltip/context-menu resources in sync; `AppearanceGuard` records the original `AppsUseLightTheme` / `SystemUsesLightTheme` values in `appearance-backup.json` and restores them only if Harbor's written value is still in effect; `AtomicFile` implements the flushed temp-file + atomic-rename writer used by settings and backups; `DockBackdrop` runs the Dock's hidden magnifier sample, blur and reusable bitmap pipeline on a dedicated capture thread; `SystemStatusService` publishes one event-driven snapshot (foreground keyboard layout, Wi-Fi/Ethernet state, battery state, volume/mute) that the bar and panels read, backed by `AudioService`, `WifiService`, `RadioService`, `BluetoothService` and `BrightnessService`; `TaskbarService` saves the one-time taskbar backup (never from Harbor's already-modified registry state), validates and recovers `.tmp` backups, moves the native taskbar to the bottom and auto-hides it with an `SHAppBarMessage` work-area update, hides its window with `ShowWindow(SW_HIDE)`, re-hides it from a cached-handle watchdog, and restores the original setup (or a safe default when recovery has no usable backup) on exit, when the option is turned off, or from `--restore-taskbar`; `RecycleBinService` queries, opens and empties the Recycle Bin for the Dock's Trash; `DesktopIconService` reads and repositions desktop icons through `IFolderView` with its one-time backup/restore; `SystemActions` runs sleep / lock / shutdown commands. `AppCatalogService` scans Start-menu `.lnk` files and resolves icons via `IShellLink` + `PrivateExtractIcons`/`SHGetFileInfo`; `ShellLauncher` starts apps with `Process.Start` and `UseShellExecute` and brings Settings to the front.
  - `Dialogs/` - `HarborDialog` (shared themed modal window: restores foreground to the previous app, `Esc`/`Enter` handling), `AboutDialog` ("About This PC") and `ConfirmDialog` (destructive confirmations, Cancel by default).
  - `DockWindow` + `DockBackdrop` - the Dock is a transparent, borderless, topmost, no-activate layered tool window anchored to the work-area bottom; a custom panel (`DockStrip`) arranges the icon elements and the divider each frame while magnifying, applying the launch bounce to the clicked icon; the window paints the live blurred backdrop (or the opaque fallback) clipped to the pill's anti-aliased rounded corners, the tinted glass gradient, themed border, soft shadow ring and the macOS-style tooltip bubble above the hovered icon. `DockBackdrop` keeps a hidden, transparent `Magnifier` control on its own thread sampling the physical pill rectangle with the Dock window excluded, expands edge-clamped samples to the blur margin, runs `DockBlur` and hands the result to the UI thread as a `WriteableBitmap` whenever the pixels change. `DockItemElement` paints each icon and its running dots (one to three for multi-window apps), handles hover/press and drag-to-reorder pointer capture, the Trash item uses the shell's Recycle Bin icon, and the fixed Finder/Launcher items use built-in vector icons from `IconService` (Finder maps to File Explorer windows and Launcher opens Launchpad). `DockPreviewWindow` is a separate opaque, non-activating rounded tool window that shows the live DWM thumbnail cards above the Dock (DWM thumbnails cannot target a layered window); `DwmThumbnailNative` wraps `dwmapi.dll`. A `WM_NCHITTEST` hook returns `HTTRANSPARENT` outside the pill and icons so transparent pixels pass clicks through.
  - `LaunchpadWindow` - a full work-area topmost overlay. Tiles are drawn by a lightweight `FrameworkElement` (`LaunchpadTile`) in a `UniformGrid`; selection lives on the window, so the search box keeps keyboard focus while the window-level `PreviewKeyDown` handles arrows, paging, `Enter` and `Esc`. Typography uses the same embedded Inter face as the bar and popups.
  - `WindowTrackerService` polls top-level windows (`EnumWindows` + DWM cloaking checks) every 750 ms and after actions. It also hands foreground back to the topmost real app window if closing the active window left Windows activating Harbor's own no-activate dock or top bar, and includes window titles in its change signature so dock menus follow document/tab changes.
  - `AutoStartService` reads/writes `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Harbor` (per-user, never elevated). `SettingsStore` loads/saves `settings.json` through `AtomicFile`. `TrayIconService` uses WinForms `NotifyIcon` for the notification-area icon and a WPF `ContextMenu` styled like the dock for its menu.
  - `Assets/Fonts/` - embedded Inter Regular / Medium / SemiBold (SIL Open Font License 1.1). `Themes/MenuBarIcons.xaml` - the monochrome bar icons (the former Apple logo geometry is removed; the orb is painted by `HarborLivingOrb`).
- Single instance: named mutex `Local\Harbor.Shell` plus named events `Local\Harbor.Activate` and `Local\Harbor.Exit`. The first instance listens on a background thread: `Local\Harbor.Activate` (a normal second launch) opens Launchpad on the UI thread, while `Local\Harbor.Exit` (`Harbor.exe --exit`) shuts down cleanly and restores the taskbar and appearance. `Harbor.exe --restore-taskbar` first asks any running instance to exit cleanly, then restores the taskbar (backup or safe fallback) and appearance without starting the shell; the standalone `scripts\restore-harbor.ps1` performs the same recovery using only PowerShell if Harbor.exe or its UI cannot launch, and can stop a hung Harbor after the clean-exit timeout.
- `scripts\harbor-recovery.ps1` holds the shared recovery helpers used by `install.ps1`, `uninstall.ps1` and `restore-harbor.ps1`; `install.ps1` copies both recovery scripts next to the installed executable. GitHub Actions workflows pin third-party actions to full-length commit SHAs, enforced by a regression test.
- No network calls, no telemetry, no background services, no elevation. Built-in Windows tools are launched by absolute path (`%SystemRoot%\System32\...`, `%SystemRoot%\explorer.exe`), never a bare command name looked up on `PATH`. Registry writes are limited to documented per-user HKCU values (taskbar location/auto-hide backed up to `taskbar-backup.json`, app light/dark theme backed up to `appearance-backup.json`, Run key only when Start with Windows is enabled), with originals restored on exit/recovery, and never touch security policy or machine-wide keys.

## Known limitations

- Only the primary monitor is used; window detection/grouping, fullscreen hiding, the menu bar, the traffic-light overlay, Launchpad and the taskbar/desktop-icon management are all primary-monitor oriented.
- **Hiding the native taskbar is presentation-only**: Harbor moves it to the bottom edge, turns on auto-hide and hides its window with `ShowWindow(SW_HIDE)`; Explorer is never terminated, patched or injected. While hidden the taskbar does not slide up on bottom-edge hover, `Win+T` has no visible effect and the tray icon / overflow flyout is unreachable; the Windows key still opens the Start menu because it is never hooked. Use **macOS Desktop Mode** in the orb menu (or tray menu when visible) or **Quit Harbor** to restore it; exiting Harbor normally restores the saved original setup.
- If Harbor is force-killed (for example from Task Manager) or Windows terminates it unexpectedly while the taskbar is hidden, the hidden taskbar window stays hidden until recovery runs. The saved backup is kept, so run `Harbor.exe --restore-taskbar`, `scripts\restore-harbor.ps1`, the **Restore Harbor** Start menu shortcut, or launch Harbor again and quit normally; Explorer restart or sign-out also brings the taskbar back. Normal exit, Windows sign-out/shutdown, `Harbor.exe --exit` and `uninstall.ps1` restore the taskbar and appearance cleanly; `install.ps1` / `uninstall.ps1` / `restore-harbor.ps1` prefer that clean exit and restore the backups directly only if a force-stop is unavoidable. Harbor's watchdog re-hides the taskbar within a second if the shell shows it again while desktop mode is on. Backups and settings are written through a flushed `.tmp` file and atomic rename, a valid `.tmp` is recovered if the main file is missing or damaged, and corrupted backups are validated out and preserved as timestamped `.corrupt-<UTC timestamp>` archives.
- If the taskbar backup is missing (for example deleted) and the taskbar is still hidden, emergency recovery shows it and resets it to a safe bottom, auto-hide-off layout. If the taskbar backup is missing **and** the taskbar is already visible (for example after a restart) while the taskbar registry values still look bottom + auto-hide, Harbor cannot distinguish that from a user who chose that setup themselves; it leaves the visible taskbar alone rather than risk changing a healthy system's preference. The user can turn auto-hide off in Windows Settings, or deleting the backup while Harbor is running will normally leave the hidden window as evidence for recovery. A backup that existed at Harbor's first run is the only way to recover the exact original edge/auto-hide after the backup is lost.
- The taskbar backup records the setup at Harbor's first run. If you later change the taskbar's own position/auto-hide in Windows Settings while Harbor is running, the orb/tray **macOS Desktop Mode** toggle still uses Harbor's settings and exit restores the saved backup. An actual power cut/BSOD cannot run process or session-ending handlers; on the next start Harbor finds either the complete old/new file or a valid `.tmp` sibling and recovers the taskbar from the backup/emergency path. This has not been verified on real hardware power loss and should not be treated as a guarantee beyond what the atomic-write and recovery design provide.
- Blur depends on Windows "Transparency effects". When transparency is off Harbor paints opaque themed surfaces instead. The bar and popups rely on Windows' own acrylic, which in some virtual machines/remote sessions (or Windows builds where the acrylic attribute renders flat) looks solid even though it is applied; the Dock renders its own live frosted glass from screen samples instead, so it keeps real background blur wherever the Magnification API is available and falls back to its opaque themed pill otherwise. The Dock's backdrop updates a few times per second (faster while the pixels behind it are changing, slower when static) rather than on every compositor frame.
- Desktop icon tidying relies on Explorer's desktop `IFolderView`/`IShellView`. If Explorer's desktop view is unavailable, or the icons cannot all fit on the planned grid, Harbor logs the reason and leaves the layout untouched. Third-party desktop-icon managers or a custom icon spacing can change what Explorer accepts. The tidy keeps the current icon view mode and never touches files or hides icons. If the icon backup is damaged, the detecting tidy leaves icons untouched and preserves the damaged file as a timestamped `.corrupt-<UTC timestamp>` archive; restore reports that no usable backup was found until a new layout is backed up.
- The Dock's soft shadow sits inside its own window, so its bottom edge is clipped by the screen edge when the Dock is near the bottom; this is deliberate and matches how a Dock normally hugs the edge.
- Store/UWP app grouping uses window titles as a heuristic; two frame-hosted apps with identical titles would merge into one dock item.
- Start-menu catalogue scans classic `.lnk` files only; pure UWP entries (notably Settings, which is built in) do not appear unless a classic shortcut exists.
- The Launchpad backdrop is a semi-transparent dark scrim, not a live blur of the desktop; `launcher.blurBackdrop` only adjusts its opacity.
- Live app menus cover classic Win32 `HMENU` windows. Modern apps that draw their own title bar show the curated menus instead: real shortcuts and window commands, not the app's full internal menu tree (for example there is no Chromium "Profiles" or "Extensions" menu, and items that depend on app state are always enabled). The generic fallback sends standard shortcuts, which an app may ignore.
- The traffic-light overlay only targets windows with a native caption and skips custom-title-bar apps, elevated windows, maximized windows under the menu bar, and windows on other monitors. It sits over the left end of the caption, so it covers the target window's small icon and, on dialogs with short captions, the first letters of the title. Turning it off is one click in the tray menu.
- Wi-Fi can join networks that already have a saved profile; any other network hands off to the Windows network flyout for the password or terms. The Wi-Fi list is whatever Windows reports after a scan and can take a few seconds to settle.
- Bluetooth lists paired devices only; pairing, unpairing and connecting new devices happen in Settings (`Manage devices…`).
- Brightness works only on displays that expose WMI brightness controls (typically laptop panels); on other displays the slider is hidden.
- The appearance switch in Control Center flips the Windows app + system light/dark theme, not just Harbor, because Harbor follows the Windows theme. Harbor saves the original values before its first switch and restores them on exit/recovery if Windows still has the value Harbor wrote; if you change the theme in Windows Settings while Harbor is running, your new choice is kept and the backup is dropped.
- Battery life estimates come from Windows (`GetSystemPowerStatus`) and are often unavailable while the estimate is still being calculated, for example right after unplugging or during heavy use.
- The top bar and dock both hide in fullscreen and the dock hides while Launchpad is open; the bar stays visible over Launchpad.
- The tray icon's position (taskbar vs. overflow flyout) is controlled by Windows, not by Harbor, and the icon is hidden along with the native taskbar while **macOS Desktop Mode** is on (use the orb menu instead). Left click and double click both open Launchpad because the overflow flyout reports both clicks the same way.
- Menus and panels dismiss when the foreground changes, so they close if another app (or a tool that activates windows) takes focus.
- Per-app volume, media controls, CPU / memory meters, a settings window and third-party tray icons (sync, updates, overflow) are not shown yet.

## License

MIT - see [LICENSE](LICENSE).
