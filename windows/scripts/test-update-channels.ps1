#Requires -Version 7.4
<#
.SYNOPSIS
    The Stable and Beta update channels (0.12.10), end to end on a GitHub-hosted Windows runner, through
    Velopack's own GithubSource reading a GitHub releases API served on this PC (github-api-server.py).
.DESCRIPTION
    Installs the stable version A with its installer and seeds a profile, then, with releases published
    one after the other on the local API:
      1. stable ignores a beta    A stable and a newer prerelease B: on Stable nothing is offered, and
                                  the prerelease's feed is never even downloaded (Velopack skips it).
      2. a beta published by      A normal (not prerelease) release whose feed holds a prerelease
         mistake                  version: the app turns it down on Stable.
      3. beta from the settings   The settings window is opened and driven through UI Automation:
                                  Recevoir les versions bêta, Rechercher les mises à jour, Télécharger,
                                  Installer et redémarrer. B is installed and the app restarts.
      4. back to stable           On Stable with B installed: nothing is offered, no downgrade to A.
      5. the next stable          A stable version C newer than B is published: Stable offers it, it is
                                  downloaded, verified, applied, and the app restarts as C.
    The profile (settings, API keys, voice model files, shortcuts) must come through untouched.
    Scenarios 1, 2, 4 and 5 run the updater headless (--pley-smoke-update --channel ...).
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Installer,
    [Parameter(Mandatory)] [string] $StableDirectory,
    [Parameter(Mandatory)] [string] $BetaDirectory,
    [Parameter(Mandatory)] [string] $NextStableDirectory,
    [Parameter(Mandatory)] [string] $StableVersion,
    [Parameter(Mandatory)] [string] $BetaVersion,
    [Parameter(Mandatory)] [string] $NextStableVersion,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [int] $Port = 8766
)

$ErrorActionPreference = 'Stop'
$profileDirectory = Join-Path $env:LOCALAPPDATA 'PleyCompanion'
$installDirectory = Join-Path $env:RUNNER_TEMP 'pley-channels-install'
if ($env:GITHUB_ACTIONS -ne 'true' -or !$env:RUNNER_TEMP -or (Test-Path $profileDirectory) -or (Test-Path $installDirectory)) {
    throw 'The channel test needs an unused PleyCompanion profile on a GitHub-hosted Windows runner.'
}
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$OutputDirectory = (Resolve-Path $OutputDirectory).Path
$summary = [System.Collections.Generic.List[string]]::new()
function Note([string] $line) { Write-Host $line; $summary.Add($line) }
$feedName = 'releases.pleycompanion-win-x64.json'

# MARK: - Install A and seed a profile

$process = Start-Process -FilePath (Resolve-Path $Installer).Path -PassThru -Wait -ArgumentList @(
    '--silent', '--installto', ('"{0}"' -f $installDirectory), '--log', ('"{0}"' -f (Join-Path $OutputDirectory 'setup.log')))
if ($process.ExitCode -ne 0) { throw "Installer failed with exit code $($process.ExitCode)." }
$executable = Join-Path $installDirectory 'current/PleyCompanion.exe'
Note "Installed $((Get-Item $executable).VersionInfo.FileVersion) ($StableVersion) with PleyCompanion-Setup.exe."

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

# MARK: - The releases, as GitHub would list them

# A release publishes its own packages and its feed (the publish workflow's assets), not the earlier ones.
function Release([string] $Tag, [string] $Directory, [string] $Version, [bool] $Prerelease, [string] $PublishedAt) {
    $files = @(Get-ChildItem -LiteralPath $Directory -File | Where-Object { $_.Name -eq $feedName -or ($_.Name -like '*.nupkg' -and $_.Name -like "*-$Version-*") } | ForEach-Object Name)
    if (!($files -contains $feedName) -or !($files | Where-Object { $_ -like '*-full.nupkg' })) { throw "$Directory has no feed or full package of $Version." }
    [ordered]@{ tag = $Tag; prerelease = $Prerelease; published_at = $PublishedAt; directory = (Resolve-Path $Directory).Path; files = $files }
}
$stable = Release "v$StableVersion" $StableDirectory $StableVersion $false '2026-12-01T09:00:00Z'
$beta = Release "v$BetaVersion" $BetaDirectory $BetaVersion $true '2026-12-02T09:00:00Z'
$next = Release "v$NextStableVersion" $NextStableDirectory $NextStableVersion $false '2026-12-03T09:00:00Z'

# A normal release whose feed holds a prerelease version (a beta published by mistake). Its package is
# never downloaded: the app must turn the version down before.
$mistakeVersion = '0.99.0-beta.1'
$mistakeDirectory = Join-Path $env:RUNNER_TEMP 'pley-mistake-release'
New-Item -ItemType Directory -Force -Path $mistakeDirectory | Out-Null
$template = (Get-Content -Raw (Join-Path $BetaDirectory $feedName) | ConvertFrom-Json).Assets | Where-Object { $_.Version -eq $BetaVersion -and "$($_.Type)" -in @('Full', '1') } | Select-Object -First 1
$mistakeAsset = $template | Select-Object *
$mistakeAsset.Version = $mistakeVersion
$mistakeAsset.FileName = $template.FileName.Replace($BetaVersion, $mistakeVersion)
@{ Assets = @($mistakeAsset) } | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $mistakeDirectory $feedName) -Encoding utf8NoBOM
$mistake = [ordered]@{ tag = "v$mistakeVersion-mistake"; prerelease = $false; published_at = '2026-12-02T12:00:00Z'; directory = $mistakeDirectory; files = @($feedName) }

$spec = Join-Path $OutputDirectory 'releases.json'
function Publish([object[]] $Releases) {
    @{ releases = @($Releases | Sort-Object { $_.published_at } -Descending) } | ConvertTo-Json -Depth 6 | Set-Content $spec -Encoding utf8NoBOM
    Note "Published on the local GitHub API: $(($Releases | ForEach-Object { "$($_.tag)$(if ($_.prerelease) { ' (prerelease)' })" }) -join ', ')"
}
Publish @($stable, $beta)

$serverLog = Join-Path $OutputDirectory 'github-api.log'
$server = Start-Process -FilePath 'python' -PassThru -NoNewWindow -ArgumentList @(
    '-I', ('"{0}"' -f (Join-Path $PSScriptRoot 'github-api-server.py')), '--spec', ('"{0}"' -f $spec), '--port', $Port, '--log', ('"{0}"' -f $serverLog))
$api = "http://127.0.0.1:$Port"
for ($attempt = 0; $attempt -lt 40; $attempt++) {
    try { Invoke-WebRequest "$api/api/v3/repos/Pleymove/PleyCompanion/releases" -UseBasicParsing -TimeoutSec 2 | Out-Null; break } catch { Start-Sleep -Milliseconds 250 }
}
$feed = "github:$api/Pleymove/PleyCompanion"

function Read-Since([string] $path, [long] $offset) {
    if (!(Test-Path $path)) { return '' }
    $stream = [IO.File]::Open($path, 'Open', 'Read', 'ReadWrite')
    try { $stream.Position = [Math]::Min($offset, $stream.Length); return [IO.StreamReader]::new($stream).ReadToEnd() } finally { $stream.Dispose() }
}
function Length-Of([string] $path) { if (Test-Path $path) { (Get-Item $path).Length } else { 0 } }

function Invoke-Smoke([string] $Name, [string] $Channel, [int] $ExpectedExit, [string[]] $Extra = @()) {
    $report = Join-Path $OutputDirectory "$Name.txt"
    $env:PLEY_UPDATE_FEED = $feed
    try {
        $run = Start-Process -FilePath $executable -PassThru -ArgumentList (@('--pley-smoke-update', ('"{0}"' -f $report), '--channel', $Channel) + $Extra)
        if (!$run.WaitForExit(300000)) { Stop-Process -Id $run.Id -Force; throw "$Name timed out." }
    }
    finally {
        Remove-Item Env:PLEY_UPDATE_FEED -ErrorAction SilentlyContinue
    }
    $lines = if (Test-Path $report) { Get-Content $report } else { @('(no report)') }
    Note "Scenario $Name, exit $($run.ExitCode) (expected $ExpectedExit):"
    $lines | ForEach-Object { Note "    $_" }
    if ($run.ExitCode -ne $ExpectedExit) { throw "Scenario $Name ended with $($run.ExitCode), expected $ExpectedExit." }
    return $lines
}

$appLog = Join-Path $profileDirectory 'Logs/app.log'
function Wait-Restart([string] $Name, [long] $Offset, [string] $AssemblyVersion) {
    for ($wait = 0; $wait -lt 240; $wait++) {
        Start-Sleep -Milliseconds 500
        $text = Read-Since $appLog $Offset
        if ($text -match "launch: PleyCompanion $([regex]::Escape($AssemblyVersion))[^\n]*\n(?s:.*)launch: ready") {
            Note "    $Name : app.log reports 'launch: PleyCompanion $AssemblyVersion' then 'launch: ready'."
            Start-Sleep -Seconds 3
            Get-Process -Name 'PleyCompanion' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
            Start-Sleep -Seconds 2
            return
        }
    }
    throw "$Name : PleyCompanion did not restart as $AssemblyVersion."
}
function Assembly-Version([string] $version) { "$(($version -split '-')[0]).0" }

try {
    # 1. Stable with a newer prerelease published: nothing offered, and its feed is never downloaded.
    $offset = Length-Of $serverLog
    $lines = Invoke-Smoke 'scenario-1-stable-ignores-beta' 'stable' 10
    if (!($lines -match '^build: update test build') -or !($lines -match '^channel: stable') -or !($lines -match '^check: up to date')) { throw 'Stable did not stay up to date.' }
    $requests = Read-Since $serverLog $offset
    if ($requests -notmatch [regex]::Escape("/download/v$StableVersion/$feedName")) { throw "The stable release's feed was not read." }
    if ($requests -match [regex]::Escape("/download/v$BetaVersion/")) { throw 'The stable channel downloaded something from the prerelease.' }
    Note "    The local API log shows the stable feed read and nothing downloaded from v$BetaVersion (Velopack skipped the prerelease)."

    # 2. A prerelease version in a normal release: turned down by the app on Stable.
    Publish @($stable, $beta, $mistake)
    $lines = Invoke-Smoke 'scenario-2-beta-published-by-mistake' 'stable' 10
    if (!($lines -match [regex]::Escape("check: $mistakeVersion ignored"))) { throw "Stable did not turn down $mistakeVersion." }
    Publish @($stable, $beta)

    # 3. Beta turned on in the settings window, then the update through its buttons.
    $logStart = Length-Of $appLog
    $env:PLEY_UPDATE_FEED = $feed
    $app = Start-Process -FilePath $executable -PassThru -ArgumentList '--pley-show-updates'
    Remove-Item Env:PLEY_UPDATE_FEED
    for ($wait = 0; $wait -lt 120; $wait++) {
        if ($app.HasExited) { throw "PleyCompanion $StableVersion exited at startup with code $($app.ExitCode)." }
        if ((Read-Since $appLog $logStart) -match 'launch: ready') { break }
        Start-Sleep -Milliseconds 500
    }
    Start-Sleep -Seconds 3
    $driverReport = Join-Path $OutputDirectory 'scenario-3-ui.txt'
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'update-ui-driver.ps1') `
        -ProcessId $app.Id -Report $driverReport -Screenshots $OutputDirectory -EnableBeta
    $driverExit = $LASTEXITCODE
    Note "Scenario scenario-3-beta-from-settings, UI driver exit $($driverExit):"
    if (Test-Path $driverReport) { Get-Content $driverReport | ForEach-Object { Note "    $_" } }
    if ($driverExit -ne 0) { throw 'The beta could not be installed from the settings window.' }
    Wait-Restart 'scenario-3' $logStart (Assembly-Version $BetaVersion)
    $channelSaved = (Get-Content -Raw $preferences | ConvertFrom-Json).'pley.updates.channel'
    if ($channelSaved -ne 'beta') { throw "The settings switch saved the channel as '$channelSaved'." }
    Note "    preferences.json: pley.updates.channel = beta."

    # 4. Back on Stable with the beta installed: no downgrade.
    $lines = Invoke-Smoke 'scenario-4-back-to-stable' 'stable' 10
    if (!($lines -contains "installed: $BetaVersion")) { throw "$BetaVersion is not the installed version." }
    if (!($lines -match '^check: up to date')) { throw "Stable offered something older than $BetaVersion." }

    # 5. A newer stable version: offered on Stable, installed, restarted.
    Publish @($stable, $beta, $next)
    $logStart = Length-Of $appLog
    $lines = Invoke-Smoke 'scenario-5-next-stable' 'stable' 0 @('--apply')
    if (!($lines -match [regex]::Escape("check: $NextStableVersion available")) -or !($lines -match '^download 1: verified')) { throw "$NextStableVersion was not downloaded and verified." }
    Wait-Restart 'scenario-5' $logStart (Assembly-Version $NextStableVersion)
    $lines = Invoke-Smoke 'scenario-5-after-restart' 'stable' 10
    if (!($lines -contains "installed: $NextStableVersion")) { throw "$NextStableVersion is not the installed version after the restart." }

    # The profile came through every step.
    $afterShell = Get-Content -LiteralPath $shell -Raw | ConvertFrom-Json
    $afterPreferences = Get-Content -LiteralPath $preferences -Raw | ConvertFrom-Json
    if ($afterShell.anthropicApiKey -ne 'ci-fake-anthropic-key' -or $afterShell.openaiApiKey -ne 'ci-fake-key' -or $afterShell.extra -ne 42 -or
        $afterShell.speechVoice -ne 'pocket-estelle' -or $afterShell.parakeetModel -ne 'parakeet-ultra' -or $afterShell.language -ne 'fr' -or
        $afterPreferences.'dictation.key' -ne 'rightShift' -or $afterPreferences.'launcher.shortcut' -ne 2 -or $afterPreferences.'dictation.engine' -ne 'parakeet') {
        throw 'The updates changed the settings, keys or shortcuts.'
    }
    foreach ($record in $modelHashes) {
        if ((Get-FileHash -LiteralPath $record.Path).Hash -ne $record.Hash) { throw "The updates changed $($record.Path)." }
    }
    Note '    Settings, API keys, voice model files (Parakeet Ultra, Pocket Estelle markers) and shortcuts are unchanged.'
}
finally {
    Get-Process -Name 'PleyCompanion' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    if ($server -and !$server.HasExited) { Stop-Process -Id $server.Id -Force -ErrorAction SilentlyContinue }
    foreach ($log in @((Join-Path $env:LOCALAPPDATA 'velopack/velopack_PleyCompanion.Windows.log'), $appLog, $preferences)) {
        if (Test-Path $log) { Copy-Item $log $OutputDirectory -ErrorAction SilentlyContinue }
    }
    $summary | Set-Content (Join-Path $OutputDirectory 'summary.txt')
}
