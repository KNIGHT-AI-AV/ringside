# Installs a test build (2.9.2's code, numbered 2.8.0) and follows its notice through to the public release.
param([Parameter(Mandatory)][string]$Setup, [Parameter(Mandatory)][string]$To)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -cne 'true' -or $env:RUNNER_ENVIRONMENT -cne 'github-hosted') { throw 'Hosted runner only.' }
$shots = "$env:RUNNER_TEMP\shots"; New-Item -ItemType Directory -Force $shots | Out-Null
$d = "$env:RUNNER_TEMP\live"; New-Item -ItemType Directory "$d\codex\sessions", "$d\claude" | Out-Null
$env:RINGSIDE_DATA = $d; $env:CODEX_HOME = "$d\codex"; $env:CLAUDE_CONFIG_DIR = "$d\claude"
@{ Version = 2; OnboardingDone = $true; CheckForUpdates = $true; StartAtLogin = $false; ShareAssistantSessions = $false; ShowClaude = $true; ShowCodex = $true; View = 'Pill' } | ConvertTo-Json | Set-Content "$d\settings.json"
$root = "$env:LOCALAPPDATA\Ringside"; $cli = "$root\current\cli\ringside.exe"; $app = "$root\current\Ringside.exe"
Start-Process $Setup '--silent' -Wait
for ($i = 0; $i -lt 40 -and -not (Test-Path $cli); $i++) { Start-Sleep 1 }
Get-Process Ringside -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2
$v = (& $cli --version | Out-String).Trim(); Write-Output "installed: $v"; if ($v -cne 'ringside 2.8.0') { throw 'wrong start version' }
if (-not (Test-Path "$root\current\licenses\THIRD-PARTY-NOTICES.txt")) { throw 'notices are missing' }
# A borderless window over the whole screen, like a game.
@'
Add-Type -AssemblyName System.Windows.Forms
$f = New-Object Windows.Forms.Form; $f.FormBorderStyle = 'None'; $f.WindowState = 'Maximized'; $f.TopMost = $true; $f.BackColor = 'Black'
$f.Add_Shown({ $f.Activate() }); $t = New-Object Windows.Forms.Timer; $t.Interval = 2000; $t.Add_Tick({ $f.Activate() }); $t.Start(); [Windows.Forms.Application]::Run($f)
'@ | Set-Content "$env:RUNNER_TEMP\full.ps1"
@'
param([string]$Mode, [string]$Shots)
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
$E = [System.Windows.Automation.AutomationElement]; $S = [System.Windows.Automation.TreeScope]
function Shot($n) { try { $b = [Windows.Forms.SystemInformation]::VirtualScreen; $i = New-Object Drawing.Bitmap $b.Width, $b.Height; $g = [Drawing.Graphics]::FromImage($i); $g.CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size); $i.Save("$Shots\$n.png") } catch { } }
function All { foreach ($p in Get-Process Ringside -ErrorAction SilentlyContinue) { foreach ($w in $E::RootElement.FindAll($S::Children, (New-Object System.Windows.Automation.PropertyCondition($E::ProcessIdProperty, $p.Id)))) { foreach ($x in $w.FindAll($S::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) { $x } } } }
$end = (Get-Date).AddMinutes(4); $said = @(); $pressed = $false
while ((Get-Date) -lt $end) {
  try {
    if (-not $pressed) {
      $b = All | Where-Object { $_.Current.Name -ceq 'Update' -and $_.Current.ControlType.ProgrammaticName -eq 'ControlType.Button' } | Select-Object -First 1
      if ($b) { Shot 'notice'; 'PASS notice: ' + ((All | ForEach-Object { $_.Current.Name } | Where-Object { $_ -match 'Ringside|Update|Later' } | Select-Object -Unique) -join ' | '); $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); $pressed = $true }
      else { Start-Sleep 1 }
    } else {
      $n = All | ForEach-Object { $_.Current.Name } | Where-Object { $_ -match '% downloaded|Starting the download|Restarting Ringside|not updated' } | Select-Object -Unique
      foreach ($x in $n) { if ($said -notcontains $x) { $said += $x; if ($said.Count -in 2, 4) { Shot "progress-$($said.Count)" } } }
      if (-not (Get-Process Ringside -ErrorAction SilentlyContinue) -or $said -match 'Restarting|not updated') { break }
      Start-Sleep -Milliseconds 100
    }
  } catch { Start-Sleep -Milliseconds 100 }
}
'card said: ' + ($said -join ' > ')
if (-not $pressed) { exit 1 }
'@ | Set-Content "$env:RUNNER_TEMP\press.ps1"
$full = Start-Process powershell.exe "-NoProfile -File `"$env:RUNNER_TEMP\full.ps1`"" -PassThru; Start-Sleep 4
Start-Process $app; Start-Sleep 125
$s = Get-Content "$d\settings.json" -Raw | ConvertFrom-Json
if ($s.NextUpdateNotice) { throw 'The notice did not wait for the full-screen window.' }
$log = Get-ChildItem $d -Filter *.log -Recurse | ForEach-Object { Get-Content $_.FullName -Tail 10 }; Write-Output "log: $($log -join ' / ')"
Write-Output 'PASS no notice while a full-screen window is in front'
Stop-Process $full.Id -Force
powershell.exe -NoProfile -File "$env:RUNNER_TEMP\press.ps1" -Shots $shots; if ($LASTEXITCODE) { throw 'no notice after the full-screen window closed' }
for ($i = 0; $i -lt 90; $i++) { Start-Sleep 2; try { $v = (& $cli --version 2>$null | Out-String).Trim() } catch { $v = '' }; if ($v -ceq "ringside $To") { break } }
if ($v -cne "ringside $To") { throw "still $v" }
for ($i = 0; $i -lt 30 -and -not (Get-Process Ringside -ErrorAction SilentlyContinue); $i++) { Start-Sleep 1 }
if (-not (Get-Process Ringside -ErrorAction SilentlyContinue)) { throw 'app did not come back after the update' }
$s = Get-Content "$d\settings.json" -Raw | ConvertFrom-Json; if ($s.View -cne 'Pill' -or -not $s.OnboardingDone) { throw 'settings lost' }
Write-Output "PASS live update 2.8.0 -> $To, app restarted, settings kept"
