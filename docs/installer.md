# Per-user Windows installer

WindowTabs remains available as the original portable single executable. The local
installer adds a conventional per-user installation without requiring administrator
rights or a third-party packaging tool.

Build it from the repository root:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File packaging/Build-Installer.ps1 -Version 2026.11.27
```

The script builds the standalone Release executable with the same version, checks its
embedded version, compiles `artifacts/WindowTabs-Workspace-Edition-<version>-Setup.exe`,
and runs package, isolated-install and isolated-uninstall probes. The probes never start
WindowTabs, write uninstall registry entries or create real shortcuts. Their hashes and
results are recorded in `artifacts/installer-manifest.json`.

The interactive installer:

- installs for the current user under `%LocalAppData%\Programs\WindowTabs Workspace Edition`;
- creates a Start menu shortcut and an entry in Windows **Installed apps**;
- embeds the exact verified `WindowTabs.exe` and the MIT license;
- replaces each installed payload file atomically during an update; the installer does
  not claim package-wide rollback if a later shortcut or registry operation fails;
- refuses to overwrite or uninstall the installed executable while that exact copy of
  WindowTabs is running, and never closes applications itself;
- keeps `%AppData%\WindowTabs` settings and workspace data during uninstall.

The setup executable is unsigned. Windows may therefore show the normal SmartScreen
warning for a locally built application. Code signing is a separate release operation.
`artifacts/` is intentionally ignored and installer binaries must not be committed.
