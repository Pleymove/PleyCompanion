#Requires -Version 7.4
param([Parameter(Mandatory)] [string] $Directory, [string] $Before = '0.12.6', [string] $After = '0.12.7')
$ErrorActionPreference = 'Stop'
$before = Get-Content (Join-Path $Directory 'before/metrics.json') -Raw | ConvertFrom-Json
$after = Get-Content (Join-Path $Directory 'after/metrics.json') -Raw | ConvertFrom-Json
if ($before.framework -ne $after.framework) { throw 'Different .NET runtime versions; comparison is invalid.' }
if ($before.applicationQuery -ne $after.applicationQuery) { throw 'Different application queries; comparison is invalid.' }
$report = @(
    "# Launcher $Before → $After · Windows x64"
    ''
    'Same runner, catalogue, query and harness; 25 warm samples after 5 discarded warmups. Opening includes the first synchronous layout, the first WPF Rendering callback (before GPU presentation), and dispatcher idle; search covers query assignment and first synchronous layout, excluding asynchronous file lookup. These are hosted-runner observations, not physical hotkey-to-photon latency.'
    ''
    "| Measurement | $Before | $After | Difference |"
    '| --- | ---: | ---: | ---: |'
)
foreach ($metric in @('openFirstLayoutP50Ms', 'openFirstLayoutP95Ms', 'openFirstRenderP50Ms', 'openFirstRenderP95Ms', 'openLayoutP50Ms', 'openLayoutP95Ms', 'searchLayoutP50Ms', 'searchLayoutP95Ms', 'searchAllocationP50Bytes', 'privateMemoryBytes', 'managedMemoryBytes')) {
    $old = [double]$before.$metric
    $new = [double]$after.$metric
    $difference = if ($old -eq 0) { 'n/a' } else { '{0:+0.0;-0.0;0}%' -f (100 * ($new - $old) / $old) }
    $report += '| {0} | {1:N2} | {2:N2} | {3} |' -f $metric, $old, $new, $difference
}
$report += @('', 'Memory is sampled in the same settled search state after a probe-only full GC and before the remaining PNG exports. It is a diagnostic snapshot, not peak production memory.', '', 'PNG exports use WPF rasterisation at 96, 120, 144 and 192 DPI. The same real installed applications are used in both revisions. Physical mixed-DPI monitors, screen readers and Windows 11 animation perception still require a workstation check.')
$report | Set-Content (Join-Path $Directory 'comparison.md') -Encoding utf8
# An absolute interactive budget avoids failing on meaningless percentages for sub-ms baselines.
if ($after.openLayoutP95Ms -gt 100 -or $after.searchLayoutP95Ms -gt 50) { throw 'Launcher exceeded warm layout budget: opening p95 <=100ms, search p95 <=50ms.' }
