<#
.SYNOPSIS
  Kit de mesure Pley Local : mesure un LLM local (llama.cpp) sur CE PC, sans droits administrateur.

.DESCRIPTION
  Recherche PleyCompanion du 10 décembre 2026. Ce script :
    1. relève le matériel (processeur, mémoire, carte graphique, pilote, alimentation) sans rien modifier ;
    2. télécharge llama.cpp b13146 et les modèles choisis, depuis GitHub et Hugging Face, et vérifie chaque fichier
       par sa taille et son SHA-256 (pins.json) ;
    3. lance llama-server sur 127.0.0.1 seulement, avec une clé aléatoire, et mesure plusieurs configurations
       (processeur seul, carte graphique, experts MoE en mémoire vive, cache d'experts, MTP, contexte) ;
    4. passe les cas de qualité de PleyCompanion (français, rédaction, JSON, outils SIMULÉS, captures d'écran) ;
    5. écrit resultats.json et resume.md dans un dossier, puis un zip à renvoyer.

  Il ne contourne aucune protection : il utilise le proxy et les certificats de Windows tels qu'ils sont, ne désactive
  aucune vérification, n'installe rien dans le système, ne demande pas de droits administrateur et n'ouvre aucun port
  réseau (127.0.0.1 seulement). Si un téléchargement, un exécutable ou un script est bloqué par une règle de
  l'entreprise, le kit s'arrête et le dit : ne cherche pas à contourner la règle.

  Tout est rangé dans -Dossier. Pour tout effacer : supprimer ce dossier.

.EXAMPLE
  .\Lancer-BancPleyLocal.ps1 -Dossier D:\PleyLocalBench
  .\Lancer-BancPleyLocal.ps1 -Dossier D:\PleyLocalBench -Modeles tout -AvecVoix
#>
[CmdletBinding()]
param(
  [string]$Dossier = (Join-Path $env:LOCALAPPDATA 'PleyLocalBench'),
  # Liste séparée par des virgules, ou « tout ». Ids : qwen4-35b-a3b, qwen4-35b-a3b-iq2xxs, qwen4-35b-a3b-iq4xs, qwen3.6-35b-a3b,
  # gemma-4-26b-a4b, gpt-oss-20b, qwen3.5-9b, qwen3.5-4b
  [string]$Modeles = 'qwen4-35b-a3b,qwen4-35b-a3b-iq2xxs,gpt-oss-20b,qwen3.5-4b',
  [ValidateSet('auto', 'cuda13', 'cuda12', 'vulkan', 'cpu')]
  [string]$Moteur = 'auto',
  [switch]$ComparerVulkan,
  [switch]$AvecVoix,
  [switch]$SansQualite,
  [switch]$Rapide,
  [switch]$Essai,
  [switch]$HorsLigne,
  [int]$Contexte = 32768
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$Ici = Split-Path -Parent $MyInvocation.MyCommand.Path
# Windows PowerShell 5.1 attache à un texte lu par Get-Content des propriétés cachées (PSPath, PSDrive, PSProvider…)
# que ConvertTo-Json parcourt en entier : la requête ne finit jamais d'être sérialisée. On lit donc par .NET.
function Lire-Texte([string]$chemin) { return [IO.File]::ReadAllText($chemin, [Text.Encoding]::UTF8) }
$Pins = (Lire-Texte (Join-Path $Ici 'pins.json')) | ConvertFrom-Json
$Debut = Get-Date
New-Item -ItemType Directory -Force $Dossier | Out-Null
$Sortie = Join-Path $Dossier ('resultats-' + $Debut.ToString('yyyyMMdd-HHmm'))
New-Item -ItemType Directory -Force $Sortie | Out-Null
Start-Transcript -Path (Join-Path $Sortie 'journal.txt') | Out-Null
$Resultats = [ordered]@{ kit = 'pley-local-2026-12'; debut = $Debut.ToString('s'); llamaCpp = $Pins.llamaCpp.tag; materiel = $null; moteur = $null; modeles = @() }

$Cache = @{}
if ($env:OS -eq 'Windows_NT') { $Cache.WindowStyle = 'Hidden' }   # fenêtres des processus auxiliaires masquées sous Windows
# -Essai : un seul réglage et quelques cas, pour vérifier en 10 à 20 minutes que tout fonctionne avant la vraie série.
function Quelques($liste, [int]$n) { if ($Essai) { return @(@($liste) | Select-Object -First $n) } return @($liste) }
$Trace = [bool]$env:PLEY_KIT_TRACE   # journal détaillé des requêtes, pour diagnostiquer le kit
function Tracer([string]$t) { if ($Trace) { Dire "  · $t" } }
function Dire([string]$t) { Write-Host ("[{0}] {1}" -f (Get-Date).ToString('HH:mm:ss'), $t) }
# Windows PowerShell 5.1 transforme toute ligne écrite sur stderr par un programme en erreur bloquante
# quand $ErrorActionPreference vaut Stop : les programmes externes passent donc par cette fonction.
function Natif([string]$Exe, [string[]]$Arguments) {
  $ancien = $ErrorActionPreference
  $ErrorActionPreference = 'Continue'
  try { $sortie = @(& $Exe @Arguments 2>&1 | ForEach-Object { "$_" }) }
  finally { $ErrorActionPreference = $ancien }
  return ,$sortie
}
function Anonymiser([string]$t) {
  if (-not $t) { return $t }
  if ($env:USERPROFILE) { $t = $t.Replace([string]$env:USERPROFILE, '%USERPROFILE%') }
  if ($env:USERNAME) { $t = $t.Replace([string]$env:USERNAME, '<utilisateur>') }
  return $t
}

# ------------------------------------------------------------------------------------------------ 1. matériel
function Lire-Materiel {
  $cpu = @(Get-CimInstance Win32_Processor)
  $cs = Get-CimInstance Win32_ComputerSystem
  $os = Get-CimInstance Win32_OperatingSystem
  $ram = @(Get-CimInstance Win32_PhysicalMemory)
  $gpus = @(Get-CimInstance Win32_VideoController | ForEach-Object { [ordered]@{ nom = $_.Name; pilote = $_.DriverVersion } })
  $nv = $null
  $smi = Get-Command nvidia-smi -ErrorAction SilentlyContinue
  if ($smi) {
    try {
      $q = Natif 'nvidia-smi' @('--query-gpu=name,memory.total,memory.used,driver_version,pcie.link.gen.max,pcie.link.width.max,pcie.link.gen.current,pcie.link.width.current,power.limit,power.max_limit,clocks.max.graphics,clocks.max.memory', '--format=csv,noheader,nounits')
      $head = (Natif 'nvidia-smi' @() | Select-String 'CUDA Version:\s*([\d.]+)').Matches
      $nv = [ordered]@{ brut = ($q -join ' | '); cudaPilote = $(if ($head.Count) { $head[0].Groups[1].Value } else { $null }) }
    } catch { $nv = [ordered]@{ erreur = $_.Exception.Message } }
  }
  $batt = @(Get-CimInstance Win32_Battery -ErrorAction SilentlyContinue)
  $plan = (Natif 'powercfg' @('/getactivescheme')) -join ' '
  $libre = $null
  try { $libre = [math]::Round((Get-PSDrive -Name ((Resolve-Path $Dossier).Path.Substring(0, 1))).Free / 1GB) } catch { }
  return [ordered]@{
    processeur = ($cpu | ForEach-Object { $_.Name.Trim() }) -join ' + '
    coeurs = ($cpu | Measure-Object NumberOfCores -Sum).Sum
    threads = ($cpu | Measure-Object NumberOfLogicalProcessors -Sum).Sum
    memoireGo = [math]::Round($cs.TotalPhysicalMemory / 1GB, 1)
    barrettes = @($ram | ForEach-Object { [ordered]@{ go = [math]::Round($_.Capacity / 1GB); vitesse = $_.Speed; configuree = $_.ConfiguredClockSpeed; type = $_.SMBIOSMemoryType } })
    cartes = $gpus
    nvidia = $nv
    windows = "$($os.Caption) $($os.Version)"
    secteur = $(if ($batt.Count -eq 0) { 'pas de batterie' } elseif ($batt[0].BatteryStatus -eq 2) { 'sur secteur' } else { 'SUR BATTERIE (résultats non représentatifs)' })
    modeAlimentation = $plan
    disqueLibreGo = $libre
  }
}

Dire 'Relevé du matériel (aucune modification)'
$Mat = Lire-Materiel
$Resultats.materiel = $Mat
$Mat | ConvertTo-Json -Depth 6 | Write-Host
if ($Mat.secteur -like 'SUR BATTERIE*') { Write-Warning 'Le PC est sur batterie : branche le chargeur et choisis le mode « Performances » pour des mesures justes.' }

# ------------------------------------------------------------------------------------------------ 2. téléchargements
function Telecharger([string]$url, [string]$dest, [long]$taille, [string]$sha) {
  if ((Test-Path $dest) -and ($taille -le 0 -or (Get-Item $dest).Length -eq $taille)) {
    Dire "déjà présent : $(Split-Path -Leaf $dest)"
  } else {
    if ($HorsLigne) { throw "Fichier absent en mode hors ligne : $dest" }
    Dire ("téléchargement : {0} ({1:N1} Go)" -f (Split-Path -Leaf $dest), ($taille / 1e9))
    New-Item -ItemType Directory -Force (Split-Path -Parent $dest) | Out-Null
    $ok = $false
    try {
      # BITS suit le proxy de Windows et reprend après une coupure ; aucun droit administrateur.
      Start-BitsTransfer -Source $url -Destination $dest -DisplayName 'PleyLocalBench' -ErrorAction Stop
      $ok = $true
    } catch {
      Dire "BITS indisponible ($($_.Exception.Message)), essai avec Invoke-WebRequest"
    }
    if (-not $ok) {
      try { Invoke-WebRequest -Uri $url -OutFile $dest -UseBasicParsing -TimeoutSec 7200 }
      catch { throw "Téléchargement refusé ou impossible : $url`n$($_.Exception.Message)`nSi c'est une règle de l'entreprise (proxy, filtrage), ne la contourne pas : lance le kit sur un autre PC ou demande l'accès." }
    }
    if ($taille -gt 0 -and (Get-Item $dest).Length -ne $taille) { throw "Taille inattendue pour $dest" }
  }
  if ($sha) {
    $h = (Get-FileHash $dest -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($h -ne $sha.ToLowerInvariant()) { Remove-Item $dest; throw "SHA-256 inattendu pour $dest (fichier supprimé)" }
  }
}

function Installer-Moteur([string]$type) {
  $motif = switch ($type) {
    'cuda13' { 'llama-b\d+-bin-win-cuda-13\.\d+-x64\.zip|cudart-llama-bin-win-cuda-13\.\d+-x64\.zip' }
    'cuda12' { 'llama-b\d+-bin-win-cuda-12\.\d+-x64\.zip|cudart-llama-bin-win-cuda-12\.\d+-x64\.zip' }
    'vulkan' { 'llama-b\d+-bin-win-vulkan-x64\.zip' }
    default { 'llama-b\d+-bin-win-cpu-x64\.zip' }
  }
  $dir = Join-Path $Dossier "moteur\$($Pins.llamaCpp.tag)-$type"
  $exe = Join-Path $dir 'llama-server.exe'
  if (-not (Test-Path $exe)) {
    foreach ($a in @($Pins.llamaCpp.assets | Where-Object { $_.name -match "^($motif)$" })) {
      $zip = Join-Path $Dossier "telechargements\$($a.name)"
      Telecharger $a.url $zip $a.size $a.sha256
      Expand-Archive -Path $zip -DestinationPath $dir -Force
    }
    $found = Get-ChildItem $dir -Recurse -Filter llama-server.exe | Select-Object -First 1
    if (-not $found) { throw "llama-server.exe introuvable après extraction ($type)" }
    if ($found.DirectoryName -ne $dir) { Copy-Item "$($found.DirectoryName)\*" $dir -Recurse -Force }
  }
  # Les fichiers téléchargés portent la marque « Internet » : un antivirus ou une règle peut les bloquer.
  try {
    $v = Natif $exe @('--version')
    $v | Select-Object -First 3 | ForEach-Object { Dire "  $_" }
    if (-not ($v -match 'version')) { throw "réponse inattendue : $($v -join ' ')" }
  }
  catch { throw "llama-server.exe ne peut pas être lancé ($type) : $($_.Exception.Message). Si un antivirus ou une règle de l'entreprise le bloque, ne contourne pas ce blocage." }
  return $exe
}

$ModeleFichiers = @{
  'qwen4-35b-a3b'       = @{ pin = 'qwen4-35b-a3b'; fichiers = @('q4km', 'q4km_part2'); mmproj = 'mmproj'; principal = 'q4km' }
  'qwen4-35b-a3b-iq4xs' = @{ pin = 'qwen4-35b-a3b'; fichiers = @('iq4xs', 'q4km_part2'); mmproj = 'mmproj'; principal = 'iq4xs'; ple = 'q4km_part2' }
  'qwen4-35b-a3b-iq2xxs' = @{ pin = 'qwen4-35b-a3b'; fichiers = @('iq2xxs', 'q4km_part2'); mmproj = 'mmproj'; principal = 'iq2xxs'; ple = 'q4km_part2' }
  'qwen3.6-35b-a3b'     = @{ pin = 'qwen3.6-35b-a3b'; fichiers = @('q4km'); mmproj = 'mmproj'; principal = 'q4km' }
  'gemma-4-26b-a4b'     = @{ pin = 'gemma-4-26b-a4b'; fichiers = @('q4km'); mmproj = 'mmproj'; principal = 'q4km' }
  'gpt-oss-20b'         = @{ pin = 'gpt-oss-20b'; fichiers = @('mxfp4'); mmproj = $null; principal = 'mxfp4' }
  'qwen3.5-9b'          = @{ pin = 'qwen3.5-9b'; fichiers = @('q4km'); mmproj = 'mmproj'; principal = 'q4km' }
  'qwen3.5-4b'          = @{ pin = 'qwen3.5-4b'; fichiers = @('q4km'); mmproj = 'mmproj'; principal = 'q4km' }
}

function Chemin-Fichier($pin, $cle) {
  $f = $pin.files.$cle
  return Join-Path $Dossier ("modeles\" + $pin.repo.Replace('/', '_') + '\' + $f.path.Replace('/', '\'))
}

function Installer-Modele([string]$id) {
  $d = $ModeleFichiers[$id]
  $pin = $Pins.models.($d.pin)
  $cles = @($d.fichiers) + @($(if ($d.mmproj -and -not $SansQualite) { $d.mmproj }))
  foreach ($cle in $cles) {
    $f = $pin.files.$cle
    if (-not $f) { throw "Fichier $cle inconnu pour $id" }
    $url = "https://huggingface.co/$($pin.repo)/resolve/$($pin.revision)/$($f.path)"
    Telecharger $url (Chemin-Fichier $pin $cle) ([long]$f.size) $f.sha256
  }
  $r = @{ gguf = (Chemin-Fichier $pin $d.principal); mmproj = $null; ple = $null }
  if ($d.mmproj -and -not $SansQualite) { $r.mmproj = Chemin-Fichier $pin $d.mmproj }
  if ($d.ple) { $r.ple = Chemin-Fichier $pin $d.ple }
  return $r
}

# ------------------------------------------------------------------------------------------------ 3. serveur et client
Add-Type -AssemblyName System.Net.Http
$Handler = New-Object System.Net.Http.HttpClientHandler
$Handler.UseProxy = $false   # le serveur est local : 127.0.0.1 ne passe jamais par le proxy
$Client = New-Object System.Net.Http.HttpClient($Handler)
$Client.Timeout = [TimeSpan]::FromMinutes(20)

$HelpCache = @{}
function Option-Connue([string]$exe, [string]$opt) {
  if (-not $HelpCache.ContainsKey($exe)) { $HelpCache[$exe] = ((Natif $exe @('--help')) -join "`n") }
  return ($HelpCache[$exe] -match ([regex]::Escape($opt) + '\b'))
}

function Port-Libre {
  $l = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, 0)
  $l.Start(); $p = $l.LocalEndpoint.Port; $l.Stop(); return $p
}

function Demarrer-Serveur([string]$exe, [hashtable]$m, [string[]]$options, [string]$nom, [switch]$Vision) {
  $port = Port-Libre
  $cle = [guid]::NewGuid().ToString('N')
  $arguments = @('-m', $m.gguf, '--host', '127.0.0.1', '--port', "$port", '--parallel', '1', '--no-webui', '--jinja', '-c', "$Contexte") + $options
  if ($m.ple) { $arguments += @('--ple', $m.ple) }
  # Réponses vocales : pas de raisonnement caché (gpt-oss garde son niveau « low », réglé par la requête).
  if ($nom -notlike 'gpt-oss*' -and (Option-Connue $exe '--reasoning')) { $arguments += @('--reasoning', 'off') }
  if ($Vision -and $m.mmproj) { $arguments += @('--mmproj', $m.mmproj, '--image-max-tokens', '512') }
  $log = Join-Path $Sortie ("serveur-$nom.log")
  $env:LLAMA_API_KEY = $cle
  $quoted = $arguments | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }
  $sw = [Diagnostics.Stopwatch]::StartNew()
  $p = Start-Process -FilePath $exe -ArgumentList $quoted -PassThru @Cache -RedirectStandardError $log -RedirectStandardOutput ($log + '.out')
  Remove-Item Env:\LLAMA_API_KEY
  while ($true) {
    if ($p.HasExited) { return @{ erreur = "arrêt au démarrage (code $($p.ExitCode)) : " + ((Get-Content $log -Tail 15 -ErrorAction SilentlyContinue) -join ' / ') } }
    try {
      $r = $Client.GetAsync("http://127.0.0.1:$port/health").GetAwaiter().GetResult()
      if ($r.IsSuccessStatusCode) { break }
    } catch { }
    if ($sw.Elapsed.TotalMinutes -gt 20) { Stop-Process -Id $p.Id -Force; return @{ erreur = 'pas prêt après 20 min' } }
    Start-Sleep -Milliseconds 250
  }
  Dire ("  serveur prêt en {0:N1} s : {1}" -f $sw.Elapsed.TotalSeconds, ($options -join ' '))
  return @{ proc = $p; port = $port; cle = $cle; charge = [math]::Round($sw.Elapsed.TotalSeconds, 2); log = $log }
}

function Arreter-Serveur($s) {
  if ($s -and $s.proc -and -not $s.proc.HasExited) { Stop-Process -Id $s.proc.Id -Force; $s.proc.WaitForExit(30000) | Out-Null }
}

function Memoire-Serveur($s) {
  try {
    $p = Get-Process -Id $s.proc.Id
    return [ordered]@{ workingSetGo = [math]::Round($p.WorkingSet64 / 1GB, 2); priveGo = [math]::Round($p.PrivateMemorySize64 / 1GB, 2); picGo = [math]::Round($p.PeakWorkingSet64 / 1GB, 2) }
  } catch { return $null }
}

function Chat($s, [object[]]$messages, [int]$max = 200, $outils = $null, $format = $null, [bool]$cache = $true, $kwargs = $null) {
  $body = [ordered]@{ messages = $messages; stream = $true; max_tokens = $max; temperature = 0.3; top_p = 0.9; top_k = 20; seed = 42; cache_prompt = $cache }
  if ($kwargs) { $body.chat_template_kwargs = $kwargs }
  if ($outils) { $body.tools = '@@OUTILS@@' }
  if ($format) { $body.response_format = $format }
  Tracer 'sérialisation de la requête'
  $json = ConvertTo-Json -InputObject $body -Depth 40 -Compress
  if ($outils) { $json = $json.Replace('"@@OUTILS@@"', $OutilsJson) }
  Tracer ("requête de {0:N0} caractères envoyée" -f $json.Length)
  $req = New-Object System.Net.Http.HttpRequestMessage([System.Net.Http.HttpMethod]::Post, "http://127.0.0.1:$($s.port)/v1/chat/completions")
  $req.Headers.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $s.cle)
  $req.Content = New-Object System.Net.Http.StringContent($json, [Text.Encoding]::UTF8, 'application/json')
  $sw = [Diagnostics.Stopwatch]::StartNew()
  $premier = $null; $texte = New-Object Text.StringBuilder; $appels = @{}; $timings = $null
  try {
    $resp = $Client.SendAsync($req, [System.Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
    Tracer ("en-têtes reçus après {0:N1} s (HTTP {1})" -f $sw.Elapsed.TotalSeconds, [int]$resp.StatusCode)
    if (-not $resp.IsSuccessStatusCode) {
      $e = "HTTP $([int]$resp.StatusCode) " + $resp.Content.ReadAsStringAsync().GetAwaiter().GetResult()
      Dire ("  requête refusée : {0}" -f $e.Substring(0, [math]::Min(300, $e.Length)))
      return @{ erreur = $e; secondes = $sw.Elapsed.TotalSeconds }
    }
    $reader = New-Object IO.StreamReader($resp.Content.ReadAsStreamAsync().GetAwaiter().GetResult(), [Text.Encoding]::UTF8)
    while (-not $reader.EndOfStream) {
      $line = $reader.ReadLine()
      if (-not $line.StartsWith('data:')) { continue }
      $data = $line.Substring(5).Trim()
      if ($data -eq '[DONE]') { Tracer ("fin du flux après {0:N1} s" -f $sw.Elapsed.TotalSeconds); break }
      if ($null -eq $premier) { Tracer ("premières données après {0:N1} s" -f $sw.Elapsed.TotalSeconds) }
      $c = $data | ConvertFrom-Json
      if ($c.timings) { $timings = $c.timings }
      foreach ($ch in @($c.choices)) {
        if (-not $ch) { continue }
        $d = $ch.delta
        if ($d -and ($d.content -or $d.tool_calls -or $d.reasoning_content) -and $null -eq $premier) { $premier = $sw.Elapsed.TotalSeconds }
        if ($d.content) { [void]$texte.Append($d.content) }
        foreach ($tc in @($d.tool_calls)) {
          if (-not $tc) { continue }
          $i = [int]$tc.index
          if (-not $appels.ContainsKey($i)) { $appels[$i] = @{ name = ''; arguments = ''; id = '' } }
          if ($tc.id) { $appels[$i].id += $tc.id }
          if ($tc.function.name) { $appels[$i].name += $tc.function.name }
          if ($tc.function.arguments) { $appels[$i].arguments += $tc.function.arguments }
        }
      }
    }
  } catch { return @{ erreur = $_.Exception.Message; secondes = $sw.Elapsed.TotalSeconds } }
  $r = [ordered]@{ texte = $texte.ToString(); appels = @($appels.Keys | Sort-Object | ForEach-Object { $appels[$_] }); secondes = [math]::Round($sw.Elapsed.TotalSeconds, 2)
    premierJeton = $(if ($null -ne $premier) { [math]::Round($premier, 3) } else { $null }) }
  if ($timings) {
    $r.jetonsPrompt = $timings.prompt_n; $r.enCache = $timings.cache_n; $r.lecturePromptJs = [math]::Round([double]$timings.prompt_per_second, 1)
    $r.jetonsGeneres = $timings.predicted_n; $r.generationJs = [math]::Round([double]$timings.predicted_per_second, 1)
    if ($timings.draft_n) { $r.brouillon = $timings.draft_n; $r.brouillonAccepte = $timings.draft_n_accepted }
  }
  return $r
}

# ------------------------------------------------------------------------------------------------ 4. capteurs (sans droits administrateur)
function Demarrer-Capteurs([string]$nom) {
  $c = @{}
  $csv = Join-Path $Sortie "cpu-$nom.csv"
  try { $c.cpu = Start-Process typeperf -ArgumentList @('"\Processor(_Total)\% Processor Time"', '"\Memory\Available MBytes"', '-si', '1', '-o', "`"$csv`"", '-y') -PassThru @Cache } catch { Dire "  (compteur processeur indisponible : $($_.Exception.Message))" }
  $c.cpuCsv = $csv
  if (Get-Command nvidia-smi -ErrorAction SilentlyContinue) {
    $g = Join-Path $Sortie "gpu-$nom.csv"
    try { $c.gpu = Start-Process nvidia-smi -ArgumentList @('--query-gpu=utilization.gpu,memory.used,power.draw,clocks.gr,pcie.link.gen.current', '--format=csv,noheader,nounits', '-lms', '500', '-f', "`"$g`"") -PassThru @Cache } catch { }
    $c.gpuCsv = $g
  }
  return $c
}

function Arreter-Capteurs($c) {
  foreach ($k in 'cpu', 'gpu') { if ($c[$k] -and -not $c[$k].HasExited) { Stop-Process -Id $c[$k].Id -Force -ErrorAction SilentlyContinue } }
  Start-Sleep -Milliseconds 500
  $r = [ordered]@{}
  if (Test-Path $c.cpuCsv) { try {
    $rows = Get-Content $c.cpuCsv | Select-Object -Skip 1 | ForEach-Object { $x = $_.Split(','); if ($x.Count -ge 3) { , @([double]($x[1].Trim('"')), [double]($x[2].Trim('"'))) } }
    if ($rows) { $r.cpuMoyen = [math]::Round(($rows | ForEach-Object { $_[0] } | Measure-Object -Average).Average, 1); $r.memoireLibreMinGo = [math]::Round((($rows | ForEach-Object { $_[1] } | Measure-Object -Minimum).Minimum) / 1024, 1) }
  } catch { } }
  if ($c.gpuCsv -and (Test-Path $c.gpuCsv)) {
    try {
      $rows = Get-Content $c.gpuCsv | ForEach-Object { $x = $_.Split(','); if ($x.Count -ge 3) { , @([double]$x[0], [double]$x[1], [double]$x[2]) } }
      if ($rows) {
        $r.gpuMoyen = [math]::Round(($rows | ForEach-Object { $_[0] } | Measure-Object -Average).Average, 1)
        $r.vramPicGo = [math]::Round((($rows | ForEach-Object { $_[1] } | Measure-Object -Maximum).Maximum) / 1024, 2)
        $r.puissanceMoyenneW = [math]::Round(($rows | ForEach-Object { $_[2] } | Measure-Object -Average).Average, 1)
      }
    } catch { }
  }
  return $r
}

# ------------------------------------------------------------------------------------------------ 5. mesures de vitesse
$Cas = Join-Path $Ici 'cas'
$OutilsJson = (Lire-Texte (Join-Path $Cas 'tools.json')).Trim()
$Outils = $OutilsJson | ConvertFrom-Json
# Windows PowerShell 5.1 réécrit mal certains tableaux venus de ConvertFrom-Json : la liste d'outils est donc
# insérée telle quelle dans la requête (llama-server répondait HTTP 500).
$PromptApp = (Lire-Texte (Join-Path $Cas 'system-prompt-fr.txt'))
$PromptCompact = "Tu es Pley, l'assistant vocal de PleyCompanion sur ce PC Windows. Réponds toujours en français, en une ou deux phrases courtes faites pour être lues à voix haute : pas de liste, pas de Markdown, pas d'emoji.`nSi la question concerne l'écran, regarde la capture. Pour montrer un élément, commence ta réponse par [POINT:x,y:nom court|texte exact affiché] où x et y sont les coordonnées en pixels du centre de l'élément dans la capture (origine en haut à gauche). Si montrer n'aide pas, commence par [POINT:none].`nQuand on te demande d'ouvrir une application, un site ou un dossier, de chercher sur le web ou un fichier, de régler le volume, de contrôler la musique ou de faire défiler, appelle l'outil correspondant au lieu d'expliquer."
$Questions = @('Donne-moi une idée de repas rapide pour ce soir.', "Explique ce qu'est un tableur à un enfant de dix ans.", 'Comment écrire un mail pour décaler une réunion ?',
  'Quelle est la différence entre un fichier PDF et un fichier Word ?', 'Propose trois titres pour une note sur le budget 2026.')
$Texte = 'Le service technique prépare la migration des postes de travail vers la nouvelle version du système. Chaque équipe doit vérifier ses dossiers partagés, ses raccourcis et ses applications métier avant la date prévue. '

function Mot-Aleatoire { -join ((1..(Get-Random -Minimum 3 -Maximum 9)) | ForEach-Object { [char](Get-Random -Minimum 97 -Maximum 123) }) }

function Mesurer-Vitesse($s, $kwargs) {
  $r = [ordered]@{}
  $sys = @{ role = 'system'; content = $PromptApp }
  $r.premiereQuestion = Chat $s @($sys, @{ role = 'user'; content = $Questions[0] }) 32 $Outils $null $true $kwargs
  Dire ("  1re question (prompt de l'app + 21 outils, {0} jetons) : 1er jeton {1} s" -f $r.premiereQuestion.jetonsPrompt, $r.premiereQuestion.premierJeton)
  $r.aChaud = @(); foreach ($q in (Quelques $Questions[1..4] 1)) { $r.aChaud += Chat $s @($sys, @{ role = 'user'; content = $q }) 200 $Outils $null $true $kwargs }
  $r.repetes = @(); foreach ($i in (Quelques (1..3) 1)) { $r.repetes += Chat $s @(@{ role = 'user'; content = 'Écris un paragraphe de 150 mots sur la mer.' }) 200 $null $null $true $kwargs }
  $r.variables = @()
  foreach ($i in (Quelques (1..5) 1)) {
    $prefixe = -join ((1..8) | ForEach-Object { (Mot-Aleatoire) + ' ' })
    $sujet = @('la montagne', 'le vélo', 'les abeilles', 'un tableur', 'le café', 'la pluie', 'les volcans', 'le jardinage')[(Get-Random -Maximum 8)]
    $r.variables += Chat $s @(@{ role = 'user'; content = "$prefixe`n$($Texte * 25)`nOublie le texte ci-dessus et écris un paragraphe de 150 mots sur $sujet." }) 200 $null $null $false $kwargs
  }
  $r.longue = Chat $s @(@{ role = 'user'; content = "Écris un texte de 400 mots sur l'organisation d'une semaine de travail efficace." }) $(if ($Essai) { 150 } else { 600 }) $null $null $true $kwargs
  $moy = { param($l, $k) $v = @($l | Where-Object { $_.$k } | ForEach-Object { [double]$_.$k }); if ($v.Count) { [math]::Round(($v | Measure-Object -Average).Average, 2) } else { $null } }
  $r.synthese = [ordered]@{
    premierJetonFroidS = $r.premiereQuestion.premierJeton
    premierJetonChaudS = & $moy $r.aChaud 'premierJeton'
    generationRepeteeJs = & $moy $r.repetes 'generationJs'
    generationVariableJs = & $moy $r.variables 'generationJs'
    premierJetonSansCacheS = & $moy $r.variables 'premierJeton'
    lecturePromptJs = & $moy $r.variables 'lecturePromptJs'
    generationLongueJs = $r.longue.generationJs
  }
  Dire ("  => génération {0} j/s (répétée) / {1} j/s (variable) / {2} j/s (longue), 1er jeton à chaud {3} s, lecture du prompt {4} j/s" -f `
      $r.synthese.generationRepeteeJs, $r.synthese.generationVariableJs, $r.synthese.generationLongueJs, $r.synthese.premierJetonChaudS, $r.synthese.lecturePromptJs)
  return $r
}

# ------------------------------------------------------------------------------------------------ 6. qualité
function Plier([string]$s) {
  if (-not $s) { return '' }
  $s = $s.ToLowerInvariant().Replace([string][char]0x2019, "'").Replace([string][char]0x202F, ' ').Replace([string][char]0xA0, ' ')
  foreach ($tiret in 0x2010, 0x2011, 0x2012, 0x2013, 0x2014, 0x2212) { $s = $s.Replace([string][char]$tiret, '-') }
  $n = $s.Normalize([Text.NormalizationForm]::FormD)
  $sb = New-Object Text.StringBuilder
  foreach ($c in $n.ToCharArray()) { if ([Globalization.CharUnicodeInfo]::GetUnicodeCategory($c) -ne [Globalization.UnicodeCategory]::NonSpacingMark) { [void]$sb.Append($c) } }
  return $sb.ToString()
}
# Motif : accents retirés seulement (le passer en minuscules changerait \W en \w) ; comparaison sans casse.
function Plier-Motif([string]$p) {
  $n = $p.Replace([string][char]0x2019, "'").Normalize([Text.NormalizationForm]::FormD)
  $sb = New-Object Text.StringBuilder
  foreach ($c in $n.ToCharArray()) { if ([Globalization.CharUnicodeInfo]::GetUnicodeCategory($c) -ne [Globalization.UnicodeCategory]::NonSpacingMark) { [void]$sb.Append($c) } }
  return $sb.ToString()
}
function Attendu-Ok([string]$texte, $cas) {
  # Les balises [POINT:…] sont retirées par l'app avant affichage et synthèse vocale.
  $t = (Plier ([regex]::Replace($texte, '\[POINT:[^\]]*\]', ''))).Trim()
  $o = [Text.RegularExpressions.RegexOptions]'Multiline, IgnoreCase'
  foreach ($p in @($cas.attendu)) { if ($p -and -not [regex]::IsMatch($t, (Plier-Motif $p), $o)) { return $false } }
  foreach ($p in @($cas.interdit)) { if ($p -and [regex]::IsMatch($t, (Plier-Motif $p), $o)) { return $false } }
  if ($cas.maxMots) { if (([regex]::Matches(([regex]::Replace($texte, '\[POINT:[^\]]*\]', '')), '\S+')).Count -gt $cas.maxMots) { return $false } }
  return $true
}
function Francais([string]$texte) {
  $fr = @('le', 'la', 'les', 'de', 'des', 'du', 'un', 'une', 'et', 'est', 'en', 'pour', 'que', 'qui', 'dans', 'sur', 'pas', 'vous', 'tu', 'il', 'ce', 'a', 'au', 'avec', 'ton', 'votre', 'sont', "c'est", 'je', 'oui', 'non')
  $en = @('the', 'is', 'and', 'you', 'to', 'of', 'it', 'that', 'this', 'click', 'your', 'are', 'with', 'on', 'for')
  $mots = [regex]::Matches($texte.ToLowerInvariant(), "[a-zàâçéèêëîïôûùüÿœ']+") | ForEach-Object { $_.Value }
  return (@($mots | Where-Object { $fr -contains $_ }).Count -ge @($mots | Where-Object { $en -contains $_ }).Count)
}
function Appel-Ok($appel, [string]$nom, $attendus) {
  if (-not [regex]::IsMatch($appel.name, "^($nom)$")) { return $false }
  try { $a = $appel.arguments | ConvertFrom-Json } catch { return $false }
  if (-not $attendus) { return $true }
  foreach ($p in $attendus.PSObject.Properties) {
    $vals = @($a.PSObject.Properties | Where-Object { $_.Name -eq $p.Name -or -not ($a.PSObject.Properties.Name -contains $p.Name) } | ForEach-Object { [string]$_.Value })
    if (-not ($vals | Where-Object { [regex]::IsMatch((Plier $_), (Plier $p.Value)) })) { return $false }
  }
  return $true
}

function Mesurer-Qualite($s, $kwargs, [bool]$vision) {
  $casBase = (Lire-Texte (Join-Path $Cas 'cas.json')) | ConvertFrom-Json
  $plus = (Lire-Texte (Join-Path $Cas 'cas-plus.json')) | ConvertFrom-Json
  $verite = (Lire-Texte (Join-Path $Cas 'ecrans\verite-terrain.json')) | ConvertFrom-Json
  $lignes = New-Object System.Collections.ArrayList
  $noter = { param($section, $id, $r, $ok) [void]$lignes.Add([ordered]@{ section = $section; id = $id; ok = [bool]$ok; secondes = $r.secondes; premierJeton = $r.premierJeton; texte = ([string]$r.texte).Substring(0, [math]::Min(300, ([string]$r.texte).Length)); appels = $r.appels; erreur = $r.erreur })
    Dire ("  [{0}] {1} : {2} ({3} s)" -f $section, $id, $(if ($ok) { 'OK' } else { 'NON' }), $r.secondes) }
  $sysC = @{ role = 'system'; content = $PromptCompact }
  [void](Chat $s @($sysC, @{ role = 'user'; content = 'Bonjour' }) 1 $Outils $null $true $kwargs)
  foreach ($c in (Quelques $casBase.texte 2)) { $r = Chat $s @($sysC, @{ role = 'user'; content = $c.question }) 220 $null $null $true $kwargs; & $noter 'texte' $c.id $r ((-not $r.erreur) -and (Attendu-Ok $r.texte $c) -and (Francais $r.texte)) }
  foreach ($sec in 'redaction', 'consignes', 'raisonnement', 'conversation') {
    foreach ($c in (Quelques $plus.$sec 1)) { $r = Chat $s @($sysC, @{ role = 'user'; content = $c.question }) 260 $null $null $true $kwargs; & $noter $sec $c.id $r ((-not $r.erreur) -and (Attendu-Ok $r.texte $c) -and (Francais $r.texte)) }
  }
  foreach ($c in (Quelques $plus.json 1)) {
    $fmt = @{ type = 'json_schema'; json_schema = @{ name = $c.id.Replace('-', '_'); schema = $c.schema; strict = $true } }
    $r = Chat $s @(@{ role = 'system'; content = 'Tu extrais des informations et réponds uniquement en JSON.' }, @{ role = 'user'; content = $c.question }) 200 $null $fmt $true $kwargs
    $ok = $false
    try { $o = $r.texte | ConvertFrom-Json; $ok = $true; foreach ($p in $c.verifier.PSObject.Properties) { if (-not [regex]::IsMatch((Plier ([string]$o.($p.Name))), (Plier $p.Value))) { $ok = $false } } } catch { }
    & $noter 'json' $c.id $r $ok
  }
  foreach ($c in (Quelques (@($casBase.outils) + @($plus.outils)) 3)) {
    $r = Chat $s @($sysC, @{ role = 'user'; content = $c.question }) 200 $Outils $null $true $kwargs
    if ($null -eq $c.outil) { $ok = (@($r.appels).Count -eq 0) -and (Attendu-Ok $r.texte $c) } else { $ok = [bool](@($r.appels) | Where-Object { Appel-Ok $_ $c.outil $c.args }) }
    & $noter 'outils' $c.id $r $ok
  }
  foreach ($c in (Quelques $plus.enchainements 1)) {
    $msgs = New-Object System.Collections.ArrayList; [void]$msgs.Add($sysC); [void]$msgs.Add(@{ role = 'user'; content = $c.question })
    $etapes = 0; $total = 0.0; $r = $null
    for ($n = 0; $n -lt $c.etapes.Count; $n++) {
      $e = $c.etapes[$n]
      $r = Chat $s $msgs.ToArray() 200 $Outils $null $true $kwargs
      $total += [double]$r.secondes
      $hit = @($r.appels) | Where-Object { Appel-Ok $_ $e.outil $e.args } | Select-Object -First 1
      if (-not $hit) { break }
      $etapes++
      if ($e.resultat) {
        $id = $(if ($hit.id) { $hit.id } else { "appel_$n" })
        [void]$msgs.Add(@{ role = 'assistant'; content = [string]$r.texte; tool_calls = @(@{ id = $id; type = 'function'; function = @{ name = $hit.name; arguments = $hit.arguments } }) })
        [void]$msgs.Add(@{ role = 'tool'; tool_call_id = $id; content = $e.resultat })
      }
    }
    $r.secondes = [math]::Round($total, 2)
    & $noter 'enchainements' $c.id $r ($etapes -eq $c.etapes.Count)
  }
  if ($vision) {
    foreach ($c in (Quelques $casBase.vision 2)) {
      $elements = @($verite.($c.ecran))
      $b64 = [Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $Cas "ecrans\$($c.ecran).png")))
      $liste = ($elements | ForEach-Object -Begin { $i = 0 } -Process { $i++; $b = $_.box; "$i. $($_.role) « $($_.name) » centre ($([int](($b[0] + $b[2]) / 2)),$([int](($b[1] + $b[3]) / 2)))" }) -join "`n"
      $contenu = @(@{ type = 'text'; text = "capture de l'écran principal, focus principal (image dimensions: 1280x800 pixels)" },
        @{ type = 'image_url'; image_url = @{ url = "data:image/png;base64,$b64" } },
        @{ type = 'text'; text = "$($c.question)`n`n[Éléments de l'écran lus par l'accessibilité Windows et l'OCR, coordonnées en pixels de la capture 1280x800 :`n$liste]" })
      $r = Chat $s @($sysC, @{ role = 'user'; content = $contenu }) 160 $null $null $true $kwargs
      if ($c.cible) {
        $e = $elements | Where-Object { $_.id -eq $c.cible } | Select-Object -First 1
        $m = [regex]::Match([string]$r.texte, '\[POINT:\s*(-?\d+)\s*,\s*(-?\d+)')
        $ok = $m.Success -and ([int]$m.Groups[1].Value -ge $e.box[0] - 6) -and ([int]$m.Groups[1].Value -le $e.box[2] + 6) -and ([int]$m.Groups[2].Value -ge $e.box[1] - 6) -and ([int]$m.Groups[2].Value -le $e.box[3] + 6)
        $tm = [regex]::Match([string]$r.texte, '\[POINT:[^\]|]*\|([^\]]*)\]')
        $okTexte = $tm.Success -and (Plier $tm.Groups[1].Value.Trim()).Length -ge 3 -and (((Plier $e.name).Contains((Plier $tm.Groups[1].Value.Trim()))) -or ((Plier $tm.Groups[1].Value.Trim()).Contains((Plier $e.name))))
        & $noter 'vision-montrer' $c.id $r ($ok -or $okTexte)
      } else {
        & $noter 'vision-lire' $c.id $r ((-not $r.erreur) -and (Attendu-Ok $r.texte $c))
      }
    }
  }
  $synthese = [ordered]@{}
  foreach ($g in ($lignes | Group-Object { $_.section })) {
    $synthese[$g.Name] = "{0}/{1} ({2:N1} s en moyenne)" -f @($g.Group | Where-Object { $_.ok }).Count, $g.Count, (($g.Group | ForEach-Object { [double]$_.secondes } | Measure-Object -Average).Average)
  }
  return [ordered]@{ synthese = $synthese; cas = $lignes }
}

# ------------------------------------------------------------------------------------------------ 7. voix en parallèle (facultatif)
$Pocket = $null
function Installer-Pocket {
  $dir = Join-Path $Dossier 'pocket-tts'
  foreach ($f in $Pins.pocket) { Telecharger $f.url (Join-Path $dir $f.name) ([long]$f.size) $f.sha256 }
  if (-not (Test-Path (Join-Path $dir 'pocket-tts.exe'))) {
    Expand-Archive (Join-Path $dir 'runtime.zip') (Join-Path $dir 'rt') -Force
    $exe = Get-ChildItem (Join-Path $dir 'rt') -Recurse -Filter pocket-tts.exe | Select-Object -First 1
    Copy-Item "$($exe.DirectoryName)\*" $dir -Recurse -Force
  }
  Copy-Item (Join-Path $Ici 'pocket-french.yaml') (Join-Path $dir 'french.yaml') -Force
  return $dir
}
function Voix-EnBoucle([string]$dir) {
  return Start-Job -ArgumentList $dir -ScriptBlock {
    param($dir)
    Set-Location $dir
    $phr = "Bonjour, je suis Pley. Je peux t'aider à retrouver un fichier, à écrire un mail ou à comprendre ce qui est affiché à l'écran."
    $res = @()
    while ($true) {
      $sw = [Diagnostics.Stopwatch]::StartNew()
      $phr | & .\pocket-tts.exe generate --config french.yaml --voice estelle.safetensors --text - --output-path (Join-Path $dir 'boucle.wav') 2>$null | Out-Null
      $res += $sw.Elapsed.TotalSeconds
      $res[-1]
    }
  }
}

# ------------------------------------------------------------------------------------------------ 8. plan de mesure
$Gpu = $Mat.nvidia -and $Mat.nvidia.brut
if ($Moteur -eq 'auto') {
  if ($Gpu) { $v = [double]('0' + $Mat.nvidia.cudaPilote); $Moteur = $(if ($v -ge 13.5) { 'cuda13' } else { 'cuda12' }) }
  elseif (@($Mat.cartes | Where-Object { $_.nom -match 'Radeon|Arc' }).Count) { $Moteur = 'vulkan' }
  else { $Moteur = 'cpu' }
}
Dire "Moteur choisi : $Moteur (llama.cpp $($Pins.llamaCpp.tag))"
$Exe = Installer-Moteur $Moteur
$ExeCpu = $(if ($Moteur -eq 'cpu') { $Exe } else { $null })
$Resultats.moteur = $Moteur

$Liste = $(if ($Modeles -eq 'tout') { @($ModeleFichiers.Keys | Sort-Object) } else { @($Modeles.Split(',') | ForEach-Object { $_.Trim() }) })
$Base = @('-fa', 'on')
function Configs([string]$id) {
  $moe = $id -match '35b|26b|20b'
  $l = New-Object System.Collections.ArrayList
  if ($id -like 'qwen4*') { $base = $Base + @('-ot', 'per_layer_token_embd=CPU') + $(if (Option-Connue $Exe '--lazy-mode') { @('--lazy-mode', 'on') } else { @() }) } else { $base = $Base }
  [void]$l.Add(@{ nom = 'processeur-seul'; options = $base + @('-dev', 'none') })
  if ($Moteur -ne 'cpu') {
    [void]$l.Add(@{ nom = 'auto-fit'; options = $base + @('-fit', 'on') })
    if ($moe) {
      [void]$l.Add(@{ nom = 'experts-en-ram'; options = $base + @('-fit', 'off', '-ngl', '99', '-cmoe') })
      [void]$l.Add(@{ nom = 'experts-en-ram+cache9000'; options = $base + @('-fit', 'off', '-ngl', '99', '-cmoe', '--moe-cache-mib', '9000') })
      if (-not $Rapide) { [void]$l.Add(@{ nom = 'auto-fit+cache6000'; options = $base + @('-fit', 'on', '--moe-cache-mib', '6000') }) }
    } else {
      [void]$l.Add(@{ nom = 'tout-en-vram'; options = $base + @('-fit', 'off', '-ngl', '99') })
    }
  }
  if ($Rapide -or $Essai) { $l = @($l | Where-Object { $_.nom -ne 'processeur-seul' -or $Moteur -eq 'cpu' }) }
  if ($Essai) { $l = @($l | Select-Object -First 1) }
  return $l
}
$Kwargs = @{ 'gpt-oss-20b' = @{ reasoning_effort = 'low' } }

if ($AvecVoix) { $Pocket = Installer-Pocket }

foreach ($id in $Liste) {
  if (-not $ModeleFichiers.ContainsKey($id)) { Write-Warning "Modèle inconnu : $id"; continue }
  Dire "=== $id ==="
  $m = Installer-Modele $id
  $kw = $(if ($Kwargs.ContainsKey($id)) { $Kwargs[$id] } else { @{ enable_thinking = $false } })
  $res = [ordered]@{ id = $id; fichier = (Anonymiser $m.gguf); configurations = @(); qualite = $null; voix = $null }
  $meilleure = $null
  foreach ($cfg in (Configs $id)) {
    $exe = $Exe
    Dire "-- configuration $($cfg.nom)"
    $capt = Demarrer-Capteurs "$id-$($cfg.nom)"
    $s = Demarrer-Serveur $exe $m $cfg.options "$id-$($cfg.nom)"
    $ligne = [ordered]@{ nom = $cfg.nom; options = ($cfg.options -join ' ') }
    if ($s.erreur) { $ligne.erreur = Anonymiser $s.erreur; Dire "  ÉCHEC : $($ligne.erreur)"; [void](Arreter-Capteurs $capt) }
    else {
      $ligne.chargementS = $s.charge
      $ligne.mesures = Mesurer-Vitesse $s $kw
      $ligne.memoireServeur = Memoire-Serveur $s
      Arreter-Serveur $s
      $ligne.capteurs = Arreter-Capteurs $capt
      Dire ("  mémoire du serveur {0} Go (pic {1} Go), VRAM pic {2} Go, CPU {3} %, GPU {4} %" -f $ligne.memoireServeur.priveGo, $ligne.memoireServeur.picGo, $ligne.capteurs.vramPicGo, $ligne.capteurs.cpuMoyen, $ligne.capteurs.gpuMoyen)
      if ($cfg.nom -ne 'processeur-seul' -and ($null -eq $meilleure -or $ligne.mesures.synthese.generationVariableJs -gt $meilleure.mesures.synthese.generationVariableJs)) { $meilleure = $ligne; $meilleure.cfg = $cfg }
      if ($Moteur -eq 'cpu' -and $null -eq $meilleure) { $meilleure = $ligne; $meilleure.cfg = $cfg }
    }
    $res.configurations += $ligne
  }
  if ($meilleure) {
    $opts = $meilleure.cfg.options
    if (-not $Essai -and $id -like 'qwen4*' -and (Option-Connue $Exe 'draft-mtp')) {
      Dire '-- meilleure configuration + MTP (2 jetons anticipés)'
      $s = Demarrer-Serveur $Exe $m ($opts + @('--spec-type', 'draft-mtp', '--spec-draft-n-max', '2')) "$id-mtp"
      if (-not $s.erreur) { $res.configurations += [ordered]@{ nom = "$($meilleure.nom)+mtp"; options = (($opts + @('--spec-type', 'draft-mtp', '--spec-draft-n-max', '2')) -join ' '); chargementS = $s.charge; mesures = (Mesurer-Vitesse $s $kw); memoireServeur = (Memoire-Serveur $s) } }
      Arreter-Serveur $s
    }
    if (-not $Rapide -and -not $Essai) {
      Dire '-- contexte 65 536 jetons et cache KV en q8_0'
      $sv = $Contexte; $script:Contexte = 65536
      $s = Demarrer-Serveur $Exe $m ($opts + @('-ctk', 'q8_0', '-ctv', 'q8_0')) "$id-ctx64k"
      $script:Contexte = $sv
      if (-not $s.erreur) { $res.configurations += [ordered]@{ nom = "$($meilleure.nom)+ctx64k-kvq8"; chargementS = $s.charge; mesures = (Mesurer-Vitesse $s $kw); memoireServeur = (Memoire-Serveur $s) } } else { $res.configurations += [ordered]@{ nom = "$($meilleure.nom)+ctx64k-kvq8"; erreur = (Anonymiser $s.erreur) } }
      Arreter-Serveur $s
    }
    $s = Demarrer-Serveur $Exe $m $opts "$id-recharge"
    if (-not $s.erreur) { $res.rechargementAChaudS = $s.charge }
    Arreter-Serveur $s
    if (-not $SansQualite) {
      Dire "-- qualité ($($meilleure.nom))"
      $s = Demarrer-Serveur $Exe $m $opts "$id-qualite" -Vision
      if (-not $s.erreur) { $res.qualite = Mesurer-Qualite $s $kw ([bool]$m.mmproj); $res.qualite.configuration = $meilleure.nom }
      Arreter-Serveur $s
    }
    if ($AvecVoix -and $Pocket) {
      Dire '-- voix Estelle en boucle pendant la génération'
      $s = Demarrer-Serveur $Exe $m $opts "$id-voix"
      if (-not $s.erreur) {
        $job = Voix-EnBoucle $Pocket
        Start-Sleep -Seconds 3
        $v = Mesurer-Vitesse $s $kw
        Stop-Job $job; $tts = @(Receive-Job $job); Remove-Job $job -Force
        $res.voix = [ordered]@{ configuration = $meilleure.nom; synthese = $v.synthese; secondesParPhraseEstelle = $tts }
        Dire ("  avec Estelle : génération variable {0} j/s ; Estelle {1} phrases, {2:N2} s par phrase" -f $v.synthese.generationVariableJs, $tts.Count, (($tts | Measure-Object -Average).Average))
      }
      Arreter-Serveur $s
    }
  }
  $Resultats.modeles += $res
  ConvertTo-Json -InputObject $Resultats -Depth 30 | Out-File -Encoding utf8 (Join-Path $Sortie 'resultats.json')
}

# ------------------------------------------------------------------------------------------------ 9. résumé
$md = New-Object Text.StringBuilder
[void]$md.AppendLine("# Kit Pley Local : résultats du $($Debut.ToString('dd/MM/yyyy HH:mm'))")
[void]$md.AppendLine('')
[void]$md.AppendLine("Matériel : $($Mat.processeur), $($Mat.memoireGo) Go ; cartes : $(($Mat.cartes | ForEach-Object { $_.nom }) -join ', ') ; NVIDIA : $($Mat.nvidia.brut) ; $($Mat.secteur).")
[void]$md.AppendLine("Moteur : llama.cpp $($Pins.llamaCpp.tag), paquet $Moteur, contexte $Contexte.")
[void]$md.AppendLine('')
[void]$md.AppendLine('| Modèle | Configuration | Chargement | 1er jeton à chaud | 1er jeton sans cache | Lecture prompt | Génération répétée | Génération variable | Longue | RAM serveur | VRAM pic | CPU | GPU |')
[void]$md.AppendLine('|---|---|---|---|---|---|---|---|---|---|---|---|---|')
foreach ($r in $Resultats.modeles) {
  foreach ($c in $r.configurations) {
    if ($c.erreur) { [void]$md.AppendLine("| $($r.id) | $($c.nom) | échec : $($c.erreur.Substring(0, [math]::Min(80, $c.erreur.Length))) | | | | | | | | | | |"); continue }
    $sy = $c.mesures.synthese
    [void]$md.AppendLine("| $($r.id) | $($c.nom) | $($c.chargementS) s | $($sy.premierJetonChaudS) s | $($sy.premierJetonSansCacheS) s | $($sy.lecturePromptJs) j/s | $($sy.generationRepeteeJs) j/s | **$($sy.generationVariableJs) j/s** | $($sy.generationLongueJs) j/s | $($c.memoireServeur.priveGo) Go | $($c.capteurs.vramPicGo) Go | $($c.capteurs.cpuMoyen) % | $($c.capteurs.gpuMoyen) % |")
  }
  if ($r.qualite) { [void]$md.AppendLine(''); [void]$md.AppendLine("Qualité $($r.id) ($($r.qualite.configuration)) : " + (($r.qualite.synthese.GetEnumerator() | ForEach-Object { "$($_.Key) $($_.Value)" }) -join ' ; ')); [void]$md.AppendLine('') }
  if ($r.voix) { [void]$md.AppendLine("Avec Estelle en parallèle : génération variable $($r.voix.synthese.generationVariableJs) j/s."); [void]$md.AppendLine('') }
}
$md.ToString() | Out-File -Encoding utf8 (Join-Path $Sortie 'resume.md')
Stop-Transcript | Out-Null
$journal = Join-Path $Sortie 'journal.txt'
(Get-Content $journal -Raw -Encoding UTF8 | ForEach-Object { Anonymiser $_ }) | Out-File -Encoding utf8 $journal
Get-ChildItem $Sortie -Filter 'serveur-*.log*' | ForEach-Object { (Get-Content $_.FullName -Raw -ErrorAction SilentlyContinue | ForEach-Object { Anonymiser $_ }) | Out-File -Encoding utf8 $_.FullName }
$zip = "$Sortie.zip"
Compress-Archive -Path "$Sortie\*" -DestinationPath $zip -Force
Write-Host ''
Write-Host "Terminé. Résumé : $Sortie\resume.md"
Write-Host "Fichier à renvoyer dans le fil PleyCompanion : $zip"
Write-Host "Aucune donnée n'a été envoyée ailleurs. Pour tout effacer : supprimer $Dossier"
