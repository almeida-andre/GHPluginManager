# Builds GRID GH Plug-in Manager and installs it for the current Windows user (no administrator rights needed).
#
#   .\build.ps1                       # build the app, then install it
#   .\build.ps1 -NoInstall            # build only (safe while the app is open)
#   .\build.ps1 -Tests -Sandbox       # also run the unit tests and save pictures of the window (one per scenario)
#   .\build.ps1 -NoDesktopShortcut    # install without the desktop shortcut (the Start Menu one is always made)
#   .\build.ps1 -Uninstall            # remove the app and its shortcuts
#
# Installs:
#   app           %LOCALAPPDATA%\Programs\Grid.GhPluginManager\Grid.GhPluginManager.exe
#                 + shortcuts "GRID GH Plug-in Manager" in the Start Menu and on the desktop
# Build output goes to %LOCALAPPDATA%\RhinoPlugins\build\Grid.GhPluginManager\ (see Directory.Build.props).
param(
    [string]$Config = 'Release',
    [switch]$NoInstall,
    [switch]$Tests,
    [switch]$Sandbox,
    [switch]$NoDesktopShortcut,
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
    foreach ($item in @($appDir, $startMenuLink, $desktopLink)) {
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
