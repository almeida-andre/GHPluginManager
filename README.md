# GRID GH Plug-in Manager

A desktop app (WPF, .NET Framework 4.8) that lists the Rhino `.rhp` and Grasshopper `.gha` plug-ins on this computer,
for each installed Rhino (7, 8, 9), before Rhino starts. It is the Rhino sibling of the GRID Add-in Manager for Revit.

**Phase 1 (this version) is read-only.** It shows:

- every plug-in and the Rhino versions that load it, struck through where a `.noN` marker turns it off;
- where it came from: Package Manager (Yak), copied by hand, a vendor installer, or McNeel;
- the active package version, older versions left on disk, and an `.rhp` that Rhino registered from an older copy;
- duplicates (the same `.gha` name loaded twice by one Rhino) and registered `.rhp` files that are gone;
- example files (`.gh`, `.ghx`, `.3dm`) and folders named example / sample / demo / tutorial / exercise, with a button
  that opens the folder.

Turning plug-ins on and off comes in Phase 2.

## Where it looks

| What | Where | Rhino |
|---|---|---|
| Installed Rhinos | `HKLM\SOFTWARE\McNeel\Rhinoceros\<v>.0\Install` (the `Rhino.exe` it names must exist and be that version) | |
| Yak packages | `%APPDATA%\McNeel\Rhinoceros\packages\<v>.0\<Name>\<version>\`; `manifest.txt` names the active version, `manifest.yml` the rest | that version |
| Hand-copied `.gha` | `%APPDATA%\Grasshopper\Libraries` (each top folder is one plug-in), `.ghlink` targets, developer folders in `grasshopper_kernel.xml` | all |
| `.rhp` | `HKCU` and `HKLM` `SOFTWARE\McNeel\Rhinoceros\<v>.0\Plug-Ins\<guid>` (`Name`, `LoadMode`, `DirectoryInstall`, `UpdateURL`, `PlugIn\FileName`) | that version |

Grasshopper skips `X.gha` when `X.no6` (Rhino 7 and 8.0–8.7), `X.no8` (Rhino 8.8+) or `X.no9` (Rhino 9) sits next to it.
`.ghuser` and `.ghpy` files always load; they are listed for information only.

## Use

- Start Menu › **GRID GH Plug-in Manager** (after `.\build.ps1`).
- `Grid.GhPluginManager.exe --scan-report x.tsv` writes everything it finds to a tab-separated file and exits.

## Build

```powershell
$env:DOTNET_CLI_UI_LANGUAGE='en'; .\build.ps1 -NoInstall -Tests -Sandbox
```

- Builds the app, runs the xUnit tests (scanners on temporary folders and a fake registry) and saves one PNG per sandbox
  scenario to `%TEMP%\Grid.GhPluginManager-sandbox`.
- `.\build.ps1` alone installs to `%LOCALAPPDATA%\Programs\Grid.GhPluginManager\` with Start Menu and desktop shortcuts.
- Build output goes to `%LOCALAPPDATA%\RhinoPlugins\build\Grid.GhPluginManager\`, outside OneDrive.

## Layout

```
src/GhPluginManager/Core   scanners, model, generic file/elevation code (no WPF; compiled into the tests)
src/GhPluginManager/UI     the window (also drawn by the sandbox)
src/GhPluginManager/App    entry point, --scan-report, ProcessElevator (Phase 2)
tests/                     xUnit, net8.0-windows, Core files linked
sandbox/                   the window on a fake computer; --snapshot FOLDER, --real FOLDER
```
