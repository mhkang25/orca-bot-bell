# Bot Bell widget uninstaller
#
#  - Stops the widget, removes the sign-in entry and %LOCALAPPDATA%\OrcaInbox\widget
#  - Removes the widget settings (%LOCALAPPDATA%\OrcaInbox\widget.json: bell position, styles)
#  - Leaves the Orca plugin alone: remove it in Orca (Settings > Plugins) if you want
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File uninstall.ps1
#   powershell -ExecutionPolicy Bypass -File uninstall.ps1 -DryRun

param([switch]$DryRun)

$ErrorActionPreference = 'Stop'

$RunKey    = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$Names     = @('BotBell', 'OrcaInboxBell')
$Base      = Join-Path $env:LOCALAPPDATA 'OrcaInbox'
$WidgetDir = Join-Path $Base 'widget'
$Settings  = Join-Path $Base 'widget.json'

function Act($desc, [scriptblock]$do) {
    if ($DryRun) { Write-Host "  [DryRun] $desc" -ForegroundColor DarkYellow }
    else { Write-Host "  $desc"; & $do }
}

$procs = Get-Process -Name $Names -ErrorAction SilentlyContinue
if ($procs) {
    Act "Stop the running widget (PID $($procs.Id -join ', '))" {
        $procs | Stop-Process -Force -ErrorAction SilentlyContinue
        $procs | Wait-Process -Timeout 10 -ErrorAction SilentlyContinue
    }
}
foreach ($n in $Names) {
    if (Get-ItemProperty -Path $RunKey -Name $n -ErrorAction SilentlyContinue) {
        Act "Remove the autostart entry '$n'" { Remove-ItemProperty -Path $RunKey -Name $n }
    }
}
if (Test-Path $WidgetDir) {
    Act "Delete $WidgetDir" {
        $err = $null
        for ($i = 0; $i -lt 10; $i++) {
            try { Remove-Item $WidgetDir -Recurse -Force; $err = $null; break }
            catch { $err = $_; Start-Sleep -Milliseconds 500 }
        }
        if ($err) { throw $err }
    }
}
if (Test-Path $Settings) {
    Act "Delete $Settings" { Remove-Item $Settings -Force }
}

Write-Host ''
if ($DryRun) { Write-Host 'Dry run: nothing was changed.' } else { Write-Host 'The widget is removed.' }
