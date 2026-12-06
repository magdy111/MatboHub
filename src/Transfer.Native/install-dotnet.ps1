# Per-user .NET SDK install. No admin rights needed.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
try { [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12 } catch { }

$dir = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
$script = Join-Path $env:TEMP 'dotnet-install.ps1'

Write-Host "Downloading dotnet-install.ps1"
Invoke-WebRequest -Uri 'https://dot.net/v1/dotnet-install.ps1' -OutFile $script -UseBasicParsing

Write-Host "Installing the .NET 10 SDK into $dir"
& $script -Channel '10.0' -InstallDir $dir -NoPath

$exe = Join-Path $dir 'dotnet.exe'
if (-not (Test-Path $exe)) { throw "dotnet.exe was not installed into $dir" }
Write-Host "Done: $exe"
