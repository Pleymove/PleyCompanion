#Requires -Version 7.4
<#
.SYNOPSIS
    Builds the self-contained Windows x64 app and packages it with Velopack.
.DESCRIPTION
    The installer and its SHA-256 are written to windows\Releases\win-x64, beside the Velopack
    packages (full, and delta when a previous release is given) and releases.pleycompanion-win-x64.json.
    The version defaults to windows\Directory.Build.props. Run with PowerShell 7 on Windows x64.
.PARAMETER ReleaseNotes
    A Markdown file shown in the app's update panel (vpk --releaseNotes).
.PARAMETER PreviousReleaseDirectory
    A folder with the previous release's full package and feed (vpk download github, or an earlier
    build): Velopack then also builds a delta package from it.
.PARAMETER PublishDirectory
    Where the app is published before packaging (default windows\publish\win-x64).
.PARAMETER ReleaseDirectory
    Where the packages are written (default windows\Releases\win-x64).
.PARAMETER UpdateTestFeed
    Builds an update test build, which reads PLEY_UPDATE_FEED (a feed on this PC). For the CI update
    test only: never publish such a build. Without it, the app reads only GitHub releases.
#>
[CmdletBinding()]
param(
    [string] $Version,
    [string] $ReleaseNotes,
    [string] $PreviousReleaseDirectory,
    [string] $PublishDirectory,
    [string] $ReleaseDirectory,
    [switch] $UpdateTestFeed
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

if (-not $IsWindows -or [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64') {
    throw 'Run the packaging script with PowerShell 7 on Windows x64.'
}

$windowsDirectory = Split-Path -Parent $PSScriptRoot
$project = 'src/OpenClicky.Windows/OpenClicky.Windows.csproj'
$publishDirectory = if ($PublishDirectory) { [IO.Path]::GetFullPath($PublishDirectory) } else { Join-Path $windowsDirectory 'publish/win-x64' }
$releaseDirectory = if ($ReleaseDirectory) { [IO.Path]::GetFullPath($ReleaseDirectory) } else { Join-Path $windowsDirectory 'Releases/win-x64' }
$channel = 'pleycompanion-win-x64'
if ($ReleaseNotes) { $ReleaseNotes = (Resolve-Path -LiteralPath $ReleaseNotes).Path }
if ($PreviousReleaseDirectory) { $PreviousReleaseDirectory = (Resolve-Path -LiteralPath $PreviousReleaseDirectory).Path }

Push-Location $windowsDirectory
try {
    if (-not $Version) {
        [xml] $buildProps = Get-Content -Raw Directory.Build.props
        $Version = $buildProps.Project.PropertyGroup.Version
    }
    if ($Version -cnotmatch '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-[A-Za-z]+\.(0|[1-9][0-9]*))?\z') {
        throw 'Use a version in X.Y.Z or X.Y.Z-tag.N format.'
    }

    dotnet tool restore
    ./scripts/fetch-speech-model.ps1

    foreach ($directory in @($publishDirectory, $releaseDirectory)) {
        if (Test-Path -LiteralPath $directory) { Remove-Item -LiteralPath $directory -Recurse -Force }
    }
    if ($PreviousReleaseDirectory) {
        # The previous full package and feed: vpk pack builds the delta from them.
        New-Item -ItemType Directory -Path $releaseDirectory | Out-Null
        $previous = @(Get-ChildItem -LiteralPath $PreviousReleaseDirectory -File | Where-Object { $_.Name -like '*-full.nupkg' -or $_.Name -eq "releases.$channel.json" })
        if (!($previous | Where-Object Name -like '*-full.nupkg')) { throw "No full package in $PreviousReleaseDirectory." }
        $previous | Copy-Item -Destination $releaseDirectory
        Write-Host "Previous release: $(($previous | ForEach-Object Name) -join ', ')"
    }

    Write-Host "Publishing PleyCompanion $Version (win-x64)"
    $testFeed = if ($UpdateTestFeed) { Write-Host 'Update test build: PLEY_UPDATE_FEED is honoured. Never publish it.'; 'true' } else { 'false' }
    dotnet publish $project -c Release -r win-x64 --self-contained true -p:RestoreLockedMode=true "-p:Version=$Version" "-p:PleyUpdateTestFeed=$testFeed" -o $publishDirectory
    Copy-Item -LiteralPath ../LICENSE -Destination $publishDirectory

    $notesArguments = if ($ReleaseNotes) { @('--releaseNotes', $ReleaseNotes) } else { @() }
    dotnet tool run vpk -- --skip-updates pack --packId PleyCompanion.Windows --packVersion $Version `
        --packDir $publishDirectory --mainExe PleyCompanion.exe --packTitle PleyCompanion --packAuthors Pleymove `
        --icon 'src/OpenClicky.Windows/Assets/OpenClicky.ico' --runtime win-x64 --channel $channel `
        --shortcuts 'Desktop,StartMenuRoot' --noPortable @notesArguments -o $releaseDirectory

    $setup = @(Get-ChildItem -LiteralPath $releaseDirectory -File -Filter '*-Setup.exe')
    if ($setup.Count -ne 1) { throw "Expected one Velopack installer, found $($setup.Count)." }
    $installer = Join-Path $releaseDirectory 'PleyCompanion-Setup.exe'
    if ($setup[0].FullName -ne $installer) { Move-Item -LiteralPath $setup[0].FullName -Destination $installer }
    $hash = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  PleyCompanion-Setup.exe" | Set-Content -LiteralPath (Join-Path $releaseDirectory 'SHA256SUMS.txt') -Encoding ascii
    Write-Host "Installer: $installer"
}
finally {
    Pop-Location
}
