# Installs the Melvor Idle 2 friends-chat mod. Run install.cmd (double-click) with the game closed.
# It does not change the game's own files: the loader goes in its own folder and a small override.cfg
# tells the game engine to start it. Undo with uninstall.cmd.
param([string]$GameDir)
$ErrorActionPreference = 'Stop'
trap { Write-Host ''; Write-Host ('ERROR: ' + $_.Exception.Message) -ForegroundColor Red; exit 1 }
. "$PSScriptRoot\find-game.ps1"
. "$PSScriptRoot\loader-start.ps1"

$GameDir = Find-Melvor2 $GameDir
if (Get-Process Melvor2 -ErrorAction SilentlyContinue) { throw 'Melvor Idle 2 is running. Close it and run this again.' }

$dataDir = Join-Path $GameDir 'data_GamesByMalcs.Melvor2_windows_x86_64'
$gameDll = Join-Path $dataDir 'GamesByMalcs.Melvor2.dll'
$origDll = "$gameDll.orig"
$tmp = "$gameDll.patched.tmp"

# Back up saves to a fixed place that survives reinstalling the mod.
$saves = Join-Path $env:APPDATA 'Games By Malcs\Melvor Idle 2\steam'
if (Test-Path $saves) {
    $dest = Join-Path $env:LOCALAPPDATA ('Melvor2Chat\save-backups\' + (Get-Date -Format 'yyyy-MM-dd_HHmmss'))
    Copy-Item $saves $dest -Recurse -Force
    Write-Host "Saves backed up to $dest"
}

$patcher = Join-Path $PSScriptRoot 'patcher\Melvor2.Patcher.exe'
$loaderDll = Join-Path $PSScriptRoot 'files\Melvor2.ModLoader.dll'
$installedText = [IO.File]::ReadAllText($gameDll, [Text.Encoding]::GetEncoding(28591))
$isPatched = $installedText.Contains('Melvor2ModBootstrap')

if (Test-OtherLoader $GameDir) {
    # Another mod loader already starts the game through override.cfg, and only one can. Fall back to
    # patching the game DLL, which that loader then runs. Always patch from an untouched original.
    Write-Host 'Another mod loader is installed, so the game DLL is patched to work alongside it.'
    if ($isPatched) {
        if (-not (Test-Path $origDll)) { throw 'Game DLL is patched but no .orig exists. In Steam, verify the game files, then run this again.' }
    } else {
        Copy-Item $gameDll $origDll -Force
    }
    & $patcher $origDll $tmp
    if ($LASTEXITCODE -ne 0) { Remove-Item $tmp -ErrorAction SilentlyContinue; throw 'Patching failed. The game was not changed.' }
    Move-Item $tmp $gameDll -Force
    Copy-Item $loaderDll $dataDir -Force
} else {
    # The game's own DLL is left exactly as Steam installed it. Undo the patch from older versions first.
    if ($isPatched) {
        if (-not (Test-Path $origDll)) { throw 'Game DLL was patched by an older version and no .orig exists. In Steam, verify the game files, then run this again.' }
        Move-Item $origDll $gameDll -Force
        Write-Host 'Original game DLL restored (this version no longer changes it).'
    } elseif (Test-Path $origDll) {
        Remove-Item $origDll -Force
    }
    Remove-Item (Join-Path $dataDir 'Melvor2.ModLoader.dll') -ErrorAction SilentlyContinue

    $loaderDir = Join-Path $GameDir 'data_Melvor2.ModLoader_windows_x86_64'
    & $patcher link $dataDir $loaderDir
    if ($LASTEXITCODE -ne 0) { throw 'Could not prepare the loader folder. The game was not changed.' }
    Copy-Item $loaderDll $loaderDir -Force
    # Last, so the game is only pointed at the loader once everything it needs is in place.
    Enable-LoaderStart $GameDir
}

$modsDir = Join-Path $GameDir 'mods'
New-Item -ItemType Directory -Force $modsDir | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'files\Melvor2.Chat.dll') $modsDir -Force

Write-Host ''
Write-Host "Installed into $GameDir"
Write-Host 'Start the game from Steam. Open chat with the Chat button (bottom right) or F8.'
