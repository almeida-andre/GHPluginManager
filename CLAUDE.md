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
  The one rename: a plug-in's `.ghuser`/`.ghpy` (alone or next to its `.gha`/`.rhp`) go `X.ghpy` ↔ `X.ghpy.disabled`
  (no marker stops those); in a shared folder (Libraries) the whole plug-in then switches every Rhino together
  (`PluginEntry.SwitchesAllRhinos`).
- `.rhp` changes are refused while that Rhino runs (Rhino writes its plug-in settings when it closes).
- Anything elevated goes through `Core/PathGuard.cs`: only create/delete a small `.no6`–`.no9` next to an existing
  `.gha`, or rename `X.ghuser`/`X.ghpy` ↔ the same name + `.disabled` in place; full local path, no links. Registry operations never run elevated (another account's HKCU).
- Network: only `YakUpdateChecker.FetchFromServer` (GET yak.rhino3d.com/versions/<name>, package names only), cached
  24 h. Tests and the sandbox give it a fake server; never let them go online.
- The load check (`src/GhPluginManager.Capture`, net48, RhinoCommon 7 NuGet at compile time only) only reads and
  writes its own `loaded\rhino-<major>.json`. It shares `Core/LoadedSession.cs` and `AtomicFile.cs` by link, so those
  two files must stay plain (no PluginEntry, no WPF). Grasshopper is read by reflection: no GH reference.
- Core and UI hold no Rhino types. Registry access goes through `IRegistryReader` / `IRegistryWriter`
  (`WindowsRegistry`, `MemoryRegistry`).
- Files the app writes: `AtomicFile.TempFor` then `AtomicFile.ReplaceWith`.
- No NuGet runtime DLLs. UI text in English, house style in `UI/Theme.xaml`.

## Findings on André's machine (2026-12-10)

- `HKLM\...\8.0\Install` points at Rhino 9's exe (Rhino 8 uninstalled): `RhinoInstall` checks the exe's major version.
- `HKCU\...\8.0\Plug-Ins` still has 35 entries; versions that are not installed are not scanned.
- Registry `FileName` is often relative to `Default Plug-ins Folder`; HKCU and HKLM both list most McNeel plug-ins.
- Rhino 9 registered `RavenPingu.Rhino.rhp` from raven 2.4.32 while 2.4.35 is active (shown as a note).
- Load check: Rhino 7.38 and 9.1 load it from the packages folder with no registry step. In a Rhino started by the
  Rhino MCP, `RhinoApp.Idle` never fires: the plug-in also writes from a 20 s timer. The MCP loads Grasshopper's DLL
  without the Grasshopper `.rhp`, so that `.rhp` reads "not loaded" there. Real GH session: Biomorpher 0.7.1 and
  Plankton 0.4.3 fail to load in Rhino 9 (shown as notes).
- Some Libraries folders and packages hold only `.ghuser` / `.ghpy`: listed as "GH objects". Proven on Rhino 9.1
  (2026-12-11, Docofossor_0904.ghpy, 38 components): neither `X.no9` nor `X.ghpy.no9` stops it loading; renamed to
  `X.ghpy.disabled` it does not load (2218 → 2180 components).
