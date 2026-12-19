[CmdletBinding()]
param(
    [string] $GameDirectory,
    [string] $HarmonyPath = $env:HarmonyPath,
    [string] $HeroicEnginePath = $env:HeroicEnginePath,
    [switch] $Force,
    [switch] $Launch,
    [switch] $DetectOnly
)

$ErrorActionPreference = 'Stop'
$repository = 'Abewlb44/Erenshor'
$branch = 'main'

function Get-Sha256([string] $File) {
    $stream = [IO.File]::OpenRead($File)
    try {
        $sha = [Security.Cryptography.SHA256]::Create()
        try { return [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
        finally { $sha.Dispose() }
    } finally { $stream.Dispose() }
}

function Find-Dependency([string] $Requested, [string[]] $Candidates) {
    if ($Requested) { return (Resolve-Path -LiteralPath $Requested).Path }
    foreach ($candidate in $Candidates) {
        if (Test-Path -LiteralPath $candidate -PathType Leaf) { return (Resolve-Path -LiteralPath $candidate).Path }
    }
}

function Assert-GameClosed([string] $Executable) {
    foreach ($process in @(Get-Process Erenshor -ErrorAction SilentlyContinue)) {
        if (!$process.Path -or $process.Path -eq $Executable) {
            throw 'Close this copy of Erenshor normally, then run the updater again.'
        }
    }
}

function Install-UpdateFiles($Files, [string] $BackupDirectory) {
    $staged = [Collections.Generic.List[object]]::new()
    try {
        foreach ($entry in $Files.GetEnumerator()) {
            $target = $entry.Key
            $source = $entry.Value
            $pending = $target + '.' + [Guid]::NewGuid().ToString('N') + '.pending'
            $backup = Join-Path $BackupDirectory ([IO.Path]::GetFileName($target))
            $item = [pscustomobject]@{ Target = $target; Pending = $pending; Backup = $backup; Installed = $false }
            $staged.Add($item)
            Copy-Item -LiteralPath $source -Destination $pending
            if ((Get-Sha256 $pending) -ne (Get-Sha256 $source)) { throw "Copy verification failed for $target." }
        }
        New-Item -ItemType Directory -Path $BackupDirectory -Force | Out-Null
        foreach ($item in $staged) {
            if (Test-Path -LiteralPath $item.Target -PathType Leaf) {
                [IO.File]::Replace($item.Pending, $item.Target, $item.Backup)
            } else {
                [IO.File]::Move($item.Pending, $item.Target)
            }
            $item.Installed = $true
        }
    } catch {
        for ($i = $staged.Count - 1; $i -ge 0; $i--) {
            $item = $staged[$i]
            if (!$item.Installed) { continue }
            if (Test-Path -LiteralPath $item.Backup -PathType Leaf) {
                [IO.File]::Copy($item.Backup, $item.Target, $true)
            } else {
                Remove-Item -LiteralPath $item.Target
            }
        }
        throw
    } finally {
        foreach ($item in $staged) {
            if (Test-Path -LiteralPath $item.Pending -PathType Leaf) { Remove-Item -LiteralPath $item.Pending }
        }
    }
}

function Resolve-ErenshorFolder([string] $Folder) {
    foreach ($candidate in @($Folder, (Join-Path $Folder 'Erenshor'))) {
        if ((Test-Path -LiteralPath (Join-Path $candidate 'Erenshor.exe') -PathType Leaf) -and
            (Test-Path -LiteralPath (Join-Path $candidate 'Erenshor_Data\Managed\Assembly-CSharp.dll') -PathType Leaf)) {
            return (Resolve-Path -LiteralPath $candidate).ProviderPath
        }
    }
}

if ($GameDirectory) {
    $game = Resolve-ErenshorFolder $GameDirectory
    if (!$game) { throw "No Erenshor installation found in '$GameDirectory' or its Erenshor subfolder." }
} else {
    $game = Resolve-ErenshorFolder $PSScriptRoot
    if (!$game) {
        Add-Type -AssemblyName System.Windows.Forms
        $picker = New-Object Windows.Forms.FolderBrowserDialog
        try {
            $picker.Description = 'Select the Erenshor game folder or the folder containing it'
            $picker.ShowNewFolderButton = $false
            if ($picker.ShowDialog() -ne [Windows.Forms.DialogResult]::OK) { return }
            $game = Resolve-ErenshorFolder $picker.SelectedPath
        } finally { $picker.Dispose() }
        if (!$game) { throw 'Neither the selected folder nor its Erenshor subfolder contains the game.' }
    }
}
Write-Host "Erenshor folder: $game"
if ($DetectOnly) { return }
$executable = Join-Path $game 'Erenshor.exe'
$gameAssembly = Join-Path $game 'Erenshor_Data\Managed\Assembly-CSharp.dll'
foreach ($required in @($executable, $gameAssembly, (Join-Path $game 'Lunaris.dll'))) {
    if (!(Test-Path -LiteralPath $required -PathType Leaf)) {
        throw "Missing $required. Run the Ascendant Realms Co-op Setup for this folder first."
    }
}

$plugins = Join-Path $game 'plugins'
New-Item -ItemType Directory -Path $plugins -Force | Out-Null
$buildDependencies = Join-Path $game 'AscendantRealmsBuild'
$harmony = Find-Dependency $HarmonyPath @(
    (Join-Path $buildDependencies '0Harmony.dll'), (Join-Path $game '0Harmony.dll'), (Join-Path $plugins '0Harmony.dll')
)
$heroic = Find-Dependency $HeroicEnginePath @(
    (Join-Path $buildDependencies 'HeroicEngine.dll'), (Join-Path $plugins 'ErenshorHeroicdifficulty.dll')
)
$destination = Join-Path $plugins 'AscendantRealms.dll'
$coop = @(Get-ChildItem -LiteralPath $plugins -Recurse -File -Filter 'ErenshorCoop80Runtime.dll')
if ($coop.Count -gt 1) { throw 'Keep one installed copy of ErenshorCoop80Runtime.dll before updating.' }
$coopDestination = if ($coop.Count -eq 1) { $coop[0].FullName }
$stateFile = Join-Path $game '.ascendant-realms-install.json'
$gameHash = Get-Sha256 $gameAssembly
$state = $null
$lock = [IO.File]::Open((Join-Path $plugins '.ascendant-realms-update.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
try {
    & {
    if (Test-Path -LiteralPath $stateFile -PathType Leaf) {
        try {
            $state = Get-Content -LiteralPath $stateFile -Raw | ConvertFrom-Json
        } catch {
            Write-Warning 'The previous update record could not be read. The installed DLL will be backed up before replacement.'
        }
    }

    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    $headers = @{ Accept = 'application/vnd.github+json'; 'User-Agent' = 'AscendantRealms-Updater' }
    if ($env:ASCENDANT_REALMS_GITHUB_TOKEN) { $headers.Authorization = "Bearer $env:ASCENDANT_REALMS_GITHUB_TOKEN" }
    $api = "https://api.github.com/repos/$repository"
    $commit = (Invoke-RestMethod -Uri "$api/commits/$branch" -Headers $headers -TimeoutSec 30).sha
    if ($commit -cnotmatch '^[0-9a-f]{40}$') { throw 'GitHub did not return a valid commit ID.' }

    if (!$Force -and ($state.commit -eq $commit -or $state.updateBaseCommit -eq $commit) -and $state.gameSha256 -eq $gameHash -and
        (Test-Path -LiteralPath $destination -PathType Leaf) -and
        $state.dllSha256 -eq (Get-Sha256 $destination) -and
        (!$coopDestination -or $state.coopSha256 -eq (Get-Sha256 $coopDestination))) {
        Write-Host "Ascendant Realms $($state.version) is already current for this game copy."
        return
    }

    if (Test-Path -LiteralPath $destination -PathType Leaf) {
        $installed = [Reflection.AssemblyName]::GetAssemblyName($destination)
        $projectInfo = Invoke-RestMethod -Uri "$api/contents/src/AscendantRealms/AscendantRealms.csproj?ref=$commit" -Headers $headers -TimeoutSec 30
        if ($projectInfo.encoding -eq 'base64') {
            $projectText = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($projectInfo.content))
            if ($projectText -match '<Version>([0-9]+(?:\.[0-9]+){1,3})</Version>') {
                $publishedVersion = [version]$Matches[1]
                $publishedVersion = [version]::new($publishedVersion.Major, $publishedVersion.Minor,
                    [Math]::Max(0, $publishedVersion.Build), [Math]::Max(0, $publishedVersion.Revision))
                if ($installed.Name -eq 'AscendantRealms' -and $installed.Version -gt $publishedVersion) {
                    Write-Host "Keeping Ascendant Realms $($installed.Version). GitHub currently publishes $publishedVersion."
                    return
                }
            }
        }
    }

    Assert-GameClosed $executable
    if (!$harmony) { throw 'Missing 0Harmony.dll. Put it in AscendantRealmsBuild beside the game or pass -HarmonyPath.' }
    # The .NET runtime alone also provides a dotnet command, but building needs an SDK.
    $sdks = @()
    if (Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue) {
        $sdks = @(& dotnet --list-sdks 2>$null | Where-Object { $_ -match '^\d' })
    }
    if ($sdks.Count -eq 0) {
        throw ('The updater builds the mod on this PC and needs the .NET SDK (not just the .NET runtime). ' +
            'Install the .NET 8 SDK (x64) from https://dotnet.microsoft.com/download/dotnet/8.0, ' +
            'or run: winget install Microsoft.DotNet.SDK.8 . Then run Play-With-Updates again. The installed DLL is unchanged.')
    }
    if ($state.embeddedHeroic -and !$heroic) {
        throw 'The installed build embeds a Heroic engine. Supply the same local engine with -HeroicEnginePath to preserve it.'
    }

    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
    $scratch = Join-Path $tempRoot ('AscendantRealms-update-' + [Guid]::NewGuid().ToString('N'))
    $null = [IO.Directory]::CreateDirectory($scratch)
    try {
        $archive = Join-Path $scratch 'source.zip'
        $source = Join-Path $scratch 'source'
        Write-Host "Building GitHub commit $($commit.Substring(0, 12)) against $game."
        Invoke-WebRequest -UseBasicParsing -Uri "$api/zipball/$commit" -Headers $headers -TimeoutSec 180 -OutFile $archive
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [IO.Compression.ZipFile]::ExtractToDirectory($archive, $source)
        $sourceRoot = @(Get-ChildItem -LiteralPath $source -Directory)
        if ($sourceRoot.Count -ne 1) { throw 'The GitHub source archive did not contain one project root.' }
        $project = Join-Path $sourceRoot[0].FullName 'src\AscendantRealms\AscendantRealms.csproj'
        $output = Join-Path $scratch 'build'
        $nugetConfig = Join-Path $scratch 'NuGet.Config'
        [IO.File]::WriteAllText($nugetConfig, '<configuration><packageSources><clear /></packageSources></configuration>')
        $buildArgs = @('build', $project, '-c', 'Release', '--nologo', '-o', $output,
            "-p:GameDir=$game", "-p:HarmonyPath=$harmony", "-p:RestoreConfigFile=$nugetConfig")
        if ($heroic) { $buildArgs += "-p:HeroicEnginePath=$heroic" }
        & dotnet @buildArgs
        if ($LASTEXITCODE -ne 0) { throw 'The new source did not build against this copy of Erenshor. The installed DLL is unchanged.' }

        $built = Join-Path $output 'AscendantRealms.dll'
        $assembly = [Reflection.AssemblyName]::GetAssemblyName($built)
        if ($assembly.Name -ne 'AscendantRealms') { throw 'The build did not produce the expected Ascendant Realms assembly.' }
        if (Test-Path -LiteralPath $destination -PathType Leaf) {
            $installed = [Reflection.AssemblyName]::GetAssemblyName($destination)
            if ($installed.Name -eq $assembly.Name -and $installed.Version -gt $assembly.Version) {
                Write-Host "Keeping Ascendant Realms $($installed.Version). GitHub currently builds $($assembly.Version)."
                return
            }
        }
        $coopBuilt = $null
        if ($coopDestination) {
            $coopProject = Join-Path $sourceRoot[0].FullName 'src\ErenshorCoop80Runtime\ErenshorCoop80Runtime.csproj'
            if (!(Test-Path -LiteralPath $coopProject -PathType Leaf)) {
                throw 'GitHub does not have the co-op updater source yet. The installed files are unchanged.'
            }
            $coopOutput = Join-Path $scratch 'build-coop'
            & dotnet build $coopProject -c Release --nologo -o $coopOutput "-p:GameDir=$game" "-p:HarmonyPath=$harmony" "-p:RestoreConfigFile=$nugetConfig"
            if ($LASTEXITCODE -ne 0) { throw 'The co-op runtime did not build. The installed files are unchanged.' }
            $coopBuilt = Join-Path $coopOutput 'ErenshorCoop80Runtime.dll'
            if ([Reflection.AssemblyName]::GetAssemblyName($coopBuilt).Name -ne 'ErenshorCoop80Runtime') {
                throw 'The build did not produce the expected co-op runtime.'
            }
        }
        $builtHash = Get-Sha256 $built
        Assert-GameClosed $executable
        if ((Get-Sha256 $gameAssembly) -ne $gameHash) {
            throw 'Erenshor changed while the updater was building. Run the updater again.'
        }

        $nextState = Join-Path $scratch 'install.json'
        $coopHash = $null
        if ($coopBuilt) { $coopHash = Get-Sha256 $coopBuilt }
        [ordered]@{
            commit = $commit
            version = $assembly.Version.ToString()
            gameSha256 = $gameHash
            dllSha256 = $builtHash
            coopSha256 = $coopHash
            embeddedHeroic = [bool]$heroic
        } | ConvertTo-Json | Set-Content -LiteralPath $nextState -Encoding UTF8
        $files = [ordered]@{ $destination = $built }
        if ($coopBuilt) { $files[$coopDestination] = $coopBuilt }
        foreach ($name in @('Play-With-Updates.bat', 'Update-Ascendant-Realms.bat', 'Update-AscendantRealms.ps1')) {
            $files[(Join-Path $game $name)] = Join-Path $sourceRoot[0].FullName "installer/$name"
        }
        $files[$stateFile] = $nextState
        $backupDirectory = Join-Path $game ('AscendantRealmsBackups\update-' + [Guid]::NewGuid().ToString('N'))
        Install-UpdateFiles $files $backupDirectory
        Write-Host "Installed Ascendant Realms $($assembly.Version) from $($commit.Substring(0, 12))."
    } finally {
        $resolvedScratch = (Resolve-Path -LiteralPath $scratch).Path
        if ($resolvedScratch -eq $scratch -and $resolvedScratch.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase)) {
            try { Remove-Item -LiteralPath $resolvedScratch -Recurse -Force }
            catch { Write-Warning "Could not remove temporary build files at $resolvedScratch." }
        }
    }
    }
} finally {
    $lock.Dispose()
}
if ($Launch) {
    Assert-GameClosed $executable
    Start-Process -FilePath $executable -WorkingDirectory $game -WindowStyle Normal
}
