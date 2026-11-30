<#
.SYNOPSIS
    Presses the update panel's buttons in a running PleyCompanion through UI Automation, as a person
    would: Rechercher les mises à jour, Télécharger, Installer et redémarrer. Used by test-update.ps1.
    With -EnableBeta (test-update-channels.ps1, 0.12.10), first turns on « Recevoir les versions bêta ».
.DESCRIPTION
    Runs under Windows PowerShell 5.1 (UIAutomationClient). The French labels are built from code
    points so the file reads the same whatever its encoding. A screenshot of the screen is saved
    before each press. Exit code 0 when the app quit after Installer et redémarrer.
#>
param(
    [Parameter(Mandatory = $true)] [int] $ProcessId,
    [Parameter(Mandatory = $true)] [string] $Report,
    [Parameter(Mandatory = $true)] [string] $Screenshots,
    [switch] $EnableBeta
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms

$e = [char]0x00E9
$check = "Rechercher les mises " + [char]0x00E0 + " jour"
$download = "T" + $e + "l" + $e + "charger"
$install = "Installer et red" + $e + "marrer"
$beta = "Recevoir les versions b" + [char]0x00EA + "ta"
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

function Find-Toggle([string] $name) {
    $byProcess = New-Object System.Windows.Automation.PropertyCondition($automation::ProcessIdProperty, $ProcessId)
    $byName = New-Object System.Windows.Automation.PropertyCondition($automation::NameProperty, $name)
    $windows = $automation::RootElement.FindAll($tree::Children, $byProcess)
    foreach ($window in $windows) {
        foreach ($element in $window.FindAll($tree::Descendants, $byName)) {
            $pattern = $null
            if ($element.Current.IsEnabled -and $element.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref] $pattern)) { return $element }
        }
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
    if ($EnableBeta) {
        $deadline = (Get-Date).AddSeconds(60)
        $toggle = $null
        while (!$toggle -and (Get-Date) -lt $deadline) { $toggle = Find-Toggle $beta; if (!$toggle) { Start-Sleep -Milliseconds 500 } }
        if (!$toggle) { throw "No '$beta' switch after 60 s." }
        $pattern = $toggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        try { $toggle.SetFocus() } catch { }
        Start-Sleep -Milliseconds 400
        Shoot '0-before-beta'
        if ($pattern.Current.ToggleState -ne [System.Windows.Automation.ToggleState]::On) { $pattern.Toggle() }
        Start-Sleep -Milliseconds 400
        if ($pattern.Current.ToggleState -ne [System.Windows.Automation.ToggleState]::On) { throw "'$beta' did not turn on." }
        Say "turned on '$beta'"
    }
    # Turning Beta on after a check checks again by itself: then Télécharger is already there.
    $deadline = (Get-Date).AddSeconds(60)
    $first = $null
    while (!$first -and (Get-Date) -lt $deadline) {
        $first = Find-Button $check
        if (!$first -and $EnableBeta) { if (Find-Button $download) { break } }
        if (!$first) { Start-Sleep -Milliseconds 500 }
    }
    if ($first) { Press $first $check '1-before-check' }
    elseif (!(Find-Button $download)) { throw "No '$check' button after 60 s." }
    else { Say "the panel already offers '$download' (checked again when Beta was turned on)" }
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
