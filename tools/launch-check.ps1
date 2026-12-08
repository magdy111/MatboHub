# Launch check: the Hub, installed the way a person installs it, stays open.
#   pwsh tools/launch-check.ps1 [-Exe <path>] [-Runs 3] [-Seconds 90]
# Runs after the upgrade check on the same runner: the new Setup has already replaced the
# published 0.1.31, and no Hub has been opened yet.
param(
  [string] $Exe = '',
  [int] $Runs = 3
)
$ErrorActionPreference = 'Stop'
$fail = New-Object System.Collections.Generic.List[string]
function Check([bool]$ok, [string]$what, [string]$detail = '') {
  if ($ok) { Write-Host "PASS  $what" } else { Write-Host "FAIL  $what $detail"; $fail.Add("$what $detail") }
}

if (-not $Exe) {
  $roots = @(
    'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall',
    'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall'
  )
  $entry = $null
  foreach ($r in $roots) {
    if (-not (Test-Path $r)) { continue }
    $entry = Get-ChildItem $r | ForEach-Object { Get-ItemProperty $_.PSPath } |
      Where-Object { $_.DisplayName -like 'Matbo*' } | Select-Object -First 1
    if ($entry) { break }
  }
  if (-not $entry) { throw 'no MatboHub uninstall entry, so nothing is installed' }
  $found = Get-ChildItem -Path $entry.InstallLocation -Filter 'MatboHub.exe' -Recurse -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
  if (-not $found) { throw "no MatboHub.exe under $($entry.InstallLocation)" }
  $Exe = $found.FullName
}
Write-Host "exe: $Exe"

# 1. The Start menu entry is there before the Hub has been opened even once, and it points at
#    the exe that is installed now. On a real machine that is the Setup, or the helper at logon.
$lnk = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\MatboHub.lnk'
Check (Test-Path $lnk) 'the Start menu entry exists before the Hub opens' $lnk
if (Test-Path $lnk) {
  $shell = New-Object -ComObject WScript.Shell
  $target = $shell.CreateShortcut($lnk).TargetPath
  Check ($target -ieq $Exe) 'the entry points at the installed exe' "it points at '$target'"
}

# 2. Three launches, each watched well past the moment the old build used to die: it went down
#    within a couple of seconds of starting, and every run below is watched for a minute and a half.
$log = Join-Path $env:LOCALAPPDATA 'MatboHub\logs\hub.log'
for ($i = 1; $i -le $Runs; $i++) {
  Get-Process MatboHub -ErrorAction SilentlyContinue | Stop-Process -Force
  Start-Sleep -Seconds 3
  $p = Start-Process -FilePath $Exe -PassThru
  $survived = $true
  $exit = ''
  foreach ($t in 10, 20, 30, 30) {
    Start-Sleep -Seconds $t
    $p.Refresh()
    if ($p.HasExited) { $survived = $false; $exit = $p.ExitCode; break }
  }
  $text = if (Test-Path $log) { Get-Content $log -Raw } else { '' }
  $last = if (Test-Path $log) { (Get-Content $log | Select-Object -Last 1) } else { 'no log' }
  Write-Host "RESULT run=$i survived=$survived exit='$exit' ui=$($text -match 'the shared UI is up') last='$last'"
  if (-not $survived) { $fail.Add("run $i died with exit $exit") }
  Get-Process MatboHub -ErrorAction SilentlyContinue | Stop-Process -Force
  Start-Sleep -Seconds 3
}

if ($fail.Count -gt 0) {
  Write-Host "`n$($fail.Count) check(s) failed:"
  $fail | ForEach-Object { Write-Host " - $_" }
  exit 1
}
Write-Host "`nall launch checks passed"
