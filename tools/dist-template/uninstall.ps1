# Removes the friends-chat mod and restores the original game DLL. Run uninstall.cmd with the game closed.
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

# First stop the game engine starting the loader, then remove the loader's folder.
Disable-LoaderStart $GameDir
Remove-Item (Join-Path $GameDir 'data_Melvor2.ModLoader_windows_x86_64') -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item (Join-Path $GameDir 'Melvor2.ModLoader.log') -ErrorAction SilentlyContinue

$patched = [IO.File]::ReadAllText($gameDll, [Text.Encoding]::GetEncoding(28591)).Contains('Melvor2ModBootstrap')
if ((Test-Path $origDll) -and -not $patched) {
    # Steam has replaced the game DLL since the mod was installed (a game update or a file check),
    # so the saved copy is from an older game version. Putting it back could stop the game starting.
    Remove-Item $origDll -Force
    Write-Host 'The game DLL is already the original one (Steam updated it). Old backup removed.'
} elseif (Test-Path $origDll) {
    Move-Item $origDll $gameDll -Force
    Write-Host 'Original game DLL restored.'
} elseif ($patched) {
    Write-Host 'No .orig backup found, so the game DLL is still patched. In Steam, verify the game files to restore it.'
} else {
    Write-Host 'The game DLL is the original one; nothing to restore.'
}
Remove-Item (Join-Path $dataDir 'Melvor2.ModLoader.dll') -ErrorAction SilentlyContinue
Remove-Item (Join-Path $GameDir 'mods\Melvor2.Chat.dll') -ErrorAction SilentlyContinue
Write-Host 'Mod removed.'
