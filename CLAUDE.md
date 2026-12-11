# GRID GH Plug-in Manager: notes for Claude

What it is: a WPF (.NET Framework 4.8) desktop app that lists Rhino `.rhp` and Grasshopper `.gha` plug-ins per Rhino
version (7, 8, 9), before Rhino starts. Rhino sibling of `C#\AddinManager`, whose generic Core (FileOps, ChangeRunner,
OpsFile, ChangeLog, Profiles, TextFilter, NameKey, AtomicFile), ProcessElevator, Theme and sandbox harness were copied
here. User docs and folder layout: `README.md`. Plan: `~\.claude\plans\assim-como-o-addinmanager-*.md`.

## Build and check

- `$env:DOTNET_CLI_UI_LANGUAGE='en'; .\build.ps1 -NoInstall -Tests -Sandbox`, then look at the PNGs in
  `%TEMP%\Grid.GhPluginManager-sandbox`.
- Real machine, read only: `Grid.GhPluginManager.exe --scan-report x.tsv`; sandbox `--real FOLDER` for pictures.

## Rules

- **What the app may change (Phase 2):** `.noN` markers next to a `.gha` (`ChangePlanner`), and the HKCU value
  `...\<v>.0\Global Options\Plug-ins\<guid>\LoadProtection` ("2" = off, removed = on). Nothing else of Rhino's:
  never `settings-Scheme__*.xml`, never `Plug-Ins\<guid>\LoadMode`, never rename or delete a `.gha`/`.rhp`.
- `.rhp` changes are refused while that Rhino runs (Rhino writes its plug-in settings when it closes).
- Anything elevated goes through `Core/PathGuard.cs`: only create/delete a small `.no6`–`.no9` next to an existing
  `.gha`, full local path, no links. Registry operations never run elevated (another account's HKCU).
- Network: only `YakUpdateChecker.FetchFromServer` (GET yak.rhino3d.com/versions/<name>, package names only), cached
  24 h. Tests and the sandbox give it a fake server; never let them go online.
- Core and UI hold no Rhino types. Registry access goes through `IRegistryReader` / `IRegistryWriter`
  (`WindowsRegistry`, `MemoryRegistry`).
- Files the app writes: `AtomicFile.TempFor` then `AtomicFile.ReplaceWith`.
- No NuGet runtime DLLs. UI text in English, house style in `UI/Theme.xaml`.

## Findings on André's machine (2026-12-10)

- `HKLM\...\8.0\Install` points at Rhino 9's exe (Rhino 8 uninstalled): `RhinoInstall` checks the exe's major version.
- `HKCU\...\8.0\Plug-Ins` still has 35 entries; versions that are not installed are not scanned.
- Registry `FileName` is often relative to `Default Plug-ins Folder`; HKCU and HKLM both list most McNeel plug-ins.
- Rhino 9 registered `RavenPingu.Rhino.rhp` from raven 2.4.32 while 2.4.35 is active (shown as a note).
- Some Libraries folders and packages hold only `.ghuser` / `.ghpy` (always load): listed as "GH objects".
