[CmdletBinding()]
param([string] $GameDirectory, [switch] $Launch)

$ErrorActionPreference = 'Stop'
$payload = Join-Path $PSScriptRoot 'payload'
$manifest = Get-Content -LiteralPath (Join-Path $payload 'manifest.json') -Raw | ConvertFrom-Json

function Get-Sha256([string] $File) {
    $stream = [IO.File]::OpenRead($File)
    try {
        $sha = [Security.Cryptography.SHA256]::Create()
        try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
        finally { $sha.Dispose() }
    } finally { $stream.Dispose() }
}

if (!$GameDirectory) {
    $parent = Split-Path -Parent $PSScriptRoot
    $steam = (Get-ItemProperty -LiteralPath 'HKCU:\Software\Valve\Steam' -Name SteamPath -ErrorAction SilentlyContinue).SteamPath
    if (!$steam) { $steam = Join-Path ([Environment]::GetEnvironmentVariable('ProgramFiles(x86)')) 'Steam' }
    $libraries = @($steam)
    $libraryFile = Join-Path $steam 'steamapps\libraryfolders.vdf'
    if (Test-Path -LiteralPath $libraryFile -PathType Leaf) {
        $libraries += foreach ($line in Get-Content -LiteralPath $libraryFile) {
            if ($line -match '^\s*"path"\s+"([^"]+)"') { $Matches[1].Replace('\\', '\') }
        }
    }

    $candidates = @($PSScriptRoot, $parent, (Join-Path $PSScriptRoot 'Erenshor'), (Join-Path $parent 'Erenshor'))
    $candidates += foreach ($library in $libraries) { Join-Path $library 'steamapps\common\Erenshor' }
    $compatible = @(foreach ($path in $candidates | Select-Object -Unique) {
        $assembly = Join-Path $path 'Erenshor_Data\Managed\Assembly-CSharp.dll'
        if ((Test-Path -LiteralPath (Join-Path $path 'Erenshor.exe') -PathType Leaf) -and
            (Test-Path -LiteralPath $assembly -PathType Leaf) -and
            $manifest.builds.gameSha256 -contains (Get-Sha256 $assembly)) {
            (Resolve-Path -LiteralPath $path).Path
        }
    })
    $compatible = @($compatible | Select-Object -Unique)
    if ($compatible.Count -eq 1) { $GameDirectory = $compatible[0] }
}

if (!$GameDirectory) {
    Add-Type -AssemblyName System.Windows.Forms
    $picker = New-Object Windows.Forms.FolderBrowserDialog
    try {
        $picker.Description = 'Select the Erenshor folder containing Erenshor.exe'
        $picker.ShowNewFolderButton = $false
        if ($compatible.Count -gt 0) { $picker.SelectedPath = $compatible[0] }
        if ($picker.ShowDialog() -ne [Windows.Forms.DialogResult]::OK) { return }
        $GameDirectory = $picker.SelectedPath
    } finally { $picker.Dispose() }
}

$game = (Resolve-Path -LiteralPath $GameDirectory).ProviderPath
if (!(Test-Path -LiteralPath (Join-Path $game 'Erenshor.exe') -PathType Leaf)) {
    $nested = Join-Path $game 'Erenshor'
    if (Test-Path -LiteralPath (Join-Path $nested 'Erenshor.exe') -PathType Leaf) {
        $game = (Resolve-Path -LiteralPath $nested).ProviderPath
    }
}
$executable = Join-Path $game 'Erenshor.exe'
$gameAssembly = Join-Path $game 'Erenshor_Data\Managed\Assembly-CSharp.dll'
foreach ($file in @($executable, $gameAssembly)) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw 'Select an installed copy of Erenshor.' }
}
foreach ($process in @(Get-Process Erenshor -ErrorAction SilentlyContinue)) {
    if (!$process.Path -or $process.Path -eq $executable) {
        throw 'Close this copy of Erenshor before running the installer.'
    }
}

$gameHash = Get-Sha256 $gameAssembly
$build = @($manifest.builds | Where-Object gameSha256 -eq $gameHash)
if ($build.Count -ne 1) { throw 'This installer was built for a different version of Erenshor.' }
$plugins = Join-Path $game 'plugins'
$destinations = [ordered]@{}
$loader = @('winhttp.dll', 'Lunaris.dll', 'Lunaris.Boot.dll')
$installedLoader = @($loader | Where-Object { Test-Path -LiteralPath (Join-Path $game $_) -PathType Leaf })
if ($installedLoader.Count -ne 0 -and $installedLoader.Count -ne $loader.Count) {
    throw 'A partial mod loader is present. Use a clean game folder or finish installing Lunaris first.'
}
if (!$installedLoader.Count) { foreach ($file in $loader) { $destinations[$file] = "shared/$file" } }

foreach ($name in @('AscendantRealms.dll', 'ErenshorCoop.dll', 'ErenshorCoop80Runtime.dll', 'LiteNetLib.dll')) {
    $existing = @(Get-ChildItem -LiteralPath $plugins -Filter $name -Recurse -File -ErrorAction SilentlyContinue)
    if ($existing.Count -gt 1) { throw "More than one copy of $name is installed. Keep one copy before installing." }
    $relative = if ($existing.Count) { $existing[0].FullName.Substring($game.Length + 1) } else { "plugins/$name" }
    if ($name -eq 'AscendantRealms.dll' -and $relative.Replace('\', '/') -ne "plugins/$name") {
        throw 'Move the existing AscendantRealms.dll to the root of the plugins folder before installing.'
    }
    $destinations[$relative] = if ($name -eq 'AscendantRealms.dll') { $build[0].file } else { "shared/$name" }
}
foreach ($file in @('0Harmony.dll', 'HeroicEngine.dll')) { $destinations["AscendantRealmsBuild/$file"] = "shared/$file" }
foreach ($file in @('Play-With-Updates.bat', 'Update-Ascendant-Realms.bat', 'Update-AscendantRealms.ps1')) {
    $destinations[$file] = "shared/$file"
}

foreach ($entry in $destinations.GetEnumerator()) {
    $source = Join-Path $payload $entry.Value
    if (!(Test-Path -LiteralPath $source -PathType Leaf)) { throw "The installer is missing $($entry.Value)." }
}
$current = Join-Path $plugins 'AscendantRealms.dll'
$built = Join-Path $payload $build[0].file
if ((Get-Sha256 $built) -ne $build[0].dllSha256) { throw 'The packaged mod failed its checksum.' }
if ((Test-Path -LiteralPath $current -PathType Leaf) -and
    [Reflection.AssemblyName]::GetAssemblyName($current).Version -gt [version]$manifest.version) {
    throw 'This game folder already has a newer Ascendant Realms build.'
}

$backupRoot = Join-Path $game ('AscendantRealmsBackups\installer-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff'))
$stateFile = Join-Path $game '.ascendant-realms-install.json'
if (Test-Path -LiteralPath $stateFile -PathType Leaf) {
    New-Item -ItemType Directory -Path $backupRoot -Force | Out-Null
    Copy-Item -LiteralPath $stateFile -Destination $backupRoot
}
foreach ($entry in $destinations.GetEnumerator()) {
    $source = Join-Path $payload $entry.Value
    $target = Join-Path $game $entry.Key
    New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
    if (Test-Path -LiteralPath $target -PathType Leaf) {
        $backup = Join-Path $backupRoot $entry.Key
        New-Item -ItemType Directory -Path (Split-Path -Parent $backup) -Force | Out-Null
        Copy-Item -LiteralPath $target -Destination $backup
    }
    Copy-Item -LiteralPath $source -Destination $target -Force
}
[ordered]@{
    updateBaseCommit = $manifest.updateBaseCommit
    version = $manifest.version
    gameSha256 = $gameHash
    dllSha256 = $build[0].dllSha256
    coopSha256 = Get-Sha256 (Join-Path $payload 'shared/ErenshorCoop80Runtime.dll')
    embeddedHeroic = $true
} | ConvertTo-Json | Set-Content -LiteralPath $stateFile -Encoding UTF8
Write-Host "Installed Ascendant Realms $($manifest.version). Use Play-With-Updates.bat from the game folder."
if ($Launch) {
    Start-Process -FilePath $executable -WorkingDirectory $game -WindowStyle Normal
}
