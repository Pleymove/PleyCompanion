#Requires -Version 7.4
# The pointer before and after (the same CursorProbe.cs compiled into both), and the 0.13.0 performance budgets.
# With -BeforeApp and -AfterApp, the moving CPU budget is read from alternated series instead of the two full probes:
# each build is started $Rounds times in the probe's moving-cpu mode, in the order before, after, after, before,
# before, after... so that a slow or busy stretch of the shared runner weighs on both builds alike, and the budget
# compares the medians of the series. The budget itself is unchanged.
param(
    [Parameter(Mandatory)] [string] $Directory,
    [string] $Before = '0.12.10',
    [string] $After = '0.13.0',
    [string] $BeforeApp,
    [string] $AfterApp,
    [ValidateRange(1, 15)] [int] $Rounds = 5
)
$ErrorActionPreference = 'Stop'
$beforeMetrics = Get-Content (Join-Path $Directory 'before/metrics.json') -Raw | ConvertFrom-Json
$afterMetrics = Get-Content (Join-Path $Directory 'after/metrics.json') -Raw | ConvertFrom-Json
if ($beforeMetrics.framework -ne $afterMetrics.framework) { throw 'Different .NET runtime versions; comparison is invalid.' }

function Get-Median([double[]] $values) {
    $sorted = @($values | Sort-Object)
    $middle = [int][Math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2 -eq 1) { return $sorted[$middle] }
    return ($sorted[$middle - 1] + $sorted[$middle]) / 2
}

# Moving CPU: alternated series when both builds are given, else the single value of each full probe.
$movingBefore = [double]$beforeMetrics.movingCpuP50Percent
$movingAfter = [double]$afterMetrics.movingCpuP50Percent
$movingSource = 'une mesure par version (sonde complète)'
$seriesRows = @()
if ($BeforeApp -and $AfterApp) {
    $apps = @{ before = $BeforeApp; after = $AfterApp }
    $series = @{ before = [System.Collections.Generic.List[double]]::new(); after = [System.Collections.Generic.List[double]]::new() }
    $order = @(foreach ($index in 0..(2 * $Rounds - 1)) { if ((($index + 1) % 4) -lt 2) { 'before' } else { 'after' } })
    $env:PLEY_CURSOR_PROBE_MODE = 'moving-cpu'
    try {
        for ($index = 0; $index -lt $order.Count; $index++) {
            $name = $order[$index]
            $output = Join-Path $Directory ('moving-cpu/{0:D2}-{1}' -f ($index + 1), $name)
            $process = Start-Process $apps[$name] -PassThru -ArgumentList @('--pley-smoke-cursor', ('"{0}"' -f $output))
            if (!$process.WaitForExit(120000)) { Stop-Process -Id $process.Id -Force; throw "Moving CPU series timed out: $name, round $($index + 1)" }
            if ($process.ExitCode -ne 0) { Get-Content "$output/error.txt" -ErrorAction Continue; throw "Moving CPU series failed: $name, round $($index + 1)" }
            $result = Get-Content (Join-Path $output 'moving-cpu.json') -Raw | ConvertFrom-Json
            if ($result.framework -ne $beforeMetrics.framework) { throw 'Different .NET runtime versions in a series; comparison is invalid.' }
            $series[$name].Add([double]$result.movingCpuP50Percent)
            $seriesRows += '| {0} | {1} | {2:N2} | {3:N2} |' -f ($index + 1), $(if ($name -eq 'before') { $Before } else { $After }), [double]$result.movingCpuP50Percent, [double]$result.movingCpuP95Percent
            Write-Host ('moving CPU series {0} ({1}): p50 {2:N2} %, p95 {3:N2} %' -f ($index + 1), $name, [double]$result.movingCpuP50Percent, [double]$result.movingCpuP95Percent)
        }
    }
    finally { Remove-Item Env:PLEY_CURSOR_PROBE_MODE -ErrorAction SilentlyContinue }
    $movingBefore = Get-Median $series['before'].ToArray()
    $movingAfter = Get-Median $series['after'].ToArray()
    $movingSource = "médiane de $Rounds séries par version, lancées en alternance"
}
# The series must measure what the full probe measures: each build's median stays within a factor of 2 (plus one point
# of noise) of its own full-probe value. A first version of the series mode measured 0.12.10 at about 16 % against
# 3.2 % in its full probe, which would have let the budget pass for the wrong reason.
$seriesConsistent = $true
$seriesConsistency = 'sans objet (une mesure par version)'
if ($seriesRows.Count -gt 0) {
    $fullBefore = [double]$beforeMetrics.movingCpuP50Percent
    $fullAfter = [double]$afterMetrics.movingCpuP50Percent
    $seriesConsistent = ($movingBefore -le $fullBefore * 2 + 1) -and ($movingBefore -ge $fullBefore / 2 - 1) -and ($movingAfter -le $fullAfter * 2 + 1) -and ($movingAfter -ge $fullAfter / 2 - 1)
    $seriesConsistency = '{0} : séries {1:N2} %, sonde complète {2:N2} % ; {3} : séries {4:N2} %, sonde complète {5:N2} %' -f $Before, $movingBefore, $fullBefore, $After, $movingAfter, $fullAfter
}
$report = @(
    "# Curseur $Before → $After · Windows x64"
    ''
    "Même runner, même sonde (``--pley-smoke-cursor``), overlay seul (sans îlot ni orbe). Avant : $($beforeMetrics.look). Après : $($afterMetrics.look). $($afterMetrics.samples) échantillons de 200 ms après 5 d'échauffement, médiane (p50) et p95. CPU en % d'un cœur, mesuré par les compteurs de cycles du processus."
    ''
    "| Mesure | $Before | $After | Écart |"
    '| --- | ---: | ---: | ---: |'
)
foreach ($metric in @('idleOverlayCpuP50Percent', 'idleCpuP50Percent', 'idleCpuP95Percent', 'floorCpuP50Percent', 'floorCpuP95Percent', 'movingCpuP50Percent', 'movingCpuP95Percent', 'renderWorkP50Ms', 'renderWorkP95Ms', 'frameIntervalP50Ms', 'frameIntervalP95Ms', 'longFramesPercent', 'frames', 'flightStartsWithinOneFrame', 'privateMemoryGrowthBytes', 'privateMemorySecondHalfGrowthBytes', 'managedMemoryGrowthBytes', 'managedMemorySecondHalfGrowthBytes', 'privateMemoryAfterFlightsBytes')) {
    $old = [double]$beforeMetrics.$metric
    $new = [double]$afterMetrics.$metric
    $difference = if ($old -eq 0) { 'n/a' } else { '{0:+0.0;-0.0;0}%' -f (100 * ($new - $old) / $old) }
    $report += '| {0} | {1:N3} | {2:N3} | {3} |' -f $metric, $old, $new, $difference
}
$megabyte = 1MB
$checks = @(
    # The pointer's own cost at rest: the process at rest minus the same process without any pointer window.
    @{ Name = 'CPU du curseur au repos (p50) ≤ 0,2 % d''un cœur, boucle arrêtée'; Passed = ([double]$afterMetrics.idleOverlayCpuP50Percent -le 0.2 -and $afterMetrics.idleLoopRests -eq $true); Value = ('{0:N3} % (processus {1:N3} %, sans fenêtre du curseur {2:N3} %), boucle arrêtée : {3}' -f $afterMetrics.idleOverlayCpuP50Percent, $afterMetrics.idleCpuP50Percent, $afterMetrics.floorCpuP50Percent, $afterMetrics.idleLoopRests) },
    # +10 % of the baseline, with half a percentage point of runner noise for small values.
    @{ Name = 'Séries du CPU en mouvement cohérentes avec la sonde complète (facteur 2, + 1 point)'; Passed = $seriesConsistent; Value = $seriesConsistency },
    @{ Name = 'CPU en mouvement (p50) ≤ avant + 10 %'; Passed = ($movingAfter -le $movingBefore * 1.10 + 0.5); Value = ('{0:N2} % contre {1:N2} %, {2}' -f $movingAfter, $movingBefore, $movingSource) },
    @{ Name = 'Travail CPU du thread UI par image pendant les vols (p95) ≤ 4 ms'; Passed = ([double]$afterMetrics.renderWorkP95Ms -le 4); Value = ('{0:N2} ms' -f $afterMetrics.renderWorkP95Ms) },
    # Fixed ceilings, not the baseline plus a margin: 0.12.10's own growth ranged from +3 to +8 MB from one run to the next,
    # which failed pull requests that never touch the pointer. Retained objects show in the managed heap (+0.05 MB measured);
    # a leak shows in the second half of the flights, after the first has paid the one-time native costs. Private memory
    # still moves by about 6 MB on its own (0.12.10: -0.46 MB over the first 25 flights, +5.96 MB over the last 25), hence 10 MB.
    @{ Name = 'Tas managé après 50 vols ≤ +1 Mo'; Passed = ([double]$afterMetrics.managedMemoryGrowthBytes -le 1 * $megabyte); Value = ('{0:+0.00;-0.00} Mo (avant : {1:+0.00;-0.00} Mo)' -f ($afterMetrics.managedMemoryGrowthBytes / $megabyte), ($beforeMetrics.managedMemoryGrowthBytes / $megabyte)) },
    @{ Name = 'Mémoire privée sur les 25 derniers vols ≤ +10 Mo'; Passed = ([double]$afterMetrics.privateMemorySecondHalfGrowthBytes -le 10 * $megabyte); Value = ('{0:+0.00;-0.00} Mo (avant : {1:+0.00;-0.00} Mo)' -f ($afterMetrics.privateMemorySecondHalfGrowthBytes / $megabyte), ($beforeMetrics.privateMemorySecondHalfGrowthBytes / $megabyte)) },
    @{ Name = 'Mémoire privée après 50 vols ≤ +20 Mo'; Passed = ([double]$afterMetrics.privateMemoryGrowthBytes -le 20 * $megabyte); Value = ('{0:+0.00;-0.00} Mo (avant : {1:+0.00;-0.00} Mo)' -f ($afterMetrics.privateMemoryGrowthBytes / $megabyte), ($beforeMetrics.privateMemoryGrowthBytes / $megabyte)) },
    @{ Name = 'Départ du vol ≤ 1 image'; Passed = ([int]$afterMetrics.flightStartsWithinOneFrame -eq [int]$afterMetrics.flights); Value = ('{0}/{1}' -f $afterMetrics.flightStartsWithinOneFrame, $afterMetrics.flights) }
)
$report += @('', '## Budgets de la 0.13.0', '', '| Budget | Résultat | Mesure |', '| --- | --- | --- |')
foreach ($check in $checks) { $report += '| {0} | {1} | {2} |' -f $check.Name, ($(if ($check.Passed) { 'respecté' } else { 'DÉPASSÉ' })), $check.Value }
if ($seriesRows.Count -gt 0) {
    $report += @('', '## CPU en mouvement, séries alternées', '', "Chaque série est un processus neuf en mode ``moving-cpu`` de la sonde : bienvenue terminée, même apparence, 3 s de mouvement pour l'échauffement, puis la même séquence que la sonde complète (curseur masqué puis réaffiché, souris immobile 6 s, souris en cercle à environ 60 Hz, $($afterMetrics.samples) échantillons de 200 ms). Le budget compare les médianes des p50.", '', '| Série | Version | p50 | p95 |', '| ---: | --- | ---: | ---: |')
    $report += $seriesRows
}
$report += @('', 'Les PNG sont des rendus WPF de la zone de l''overlay à 96, 120, 144 et 192 DPI (fond graphite, et fond clair à 96 DPI). Les variantes « contraste élevé » simulent le réglage dans l''overlay avec les couleurs système du runner. La fluidité perçue sur un vrai GPU, le Narrateur et deux écrans de mise à l''échelle différente restent des vérifications manuelles.')
$report | Set-Content (Join-Path $Directory 'comparison.md') -Encoding utf8
$failed = @($checks | Where-Object { -not $_.Passed })
if ($failed.Count -gt 0) { throw "Budget du curseur dépassé : $(($failed | ForEach-Object { $_.Name }) -join ' ; ')" }
