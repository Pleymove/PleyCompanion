#Requires -Version 7.4
<#
.SYNOPSIS
    A real in-app update on a GitHub-hosted Windows runner: install version A with its installer,
    serve version B from a Velopack feed on this PC, then let the installed app check, download,
    verify, apply and restart, and check that the profile came through untouched.
.DESCRIPTION
    Scenarios, in order, all on the same installed A:
      1. no connection      the feed's port is closed: the check fails as a network error.
      2. invalid package    every package is corrupted: the download fails its SHA-256, nothing is kept.
      3. delta corrupted    the delta fails its SHA-256: Velopack falls back to the full package.
      4. download cut       each package stops halfway once: the download fails, Réessayer succeeds.
      5. the real update    the app is opened on Settings › Général and its buttons are pressed through
                            UI Automation: Rechercher les mises à jour, Télécharger, Installer et
                            redémarrer. Velopack applies B and restarts it; B must start with the
                            seeded settings, keys, models and shortcuts unchanged.
    Scenarios 1 to 4 run the same UpdateController headless (--pley-smoke-update). The feed is
    windows/scripts/update-feed-server.py, reached through PLEY_UPDATE_FEED (loopback only).
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Installer,
    [Parameter(Mandatory)] [string] $FeedDirectory,
    [Parameter(Mandatory)] [version] $ExpectedVersion,
    [Parameter(Mandatory)] [version] $TargetVersion,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [int] $Port = 8765
)

$ErrorActionPreference = 'Stop'
$profileDirectory = Join-Path $env:LOCALAPPDATA 'PleyCompanion'
$installDirectory = Join-Path $env:RUNNER_TEMP 'pley-update-install'
if ($env:GITHUB_ACTIONS -ne 'true' -or !$env:RUNNER_TEMP -or (Test-Path $profileDirectory) -or (Test-Path $installDirectory)) {
    throw 'The update test needs an unused PleyCompanion profile on a GitHub-hosted Windows runner.'
}
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$OutputDirectory = (Resolve-Path $OutputDirectory).Path
$FeedDirectory = (Resolve-Path $FeedDirectory).Path
$summary = [System.Collections.Generic.List[string]]::new()
function Note([string] $line) { Write-Host $line; $summary.Add($line) }

# MARK: - Install A and seed a profile

$setupLog = Join-Path $OutputDirectory 'setup-a.log'
$process = Start-Process -FilePath (Resolve-Path $Installer).Path -PassThru -Wait -ArgumentList @(
    '--silent', '--installto', ('"{0}"' -f $installDirectory), '--log', ('"{0}"' -f $setupLog))
if ($process.ExitCode -ne 0) { throw "Installer failed with exit code $($process.ExitCode)." }
$executable = Join-Path $installDirectory 'current/PleyCompanion.exe'
$packages = Join-Path $installDirectory 'packages'
$installed = [version](Get-Item $executable).VersionInfo.FileVersion
if ($installed -ne $ExpectedVersion) { throw "Expected $ExpectedVersion installed, found $installed." }
Note "Installed $installed with PleyCompanion-Setup.exe. Packages kept by the installer: $((Get-ChildItem $packages -File -ErrorAction SilentlyContinue | ForEach-Object Name) -join ', ')"

$shell = Join-Path $profileDirectory 'shell.json'
$preferences = Join-Path $profileDirectory 'preferences.json'
$parakeet = Join-Path $profileDirectory 'Models/ParakeetUltra/sherpa-onnx-nemo-parakeet-tdt-0.6b-ultra-int8/tokens.txt'
$pocket = Join-Path $profileDirectory 'Models/PocketTTS/estelle/voice.bin'
foreach ($file in @($shell, $parakeet, $pocket)) { New-Item -ItemType Directory -Force -Path (Split-Path $file) | Out-Null }
'{"language":"fr","speechVoice":"pocket-estelle","transcriptionProvider":"parakeet","parakeetModel":"parakeet-ultra","anthropicApiKey":"ci-fake-anthropic-key","openaiApiKey":"ci-fake-key","extra":42}' |
    Set-Content -LiteralPath $shell -Encoding utf8NoBOM
'{"dictation.engine":"parakeet","dictation.language":"fr-FR","dictation.key":"rightShift","launcher.shortcut":2,"openclicky.firstRunTour.step":"dictate","openclicky.settingsTourPlayed":true,"isOpenClickyRealtimeVoiceEnabled":false}' |
    Set-Content -LiteralPath $preferences -Encoding utf8NoBOM
'ci-parakeet-ultra-marker' | Set-Content -LiteralPath $parakeet
'ci-pocket-estelle-marker' | Set-Content -LiteralPath $pocket
$modelHashes = Get-FileHash -LiteralPath @($parakeet, $pocket)

# MARK: - The feed

$serverLog = Join-Path $OutputDirectory 'feed-server.log'
$server = Start-Process -FilePath 'python' -PassThru -NoNewWindow -ArgumentList @(
    '-I', ('"{0}"' -f (Join-Path $PSScriptRoot 'update-feed-server.py')), '--root', ('"{0}"' -f $FeedDirectory),
    '--port', $Port, '--log', ('"{0}"' -f $serverLog))
$feed = "http://127.0.0.1:$Port"
for ($attempt = 0; $attempt -lt 40; $attempt++) {
    try { Invoke-WebRequest "$feed/ok/releases.pleycompanion-win-x64.json" -UseBasicParsing -TimeoutSec 2 | Out-Null; break } catch { Start-Sleep -Milliseconds 250 }
}
$feedJson = Get-Content -Raw (Join-Path $FeedDirectory 'releases.pleycompanion-win-x64.json') | ConvertFrom-Json
Note "Feed: $(($feedJson.Assets | ForEach-Object { "$($_.Type) $($_.Version) ($($_.Size) bytes)" }) -join '; ')"

$targetText = "$($TargetVersion.Major).$($TargetVersion.Minor).$($TargetVersion.Build)"
$basePackage = Get-ChildItem $FeedDirectory -File -Filter '*-full.nupkg' | Where-Object { $_.Name -notlike "*$targetText*" } | Select-Object -First 1
if (!$basePackage) { throw "The feed has no full package of $ExpectedVersion to build deltas on." }

# Each download attempt leaves only its target in packages (Velopack's CleanPackagesExcept): put back the
# state of a fresh installation, the installed version's full package, which deltas start from.
function Reset-Packages {
    Get-ChildItem $packages -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -like "*$targetText*" -or $_.Name -like '*.partial' } |
        Remove-Item -Force
    if (!(Test-Path (Join-Path $packages $basePackage.Name))) { Copy-Item $basePackage.FullName $packages }
}

function Invoke-Scenario([string] $Name, [string] $Feed, [int] $ExpectedExit, [string[]] $Extra = @()) {
    $report = Join-Path $OutputDirectory "$Name.txt"
    $env:PLEY_UPDATE_FEED = $Feed
    try {
        $run = Start-Process -FilePath $executable -PassThru -ArgumentList (@('--pley-smoke-update', ('"{0}"' -f $report)) + $Extra)
        if (!$run.WaitForExit(240000)) { Stop-Process -Id $run.Id -Force; throw "$Name timed out." }
    }
    finally {
        Remove-Item Env:PLEY_UPDATE_FEED -ErrorAction SilentlyContinue
    }
    $lines = if (Test-Path $report) { Get-Content $report } else { @('(no report)') }
    Note "Scenario $Name, exit $($run.ExitCode) (expected $ExpectedExit):"
    $lines | ForEach-Object { Note "    $_" }
    if ($run.ExitCode -ne $ExpectedExit) { throw "Scenario $Name ended with $($run.ExitCode), expected $ExpectedExit." }
    $version = [version](Get-Item $executable).VersionInfo.FileVersion
    if ($version -ne $ExpectedVersion) { throw "Scenario $Name changed the installed version to $version." }
    return $lines
}

function Read-Since([string] $path, [long] $offset) {
    if (!(Test-Path $path)) { return '' }
    $stream = [IO.File]::Open($path, 'Open', 'Read', 'ReadWrite')
    try { $stream.Position = [Math]::Min($offset, $stream.Length); return [IO.StreamReader]::new($stream).ReadToEnd() } finally { $stream.Dispose() }
}

$velopackLog = Join-Path $env:LOCALAPPDATA 'velopack/velopack_PleyCompanion.Windows.log'
function Velopack-LogLength { if (Test-Path $velopackLog) { (Get-Item $velopackLog).Length } else { 0 } }
function Velopack-LogSince([long] $offset) { Read-Since $velopackLog $offset }

try {
    # 1. No connection: nothing listens on port 9.
    $lines = Invoke-Scenario 'scenario-1-no-connection' 'http://127.0.0.1:9/' 20
    if (!($lines -match '^build: update test build')) { throw 'The installer under test is not an update test build (build-release.ps1 -UpdateTestFeed).' }
    if (!($lines -match 'check: failed, Network')) { throw 'The closed port was not reported as a network failure.' }

    # 2. Invalid package: every package is corrupted (the delta, then the full package it falls back to).
    Reset-Packages
    $lines = Invoke-Scenario 'scenario-2-invalid-package' "$feed/bad/" 31
    if (!($lines -match 'download 1: failed, Integrity')) { throw 'The corrupted package was not reported as invalid.' }
    $left = @(Get-ChildItem $packages -File | Where-Object { $_.Name -like "*$targetText*" })
    if ($left) { throw "A corrupted package stayed on disk: $($left.Name -join ', ')" }
    Note '    No package of the new version was left on disk.'

    # 3. Corrupted delta: Velopack falls back to the full package.
    Reset-Packages
    $offset = Velopack-LogLength
    $lines = Invoke-Scenario 'scenario-3-delta-fallback' "$feed/baddelta/" 0
    $log = Velopack-LogSince $offset
    if ($lines -match 'delta [1-9]') {
        if ($log -notmatch 'falling back to full update') { throw 'The corrupted delta did not fall back to the full package.' }
        Note '    Velopack log: "Unable to apply delta updates, falling back to full update."'
    }
    else {
        Note '    No delta was offered (Velopack had no local base package): the full package was used.'
    }

    # 4. Download cut halfway, then Réessayer.
    Reset-Packages
    $lines = Invoke-Scenario 'scenario-4-interrupted-then-retry' "$feed/cut/" 0 @('--retry')
    if (!($lines -match 'download 1: failed, Network') -or !($lines -match 'download 2: verified')) { throw 'The cut download was not retried successfully.' }

    # 5. The real update, through the settings window's buttons, from a fresh installation's state.
    Reset-Packages
    $offset = Velopack-LogLength
    $appLog = Join-Path $profileDirectory 'Logs/app.log'
    $logStart = if (Test-Path $appLog) { (Get-Item $appLog).Length } else { 0 }
    $env:PLEY_UPDATE_FEED = "$feed/ok/"
    $app = Start-Process -FilePath $executable -PassThru -ArgumentList '--pley-show-updates'
    Remove-Item Env:PLEY_UPDATE_FEED
    for ($wait = 0; $wait -lt 120; $wait++) {
        if ($app.HasExited) { throw "PleyCompanion $ExpectedVersion exited at startup with code $($app.ExitCode)." }
        if ((Read-Since $appLog $logStart) -match 'launch: ready') { break }
        Start-Sleep -Milliseconds 500
    }
    Start-Sleep -Seconds 3
    $driverReport = Join-Path $OutputDirectory 'scenario-5-ui.txt'
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'update-ui-driver.ps1') `
        -ProcessId $app.Id -Report $driverReport -Screenshots $OutputDirectory
    $driverExit = $LASTEXITCODE
    Note "Scenario scenario-5-real-update, UI driver exit $($driverExit):"
    if (Test-Path $driverReport) { Get-Content $driverReport | ForEach-Object { Note "    $_" } }
    if ($driverExit -ne 0) { throw 'The update could not be driven from the settings window.' }

    # Velopack applies B and starts it again.
    $updated = $false
    for ($wait = 0; $wait -lt 240; $wait++) {
        Start-Sleep -Milliseconds 500
        $version = [version](Get-Item $executable -ErrorAction SilentlyContinue).VersionInfo.FileVersion
        $text = Read-Since $appLog $logStart
        $launch = [regex]::Match($text, "launch: PleyCompanion $([regex]::Escape($TargetVersion.ToString()))[^\n]*\n(?s:.*)launch: ready")
        if ($version -eq $TargetVersion -and $launch.Success) { $updated = $true; break }
    }
    if (!$updated) { throw "PleyCompanion did not restart as $TargetVersion (installed: $version)." }
    Note "    Restarted as $TargetVersion; app.log reports 'launch: PleyCompanion $TargetVersion' then 'launch: ready'."
    $applied = Velopack-LogSince $offset
    Note ("    Package used: " + $(if ($applied -match 'Delta update download complete') { 'delta (differential update)' } elseif ($applied -match 'Full release download complete') { 'full package' } else { 'not found in the Velopack log' }))

    # The profile came through.
    $afterShell = Get-Content -LiteralPath $shell -Raw | ConvertFrom-Json
    $afterPreferences = Get-Content -LiteralPath $preferences -Raw | ConvertFrom-Json
    if ($afterShell.anthropicApiKey -ne 'ci-fake-anthropic-key' -or $afterShell.openaiApiKey -ne 'ci-fake-key' -or $afterShell.extra -ne 42 -or
        $afterShell.speechVoice -ne 'pocket-estelle' -or $afterShell.parakeetModel -ne 'parakeet-ultra' -or $afterShell.language -ne 'fr' -or
        $afterPreferences.'dictation.key' -ne 'rightShift' -or $afterPreferences.'launcher.shortcut' -ne 2 -or $afterPreferences.'dictation.engine' -ne 'parakeet') {
        throw 'The update changed the settings, keys or shortcuts.'
    }
    foreach ($record in $modelHashes) {
        if ((Get-FileHash -LiteralPath $record.Path).Hash -ne $record.Hash) { throw "The update changed $($record.Path)." }
    }
    Note '    Settings, API keys, voice model files (Parakeet Ultra, Pocket Estelle markers) and shortcuts are unchanged.'
}
finally {
    Get-Process -Name 'PleyCompanion' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    if ($server -and !$server.HasExited) { Stop-Process -Id $server.Id -Force -ErrorAction SilentlyContinue }
    foreach ($log in @($velopackLog, (Join-Path $profileDirectory 'Logs/app.log'))) {
        if (Test-Path $log) { Copy-Item $log $OutputDirectory -ErrorAction SilentlyContinue }
    }
    Copy-Item (Join-Path $FeedDirectory 'releases.pleycompanion-win-x64.json') $OutputDirectory -ErrorAction SilentlyContinue
    $summary | Set-Content (Join-Path $OutputDirectory 'summary.txt')
}
