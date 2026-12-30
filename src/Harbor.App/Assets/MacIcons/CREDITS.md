# macOS-style icon assets

These PNG icons are bundled from the following MIT-licensed icon projects and
trimmed to 256×256 for Harbor:

- **donavon/big-sur-icons** — https://github.com/donavon/big-sur-icons
  - `Brave.png`, `Chrome.png`, `Slack.png`, `VSCode.png`
  - Copyright (c) 2020 Donavon West — see `LICENSE-donavon.txt`
- **moneko-o/BigSur-icon** — https://github.com/moneko-o/BigSur-icon
  - `AndroidStudio.png`, `Docker.png`, `Edge.png`, `Excel.png`, `Figma.png`,
    `GitHub.png`, `OneDrive.png`, `OneNote.png`, `PowerPoint.png`,
    `PythonIdle.png`, `RemoteDesktop.png`, `Steam.png`, `TorBrowser.png`,
    `VLC.png`, `WeChat.png`, `Word.png`
  - Copyright (c) 2022 Moneko — see `LICENSE-moneko.txt`
- **Harbor-generated tiles**
  - `Python.png`, `PythonDocs.png` — Big Sur-style tiles drawn for Harbor and
    composited with the Python logo (https://www.python.org/community/logos/),
    a trademark of the Python Software Foundation.
  - `GitBash.png`, `GitCmd.png`, `GitGui.png` — Git for Windows mark on Big Sur
    tiles with terminal/console/GUI badges so the three tools are easy to tell
    apart.
  - `NodeCmdPrompt.png`, `NodeInstallTools.png` — Node.js hexagon / install
    glyph on Big Sur tiles for Node.js's Start-menu tools.
  - `AmdBugReport.png` — bug-report tile so AMD Bug Report Tool does not look
    identical to AMD Software: Adrenalin Edition.

Apps without a bundled icon (including pgAdmin 4, Stack Builder, SQL Shell and
Reload Configuration, which keep their own distinct icons) are automatically
wrapped in Harbor's own Big Sur style rounded tile with a tinted background,
glass highlight and soft shadow.
