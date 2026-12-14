[CmdletBinding()]
param(
    [string] $GameDirectory,
    [string] $HarmonyPath = $env:HarmonyPath,
    [string] $HeroicEnginePath = $env:HeroicEnginePath,
    [switch] $Force
)

$ErrorActionPreference = 'Stop'
$repository = 'Abewlb44/Erenshor'
$branch = 'main'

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

if (!$GameDirectory) {
    if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'Erenshor.exe') -PathType Leaf) {
        $GameDirectory = $PSScriptRoot
    } else {
        $GameDirectory = Join-Path ([Environment]::GetEnvironmentVariable('ProgramFiles(x86)')) 'Steam\steamapps\common\Erenshor'
    }
}

$game = (Resolve-Path -LiteralPath $GameDirectory).Path
$executable = Join-Path $game 'Erenshor.exe'
$gameAssembly = Join-Path $game 'Erenshor_Data\Managed\Assembly-CSharp.dll'
foreach ($required in @($executable, $gameAssembly, (Join-Path $game 'Lunaris.dll'))) {
    if (!(Test-Path -LiteralPath $required -PathType Leaf)) {
        throw "Missing $required. Point the updater at an Erenshor installation with Lunaris."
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
$stateFile = Join-Path $game '.ascendant-realms-install.json'
$gameHash = (Get-FileHash -LiteralPath $gameAssembly -Algorithm SHA256).Hash
$state = $null
$lock = [IO.File]::Open((Join-Path $plugins '.ascendant-realms-update.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
try {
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

    if (!$Force -and $state.commit -eq $commit -and $state.gameSha256 -eq $gameHash -and
        (Test-Path -LiteralPath $destination -PathType Leaf) -and
        $state.dllSha256 -eq (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash) {
        Write-Host "Ascendant Realms $($state.version) is already current for this game copy."
        return
    }

    Assert-GameClosed $executable
    if (!$harmony) { throw 'Missing 0Harmony.dll. Put it in AscendantRealmsBuild beside the game or pass -HarmonyPath.' }
    if (!(Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue)) {
        throw 'Install the .NET SDK before using the updater to build a new version.'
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
        Expand-Archive -LiteralPath $archive -DestinationPath $source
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
        $builtHash = (Get-FileHash -LiteralPath $built -Algorithm SHA256).Hash
        Assert-GameClosed $executable
        if ((Get-FileHash -LiteralPath $gameAssembly -Algorithm SHA256).Hash -ne $gameHash) {
            throw 'Erenshor changed while the updater was building. Run the updater again.'
        }

        $pending = Join-Path $plugins ('AscendantRealms-' + [Guid]::NewGuid().ToString('N') + '.pending')
        try {
            Copy-Item -LiteralPath $built -Destination $pending
            if ((Get-FileHash -LiteralPath $pending -Algorithm SHA256).Hash -ne $builtHash) { throw 'The copied build failed verification.' }
            if (Test-Path -LiteralPath $destination -PathType Leaf) {
                $backups = Join-Path $game 'AscendantRealmsBackups'
                New-Item -ItemType Directory -Path $backups -Force | Out-Null
                $backup = Join-Path $backups ('AscendantRealms-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '.dll')
                [IO.File]::Replace($pending, $destination, $backup)
                Write-Host "Previous DLL backed up to $backup."
            } else {
                [IO.File]::Move($pending, $destination)
            }
        } finally {
            if (Test-Path -LiteralPath $pending -PathType Leaf) { Remove-Item -LiteralPath $pending }
        }
        [ordered]@{
            commit = $commit
            version = $assembly.Version.ToString()
            gameSha256 = $gameHash
            dllSha256 = $builtHash
            embeddedHeroic = [bool]$heroic
        } | ConvertTo-Json | Set-Content -LiteralPath $stateFile -Encoding UTF8
        Write-Host "Installed Ascendant Realms $($assembly.Version)."
    } finally {
        $resolvedScratch = (Resolve-Path -LiteralPath $scratch).Path
        if ($resolvedScratch -eq $scratch -and $resolvedScratch.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -LiteralPath $resolvedScratch -Recurse -Force
        }
    }
} finally {
    $lock.Dispose()
}
