# Makes the files for a GitHub release in dist\<version>\ (needs the .NET 10 SDK and Inno Setup 6):
#   ReadyZoomAndRecord-<version>-Setup.exe  the installer (for this Windows account only, no administrator needed)
#   ReadyZoomAndRecord.exe                  the program on its own (runs from any folder), and what stand-alone copies update with
#                                           (installed copies download and run the installer; 1.7.0 and older use this file too)
# Both include .NET, so they run on any 64-bit Windows 10 (2004 or later) or 11 PC without installing anything else.
# The version is <Version> in ReadyZoomAndRecord.csproj. -TestInstaller also makes a test installer (another name and ID)
# for trying the installer out without touching a real install. bin\ is left alone, so a running copy doesn't matter.
param([switch]$TestInstaller)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$ico = Join-Path $root 'app.ico'
if (-not (Test-Path $ico)) { & (Join-Path $root 'make-icon.ps1') -Path $ico }

# The program, with .NET inside it, compressed
$pub = Join-Path $root 'out\publish-sc'
if (Test-Path $pub) { Remove-Item $pub -Recurse -Force }
dotnet publish (Join-Path $root 'ReadyZoomAndRecord.csproj') -c Release -r win-x64 --self-contained true -o $pub --nologo -v quiet `
  -p:SelfContained=true -p:EnableCompressionInSingleFile=true
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
$exe = Join-Path $pub 'ReadyZoomAndRecord.exe'
$extra = Get-ChildItem $pub -File | Where-Object { $_.Name -ne 'ReadyZoomAndRecord.exe' -and $_.Extension -ne '.pdb' }
if ($extra) { throw "The build left more than one file: $($extra.Name -join ', ')" }

$v = [Version](Get-Item $exe).VersionInfo.FileVersion
$version = '{0}.{1}.{2}' -f $v.Major, $v.Minor, [Math]::Max(0, $v.Build)

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") |
  Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 is needed for the installer: https://jrsoftware.org/isinfo.php' }

$out = Join-Path $root "dist\$version"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory $out | Out-Null
$iss = Join-Path $root 'installer\ReadyZoomAndRecord.iss'

# The installer
& $iscc /Qp "/DAppVersion=$version" "/DSourceExe=$exe" "/O$out" "/FReadyZoomAndRecord-$version-Setup" $iss | Out-Host
if ($LASTEXITCODE -ne 0) { throw "Inno Setup stopped with code $LASTEXITCODE" }
if ($TestInstaller) {
  & $iscc /Qp "/DAppVersion=$version" "/DSourceExe=$exe" /DTestBuild "/O$(Join-Path $root 'dist\test')" "/FReadyZoomAndRecord-$version-Setup-TEST" $iss | Out-Host
  if ($LASTEXITCODE -ne 0) { throw "Inno Setup stopped with code $LASTEXITCODE (test installer)" }
}

# The program on its own
Copy-Item $exe $out

Get-ChildItem $out | ForEach-Object { '{0,-40} {1,12:N0} bytes  SHA256 {2}' -f $_.Name, $_.Length, (Get-FileHash $_.FullName).Hash }
