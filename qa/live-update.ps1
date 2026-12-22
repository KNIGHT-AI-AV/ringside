# Installs an older public Ringside, waits for its own update offer, presses Update like a user, and checks the result.
param([Parameter(Mandatory)][string]$From, [Parameter(Mandatory)][string]$To)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -cne 'true' -or $env:RUNNER_ENVIRONMENT -cne 'github-hosted') { throw 'Hosted runner only.' }
$setup = "$env:RUNNER_TEMP\setup.exe"
curl.exe -fsSL -o $setup "https://github.com/KNIGHT-AI-AV/ringside/releases/download/v$From/Ringside-win-Setup.exe"; if ($LASTEXITCODE) { throw 'download' }
$d = "$env:RUNNER_TEMP\live"; New-Item -ItemType Directory "$d\codex\sessions", "$d\claude" | Out-Null
$env:RINGSIDE_DATA = $d; $env:CODEX_HOME = "$d\codex"; $env:CLAUDE_CONFIG_DIR = "$d\claude"
@{ Version = 2; OnboardingDone = $true; CheckForUpdates = $true; StartAtLogin = $false; ShareAssistantSessions = $false; ShowClaude = $true; ShowCodex = $true; View = 'Pill' } | ConvertTo-Json | Set-Content "$d\settings.json"
$root = "$env:LOCALAPPDATA\Ringside"; $cli = "$root\current\cli\ringside.exe"; $app = "$root\current\Ringside.exe"
Start-Process $setup '--silent' -Wait
for ($i = 0; $i -lt 40 -and -not (Test-Path $cli); $i++) { Start-Sleep 1 }
Get-Process Ringside -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2
$v = (& $cli --version | Out-String).Trim(); Write-Output "installed: $v"; if ($v -cne "ringside $From") { throw 'wrong start version' }
Start-Process $app
@'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$E = [System.Windows.Automation.AutomationElement]; $S = [System.Windows.Automation.TreeScope]; $end = (Get-Date).AddMinutes(6)
$btn = New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($E::NameProperty, 'Update')), (New-Object System.Windows.Automation.PropertyCondition($E::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
while ((Get-Date) -lt $end) {
  foreach ($p in Get-Process Ringside -ErrorAction SilentlyContinue) {
    $w = $E::RootElement.FindAll($S::Children, (New-Object System.Windows.Automation.PropertyCondition($E::ProcessIdProperty, $p.Id)))
    foreach ($x in $w) { $b = $x.FindFirst($S::Descendants, $btn); if ($b) { $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); 'PASS update offer appeared and Update was pressed'; exit 0 } }
  }
  Start-Sleep 1
}
'no update offer'; exit 1
'@ | Set-Content "$env:RUNNER_TEMP\press.ps1"
powershell.exe -NoProfile -File "$env:RUNNER_TEMP\press.ps1"; $r = $LASTEXITCODE
if ($r) { Get-ChildItem $d -Filter *.log -Recurse | ForEach-Object { Get-Content $_.FullName -Tail 20 }; throw 'no offer' }
for ($i = 0; $i -lt 120; $i++) { Start-Sleep 2; try { $v = (& $cli --version 2>$null | Out-String).Trim() } catch { $v = '' }; if ($v -ceq "ringside $To") { break } }
if ($v -cne "ringside $To") { throw "still $v" }
for ($i = 0; $i -lt 30 -and -not (Get-Process Ringside -ErrorAction SilentlyContinue); $i++) { Start-Sleep 1 }
if (-not (Get-Process Ringside -ErrorAction SilentlyContinue)) { throw 'app did not come back after the update' }
$s = Get-Content "$d\settings.json" -Raw | ConvertFrom-Json; if ($s.View -cne 'Pill' -or -not $s.OnboardingDone) { throw 'settings lost' }
Write-Output "PASS live update $From -> $To, app restarted, settings kept"
