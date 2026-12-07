# Builds the mods and installs them into Melvor Idle 2.
#   - backs up saves
#   - leaves the game's own DLL untouched (and restores it if an older version of the mod patched it)
#   - puts the loader in its own data_Melvor2.ModLoader_windows_x86_64 folder with a copy of the .NET runtime
#   - points the game engine at the loader with override.cfg, and copies the mods into <game>\mods
# Undo with uninstall.ps1.
param([string]$GameDir)

. "$PSScriptRoot\common.ps1"
. "$PSScriptRoot\sign.ps1"
$GameDir = Get-GameDir $GameDir
Assert-GameClosed

$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = 'C:\Program Files\dotnet\dotnet.exe' }
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

$dataDir = Join-Path $GameDir $DataDirName
$gameDll = Join-Path $dataDir $GameDllName
$origDll = "$gameDll.orig"
$modsDir = Join-Path $GameDir 'mods'

# Refresh the reference copies so mods compile against the installed game version.
$refDir = Join-Path $RepoRoot 'game-ref'
New-Item -ItemType Directory -Force $refDir | Out-Null
Copy-Item "$dataDir\*.dll" $refDir -Force
# Never compile against a patched DLL: prefer the untouched original when one exists.
if (Test-Path $origDll) {
    $installed = [IO.File]::ReadAllText($gameDll, [Text.Encoding]::GetEncoding(28591))
    if ($installed.Contains('Melvor2ModBootstrap')) { Copy-Item $origDll (Join-Path $refDir $GameDllName) -Force }
}

Write-Host 'Building...'
foreach ($proj in 'tools\Melvor2.Patcher', 'src\Melvor2.ModLoader', 'src\Melvor2.Chat') {
    & $dotnet build (Join-Path $RepoRoot $proj) -c Release -v q --nologo | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Build failed: $proj" }
}

# Sign the freshly built DLLs when signing is configured, so Smart App Control accepts this dev build too.
$built = @((Join-Path $RepoRoot "src\Melvor2.ModLoader\bin\Release\net10.0\$LoaderDllName"),
           (Join-Path $RepoRoot 'src\Melvor2.Chat\bin\Release\net10.0\Melvor2.Chat.dll'))
Invoke-CodeSign -Path $built | Out-Null

Backup-Saves

$patcher = Join-Path $RepoRoot 'tools\Melvor2.Patcher\bin\Release\net10.0\Melvor2.Patcher.dll'
$loaderDll = Join-Path $RepoRoot "src\Melvor2.ModLoader\bin\Release\net10.0\$LoaderDllName"
$installedText = [IO.File]::ReadAllText($gameDll, [Text.Encoding]::GetEncoding(28591))
$isPatched = $installedText.Contains('Melvor2ModBootstrap')

if (Test-OtherLoader $GameDir) {
    # Another mod loader already starts the game through override.cfg, and only one can. Fall back to
    # patching the game DLL, which that loader then runs. (Smart App Control refuses a patched game DLL.)
    Write-Host 'Another mod loader is installed, so the game DLL is patched instead.'
    $tmp = "$gameDll.patched.tmp"
    if ($isPatched) {
        if (-not (Test-Path $origDll)) { throw 'Game DLL is patched but no .orig exists. Verify game files in Steam, then run again.' }
    } else {
        Copy-Item $gameDll $origDll -Force
    }
    & $dotnet $patcher $origDll $tmp
    if ($LASTEXITCODE -ne 0) { Remove-Item $tmp -ErrorAction SilentlyContinue; throw 'Patching failed. Game DLL was not changed.' }
    Move-Item $tmp $gameDll -Force
    Write-Host 'Game DLL patched. Original kept as .orig'
    Copy-Item $loaderDll $dataDir -Force
} else {
    # The game's own DLL is left exactly as Steam installed it. Undo the patch from older versions first.
    if ($isPatched) {
        if (-not (Test-Path $origDll)) { throw 'Game DLL is patched but no .orig exists. Verify game files in Steam, then run again.' }
        Move-Item $origDll $gameDll -Force
        Write-Host 'Original game DLL restored (this version no longer changes it).'
    } elseif (Test-Path $origDll) {
        Remove-Item $origDll -Force
    }
    Remove-Item (Join-Path $dataDir $LoaderDllName) -ErrorAction SilentlyContinue

    $loaderDir = Join-Path $GameDir $LoaderDirName
    & $dotnet $patcher link $dataDir $loaderDir
    if ($LASTEXITCODE -ne 0) { throw 'Could not prepare the loader folder. The game was not changed.' }
    Copy-Item $loaderDll $loaderDir -Force
    # Last, so the game is only pointed at the loader once everything it needs is in place.
    Enable-LoaderStart $GameDir
}

New-Item -ItemType Directory -Force $modsDir | Out-Null
Copy-Item (Join-Path $RepoRoot 'src\Melvor2.Chat\bin\Release\net10.0\Melvor2.Chat.dll') $modsDir -Force

Write-Host "Installed. Mods folder: $modsDir"
