# Builds GRID GH Plug-in Manager and installs it for the current Windows user (no administrator rights needed).
#
#   .\build.ps1                       # build the app, then install it
#   .\build.ps1 -NoInstall            # build only (safe while the app is open)
#   .\build.ps1 -Tests -Sandbox       # also run the unit tests and save pictures of the window (one per scenario)
#   .\build.ps1 -NoDesktopShortcut    # install without the desktop shortcut (the Start Menu one is always made)
#   .\build.ps1 -Uninstall            # remove the app, its shortcuts and the load check
#   .\build.ps1 -NoLoadCheck          # install without the load-check plug-in
#
# Installs:
#   app           %LOCALAPPDATA%\Programs\Grid.GhPluginManager\Grid.GhPluginManager.exe
#                 + shortcuts "GRID GH Plug-in Manager" in the Start Menu and on the desktop
#   load check    %APPDATA%\McNeel\Rhinoceros\packages\<7.0|8.0|9.0>\grid-ghpm-loadcheck\<version>\
#                 (a small .rhp that writes what Rhino and Grasshopper loaded; Rhino loads it like a package)
# Build output goes to %LOCALAPPDATA%\RhinoPlugins\build\Grid.GhPluginManager\ (see Directory.Build.props).
param(
    [string]$Config = 'Release',
    [switch]$NoInstall,
    [switch]$Tests,
    [switch]$Sandbox,
    [switch]$NoDesktopShortcut,
    [switch]$NoLoadCheck,
    [switch]$Uninstall
)
# 'Continue': in Windows PowerShell 5.1, 'Stop' turns any dotnet line on stderr into a fatal error.
# Each step is checked through $LASTEXITCODE instead.
$ErrorActionPreference = 'Continue'
$here = $PSScriptRoot
$name = 'Grid.GhPluginManager'
$appProject = Join-Path $here 'src\GhPluginManager\GhPluginManager.csproj'
# Same folder as the BuildRoot default in Directory.Build.props.
$buildRoot = Join-Path $env:LOCALAPPDATA "RhinoPlugins\build\$name\"
$appDir = Join-Path $env:LOCALAPPDATA "Programs\$name"
$shortcutName = 'GRID GH Plug-in Manager.lnk'
$startMenuLink = Join-Path ([Environment]::GetFolderPath('Programs')) $shortcutName
$desktopLink = Join-Path ([Environment]::GetFolderPath('Desktop')) $shortcutName
$failed = @()
$checkProject = Join-Path $here 'src\GhPluginManager.Capture\GhPluginManager.Capture.csproj'
$checkName = 'grid-ghpm-loadcheck'
$packagesRoot = Join-Path $env:APPDATA 'McNeel\Rhinoceros\packages'
$version = ([xml](Get-Content (Join-Path $here 'Directory.Build.props'))).Project.PropertyGroup.Version | Select-Object -First 1
$rhinoRunning = @(Get-Process Rhino -ErrorAction SilentlyContinue).Count -gt 0
# Rhino 7, 8 and 9 that are installed (the same .rhp loads in all three).
$rhinoMajors = @(7, 8, 9 | Where-Object { Test-Path "HKLM:\SOFTWARE\McNeel\Rhinoceros\$_.0\Install" })

function New-Shortcut([string]$link, [string]$target) {
    $shell = New-Object -ComObject WScript.Shell
    $s = $shell.CreateShortcut($link)
    $s.TargetPath = $target
    $s.WorkingDirectory = Split-Path $target
    $s.IconLocation = "$target,0"
    $s.Description = 'Rhino and Grasshopper plug-ins per Rhino version'
    $s.Save()
}

$appRunning = @(Get-Process $name -ErrorAction SilentlyContinue).Count -gt 0

if ($Uninstall) {
    if ($appRunning) { Write-Warning 'The GH Plug-in Manager is open; close it first.'; exit 1 }
    $checkDirs = @(7, 8, 9 | ForEach-Object { Join-Path $packagesRoot "$_.0\$checkName" })
    if ($rhinoRunning) { Write-Warning 'Rhino is open and keeps the load check locked; close it first.'; exit 1 }
    foreach ($item in @($appDir, $startMenuLink, $desktopLink) + $checkDirs) {
        if (Test-Path $item) { Remove-Item $item -Recurse -Force -ErrorAction SilentlyContinue }
        if (Test-Path $item) { $failed += "uninstall $item"; Write-Warning "Could not remove $item" }
    }
    Write-Host 'App: removed'
    if ($failed.Count) { exit 1 } else { exit 0 }
}

# ---- the desktop app (.NET Framework 4.8)
Write-Host '== GH Plug-in Manager app' -ForegroundColor Cyan
& dotnet build $appProject -c $Config -nologo -v:minimal
if ($LASTEXITCODE -ne 0) { $failed += 'build app' }
elseif (-not $NoInstall) {
    if ($appRunning) {
        Write-Warning 'The GH Plug-in Manager is open and keeps its exe locked. Close it and run this again to install.'
        $failed += 'install app (app open)'
    } else {
        $out = Join-Path $buildRoot "bin\GhPluginManager\$Config"
        try {
            New-Item -ItemType Directory -Force $appDir -ErrorAction Stop | Out-Null
            Get-ChildItem $out -File | Where-Object { $_.Name -like "$name.exe*" -or $_.Name -eq "$name.pdb" } |
                Copy-Item -Destination $appDir -Force -ErrorAction Stop
            $exe = Join-Path $appDir "$name.exe"
            New-Shortcut $startMenuLink $exe
            if (-not $NoDesktopShortcut) { New-Shortcut $desktopLink $exe }
            Write-Host "   installed: $exe"
        } catch {
            Write-Warning "Install of the app failed: $($_.Exception.Message)"
            $failed += 'install app'
        }
    }
}

# ---- the load check (.rhp, net48, RhinoCommon 7 at compile time only)
Write-Host '== Load check plug-in' -ForegroundColor Cyan
& dotnet build $checkProject -c $Config -nologo -v:minimal
if ($LASTEXITCODE -ne 0) { $failed += 'build load check' }
elseif (-not $NoInstall -and -not $NoLoadCheck) {
    if ($rhinoRunning) {
        Write-Warning 'Rhino is open and keeps the load check locked. Close Rhino and run this again to install it.'
        $failed += 'install load check (Rhino open)'
    } else {
        $rhp = Join-Path $buildRoot "bin\GhPluginManager.Capture\$Config\Grid.GhPluginManager.LoadCheck.rhp"
        foreach ($major in $rhinoMajors) {
            $pkg = Join-Path $packagesRoot "$major.0\$checkName"
            $dir = Join-Path $pkg $version
            try {
                # Only this version: Rhino loads the one manifest.txt names, older folders are clutter.
                if (Test-Path $pkg) { Get-ChildItem $pkg -Directory | Where-Object Name -ne $version | Remove-Item -Recurse -Force -ErrorAction Stop }
                New-Item -ItemType Directory -Force $dir -ErrorAction Stop | Out-Null
                Copy-Item $rhp $dir -Force -ErrorAction Stop
                $yml = "---`nname: $checkName`nversion: $version`nauthors:`n- GRID`ndescription: >`n  Writes which plug-ins Rhino and Grasshopper loaded, for the GRID GH Plug-in Manager.`nplatform: win`n"
                [IO.File]::WriteAllText((Join-Path $dir 'manifest.yml'), $yml)
                [IO.File]::WriteAllText((Join-Path $pkg 'manifest.txt'), $version)
                Write-Host "   installed for Rhino ${major}: $dir"
            } catch {
                Write-Warning "Install of the load check for Rhino $major failed: $($_.Exception.Message)"
                $failed += "install load check $major"
            }
        }
    }
}

if ($Tests) {
    $tp = Join-Path $here 'tests\GhPluginManager.Tests\GhPluginManager.Tests.csproj'
    Write-Host '== Tests' -ForegroundColor Cyan
    & dotnet test $tp -nologo -v:minimal
    if ($LASTEXITCODE -ne 0) { $failed += 'tests' }
}

if ($Sandbox) {
    $sp = Join-Path $here 'sandbox\GhPluginManager.Sandbox\GhPluginManager.Sandbox.csproj'
    Write-Host '== Sandbox (one picture of the window per scenario)' -ForegroundColor Cyan
    $pictures = Join-Path $env:TEMP "$name-sandbox"
    & dotnet run --project $sp -c $Config -- --snapshot $pictures
    if ($LASTEXITCODE -ne 0) { $failed += 'sandbox' } else { Write-Host "   pictures: $pictures" }
}

if ($failed.Count) { Write-Host "FAILED: $($failed -join ', ')" -ForegroundColor Red; exit 1 }
Write-Host 'OK' -ForegroundColor Green
