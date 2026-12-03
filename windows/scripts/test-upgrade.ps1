#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $BaselineInstaller,
    [Parameter(Mandatory)] [string] $Installer,
    [version] $ExpectedBaselineVersion = '0.12.1.0',
    [version] $ExpectedVersion = '0.12.7.0',
    # A beta and the build that follows it share the file version X.Y.Z.0 (betas differ only by their product version,
    # X.Y.Z-beta.N). With this switch, the new build must carry a later product version and a different executable.
    [switch] $SameFileVersion
)

$ErrorActionPreference = 'Stop'
$profileDirectory = Join-Path $env:LOCALAPPDATA 'PleyCompanion'
$installDirectory = Join-Path $env:RUNNER_TEMP 'pley-upgrade-install'
$preservedDirectory = Join-Path $env:LOCALAPPDATA 'PleyCompanion-UpgradeSmoke'
if ($env:GITHUB_ACTIONS -ne 'true' -or !$env:RUNNER_TEMP -or
    (Test-Path $profileDirectory) -or (Test-Path $installDirectory) -or (Test-Path $preservedDirectory)) {
    throw 'The upgrade smoke test needs an unused PleyCompanion profile on a GitHub-hosted Windows runner.'
}
# The welcome tour never starts on its own in a GitHub Actions run, unless the run asks for it (0.14): this script
# checks the real behaviour, the tour on a brand-new profile only and never after an upgrade. Builds older than 0.14
# ignore the variable.
$env:PLEY_TEST_WELCOME_TOUR = '1'

function Install-PleyCompanion([string] $Setup, [string] $LogFile) {
    $process = Start-Process -FilePath (Resolve-Path $Setup).Path -PassThru -Wait -ArgumentList @(
        '--silent', '--installto', ('"{0}"' -f $installDirectory), '--log', ('"{0}"' -f $LogFile)
    )
    if ($process.ExitCode -ne 0) {
        if (Test-Path $LogFile) { Get-Content $LogFile | Write-Host }
        throw "Installer failed with exit code $($process.ExitCode)."
    }
}

# Launches the installed app until it reports that startup is ready, then checks whether the welcome tour started on
# its own: never expected on an existing profile; expected on a brand-new one (-ExpectTour), a moment after startup.
function Assert-WelcomeTourAtStart([switch] $ExpectTour) {
    $process = Start-Process -FilePath $executable -PassThru
    $log = Join-Path $profileDirectory 'Logs/app.log'
    $tourPattern = 'welcome tour: starts on its own|tour: (meet|dictate)'
    try {
        for ($iteration = 0; $iteration -lt 60; $iteration++) {
            if ($process.HasExited) { throw "PleyCompanion exited at startup with code $($process.ExitCode)." }
            if ((Test-Path $log) -and (Select-String -Quiet -LiteralPath $log -SimpleMatch 'launch: ready')) { break }
            Start-Sleep -Milliseconds 500
        }
        if (!(Test-Path $log) -or !(Select-String -Quiet -LiteralPath $log -SimpleMatch 'launch: ready')) {
            throw 'PleyCompanion did not report that startup was ready.'
        }
        if ($ExpectTour) {
            # The tour opens 2 s after startup (CompanionManager.StartWelcomeTourSoonAsync); allow a slow runner.
            for ($iteration = 0; $iteration -lt 30; $iteration++) {
                if (Select-String -Quiet -LiteralPath $log -SimpleMatch 'welcome tour: starts on its own (new profile)') { break }
                Start-Sleep -Milliseconds 500
            }
            if (!(Select-String -Quiet -LiteralPath $log -SimpleMatch 'welcome tour: starts on its own (new profile)')) {
                throw 'The welcome tour did not start on its own on a brand-new profile.'
            }
            # Mission 6: the welcome window itself opens right after (and saves the tour as started).
            for ($iteration = 0; $iteration -lt 20; $iteration++) {
                if (Select-String -Quiet -LiteralPath $log -SimpleMatch 'onboarding: window shown (StartFresh') { break }
                Start-Sleep -Milliseconds 500
            }
        }
        else {
            # Give any tour waiting for WPF startup, its 2 s delay or the permission poll time to open.
            Start-Sleep -Seconds 6
            if (Select-String -Quiet -LiteralPath $log -Pattern $tourPattern) { throw 'The welcome tour started automatically.' }
        }
    }
    finally {
        if (!$process.HasExited) { Stop-Process -Id $process.Id; $process.WaitForExit() }
    }
}

Install-PleyCompanion $BaselineInstaller (Join-Path $env:RUNNER_TEMP 'pley-baseline-setup.log')
$executable = Join-Path $installDirectory 'current/PleyCompanion.exe'
$baselineVersion = [version](Get-Item $executable).VersionInfo.FileVersion
$baselineProduct = (Get-Item $executable).VersionInfo.ProductVersion
$baselineHash = (Get-FileHash -LiteralPath $executable).Hash
if ($baselineVersion -ne $ExpectedBaselineVersion) { throw "Expected $ExpectedBaselineVersion, installed $baselineVersion." }

$shell = Join-Path $profileDirectory 'shell.json'
$preferences = Join-Path $profileDirectory 'preferences.json'
$models = Join-Path $profileDirectory 'Models/Parakeet/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8'
$model = Join-Path $models 'tokens.txt'
$kokoro = Join-Path $profileDirectory 'Models/Kokoro/kokoro-multi-lang-v1_0'
$voices = Join-Path $kokoro 'voices.bin'
New-Item -ItemType Directory -Path $models, $kokoro | Out-Null
'{"language":"fr","speechVoice":"piper-siwis","kokoroSpeaker":30,"transcriptionProvider":"parakeet","parakeetModel":"parakeet-ultra","anthropicApiKey":"ci-fake-anthropic-key","token":"ci-fake-token","openaiApiKey":"ci-fake-key","backendUrl":"http://127.0.0.1:1","extra":42}' |
    Set-Content -LiteralPath $shell -Encoding utf8NoBOM
'{"dictation.engine":"parakeet","dictation.language":"en-GB","dictation.key":"rightShift","launcher.shortcut":2,"openclicky.firstRunTour.step":"dictate","isOpenClickyRealtimeVoiceEnabled":false}' |
    Set-Content -LiteralPath $preferences -Encoding utf8NoBOM
'ci-model-file' | Set-Content -LiteralPath $model
'ci-voice-file' | Set-Content -LiteralPath $voices
$ultra = Join-Path $profileDirectory 'Models/ParakeetUltra/sherpa-onnx-nemo-parakeet-tdt-0.6b-ultra-int8/tokens.txt'
$piper = Join-Path $profileDirectory 'Models/PiperSiwis/vits-piper-fr_FR-siwis-medium/tokens.txt'
foreach ($marker in @($ultra, $piper)) {
    New-Item -ItemType Directory -Force -Path (Split-Path $marker) | Out-Null
    'ci-model-marker' | Set-Content -LiteralPath $marker
}
$hashes = Get-FileHash -LiteralPath @($shell, $preferences, $model, $voices, $ultra, $piper)

Install-PleyCompanion $Installer (Join-Path $env:RUNNER_TEMP 'pley-phase2-setup.log')
$newVersion = [version](Get-Item $executable).VersionInfo.FileVersion
if ($newVersion -ne $ExpectedVersion) { throw "Expected installer $ExpectedVersion, got $newVersion." }
if ($SameFileVersion) {
    $newProduct = (Get-Item $executable).VersionInfo.ProductVersion
    $from = [semver]($baselineProduct -split '\+')[0]
    $to = [semver]($newProduct -split '\+')[0]
    if ($to -le $from) { throw "The new installer did not replace $baselineProduct with a later product version ($newProduct)." }
    if ((Get-FileHash -LiteralPath $executable).Hash -eq $baselineHash) { throw 'The new installer left the former executable in place.' }
    "Product version $baselineProduct → $newProduct."
}
elseif ($newVersion -le $baselineVersion) { throw "The new installer did not replace $baselineVersion with a later version." }
foreach ($record in $hashes) {
    if ((Get-FileHash -LiteralPath $record.Path).Hash -ne $record.Hash) {
        throw "The installer altered $(Split-Path $record.Path -Leaf)."
    }
}
Assert-WelcomeTourAtStart
$upgradedShell = Get-Content -LiteralPath $shell -Raw | ConvertFrom-Json
$upgradedPreferences = Get-Content -LiteralPath $preferences -Raw | ConvertFrom-Json
if ($upgradedShell.language -ne 'fr' -or $upgradedShell.speechVoice -ne 'piper-siwis' -or $upgradedShell.token -ne 'ci-fake-token' -or
    $upgradedShell.openaiApiKey -ne 'ci-fake-key' -or $upgradedShell.extra -ne 42 -or $upgradedShell.kokoroSpeaker -ne 30 -or
    $upgradedShell.anthropicApiKey -ne 'ci-fake-anthropic-key' -or $upgradedShell.transcriptionProvider -ne 'parakeet' -or $upgradedShell.parakeetModel -ne 'parakeet-ultra' -or
    $upgradedPreferences.'dictation.engine' -ne 'parakeet' -or $upgradedPreferences.'launcher.shortcut' -ne 2 -or $upgradedPreferences.'dictation.language' -ne 'en-GB' -or
    $upgradedPreferences.'dictation.key' -ne 'rightShift' -or (Get-FileHash -LiteralPath $model).Hash -ne $hashes[2].Hash -or
    (Get-FileHash -LiteralPath $voices).Hash -ne $hashes[3].Hash) {
    throw 'The first upgraded launch changed the former profile.'
}
foreach ($marker in $hashes[2..5]) {
    if ((Get-FileHash -LiteralPath $marker.Path).Hash -ne $marker.Hash) { throw 'Upgraded app changed a model marker.' }
}
"Upgrade $baselineVersion → $newVersion. Setup preserved all seeded files byte for byte and the app retained the prior choices on launch."

# 0.13.0 (Pierre, 1 December): a profile that never chose a pointer (still the original red triangle) gets the Éclat;
# a chosen look is kept. Decided once.
if ($upgradedPreferences.'pointer.lookDecided' -ne $true) { throw 'The upgraded profile was not marked as decided.' }
if ($upgradedPreferences.'pointer.color' -ne 'violet' -or $upgradedPreferences.'pointer.style' -ne 'eclat') {
    throw "A profile without a pointer choice did not get the violet Éclat: $($upgradedPreferences.'pointer.color')/$($upgradedPreferences.'pointer.style')."
}
'Upgraded profile without a pointer choice: now the violet Éclat (decided once).'

# A profile that had chosen Blue/Ring before the Éclat (the same profile, its choice set as 0.12.10 would store it).
$chosen = Get-Content -LiteralPath $preferences -Raw | ConvertFrom-Json -AsHashtable
$chosen.Remove('pointer.lookDecided')
$chosen['pointer.color'] = 'blue'
$chosen['pointer.style'] = 'ring'
$chosen | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $preferences -Encoding utf8NoBOM
Assert-WelcomeTourAtStart
$chosenAfter = Get-Content -LiteralPath $preferences -Raw | ConvertFrom-Json
if ($chosenAfter.'pointer.color' -ne 'blue' -or $chosenAfter.'pointer.style' -ne 'ring' -or $chosenAfter.'pointer.lookDecided' -ne $true) {
    throw "A profile that chose Blue/Ring changed look: $($chosenAfter.'pointer.color')/$($chosenAfter.'pointer.style')."
}
'Upgraded profile that chose Blue/Ring: kept Blue/Ring.'

Move-Item -LiteralPath $profileDirectory -Destination $preservedDirectory
Assert-WelcomeTourAtStart -ExpectTour
$freshShell = Get-Content -LiteralPath $shell -Raw | ConvertFrom-Json
$freshPreferences = Get-Content -LiteralPath $preferences -Raw | ConvertFrom-Json
if ($freshShell.language -ne 'fr' -or $freshShell.speechVoice -ne 'kokoro' -or $freshShell.transcriptionProvider -ne 'parakeet' -or
    $freshPreferences.'dictation.engine' -ne 'parakeet' -or $freshPreferences.'dictation.language' -ne 'fr-FR' -or
    $freshPreferences.'isOpenClickyRealtimeVoiceEnabled' -ne $false) {
    throw 'The new installation did not start with the local French profile.'
}
if ($freshPreferences.'pointer.color' -ne 'violet' -or $freshPreferences.'pointer.style' -ne 'eclat' -or $freshPreferences.'pointer.lookDecided' -ne $true) {
    throw "The new installation did not start with the violet Éclat: $($freshPreferences.'pointer.color')/$($freshPreferences.'pointer.style')."
}
'Fresh launch. French local voice defaults, the violet Éclat pointer, and the welcome tour started on its own (never after an upgrade).'

# Mission 6: the fresh launch opened PleyCompanion's own welcome window (not the island's historical tour), and the tour
# was saved as started; the app is stopped mid-tour above, so the next launch resumes it where it stopped. Nothing else.
$freshLog = Join-Path $profileDirectory 'Logs/app.log'
if (!(Select-String -Quiet -LiteralPath $freshLog -SimpleMatch 'onboarding: window shown (StartFresh')) {
    throw 'The fresh launch did not open the welcome window.'
}
if ($freshPreferences.'pley.onboarding'.status -notin @('inProgress', 'paused') -or $freshPreferences.'pley.onboarding'.step -ne 'welcome') {
    throw "The welcome tour was not saved as started: $($freshPreferences.'pley.onboarding' | ConvertTo-Json -Compress)."
}
$process = Start-Process -FilePath $executable -PassThru
try {
    for ($iteration = 0; $iteration -lt 60; $iteration++) {
        if ($process.HasExited) { throw "PleyCompanion exited at startup with code $($process.ExitCode)." }
        if (Select-String -Quiet -LiteralPath $freshLog -SimpleMatch 'onboarding: window shown (Resume') { break }
        Start-Sleep -Milliseconds 500
    }
    if (!(Select-String -Quiet -LiteralPath $freshLog -SimpleMatch 'onboarding: window shown (Resume')) {
        throw 'An interrupted welcome tour did not resume at the next launch.'
    }
}
finally {
    if (!$process.HasExited) { Stop-Process -Id $process.Id; $process.WaitForExit() }
}
$resumed = (Get-Content -LiteralPath $preferences -Raw | ConvertFrom-Json).'pley.onboarding'
if ($resumed.automaticResumes -ne 1) { throw "The resumed tour did not count its automatic reopening: $($resumed | ConvertTo-Json -Compress)." }
'Interrupted welcome tour: resumed at the next launch, at the step where it stopped (automatic reopenings counted).'
