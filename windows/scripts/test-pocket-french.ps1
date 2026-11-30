#Requires -Version 7.4
[CmdletBinding()]
param([Parameter(Mandatory)] [string] $OutputDirectory)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$work = Join-Path $env:RUNNER_TEMP 'pocket-french-probe'
New-Item -ItemType Directory -Force -Path $work | Out-Null
$report = Join-Path $OutputDirectory 'pocket-fr-report.txt'
$binaryUrl = 'https://github.com/kyutai-labs/pocket-tts/releases/download/v4.0.1/pocket-tts-3.3.0-x86_64-pc-windows-msvc.zip'
$binaryHash = '98753041f2e65744b989776f87bccb93f1f574a08afe1890c5427ec94cd6309c'
$base = 'https://huggingface.co/kyutai/pocket-tts-without-voice-cloning/resolve'
$files = @(
    @{ Name = 'model.safetensors'; Hash = '56366cfed6c25bfcd3bf4c61e66e06efaf52e78a5d06e1dcade1c588495bc699'; Url = "$base/1e08e6a23401048648a9fdcfde2f89348215c2a7/languages/french/model.safetensors" },
    @{ Name = 'tokenizer.json'; Hash = '6211acffe9cb95172f71f0051f18e26ea305b2b32ea00b331ee976551c70887f'; Url = "$base/8843db76457a91db32077edf8dfcd1c0e3e755fd/languages/french/tokenizer.json" },
    @{ Name = 'estelle.safetensors'; Hash = 'd9efd55657f74ba9483caec23f9fd1d155e121b058feef86af3760d54ea8aa15'; Url = "$base/a3055dcb533cf2ec90458008a01e7cef550bae2a/languages/french/embeddings/estelle.safetensors" }
)
try {
    $cpu = (Get-CimInstance Win32_Processor | Select-Object -First 1 -ExpandProperty Name)
    "CPU: $cpu; process architecture: $([Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture); AVX2: $([System.Runtime.Intrinsics.X86.Avx2]::IsSupported)" | Add-Content -LiteralPath $report
    if ([Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne [Runtime.InteropServices.Architecture]::X64 -or ![System.Runtime.Intrinsics.X86.Avx2]::IsSupported) {
        throw 'The tested Pocket binary requires Windows x64 and AVX2.'
    }
    $zip = Join-Path $work 'pocket.zip'
    Invoke-WebRequest -Uri $binaryUrl -OutFile $zip
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $zip).Hash -ne $binaryHash) { throw 'Pocket TTS archive SHA-256 mismatch.' }
    Expand-Archive -LiteralPath $zip -DestinationPath $work -Force
    $exe = Join-Path $work 'pocket-tts-3.3.0-x86_64-pc-windows-msvc/pocket-tts.exe'
    foreach ($file in $files) {
        $path = Join-Path $work $file.Name
        Invoke-WebRequest -Uri $file.Url -OutFile $path
        $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash
        if ($hash -ne $file.Hash) { throw "SHA-256 mismatch: $($file.Name)." }
        "$($file.Name) SHA256: $hash; bytes: $((Get-Item -LiteralPath $path).Length)" | Add-Content -LiteralPath $report
    }
    # A custom config with only local paths ensures the cloning weights are never requested.
    $yaml = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'pocket-french.yaml') -Raw
    $modelPath = (Join-Path $work 'model.safetensors').Replace('\', '/')
    $tokenizerPath = (Join-Path $work 'tokenizer.json').Replace('\', '/')
    $yaml = $yaml -replace '(?m)^weights_path:.*$', "weights_path: '$modelPath'"
    $yaml = $yaml -replace '(?m)^weights_path_without_voice_cloning:.*\r?\n', ''
    $yaml = $yaml -replace '(?m)^(\s*tokenizer_path:).*$' , "`${1} '$tokenizerPath'"
    $config = Join-Path $work 'french-local.yaml'
    Set-Content -LiteralPath $config -Value $yaml -Encoding utf8NoBOM
    $wav = Join-Path $OutputDirectory 'pocket-estelle-fr.wav'
    $voice = Join-Path $work 'estelle.safetensors'
    $sentence = "Bonjour, j’ai préparé le café. Où est passée la clé ?"
    $timer = [Diagnostics.Stopwatch]::StartNew()
    & $exe generate --config $config --voice $voice --text $sentence --output-path $wav
    $exit = $LASTEXITCODE
    $timer.Stop()
    if ($exit -ne 0) { throw "Pocket TTS exited with code $exit." }
    $data = [IO.File]::ReadAllBytes($wav)
    if ($data.Length -lt 24044 -or [Text.Encoding]::ASCII.GetString($data, 0, 4) -ne 'RIFF' -or [Text.Encoding]::ASCII.GetString($data, 8, 4) -ne 'WAVE') { throw 'Pocket TTS did not produce a plausible WAV.' }
    "Windows x64; Pocket TTS native archive v4.0.1 (CLI 3.3.0), SHA256 $binaryHash" | Add-Content -LiteralPath $report
    "Generation wall time: $($timer.Elapsed.TotalSeconds.ToString('F3', [Globalization.CultureInfo]::InvariantCulture)) s; WAV bytes: $($data.Length)." | Add-Content -LiteralPath $report
    'This probe does not measure first audio latency or establish perceptual quality.' | Add-Content -LiteralPath $report
    Get-Content -LiteralPath $report
}
catch {
    "Failed: $($_.Exception.Message)" | Add-Content -LiteralPath $report
    throw
}
