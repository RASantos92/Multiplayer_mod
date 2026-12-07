# Read-only check for the Melvor Idle 2 chat and guild mod. Run it from the README line:
#   powershell -NoExit -NoProfile -ExecutionPolicy Bypass -Command "irm https://raw.githubusercontent.com/RASantos92/Multiplayer_mod/main/check.ps1 | iex"
#
# Prints whether the game DLL is patched, which mod files are present, the mod's lines, error lines and last
# lines from the game log, other mods in the game folder, and any game crashes Windows recorded.
# It changes nothing, sends nothing, and does not read the guild key in mod-data.

& {
  $steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
  if (-not $steam) { $steam = 'C:\Program Files (x86)\Steam' }
  $libs = @($steam)
  $vdf = Join-Path $steam 'steamapps\libraryfolders.vdf'
  if (Test-Path $vdf) { Get-Content $vdf | ForEach-Object { if ($_ -match '"path"\s+"(.+)"') { $libs += $Matches[1].Replace('\\', '\') } } }
  $game = $libs | ForEach-Object { Join-Path $_ 'steamapps\common\Melvor Idle 2' } | Where-Object { Test-Path (Join-Path $_ 'Melvor2.exe') } | Select-Object -First 1
  '=== Melvor 2 mod check ==='
  if (-not $game) { 'Game folder: NOT FOUND'; return }
  $data = Join-Path $game 'data_GamesByMalcs.Melvor2_windows_x86_64'
  $dll = Join-Path $data 'GamesByMalcs.Melvor2.dll'
  $patched = [IO.File]::ReadAllText($dll, [Text.Encoding]::GetEncoding(28591)).Contains('Melvor2ModBootstrap')
  "Game running now:   $([bool](Get-Process Melvor2 -ErrorAction SilentlyContinue))"
  "Game DLL patched:   $patched   (changed $((Get-Item $dll).LastWriteTime))"
  "Game DLL signature: $((Get-AuthenticodeSignature $dll).Status)   (Valid = untouched; Windows Smart App Control refuses a patched one)"
  $cfg = Join-Path $game 'override.cfg'
  $start = if ((Test-Path $cfg) -and ((Get-Content $cfg -Raw) -match 'assembly_name="([^"]+)"')) { $Matches[1] } else { 'the game itself' }
  "Game is started by: $start"
  foreach ($f in "$game\data_Melvor2.ModLoader_windows_x86_64\Melvor2.ModLoader.dll", "$data\GamesByMalcs.Melvor2.dll.orig", "$data\Melvor2.ModLoader.dll", "$game\mods\Melvor2.Chat.dll", "$game\override.cfg") {
    $i = Get-Item $f -ErrorAction SilentlyContinue
    $v = if ($i -and $i.Extension -eq '.dll' -and $i.VersionInfo.FileVersion) { "v$($i.VersionInfo.FileVersion)  " } else { '' }
    $s = if ($i) { "yes  $v(changed $($i.LastWriteTime))" } else { 'no' }
    $n = if ($f -like '*data_Melvor2.ModLoader*') { 'Loader (own folder)' } elseif ($f -like '*ModLoader.dll') { 'Loader (old place)' } else { Split-Path $f -Leaf }
    "{0,-29} {1}" -f $n, $s
  }
  $log = Join-Path $env:APPDATA 'Games By Malcs\Melvor Idle 2\logs\godot.log'
  if (Test-Path $log) {
    "--- game log (last start: $((Get-Item $log).LastWriteTime)) ---"
    $lines = Select-String -Path $log -Pattern 'Game Version|\[ModLoader\]|\[Chat\]|Application Control|Melvor2\.Chat|Melvor2\.ModLoader' | Where-Object { $_.Line -notmatch 'probe dir' } | ForEach-Object { $_.Line.Replace($env:USERPROFILE, '~') } | Select-Object -First 25
    if ($lines) { $lines } else { '(no mod lines in the log: the mod did not start)' }
    # If the game crashed, the reason is usually in the error lines or the last thing it wrote.
    $errors = Select-String -Path $log -Pattern 'ERROR|Exception|Unhandled|FATAL|Could not load' | Where-Object { $_.Line -notmatch '\[Chat\]|\[ModLoader\]|No loader found for resource' } | ForEach-Object { $_.Line.Replace($env:USERPROFILE, '~') } | Select-Object -First 8
    if ($errors) { '--- errors in the game log ---'; $errors | ForEach-Object { $_.Substring(0, [Math]::Min(300, $_.Length)) } }
    '--- last lines of the game log ---'
    Get-Content $log -Tail 8 | ForEach-Object { $t = $_.Replace($env:USERPROFILE, '~'); $t.Substring(0, [Math]::Min(300, $t.Length)) }
  } else { 'Game log: not found' }
  $note = Join-Path $game 'Melvor2.ModLoader.log'
  if (Test-Path $note) { '--- loader start-up problems ---'; Get-Content $note -Tail 6 | ForEach-Object { $t = $_.Replace($env:USERPROFILE, '~'); $t.Substring(0, [Math]::Min(400, $t.Length)) } }
  '--- other things in the game folder ---'
  $acf = Get-ChildItem (Join-Path (Split-Path (Split-Path $game)) 'appmanifest_*.acf') -ErrorAction SilentlyContinue | Where-Object { (Get-Content $_.FullName -Raw) -match '"Melvor Idle 2"' } | Select-Object -First 1
  if ($acf -and ((Get-Content $acf.FullName -Raw) -match '"buildid"\s+"(\d+)"')) { "Steam game build:   $($Matches[1])" }
  $extra = @(Get-ChildItem (Join-Path $game 'mods') -ErrorAction SilentlyContinue | Where-Object { $_.Name -ne 'Melvor2.Chat.dll' } | ForEach-Object { $_.Name })
  "Other mods:         $(if ($extra) { $extra -join ', ' } else { 'none' })"
  $loaders = @('winmm.dll', 'version.dll', 'dinput8.dll', 'doorstop_config.ini', 'override.cfg.off') | Where-Object { Test-Path (Join-Path $game $_) }
  "Other mod loaders:  $(if ($loaders) { $loaders -join ', ' } else { 'none found' })"
  '--- Windows security ---'
  $sac = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\CI\Policy' -ErrorAction SilentlyContinue).VerifiedAndReputablePolicyState
  $sacText = switch ($sac) { 0 { 'Off' } 1 { 'On' } 2 { 'Evaluation' } default { 'unknown' } }
  "Smart App Control:  $sacText"
  try {
    $av = (Get-CimInstance -Namespace root/SecurityCenter2 -ClassName AntivirusProduct -ErrorAction Stop | ForEach-Object { $_.displayName } | Sort-Object -Unique) -join ', '
    "Antivirus:          $av"
  } catch { 'Antivirus:          (could not read)' }
  try {
    $blocks = Get-WinEvent -FilterHashtable @{ LogName = 'Microsoft-Windows-CodeIntegrity/Operational'; StartTime = (Get-Date).AddDays(-3) } -ErrorAction Stop |
      Where-Object { $_.Message -match 'Melvor' } | Select-Object -First 4
    if ($blocks) {
      'Windows blocked or flagged these files (newest first):'
      foreach ($b in $blocks) {
        $m = ($b.Message -replace '\s+', ' ').Replace($env:USERPROFILE, '~')
        "  [$($b.TimeCreated)] id $($b.Id): $($m.Substring(0, [Math]::Min(260, $m.Length)))"
      }
    } else { 'Windows code-integrity log: nothing about Melvor in the last 3 days' }
  } catch { "Windows code-integrity log: nothing found or could not read ($($_.Exception.Message))" }
  try {
    $crashes = Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'Application Error', '.NET Runtime', 'Windows Error Reporting'; StartTime = (Get-Date).AddDays(-3) } -ErrorAction Stop |
      Where-Object { $_.Message -match 'Melvor' } | Select-Object -First 3
    if ($crashes) {
      'Windows recorded these game crashes (newest first):'
      foreach ($c in $crashes) {
        $m = ($c.Message -replace '\s+', ' ').Replace($env:USERPROFILE, '~')
        "  [$($c.TimeCreated)] $($c.ProviderName) id $($c.Id): $($m.Substring(0, [Math]::Min(500, $m.Length)))"
      }
    } else { 'Windows crash log:  nothing about Melvor in the last 3 days' }
  } catch { 'Windows crash log:  nothing about Melvor in the last 3 days' }
  '=== end ==='
}
