# Builds the widget release zip: a self-contained single-file BotBell.exe (no .NET install needed)
# plus install.ps1, uninstall.ps1 and LICENSE.
#   powershell -ExecutionPolicy Bypass -File widget\make_release_zip.ps1 -OutDir <folder>
# Writes <OutDir>\BotBell-widget-win-x64-v<plugin version>.zip and prints its SHA-256.

param(
    [Parameter(Mandatory = $true)][string]$OutDir,
    [string]$Stage = (Join-Path $env:TEMP 'botbell_widget_release')
)

$ErrorActionPreference = 'Stop'
$Repo = Split-Path $PSScriptRoot -Parent
$Version = (Get-Content (Join-Path $Repo 'plugin\orca-plugin.json') -Raw -Encoding UTF8 | ConvertFrom-Json).version
$Name = "BotBell-widget-win-x64-v$Version"
$Zip = Join-Path $OutDir "$Name.zip"
if (Test-Path $Zip) { throw "Already exists: $Zip" }

if (Test-Path $Stage) { Remove-Item $Stage -Recurse -Force }
$Root = Join-Path $Stage $Name
New-Item -ItemType Directory -Path $Root -Force | Out-Null

& dotnet publish (Join-Path $PSScriptRoot 'BotBell\BotBell.csproj') -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:Version=$Version -o (Join-Path $Stage 'publish')
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }

Copy-Item (Join-Path $Stage 'publish\BotBell.exe') $Root
Copy-Item (Join-Path $PSScriptRoot 'install.ps1'), (Join-Path $PSScriptRoot 'uninstall.ps1') $Root
Copy-Item (Join-Path $Repo 'LICENSE') (Join-Path $Root 'LICENSE.txt')

Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
$archive = [IO.Compression.ZipFile]::Open($Zip, [IO.Compression.ZipArchiveMode]::Create)
try {
    Get-ChildItem $Root -Recurse -File | ForEach-Object {
        $entry = ($Name + '/' + $_.FullName.Substring($Root.Length + 1)) -replace '\\', '/'
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $_.FullName, $entry, [IO.Compression.CompressionLevel]::Optimal)
    }
} finally { $archive.Dispose() }

Write-Host "Built: $Zip ($([math]::Round((Get-Item $Zip).Length / 1MB, 1)) MB)"
Write-Host "SHA256: $((Get-FileHash $Zip -Algorithm SHA256).Hash)"
