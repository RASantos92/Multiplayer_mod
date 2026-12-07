# Removes the mods and restores the original game DLL.
# If anything looks wrong afterwards, use Steam: Properties > Installed Files > Verify integrity.
param([string]$GameDir)

. "$PSScriptRoot\common.ps1"
$GameDir = Get-GameDir $GameDir
Assert-GameClosed

$dataDir = Join-Path $GameDir $DataDirName
$gameDll = Join-Path $dataDir $GameDllName
$origDll = "$gameDll.orig"

# First stop the game engine starting the loader, then remove the loader's folder.
Disable-LoaderStart $GameDir
Remove-Item (Join-Path $GameDir $LoaderDirName) -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item (Join-Path $GameDir 'Melvor2.ModLoader.log') -ErrorAction SilentlyContinue

$patched = [IO.File]::ReadAllText($gameDll, [Text.Encoding]::GetEncoding(28591)).Contains('Melvor2ModBootstrap')
if ((Test-Path $origDll) -and -not $patched) {
    # Steam has replaced the game DLL since the install, so the saved copy is from an older game version.
    Remove-Item $origDll -Force
    Write-Host 'The game DLL is already the original one (Steam updated it). Old backup removed.'
} elseif (Test-Path $origDll) {
    Move-Item $origDll $gameDll -Force
    Write-Host 'Original game DLL restored.'
} elseif ($patched) {
    Write-Host 'No .orig backup found, so the game DLL is still patched. Verify the game files in Steam to restore it.'
} else {
    Write-Host 'No .orig backup found; game DLL left as is.'
}

Remove-Item (Join-Path $dataDir $LoaderDllName) -ErrorAction SilentlyContinue
Remove-Item (Join-Path $GameDir 'mods\Melvor2.Chat.dll') -ErrorAction SilentlyContinue
Write-Host 'Mods removed.'
