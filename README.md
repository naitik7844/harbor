# Harbor

A personal, open-source macOS-style dock for Windows 11 — built as a native WPF app (.NET 9) that runs alongside the Windows taskbar. No admin rights, no DLL injection, no Explorer patching, no network access.

> Harbor is an independent project. It is not affiliated with, endorsed by, or sponsored by Apple, and it ships no Apple assets or branding.

## Status

**Phase 1 — Foundation + Dock** is implemented.

| Phase | Scope | Status |
| --- | --- | --- |
| 1 | Solution layout, core layout/filter logic, Dock window alongside the native taskbar, pinned + running apps, settings persistence | Done |
| 2 | Top menu bar (clock, active app controls) + Launchpad app grid with search | Planned |
| 3 | System status, settings UI | Planned |
| 4 | Polish, packaging, CI hardening, publish | Planned |
| Later (opt-in) | Hide native taskbar, classic-app menus via UI Automation, tray icon forwarding | Planned |

Phase 1 targets the primary monitor. The Windows taskbar stays visible and untouched.

## Requirements

- Windows 11 (x64)
- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) to build; the .NET 9 Desktop Runtime to run a published build

## Build, run, test

```powershell
# from the repository root
dotnet test
dotnet run --project src\Harbor.App
```

To publish a single-file build (requires the .NET 9 Desktop Runtime on the target machine):

```powershell
dotnet publish src\Harbor.App\Harbor.App.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
```

Harbor currently has no tray icon. To stop it, right-click the dock background and choose **Exit Harbor**, or close the `Harbor Dock` window (for example with `taskkill /im Harbor.exe`).

## Using the dock

- **Magnification** — hovering the dock grows icons with a cosine falloff; the pill widens and stays centred.
- **Left-click a pinned app** — launches it if it is not running; brings it forward if it is; minimises it when it is already the active app with one window; cycles windows when the app has several.
- **Left-click an unpinned running app** — same activation behaviour. The app stays unpinned until you choose **Pin to Dock**; it disappears from the dock when its last window closes.
- **Running indicator** — a dot under the icon marks a running app; the dot is brighter for the active window.
- **Right-click an icon** — open a new window, close the window / all windows, pin or unpin, exit.
- **Right-click the dock background** — reload the app catalogue, open `settings.json`, exit.
- **Fullscreen apps** — the dock hides while a fullscreen window covers the primary monitor and returns afterwards.
- Clicks outside the pill (including the transparent room reserved for magnification) pass through to the window underneath.

Pinned apps are matched to running windows by executable. Packaged apps are handled on a best-effort basis: Store Notepad running from `WindowsApps` matches the System32 alias by image name, and UWP-style apps hosted by `ApplicationFrameHost.exe` (Settings, Calculator, …) are grouped by window title and matched by name.

## Settings

On first run Harbor writes `%APPDATA%\Harbor\settings.json`; a log is kept at `%APPDATA%\Harbor\harbor.log`.

```json
{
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

`launcher` settings are reserved for Phase 2. Values are clamped to sane ranges when the file is loaded. Pins created by the dock (for example via **Pin to Dock**) are saved here; edit the file and restart Harbor to change dock geometry. Changes made through the context menus are written immediately.

## How it works

- `src/Harbor.Core` — pure logic with no Windows dependencies: magnification/arrangement math (`DockLayout`), window filtering and grouping (`WindowFilter`), pin matching (`PinMatcher`), fullscreen detection geometry (`FullscreenDetector`), Launchpad search ranking (`AppSearch`), settings JSON (`HarborSettings`). Covered by xUnit tests in `tests/Harbor.Core.Tests`.
- `src/Harbor.App` — WPF shell: a transparent, borderless, topmost, no-activate tool window (`DockWindow`) positioned inside `SystemParameters.WorkArea`. A custom panel (`DockStrip`) arranges icon elements each frame while magnifying. Win32 and shell interop live under `Interop/` and `Services/`: `EnumWindows` + DWM cloaking checks for running apps, `PrivateExtractIcons`/`SHGetFileInfo` for shell icons, `IShellLink` COM resolution for Start-menu shortcuts, and `Process.Start` with `UseShellExecute` for launching.
- The dock window is layered (`AllowsTransparency`) and only paints inside the pill and its icons, so Windows hit-testing passes clicks through everywhere else. A `WM_NCHITTEST` hook returns `HTTRANSPARENT` outside the pill as a second line of defence.
- One instance per Windows session (named mutex `Local\Harbor.Shell`).
- No network calls, no telemetry, no background services, no elevation.

## Known limitations

- Only the primary monitor's dock is shown; window detection/grouping and fullscreen hiding are primary-monitor oriented.
- Store/UWP app grouping uses window titles as a heuristic; two frame-hosted apps with identical titles would merge into one dock item.
- Start-menu catalogue scans classic `.lnk` files only; pure UWP entries (notably Settings, which is built in) do not appear unless a classic shortcut exists.
- Launchpad, the top bar, system status and a settings UI are not part of Phase 1.
- Tooltip and context-menu styling is deliberately lightweight to stay close to the dock's visual language.

## License

MIT — see [LICENSE](LICENSE).
