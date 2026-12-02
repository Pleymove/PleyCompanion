#Requires -Version 7.4
# Mission 9 and 10 (0.14): the real app on a GitHub-hosted Windows runner, from a fresh profile.
#   1. first start and idle cost (CPU, memory, handles, GDI and USER objects over 30 s);
#   2. a second launch: it hands its arguments to the first (the diagnostics page opens) and exits;
#   3. Explorer killed and restarted: the app survives and still answers;
#   4. the screen resolution changed and restored (when the runner's display allows it);
#   5. a crash (the process killed): nothing is left running, the data files still read, the next start works;
#   6. a voice helper (Parakeet) ends as soon as its pipe closes, as it does when the app ends or crashes.
# Writes results.txt (one line per check, OK or ÉCHEC) and measurements.json to -OutputDirectory; fails on any ÉCHEC.
# Lock, sleep, monitors plugged or unplugged and audio devices need real hardware: windows/docs/robustesse.md.
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $App,
    [Parameter(Mandatory)] [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
$profileDirectory = Join-Path $env:LOCALAPPDATA 'PleyCompanion'
if ($env:GITHUB_ACTIONS -ne 'true' -or (Test-Path $profileDirectory)) {
    throw 'The robustness test needs an unused PleyCompanion profile on a GitHub-hosted Windows runner.'
}
$App = (Resolve-Path $App).Path
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$log = Join-Path $profileDirectory 'Logs/app.log'
$results = [System.Collections.Generic.List[string]]::new()
$measurements = [ordered]@{}
$failures = 0
function Check([string] $Name, [bool] $Passed, [string] $Detail = '') {
    $line = '{0} · {1}{2}' -f ($Passed ? 'OK' : 'ÉCHEC'), $Name, ($Detail ? " · $Detail" : '')
    $results.Add($line)
    Write-Host $line
    if (!$Passed) { $script:failures++ }
}

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class PleyNative {
    [DllImport("user32.dll")] public static extern uint GetGuiResources(IntPtr process, uint flags);
    public delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    public static IntPtr FindWindow(uint processId, string title) {
        IntPtr found = IntPtr.Zero;
        EnumWindows((hwnd, _) => {
            uint pid; GetWindowThreadProcessId(hwnd, out pid);
            if (pid != processId || !IsWindowVisible(hwnd)) return true;
            var text = new StringBuilder(256); GetWindowText(hwnd, text, 256);
            if (text.ToString().Contains(title)) { found = hwnd; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }
    /// <summary>True when the window's thread answers a WM_NULL within the timeout.</summary>
    public static bool Answers(IntPtr hwnd, uint milliseconds) {
        IntPtr result;
        return SendMessageTimeout(hwnd, 0, IntPtr.Zero, IntPtr.Zero, 0x0002 /* SMTO_ABORTIFHUNG */, milliseconds, out result) != IntPtr.Zero;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DEVMODE {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra; public int dmFields;
        public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels; public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE devMode);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int ChangeDisplaySettings(ref DEVMODE devMode, int flags);
    public static DEVMODE Current() { var mode = new DEVMODE(); mode.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)); EnumDisplaySettings(null, -1, ref mode); return mode; }
    /// <summary>0 on success (DISP_CHANGE_SUCCESSFUL), else the Windows code.</summary>
    public static int SetSize(int width, int height) {
        var mode = Current(); mode.dmPelsWidth = width; mode.dmPelsHeight = height; mode.dmFields = 0x80000 | 0x100000;
        return ChangeDisplaySettings(ref mode, 0);
    }
}
'@

function Get-AppProcesses { @(Get-Process -Name 'PleyCompanion' -ErrorAction SilentlyContinue) }

function Sample([System.Diagnostics.Process] $Process) {
    $Process.Refresh()
    [pscustomobject]@{
        Cpu = $Process.TotalProcessorTime.TotalMilliseconds
        Wall = [Environment]::TickCount64
        PrivateMb = [math]::Round($Process.PrivateMemorySize64 / 1MB, 1)
        WorkingSetMb = [math]::Round($Process.WorkingSet64 / 1MB, 1)
        Handles = $Process.HandleCount
        Threads = $Process.Threads.Count
        Gdi = [PleyNative]::GetGuiResources($Process.Handle, 0)
        User = [PleyNative]::GetGuiResources($Process.Handle, 1)
    }
}

# Waits for the next « launch: ready » after $Offset bytes of the log; the elapsed milliseconds, or -1.
function Wait-Ready([System.Diagnostics.Process] $Process, [long] $Offset, [int] $TimeoutSeconds = 60) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ($watch.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        if ($Process.HasExited) { return -1 }
        if (Test-Path $log) {
            $stream = [IO.File]::Open($log, 'Open', 'Read', 'ReadWrite, Delete')
            try {
                if ($stream.Length -gt $Offset) {
                    $stream.Position = $Offset
                    $tail = [IO.StreamReader]::new($stream).ReadToEnd()
                    if ($tail.Contains('launch: ready')) { return [int]$watch.Elapsed.TotalMilliseconds }
                }
            } finally { $stream.Dispose() }
        }
        Start-Sleep -Milliseconds 50
    }
    return -1
}

function Log-Length { if (Test-Path $log) { (Get-Item $log).Length } else { 0 } }

function Errors-Since([long] $Offset) {
    if (!(Test-Path $log)) { return @() }
    $stream = [IO.File]::Open($log, 'Open', 'Read', 'ReadWrite, Delete')
    try { $stream.Position = [math]::Min($Offset, $stream.Length); $text = [IO.StreamReader]::new($stream).ReadToEnd() } finally { $stream.Dispose() }
    @($text -split "`n" | Where-Object { $_ -match ' error: |unhandled|has not answered' })
}

$primary = $null
try {
    # 1. First start, then idle.
    $primary = Start-Process -FilePath $App -PassThru
    $firstStart = Wait-Ready $primary 0
    $measurements.firstStartMs = $firstStart
    Check "premier démarrage (profil neuf) jusqu’à « launch: ready » en moins de 20 s" ($firstStart -ge 0 -and $firstStart -lt 20000) "$firstStart ms"

    Start-Sleep -Seconds 15
    $samples = @()
    for ($second = 0; $second -le 30; $second++) { $samples += Sample $primary; Start-Sleep -Seconds 1 }
    $cores = [Environment]::ProcessorCount
    $cpuPercents = for ($index = 1; $index -lt $samples.Count; $index++) {
        $wall = $samples[$index].Wall - $samples[$index - 1].Wall
        if ($wall -gt 0) { ($samples[$index].Cpu - $samples[$index - 1].Cpu) / $wall / $cores * 100 }
    }
    $idleCpu = [math]::Round(($cpuPercents | Measure-Object -Average).Average, 3)
    $idlePeak = [math]::Round(($cpuPercents | Measure-Object -Maximum).Maximum, 2)
    $first = $samples[0]; $last = $samples[-1]
    $measurements.idle = [ordered]@{
        cpuPercentMean = $idleCpu; cpuPercentPeak = $idlePeak; cores = $cores
        privateMb = @($first.PrivateMb, $last.PrivateMb); workingSetMb = @($first.WorkingSetMb, $last.WorkingSetMb)
        handles = @($first.Handles, $last.Handles); threads = @($first.Threads, $last.Threads)
        gdi = @($first.Gdi, $last.Gdi); user = @($first.User, $last.User)
    }
    Check 'au repos : processeur moyen sous 1 % sur 30 s' ($idleCpu -lt 1) "moyenne $idleCpu %, pic $idlePeak % ($cores cœurs)"
    Check 'au repos : mémoire privée stable sur 30 s (moins de 10 Mo de plus)' (($last.PrivateMb - $first.PrivateMb) -lt 10) "$($first.PrivateMb) → $($last.PrivateMb) Mo, ensemble de travail $($last.WorkingSetMb) Mo"
    Check 'au repos : handles, objets GDI et USER stables' (($last.Handles - $first.Handles) -lt 50 -and ($last.Gdi - $first.Gdi) -lt 10 -and ($last.User - $first.User) -lt 10) `
        "handles $($first.Handles) → $($last.Handles), GDI $($first.Gdi) → $($last.Gdi), USER $($first.User) → $($last.User), fils $($last.Threads)"

    # 2. A second launch forwards its arguments and exits; the first opens the diagnostics page.
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $second = Start-Process -FilePath $App -PassThru -ArgumentList '--pley-diagnostics'
    $exited = $second.WaitForExit(10000)
    $measurements.secondLaunchExitMs = [int]$watch.Elapsed.TotalMilliseconds
    Check 'deuxième lancement : se termine aussitôt (code 0)' ($exited -and $second.ExitCode -eq 0) "$([int]$watch.Elapsed.TotalMilliseconds) ms"
    Check 'une seule instance après le deuxième lancement' ((Get-AppProcesses).Count -eq 1) "$((Get-AppProcesses).Count) processus PleyCompanion"
    $diagnostics = [IntPtr]::Zero
    for ($try = 0; $try -lt 100 -and $diagnostics -eq [IntPtr]::Zero; $try++) { Start-Sleep -Milliseconds 100; $diagnostics = [PleyNative]::FindWindow([uint32]$primary.Id, 'Diagnostic') }
    Check 'arguments transmis à la première instance : page de diagnostic ouverte' ($diagnostics -ne [IntPtr]::Zero)

    # 3. Explorer restarts (taskbar and tray rebuilt).
    $beforeExplorer = Log-Length
    $explorer = @(Get-Process -Name explorer -ErrorAction SilentlyContinue)
    if ($explorer.Count -eq 0) {
        Check "redémarrage de l’Explorateur" $true "pas d’Explorateur sur ce runner : cas documenté pour un vrai PC"
    } else {
        $explorer | Stop-Process -Force
        Start-Sleep -Seconds 3
        if (@(Get-Process -Name explorer -ErrorAction SilentlyContinue).Count -eq 0) { Start-Process explorer.exe | Out-Null }
        Start-Sleep -Seconds 5
        $answers = $diagnostics -ne [IntPtr]::Zero -and [PleyNative]::Answers($diagnostics, 5000)
        Check 'Explorateur tué puis relancé : PleyCompanion toujours actif et réactif' (!$primary.HasExited -and $answers) "$(@(Errors-Since $beforeExplorer).Count) erreur(s) journalisée(s)"
    }

    # 4. Resolution change and back (DisplaySettingsChanged: overlays and screens follow).
    $beforeDisplay = Log-Length
    $mode = [PleyNative]::Current()
    $width = $mode.dmPelsWidth; $height = $mode.dmPelsHeight
    $target = if ($width -ne 1280) { @(1280, 720) } else { @(1024, 768) }
    $changed = [PleyNative]::SetSize($target[0], $target[1])
    if ($changed -ne 0) {
        Check 'changement de résolution' $true "refusé par l’écran virtuel du runner (code $changed) : cas documenté pour un vrai PC"
    } else {
        Start-Sleep -Seconds 3
        $restored = [PleyNative]::SetSize($width, $height)
        Start-Sleep -Seconds 3
        $answers = $diagnostics -ne [IntPtr]::Zero -and [PleyNative]::Answers($diagnostics, 5000)
        $errors = @(Errors-Since $beforeDisplay)
        Check "changement de résolution $($width)×$($height) → $($target[0])×$($target[1]) → retour : actif, réactif, sans erreur" (!$primary.HasExited -and $answers -and $errors.Count -eq 0) "retour code $restored, $($errors.Count) erreur(s)"
    }

    # 5. A crash: the process killed. Nothing may be left running, data must still read, the next start must work.
    $children = @(Get-CimInstance Win32_Process -Filter "ParentProcessId = $($primary.Id)" | Select-Object -ExpandProperty ProcessId)
    Stop-Process -Id $primary.Id -Force
    $primary.WaitForExit(5000) | Out-Null
    Start-Sleep -Seconds 3
    $orphans = @($children | Where-Object { Get-Process -Id $_ -ErrorAction SilentlyContinue } | Where-Object { (Get-Process -Id $_).ProcessName -like 'PleyCompanion*' })
    Check 'après un crash : aucun processus PleyCompanion restant' ((Get-AppProcesses).Count -eq 0 -and $orphans.Count -eq 0) "$($children.Count) processus enfant(s) au moment du crash"
    $unreadable = @(Get-ChildItem $profileDirectory -Filter *.json -File -Recurse -ErrorAction SilentlyContinue | Where-Object {
        try { Get-Content -Raw $_.FullName | ConvertFrom-Json -Depth 64 | Out-Null; $false } catch { $true } })
    Check 'après un crash : fichiers JSON du profil lisibles' ($unreadable.Count -eq 0) "$(@(Get-ChildItem $profileDirectory -Filter *.json -File -Recurse).Count) fichier(s) lus"
    $offset = Log-Length
    $primary = Start-Process -FilePath $App -PassThru
    $warmStart = Wait-Ready $primary $offset
    $measurements.warmStartAfterCrashMs = $warmStart
    Check "redémarrage après le crash (verrou d’instance abandonné repris) en moins de 10 s" ($warmStart -ge 0 -and $warmStart -lt 10000) "$warmStart ms"
    Check 'une seule instance après le redémarrage' ((Get-AppProcesses).Count -eq 1)
    Stop-Process -Id $primary.Id -Force
    $primary.WaitForExit(5000) | Out-Null
    $primary = $null

    # 6. A voice helper ends with its pipe (the app closing it, or the app's crash closing it).
    $start = [Diagnostics.ProcessStartInfo]::new($App)
    $start.ArgumentList.Add('--openclicky-parakeet-helper')
    $start.UseShellExecute = $false
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $helper = [Diagnostics.Process]::Start($start)
    Start-Sleep -Seconds 2
    $alive = !$helper.HasExited
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $helper.StandardInput.Close()
    $ended = $helper.WaitForExit(5000)
    $measurements.helperExitMs = [int]$watch.Elapsed.TotalMilliseconds
    if (!$ended) { $helper.Kill() }
    Check 'processus vocal auxiliaire : se termine dès que son canal se ferme' ($alive -and $ended -and $helper.ExitCode -eq 0) "$([int]$watch.Elapsed.TotalMilliseconds) ms"

    $all = @(Errors-Since 0)
    $measurements.loggedErrors = $all.Count
    Check 'journal : aucune exception non gérée' (@($all | Where-Object { $_ -match 'unhandled' }).Count -eq 0) "$($all.Count) ligne(s) d’erreur ou de blocage au total"
}
catch {
    Check 'déroulement du test' $false $_.Exception.Message
}
finally {
    if ($primary -and !$primary.HasExited) { Stop-Process -Id $primary.Id -Force -ErrorAction SilentlyContinue }
    Get-AppProcesses | Stop-Process -Force -ErrorAction SilentlyContinue
    $results | Set-Content -Encoding utf8 (Join-Path $OutputDirectory 'results.txt')
    $measurements | ConvertTo-Json -Depth 6 | Set-Content -Encoding utf8 (Join-Path $OutputDirectory 'measurements.json')
}
if ($failures -gt 0) { throw "$failures robustness check(s) failed." }
