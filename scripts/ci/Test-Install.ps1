param(
  [Parameter(Mandatory)][string]$Installer,
  [Parameter(Mandatory)][string]$ReportDir
)
# Real installation test on the CI Windows machine. Every check records PASS/FAIL; any FAIL fails the job.
$ErrorActionPreference = 'Stop'
$Installer = (Resolve-Path $Installer).Path
New-Item -ItemType Directory -Force $ReportDir | Out-Null
# Absolute path: the Inno uninstaller re-launches itself from a temp folder, so relative log paths would break.
$ReportDir = (Resolve-Path $ReportDir).Path
$results = New-Object System.Collections.Generic.List[object]
function Check([string]$name, [bool]$ok, [string]$detail = '') {
  $script:results.Add([pscustomobject]@{ Check = $name; Result = $(if ($ok) { 'PASS' } else { 'FAIL' }); Detail = $detail })
  Write-Host ("{0,-60} {1} {2}" -f $name, $(if ($ok) { 'PASS' } else { 'FAIL' }), $detail)
}

$installDir = Join-Path $env:ProgramFiles 'NILCE'
$exe        = Join-Path $installDir 'NILCE.exe'
$uninstKey  = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{6F1D2B3A-5C7E-4A90-9B1E-3D8A4C2E7F10}_is1'
$startMenu  = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\NILCE\NILCE Professional.lnk'
$desktop    = Join-Path $env:PUBLIC 'Desktop\NILCE Professional.lnk'
$userData   = Join-Path $env:LOCALAPPDATA 'NILCE'

function Install([string]$logName, [string]$tasks) {
  $log = Join-Path $ReportDir $logName
  $p = Start-Process -FilePath $Installer -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOCANCEL /LOG=`"$log`" /TASKS=`"$tasks`"" -Wait -PassThru
  return $p.ExitCode
}

try {
  # ---- fresh install ----
  $code = Install 'install-fresh.log' 'desktopicon'
  Check 'Fresh install exit code is 0' ($code -eq 0) "exit=$code"
  Check 'NILCE.exe installed in Program Files\NILCE' (Test-Path $exe) $exe
  Check 'Bundled .NET runtime present (self-contained)' ((Test-Path (Join-Path $installDir 'hostfxr.dll')) -or (Test-Path (Join-Path $installDir 'coreclr.dll'))) ''
  Check 'Core libraries installed' ((Test-Path (Join-Path $installDir 'Nilce.Core.dll')) -and (Test-Path (Join-Path $installDir 'Nilce.Windows.dll'))) ''
  Check 'Registered in Installed Apps (uninstall key)' (Test-Path $uninstKey) $uninstKey
  if (Test-Path $uninstKey) {
    $k = Get-ItemProperty $uninstKey
    Check 'Installed Apps display name' ($k.DisplayName -like 'NILCE Professional*') $k.DisplayName
    Check 'Installed Apps uninstall string present' (-not [string]::IsNullOrEmpty($k.UninstallString)) $k.UninstallString
  }
  Check 'Installation manuals installed (Spanish and English)' ((Test-Path (Join-Path $installDir 'manual\Manual_Instalacion_ES.html')) -and (Test-Path (Join-Path $installDir 'manual\Installation_Manual_EN.html'))) ''
  Check 'MIT license and dependency inventory installed' ((Test-Path (Join-Path $installDir 'LICENSE.txt')) -and (Test-Path (Join-Path $installDir 'OPEN_SOURCE_DEPENDENCIES.md'))) ''
  Check 'Start menu shortcut exists' (Test-Path $startMenu) $startMenu
  Check 'Desktop shortcut exists' (Test-Path $desktop) $desktop

  # ---- functional smoke test: real scan on this machine, no UI ----
  $smokeDir = Join-Path $ReportDir 'smoke'
  $sp = Start-Process -FilePath $exe -ArgumentList "--smoke-test `"$smokeDir`"" -PassThru
  if (-not $sp.WaitForExit(120000)) { $sp.Kill(); Write-Host 'Smoke test timed out after 120s' }
  Check 'Headless smoke test (real Quick Scan) exit code is 0' ($sp.HasExited -and $sp.ExitCode -eq 0) "exited=$($sp.HasExited) exit=$($sp.ExitCode)"
  $html = @(Get-ChildItem $smokeDir -Filter *.html -ErrorAction SilentlyContinue)
  $json = @(Get-ChildItem $smokeDir -Filter *.json -ErrorAction SilentlyContinue)
  Check 'Smoke test wrote HTML and JSON reports' (($html.Count -ge 1) -and ($json.Count -ge 1)) "html=$($html.Count) json=$($json.Count)"
  if ($json.Count -ge 1) {
    $rep = Get-Content $json[0].FullName -Raw | ConvertFrom-Json
    Check 'Report contains real findings' ($rep.Scan.Findings.Count -gt 0) "findings=$($rep.Scan.Findings.Count)"
    Check 'Report machine name matches this computer' ($rep.Machine.ComputerName -eq $env:COMPUTERNAME) $rep.Machine.ComputerName
  }

  # ---- module self-test: every module's real Windows backend, including real DISM / chkdsk / DNS flush runs ----
  $stFile = Join-Path $ReportDir 'module-selftest.json'
  $st = Start-Process -FilePath $exe -ArgumentList "--module-selftest `"$stFile`"" -PassThru
  if (-not $st.WaitForExit(1800000)) { $st.Kill(); Write-Host 'Module self-test timed out' }
  Check 'Module self-test process exit code is 0' ($st.HasExited -and $st.ExitCode -eq 0) "exited=$($st.HasExited) exit=$($st.ExitCode)"
  if (Test-Path $stFile) {
    foreach ($r in (Get-Content $stFile -Raw | ConvertFrom-Json)) { Check ("Self-test: " + $r.Check) ([bool]$r.Passed) $r.Detail }
  } else { Check 'Module self-test wrote its results' $false 'file missing' }

  # ---- GUI startup ----
  $gui = Start-Process -FilePath $exe -PassThru
  $deadline = (Get-Date).AddSeconds(30); $handle = 0
  while ((Get-Date) -lt $deadline -and -not $gui.HasExited) {
    $gui.Refresh(); $handle = $gui.MainWindowHandle
    if ($handle -ne 0) { break }
    Start-Sleep -Milliseconds 500
  }
  Check 'GUI starts and shows a main window' ((-not $gui.HasExited) -and ($handle -ne 0)) "handle=$handle exited=$($gui.HasExited)"
  Start-Sleep -Seconds 6   # let a few live samples run
  Check 'GUI still running after 6 seconds (no crash)' (-not $gui.HasExited) ''
  $title = ''; if (-not $gui.HasExited) { $gui.Refresh(); $title = $gui.MainWindowTitle }
  Check 'Window title is NILCE Professional' ($title -eq 'NILCE Professional') $title
  if (-not $gui.HasExited) { $null = $gui.CloseMainWindow(); if (-not $gui.WaitForExit(8000)) { $gui.Kill() } }
  $logs = @(Get-ChildItem (Join-Path $userData 'Logs') -Filter *.log -ErrorAction SilentlyContinue)
  Check 'Application log file created in %LOCALAPPDATA%\NILCE\Logs' ($logs.Count -ge 1) ''
  if ($logs.Count -ge 1) {
    $errs = @(Select-String -Path $logs[0].FullName -Pattern '\[ERROR\]' -SimpleMatch:$false)
    Check 'No ERROR entries in application log' ($errs.Count -eq 0) "errors=$($errs.Count)"
    foreach ($e in ($errs | Select-Object -First 5)) { Write-Host ("APPLOG: " + $e.Line) }
    if ($errs.Count -gt 0) { Get-Content $logs[0].FullName -Tail 40 | ForEach-Object { Write-Host ("APPLOG-TAIL: " + $_) } }
    Copy-Item $logs[0].FullName (Join-Path $ReportDir 'app.log') -ErrorAction SilentlyContinue
  }

  # ---- upgrade / repair (install over existing) preserving user data ----
  $marker = Join-Path $userData 'upgrade-marker.txt'
  'keep me' | Out-File $marker
  $code2 = Install 'install-upgrade.log' 'desktopicon'
  Check 'Upgrade/repair install over existing exit code is 0' ($code2 -eq 0) "exit=$code2"
  Check 'User data preserved across upgrade' (Test-Path $marker) $marker
  Check 'Still a single Installed Apps entry after upgrade' (@(Get-ChildItem 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall' | Where-Object { (Get-ItemProperty $_.PSPath).DisplayName -like 'NILCE Professional*' }).Count -eq 1) ''

  # ---- uninstall ----
  $unins = Join-Path $installDir 'unins000.exe'
  Check 'Uninstaller exists' (Test-Path $unins) $unins
  if (Test-Path $unins) {
    $up = Start-Process -FilePath $unins -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=`"$(Join-Path $ReportDir 'uninstall.log')`"" -Wait -PassThru
    Check 'Uninstall exit code is 0' ($up.ExitCode -eq 0) "exit=$($up.ExitCode)"
    if ($up.ExitCode -ne 0) { Write-Host '----- uninstall.log -----'; Get-Content (Join-Path $ReportDir 'uninstall.log') -ErrorAction SilentlyContinue | Select-Object -Last 60 | ForEach-Object { Write-Host $_ }; Write-Host '----- end -----' }
    Start-Sleep -Seconds 2
    Check 'Program files removed' (-not (Test-Path $exe)) ''
    Check 'Installed Apps entry removed' (-not (Test-Path $uninstKey)) ''
    Check 'Start menu shortcut removed' (-not (Test-Path $startMenu)) ''
    Check 'Desktop shortcut removed' (-not (Test-Path $desktop)) ''
    Check 'User data kept after uninstall (by design)' (Test-Path $marker) ''
  }
}
catch {
  Check 'Test script ran without unexpected error' $false $_.Exception.Message
}
finally {
  Remove-Item (Join-Path $userData 'upgrade-marker.txt') -ErrorAction SilentlyContinue
  $results | ConvertTo-Json -Depth 3 | Out-File (Join-Path $ReportDir 'install-test-results.json') -Encoding utf8
  $md = @('# NILCE installer test report', '', "Run on: $(Get-Date -Format s) on $env:COMPUTERNAME ($((Get-CimInstance Win32_OperatingSystem).Caption))", '', '| Check | Result | Detail |', '|---|---|---|')
  foreach ($r in $results) { $md += "| $($r.Check) | $($r.Result) | $($r.Detail -replace '\|','/') |" }
  $md | Out-File (Join-Path $ReportDir 'install-test-report.md') -Encoding utf8
  if ($env:GITHUB_STEP_SUMMARY) { $md | Out-File $env:GITHUB_STEP_SUMMARY -Append -Encoding utf8 }
}
$failed = @($results | Where-Object Result -eq 'FAIL')
if ($failed.Count -gt 0) { Write-Error "$($failed.Count) install check(s) failed"; exit 1 }
Write-Host "All $($results.Count) install checks passed"
