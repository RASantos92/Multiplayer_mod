# How the game is pointed at the mod loader: a Godot "override.cfg" next to Melvor2.exe that names the
# loader as the assembly the engine starts. No game file is changed.
$LoaderStartLine = 'project/assembly_name="Melvor2.ModLoader"'

# True when another mod loader already starts the game this way. Only one can.
function Test-OtherLoader {
    param([string]$GameDir)
    $cfg = Join-Path $GameDir 'override.cfg'
    if (-not (Test-Path $cfg)) { return $false }
    $text = [IO.File]::ReadAllText($cfg)
    return ($text -match 'project/assembly_name') -and (-not $text.Contains($LoaderStartLine))
}

function Enable-LoaderStart {
    param([string]$GameDir)
    $cfg = Join-Path $GameDir 'override.cfg'
    $text = if (Test-Path $cfg) { [IO.File]::ReadAllText($cfg) } else { '' }
    if ($text.Contains($LoaderStartLine)) { return }
    $section = "[dotnet]`r`n`r`n$LoaderStartLine`r`n"
    if ($text.Trim()) { $text = $text.TrimEnd() + "`r`n`r`n" + $section } else { $text = $section }
    [IO.File]::WriteAllText($cfg, $text, (New-Object Text.UTF8Encoding $false))
}

# Removes only what Enable-LoaderStart added; anything else in the file is kept.
function Disable-LoaderStart {
    param([string]$GameDir)
    $cfg = Join-Path $GameDir 'override.cfg'
    if (-not (Test-Path $cfg)) { return }
    $text = [IO.File]::ReadAllText($cfg)
    if (-not $text.Contains($LoaderStartLine)) { return }
    $text = $text.Replace($LoaderStartLine, '')
    $text = [regex]::Replace($text, '\[dotnet\]\s*(?=\[|$)', '')
    if ($text.Trim()) { [IO.File]::WriteAllText($cfg, $text.Trim() + "`r`n", (New-Object Text.UTF8Encoding $false)) }
    else { Remove-Item $cfg -Force }
}
