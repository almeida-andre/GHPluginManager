# GRID GH Plug-in Manager

A desktop app (WPF, .NET Framework 4.8) that lists the Rhino `.rhp` and Grasshopper `.gha` plug-ins on this computer,
for each installed Rhino (7, 8, 9), before Rhino starts. It is the Rhino sibling of the GRID Add-in Manager for Revit.

![The GH Plug-in Manager window](docs/window.png)

It shows:

- every plug-in and the Rhino versions that load it, struck through where it is off;
- where it came from: Package Manager (Yak), copied by hand, a vendor installer, or McNeel;
- the active package version, older versions left on disk, and an `.rhp` that Rhino registered from an older copy;
- duplicates (the same `.gha` name loaded twice by one Rhino) and registered `.rhp` files that are gone;
- example files (`.gh`, `.ghx`, `.3dm`) and folders named example / sample / demo / tutorial / exercise, with a button
  that opens the folder.

## Turning plug-ins on and off

Each Rhino version that has plug-ins gets its own column (**RHINO 7**, **RHINO 9**) with one switch per row: green
with a filled dot = loads there, grey with an empty dot = off, amber = partly off, red = registered but the file is
missing; empty where the plug-in is not installed for that Rhino. Click a switch to stage the opposite state (black
outline until Apply); **Apply** writes all pending changes, **Discard** forgets them. Changes take effect the next
time Rhino starts.

- **Several at once:** select rows with Ctrl+click or Shift+click (Ctrl+A for all), then click a switch in one of the
  selected rows: every selected row gets the same state in that Rhino. Or click a column title (**RHINO 9 ▾**) for
  *Turn selected on/off* (all rows shown when none is selected).
- **Path:** click the path in *Status and location* to open the folder in Explorer.

| Part | Off | On | Proven |
|---|---|---|---|
| `.gha` | creates `X.no6` / `X.no8` / `X.no9` next to every `.gha` of the plug-in (for that Rhino) | deletes that marker | Rhino 9.1: Heron skipped with the marker, loaded without it |
| `.ghuser` / `.ghpy` (alone, or next to the plug-in's `.gha` / `.rhp`) | renames each to `X.ghpy.disabled`; in Libraries this turns the plug-in off in **every** Rhino at once (one click stages all versions, markers included) | renames back | Rhino 9.1: Docofossor's 38 components gone when renamed (a marker did nothing) |
| `.rhp` | `HKCU\SOFTWARE\McNeel\Rhinoceros\<v>.0\Global Options\Plug-ins\<guid>` `LoadProtection` = `"2"` (what Options › Plug-ins writes) | removes the value | Rhino 9.1: not loaded, not even by one of its commands |

- Nothing is moved, renamed or deleted except markers and the `.disabled` rename of user objects. The app's markers contain the text `Grid.GhPluginManager`; it
  asks before deleting a marker another tool wrote (Cigarra, for example).
- `.rhp` changes wait while that Rhino is running: Rhino writes its plug-in settings when it closes. Markers apply anyway.
- Markers in Program Files or ProgramData ask for administrator permission once per Apply. The elevated copy only
  creates or deletes `.noN` files next to an existing `.gha` (`Core/PathGuard.cs`).
- When a Yak update brings a turned-off package back on (the new version folder has no marker), the window stages it
  off again; you still click Apply.
- Every change is logged in `%LOCALAPPDATA%\Grid\GhPluginManager\changes.log`; deleted markers are copied to `backup\`.

### Profiles

- The panel on the right (bookmark button to show or hide it; it opens by itself once a profile exists) saves named sets of on/off states to
  `%APPDATA%\Grid\GhPluginManager\profiles.json`.
- **Save shown as new profile** / **Update** keep the state of every switchable cell of the rows shown, in the Rhino
  versions chosen (filters apply; a pending change counts as its new state).
- **Load** stages only the cells that differ from what the window shows; plug-ins and Rhino versions the profile does
  not name are left alone, and a partly-off plug-in saved as on stays partly off. Nothing is written until Apply.
  The status line says how many changes were staged and how many items are not installed now.
- **Rename** and **Delete** (asks first) work on the selected profile.

## Updates

- **Check updates** asks `https://yak.rhino3d.com/versions/<name>` (public, no account; only package names are sent)
  about every Package Manager plug-in. The window also does it on its own when opened, at most once a day.
- A package shows **UPDATE x.y** when the server has a newer Windows (or any-platform), non-beta version built for
  that Rhino: `any`, an older Rhino (`rh8_12` fits Rhino 9), or the same Rhino up to its minor version (`rh8_12` needs
  8.12+). The tooltip also names a newer version that needs a newer Rhino. Filter: *Update available*.
- Answers are cached in `%LOCALAPPDATA%\Grid\GhPluginManager\yak-cache.json` for 24 hours.
- Installing stays with Rhino's Package Manager. food4rhino has no API: the row menu has **Search food4rhino**.

## Load check (what Rhino really loaded)

- `build.ps1` installs a small plug-in, `Grid.GhPluginManager.LoadCheck.rhp`, as a package for each installed Rhino:
  `%APPDATA%\McNeel\Rhinoceros\packages\<7.0|8.0|9.0>\grid-ghpm-loadcheck\<version>\`. Rhino loads it like any
  package (one net48 file for 7, 8 and 9; it is hidden from the app's list). Skip it with `-NoLoadCheck`.
- It writes `%LOCALAPPDATA%\Grid\GhPluginManager\loaded\rhino-<major>.json`: the `.rhp` list with loaded / not
  loaded, shortly after Rhino starts and again when it closes, plus the `.gha` files Grasshopper loaded (kept from
  the last session that opened GH). It never changes a plug-in; errors go to `loaded\loadcheck.log`.
- The app shows "last session" times in the header and the result in each Rhino cell's tooltip, and adds a note
  (filter *Needs attention*) when a `.gha` is on but Grasshopper did not load it, or a plug-in is off but loaded.
- `--scan-report` has a *LastSession* column.
- Not loaded `.rhp` is normal for plug-ins that load when needed; only `.gha` mismatches and off-but-loaded get a note.

## Where it looks

| What | Where | Rhino |
|---|---|---|
| Installed Rhinos | `HKLM\SOFTWARE\McNeel\Rhinoceros\<v>.0\Install` (the `Rhino.exe` it names must exist and be that version) | |
| Yak packages | `%APPDATA%\McNeel\Rhinoceros\packages\<v>.0\<Name>\<version>\`; `manifest.txt` names the active version, `manifest.yml` the rest | that version |
| Hand-copied `.gha` | `%APPDATA%\Grasshopper\Libraries` (each top folder is one plug-in), `.ghlink` targets, developer folders in `grasshopper_kernel.xml` | all |
| `.rhp` | `HKCU` and `HKLM` `SOFTWARE\McNeel\Rhinoceros\<v>.0\Plug-Ins\<guid>` (`Name`, `LoadMode`, `DirectoryInstall`, `UpdateURL`, `PlugIn\FileName`) | that version |

Grasshopper skips `X.gha` when `X.no6` (Rhino 7 and 8.0–8.7), `X.no8` (Rhino 8.8+) or `X.no9` (Rhino 9) sits next to it.
`.ghuser` and `.ghpy` files ignore markers; they are turned off by renaming them to `.disabled` (also when the plug-in
has a `.gha`, e.g. Pufferfish, whose user objects would otherwise keep loading).

## Use

- Start Menu › **GRID GH Plug-in Manager** (after `.\build.ps1`).
- `Grid.GhPluginManager.exe --scan-report x.tsv` writes everything it finds to a tab-separated file and exits (last
  column: newer version on the package server; it asks the server about packages not checked in the last day).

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
src/GhPluginManager/App    entry point, --scan-report, --apply (the elevated copy), ProcessElevator
tests/                     xUnit, net8.0-windows, Core files linked
sandbox/                   the window on a fake computer; --snapshot FOLDER, --real FOLDER
```

## License

MIT. See [LICENSE](LICENSE).
