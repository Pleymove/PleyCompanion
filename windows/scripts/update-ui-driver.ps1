<#
.SYNOPSIS
    Presses the update panel's buttons in a running PleyCompanion through UI Automation, as a person
    would: Rechercher les mises à jour, Télécharger, Installer et redémarrer. Used by test-update.ps1.
.DESCRIPTION
    Runs under Windows PowerShell 5.1 (UIAutomationClient). The French labels are built from code
    points so the file reads the same whatever its encoding. A screenshot of the screen is saved
    before each press. Exit code 0 when the app quit after Installer et redémarrer.
#>
param(
    [Parameter(Mandatory = $true)] [int] $ProcessId,
    [Parameter(Mandatory = $true)] [string] $Report,
    [Parameter(Mandatory = $true)] [string] $Screenshots
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms

$e = [char]0x00E9
$check = "Rechercher les mises " + [char]0x00E0 + " jour"
$download = "T" + $e + "l" + $e + "charger"
$install = "Installer et red" + $e + "marrer"
$lines = New-Object System.Collections.Generic.List[string]
function Say([string] $line) {
    $lines.Add(("{0:HH:mm:ss} {1}" -f (Get-Date), $line))
    [IO.File]::WriteAllLines($Report, $lines, [Text.Encoding]::UTF8)
    Write-Host $line
}

$automation = [System.Windows.Automation.AutomationElement]
$tree = [System.Windows.Automation.TreeScope]

function Find-Button([string] $name) {
    $byProcess = New-Object System.Windows.Automation.PropertyCondition($automation::ProcessIdProperty, $ProcessId)
    $byName = New-Object System.Windows.Automation.PropertyCondition($automation::NameProperty, $name)
    $byType = New-Object System.Windows.Automation.PropertyCondition($automation::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    $windows = $automation::RootElement.FindAll($tree::Children, $byProcess)
    foreach ($window in $windows) {
        $button = $window.FindFirst($tree::Descendants, (New-Object System.Windows.Automation.AndCondition($byName, $byType)))
        if ($button -and $button.Current.IsEnabled) { return $button }
    }
    return $null
}

function Wait-Button([string] $name, [int] $seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) {
        if ((Get-Process -Id $ProcessId -ErrorAction SilentlyContinue) -eq $null) { throw "PleyCompanion quit while waiting for '$name'." }
        $button = Find-Button $name
        if ($button) { return $button }
        Start-Sleep -Milliseconds 500
    }
    throw "No '$name' button after $seconds s."
}

function Shoot([string] $name) {
    $bounds = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $bitmap = New-Object System.Drawing.Bitmap($bounds.Width, $bounds.Height)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.CopyFromScreen($bounds.Left, $bounds.Top, 0, 0, $bitmap.Size)
        $bitmap.Save((Join-Path $Screenshots "ui-$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $graphics.Dispose()
        $bitmap.Dispose()
    }
}

function Press($button, [string] $name, [string] $shot) {
    $window = $null
    try { $button.SetFocus() } catch { }
    Start-Sleep -Milliseconds 400
    Shoot $shot
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Say "pressed '$name'"
}

try {
    Say "PleyCompanion process $ProcessId"
    Press (Wait-Button $check 60) $check '1-before-check'
    Press (Wait-Button $download 120) $download '2-available'
    $ready = Wait-Button $install 600
    Say 'download finished: the panel offers Installer et redemarrer'
    Press $ready $install '3-ready'
    $process = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
    if ($process -and !$process.WaitForExit(60000)) { throw 'PleyCompanion did not quit within 60 s of Installer et redemarrer.' }
    Say 'PleyCompanion quit for Velopack to apply the update'
    exit 0
}
catch {
    Say "failed: $($_.Exception.Message)"
    try { Shoot 'failure' } catch { }
    exit 1
}
