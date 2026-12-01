# Builds bin\ReadyZoomAndRecord.exe (one file, needs the .NET 10 Desktop Runtime, which is installed on this PC).
#   .\build.ps1                 framework-dependent single file (small)
#   .\build.ps1 -SelfContained  includes .NET, runs on any 64-bit Windows 10/11 PC (much bigger)
param([switch]$SelfContained)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$ico = Join-Path $root 'app.ico'
if (-not (Test-Path $ico)) { & (Join-Path $root 'make-icon.ps1') -Path $ico }

$out = Join-Path $root 'bin'
$sc = if ($SelfContained) { 'true' } else { 'false' }
dotnet publish (Join-Path $root 'ReadyZoomAndRecord.csproj') -c Release -r win-x64 --self-contained $sc -o $out --nologo -v quiet -p:SelfContained=$sc
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
Get-ChildItem $out -Filter *.pdb -ErrorAction SilentlyContinue | Remove-Item -Force
Write-Host "Built $out\ReadyZoomAndRecord.exe"
