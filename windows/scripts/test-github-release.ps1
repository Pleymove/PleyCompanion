#Requires -Version 7.4
<#
.SYNOPSIS
    Checks the real update path through GitHub Releases on a GitHub-hosted Windows runner.
.DESCRIPTION
    Installs PleyCompanion-Setup.exe of the starting version from its own release (after checking it
    against that release's SHA256SUMS.txt), then runs the installed public build's updater headless
    (--pley-smoke-update --apply), which reads Pleymove/PleyCompanion's releases anonymously like any
    installed app. From an older version it must download, verify and apply the latest one and restart
    as it; from the latest it must find nothing newer. GitHub's anonymous rate limit is retried.
    -Channel beta (0.12.10): from the latest stable version (by default), the Stable channel must not
    offer the latest beta (a GitHub prerelease), then the Beta channel must install it and restart.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Repository,
    [ValidateSet('stable', 'beta')] [string] $Channel = 'stable',
    [string] $FromVersion,
    [Parameter(Mandatory)] [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
$profileDirectory = Join-Path $env:LOCALAPPDATA 'PleyCompanion'
$installDirectory = Join-Path $env:RUNNER_TEMP 'pley-release-install'
if ($env:GITHUB_ACTIONS -ne 'true' -or (Test-Path $profileDirectory) -or (Test-Path $installDirectory)) {
    throw 'This check needs an unused PleyCompanion profile on a GitHub-hosted Windows runner.'
}
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$summary = [System.Collections.Generic.List[string]]::new()
function Note([string] $line) { Write-Host $line; $summary.Add($line) }

try {
    $releases = gh api "repos/$Repository/releases?per_page=100" | ConvertFrom-Json
    $published = @($releases | Where-Object { !$_.draft -and !$_.prerelease -and $_.tag_name -match '^v\d+\.\d+\.\d+$' } |
        Sort-Object { [version]$_.tag_name.Substring(1) } -Descending)
    if (!$published) { throw "No published release in $Repository." }
    $latest = $published[0].tag_name.Substring(1)
    if ($Channel -eq 'beta') {
        $betas = @($releases | Where-Object { !$_.draft -and $_.prerelease -and $_.tag_name -match '^v\d+\.\d+\.\d+-beta\.\d+$' } |
            Sort-Object { [semver]$_.tag_name.Substring(1) } -Descending)
        if (!$betas) { throw "No published beta in $Repository." }
        $beta = $betas[0].tag_name.Substring(1)
        if (!$FromVersion) { $FromVersion = $latest }
        Note "Latest stable: $latest. Latest beta: $beta. Installed first: $FromVersion."
    }
    else {
        if (!$FromVersion) { $FromVersion = if ($published.Count -gt 1) { $published[1].tag_name.Substring(1) } else { $latest } }
        Note "Latest published: $latest. Installed first: $FromVersion."
    }

    $download = Join-Path $env:RUNNER_TEMP 'pley-release-download'
    gh release download "v$FromVersion" --repo $Repository --dir $download --pattern 'PleyCompanion-Setup.exe' --pattern 'SHA256SUMS.txt'
    $expected = (Get-Content (Join-Path $download 'SHA256SUMS.txt') | Where-Object { $_ -like '*  PleyCompanion-Setup.exe' }) -split '  ' | Select-Object -First 1
    $actual = (Get-FileHash (Join-Path $download 'PleyCompanion-Setup.exe') -Algorithm SHA256).Hash.ToLowerInvariant()
    if (!$expected -or $actual -ne $expected) { throw "PleyCompanion-Setup.exe of v$FromVersion does not match its SHA256SUMS.txt." }
    Note "PleyCompanion-Setup.exe v$FromVersion matches SHA256SUMS.txt ($actual)."

    $setup = Start-Process (Join-Path $download 'PleyCompanion-Setup.exe') -PassThru -Wait -ArgumentList @(
        '--silent', '--installto', ('"{0}"' -f $installDirectory), '--log', ('"{0}"' -f (Join-Path $OutputDirectory 'setup.log')))
    if ($setup.ExitCode -ne 0) { throw "Installer failed with exit code $($setup.ExitCode)." }
    $executable = Join-Path $installDirectory 'current/PleyCompanion.exe'
    Note "Installed $((Get-Item $executable).VersionInfo.FileVersion)."
    New-Item -ItemType Directory -Force -Path $profileDirectory | Out-Null
    '{"openclicky.firstRunTour.step":"dictate","openclicky.settingsTourPlayed":true}' | Set-Content (Join-Path $profileDirectory 'preferences.json') -Encoding utf8NoBOM

    $appLog = Join-Path $profileDirectory 'Logs/app.log'
    # The installed app's updater, headless; GitHub's anonymous rate limit (exit 20) is waited out.
    function Invoke-Updater([string] $Name, [string] $UpdateChannel, [string[]] $Extra = @()) {
        $report = Join-Path $OutputDirectory "$Name.txt"
        for ($attempt = 1; $attempt -le 4; $attempt++) {
            $run = Start-Process $executable -PassThru -ArgumentList (@('--pley-smoke-update', ('"{0}"' -f $report), '--channel', $UpdateChannel) + $Extra)
            if (!$run.WaitForExit(600000)) { Stop-Process -Id $run.Id -Force; throw "$Name timed out." }
            $script:lines = Get-Content $report
            Note "$Name, attempt $attempt, exit $($run.ExitCode):"
            $script:lines | ForEach-Object { Note "    $_" }
            if (!($script:lines -contains 'build: public build (GitHub releases only)') -or !($script:lines -contains "feed: https://github.com/$Repository/releases")) {
                throw 'The installed build did not read the GitHub feed.'
            }
            if ($run.ExitCode -ne 20) { break }
            Start-Sleep -Seconds 90
        }
        return $run.ExitCode
    }

    if ($Channel -eq 'beta') {
        $exit = Invoke-Updater 'stable-channel' 'stable'
        $found = $lines | Select-String -Pattern '^check: (\S+) available' | Select-Object -First 1
        $offered = if ($found) { $found.Matches[0].Groups[1].Value } else { $null }
        if ($exit -notin 0, 10 -or ($offered -and $offered -match '-')) { throw "The Stable channel offered a prerelease or failed (exit $exit)." }
        Note "The Stable channel did not offer $beta$(if ($offered) { " (it offered the stable $offered)" })."
        $logStart = if (Test-Path $appLog) { (Get-Item $appLog).Length } else { 0 }
        $exit = Invoke-Updater 'beta-channel' 'beta' @('--apply')
        if ($exit -ne 0 -or !($lines -match "^check: $([regex]::Escape($beta)) available") -or !($lines -match '^download 1: verified|^download: already')) {
            throw "The Beta channel did not download and verify $beta (exit $exit)."
        }
        $target = "$(($beta -split '-')[0]).0"
        $restarted = $false
        for ($wait = 0; $wait -lt 240; $wait++) {
            Start-Sleep -Milliseconds 500
            $stream = if (Test-Path $appLog) { [IO.File]::Open($appLog, 'Open', 'Read', 'ReadWrite') } else { $null }
            $log = if ($stream) { try { $stream.Position = [Math]::Min($logStart, $stream.Length); [IO.StreamReader]::new($stream).ReadToEnd() } finally { $stream.Dispose() } } else { '' }
            if ($log -match "launch: PleyCompanion $([regex]::Escape($target))[^\n]*\n(?s:.*)launch: ready") { $restarted = $true; break }
        }
        if (!$restarted) { throw "PleyCompanion did not restart as $beta." }
        Get-Process -Name 'PleyCompanion' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 2
        $exit = Invoke-Updater 'after-restart' 'beta'
        if (!($lines -contains "installed: $beta")) { throw "$beta is not the installed version after the restart." }
        Note "Updated from $FromVersion to the beta $beta through GitHub Releases (prerelease) and restarted."
        return
    }

    $exit = Invoke-Updater 'update' 'stable' @('--apply')
    $run = [pscustomobject]@{ ExitCode = $exit }

    if ($FromVersion -eq $latest) {
        if ($run.ExitCode -ne 10) { throw "Expected 'up to date' from the latest version, got exit $($run.ExitCode)." }
        Note "The latest version found nothing newer on GitHub: the feed is readable."
    }
    else {
        if ($run.ExitCode -ne 0 -or !($lines -match '^download 1: verified|^download: already')) { throw "The update to $latest did not download and verify (exit $($run.ExitCode))." }
        $target = [version]"$latest.0"
        $restarted = $false
        for ($wait = 0; $wait -lt 240; $wait++) {
            Start-Sleep -Milliseconds 500
            $version = [version](Get-Item $executable -ErrorAction SilentlyContinue).VersionInfo.FileVersion
            $log = if (Test-Path $appLog) { Get-Content $appLog -Raw } else { '' }
            if ($version -eq $target -and $log -match "launch: PleyCompanion $([regex]::Escape($target.ToString()))[^\n]*\n(?s:.*)launch: ready") { $restarted = $true; break }
        }
        if (!$restarted) { throw "PleyCompanion did not restart as $latest." }
        Note "Updated from $FromVersion to $latest through GitHub Releases and restarted as $target."
    }
}
finally {
    Get-Process -Name 'PleyCompanion' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    foreach ($log in @((Join-Path $env:LOCALAPPDATA 'velopack/velopack_PleyCompanion.Windows.log'), (Join-Path $profileDirectory 'Logs/app.log'))) {
        if (Test-Path $log) { Copy-Item $log $OutputDirectory -ErrorAction SilentlyContinue }
    }
    $summary | Set-Content (Join-Path $OutputDirectory 'summary.txt')
}
