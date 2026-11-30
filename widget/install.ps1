# Bot Bell widget installer (Windows 10/11, x64)
#
#  - Copies BotBell.exe to %LOCALAPPDATA%\OrcaInbox\widget
#  - Starts it when you sign in to Windows (HKCU Run key, no admin rights)
#  - Starts it now
#
# The widget only shows what the Bot Bell Orca plugin serves on 127.0.0.1, so install the
# plugin in Orca too (Settings > Plugins > Community, "Bot Bell").
#
# Usage (from the unzipped folder):
#   powershell -ExecutionPolicy Bypass -File install.ps1
#   powershell -ExecutionPolicy Bypass -File install.ps1 -NoAutostart   # do not start at sign-in
#   powershell -ExecutionPolicy Bypass -File install.ps1 -DryRun        # only print what it would do

param([switch]$NoAutostart, [switch]$DryRun)

$ErrorActionPreference = 'Stop'

$RunKey    = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$RunName   = 'BotBell'
$OldNames  = @('OrcaInboxBell')   # earlier builds of the same widget
$Src       = Join-Path $PSScriptRoot 'BotBell.exe'
$Base      = Join-Path $env:LOCALAPPDATA 'OrcaInbox'
$WidgetDir = Join-Path $Base 'widget'
$Exe       = Join-Path $WidgetDir 'BotBell.exe'

function Act($desc, [scriptblock]$do) {
    if ($DryRun) { Write-Host "  [DryRun] $desc" -ForegroundColor DarkYellow }
    else { Write-Host "  $desc"; & $do }
}

if (-not (Test-Path $Src)) {
    Write-Host "BotBell.exe was not found next to install.ps1 ($PSScriptRoot). Unzip the whole archive first."
    exit 1
}

# 1) Stop a running widget (this one or an earlier build)
$procs = Get-Process -Name (@('BotBell') + $OldNames) -ErrorAction SilentlyContinue
if ($procs) {
    Act "Stop the running widget (PID $($procs.Id -join ', '))" {
        $procs | Stop-Process -Force -ErrorAction SilentlyContinue
        $procs | Wait-Process -Timeout 10 -ErrorAction SilentlyContinue
    }
}

# 2) Copy. Files can stay locked for a moment after the process ends, so retry a few times.
Act "Copy BotBell.exe to $WidgetDir" {
    New-Item -ItemType Directory -Path $WidgetDir -Force | Out-Null
    $err = $null
    for ($i = 0; $i -lt 10; $i++) {
        try {
            Get-ChildItem $WidgetDir -File | Where-Object { $_.Name -ne 'BotBell.exe' } | Remove-Item -Force
            Copy-Item $Src $Exe -Force
            $err = $null; break
        } catch { $err = $_; Start-Sleep -Milliseconds 500 }
    }
    if ($err) { throw $err }
}

# 3) Start at sign-in
foreach ($old in $OldNames) {
    if (Get-ItemProperty -Path $RunKey -Name $old -ErrorAction SilentlyContinue) {
        Act "Remove the old autostart entry '$old'" { Remove-ItemProperty -Path $RunKey -Name $old }
    }
}
if ($NoAutostart) {
    if (Get-ItemProperty -Path $RunKey -Name $RunName -ErrorAction SilentlyContinue) {
        Act "Remove the autostart entry '$RunName'" { Remove-ItemProperty -Path $RunKey -Name $RunName }
    }
} else {
    Act "Start at sign-in: $RunKey\$RunName" {
        New-ItemProperty -Path $RunKey -Name $RunName -Value "`"$Exe`"" -PropertyType String -Force | Out-Null
    }
}

# 4) Start now
Act "Start $Exe" { Start-Process -FilePath $Exe -WorkingDirectory $WidgetDir }

Write-Host ''
if ($DryRun) { Write-Host 'Dry run: nothing was changed.' }
else {
    Write-Host 'Done. The bell sits at the bottom right of your screen; drag it anywhere.'
    Write-Host 'If it stays grey, check that Orca is running and the Bot Bell plugin is enabled.'
}
