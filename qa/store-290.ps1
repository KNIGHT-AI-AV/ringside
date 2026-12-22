param([Parameter(Mandatory)][string]$Msix)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -cne 'true' -or $env:RUNNER_ENVIRONMENT -cne 'github-hosted') { throw 'Run only on a disposable hosted runner.' }
$shots = Join-Path $env:RUNNER_TEMP 'shots'; New-Item -ItemType Directory -Force $shots | Out-Null
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes, System.IO.Compression.FileSystem
function Shot([string]$name) {
    try { $b = [Windows.Forms.SystemInformation]::VirtualScreen; $i = New-Object Drawing.Bitmap $b.Width, $b.Height
        $g = [Drawing.Graphics]::FromImage($i); $g.CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size); $i.Save((Join-Path $shots "$name.png")); $g.Dispose(); $i.Dispose() }
    catch { Write-Output "No screenshot for ${name}: $($_.Exception.Message)" }
}
function Until([scriptblock]$test, [int]$seconds = 60) { $end = (Get-Date).AddSeconds($seconds); do { $r = & $test; if ($r) { return $r }; Start-Sleep -Milliseconds 500 } while ((Get-Date) -lt $end); return $null }
function Names([int]$id) {
    $e = [Windows.Automation.AutomationElement]; $out = @()
    $c = New-Object Windows.Automation.PropertyCondition($e::ProcessIdProperty, $id)
    foreach ($w in $e::RootElement.FindAll([Windows.Automation.TreeScope]::Children, $c)) {
        $out += $w.Current.Name
        foreach ($d in $w.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition)) { $out += $d.Current.Name } }
    return @($out | Where-Object { $_ })
}
function Alias([string]$name, [string[]]$arguments) {
    $exe = Join-Path $env:LOCALAPPDATA "Microsoft\WindowsApps\$name"
    $p = New-Object Diagnostics.ProcessStartInfo; $p.FileName = $exe; $p.Arguments = $arguments -join ' '; $p.UseShellExecute = $false; $p.RedirectStandardOutput = $true; $p.RedirectStandardError = $true; $p.CreateNoWindow = $true
    $x = [Diagnostics.Process]::Start($p); $o = $x.StandardOutput.ReadToEndAsync(); $r = $x.StandardError.ReadToEndAsync()
    if (-not $x.WaitForExit(60000)) { $x.Kill(); throw "$name timed out" }
    return [pscustomobject]@{ Code = $x.ExitCode; Out = $o.Result.Trim(); Err = $r.Result.Trim() }
}
# Disposable profile, so sample Codex data goes in the default place the Store app reads.
$sessions = Join-Path $env:USERPROFILE '.codex\sessions'; New-Item -ItemType Directory -Force $sessions | Out-Null
$now = [DateTimeOffset]::UtcNow
$line = @{ timestamp = $now.ToString('o'); type = 'event_msg'; payload = @{ type = 'token_count'; rate_limits = @{ primary = @{ used_percent = 41; window_minutes = 300; resets_at = $now.AddHours(1).ToUnixTimeSeconds() } } } } | ConvertTo-Json -Depth 8 -Compress
[IO.File]::WriteAllText((Join-Path $sessions 'rollout-fixture.jsonl'), $line + "`n")

$key = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock'; New-Item -Path $key -Force | Out-Null
Set-ItemProperty -Path $key -Name AllowDevelopmentWithoutDevLicense -Value 1 -Type DWord
$layout = Join-Path $env:RUNNER_TEMP 'layout'; [IO.Compression.ZipFile]::ExtractToDirectory($Msix, $layout)
Remove-Item (Join-Path $layout 'AppxBlockMap.xml'), (Join-Path $layout 'AppxSignature.p7x'), (Join-Path $layout '[Content_Types].xml') -ErrorAction SilentlyContinue
Remove-Item -LiteralPath (Join-Path $layout '[Content_Types].xml') -ErrorAction SilentlyContinue
Add-AppxPackage -Register (Join-Path $layout 'AppxManifest.xml')
$pkg = Get-AppxPackage KnightAIAV.RingsideAIUsageMonitor
if (-not $pkg -or $pkg.Version -ne '2.9.0.0') { throw 'Package is not registered.' }
Write-Output "PASS registered $($pkg.PackageFullName)"
try {
    # A fresh hosted profile can sit on the Windows privacy page, which hides the desktop from screenshots.
    Get-Process WWAHost, UserOOBEBroker, CloudExperienceHostBroker -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Process explorer.exe "shell:AppsFolder\$($pkg.PackageFamilyName)!App"
    $app = Until { Get-Process Ringside -ErrorAction SilentlyContinue | Select-Object -First 1 } 90
    if (-not $app) { throw 'The Store app did not start.' }
    $welcome = Until { $n = Names $app.Id; if ($n.Count -gt 3) { ,$n } } 60
    Shot 'first-launch'
    Write-Output ('First launch shows: ' + (($welcome | Select-Object -Unique | Select-Object -First 30) -join ' | '))
    if (-not $welcome) { throw 'No accessible first window.' }
    Start-Sleep 10
    if ($app.HasExited) { throw 'The Store app closed by itself.' }
    Write-Output 'PASS first launch stays open'
    # Readings start only after the welcome cards are finished or skipped, so skip them the way a person would.
    $e = [Windows.Automation.AutomationElement]
    $mine = New-Object Windows.Automation.PropertyCondition($e::ProcessIdProperty, $app.Id)
    $button = New-Object Windows.Automation.PropertyCondition($e::ControlTypeProperty, [Windows.Automation.ControlType]::Button)
    $buttons = @(foreach ($w in $e::RootElement.FindAll([Windows.Automation.TreeScope]::Children, $mine)) { if ($w.Current.Name -eq 'Welcome to Ringside') { $w.FindAll([Windows.Automation.TreeScope]::Descendants, $button) } })
    Write-Output ('Welcome buttons: ' + (($buttons | ForEach-Object { $_.Current.Name }) -join ' | '))
    $skip = $buttons | Where-Object { $_.Current.Name -match '^(Skip|Close)' } | Sort-Object { $_.Current.Name -notmatch '^Skip' } | Select-Object -First 1
    if (-not $skip) { throw 'No Skip or Close button on the welcome cards.' }
    $skip.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    $meter = Until { $n = Names $app.Id; if ($n -ccontains 'Codex' -and $n -ccontains '41%') { ,$n } } 60
    Shot 'meter'
    Write-Output ('After skipping: ' + ((Names $app.Id | Select-Object -Unique | Select-Object -First 20) -join ' | '))
    if (-not $meter) { throw 'The meter did not show the sample reading.' }
    Write-Output 'PASS meter shows Codex 41%'
    $v = Alias 'ringside.exe' @('--version'); Write-Output "ringside --version: [$($v.Code)] $($v.Out) $($v.Err)"
    if ($v.Code -ne 0 -or $v.Out -cne 'ringside 2.9.0') { throw 'Terminal command reports the wrong version.' }
    $u = Until { $r = Alias 'ringside.exe' @('usage', '--json'); if ($r.Out -match '41') { $r } } 60
    if (-not $u) { $u = Alias 'ringside.exe' @('usage', '--json'); Write-Output "usage: [$($u.Code)] $($u.Out) $($u.Err)"; $h = Alias 'ringside.exe' @('--help'); Write-Output $h.Out; throw 'Terminal command did not return the sample reading.' }
    Write-Output "PASS terminal reading [$($u.Code)] $($u.Out.Substring(0, [Math]::Min(400, $u.Out.Length)))"
    Shot 'after-reading'
    # Two ways back in: after a clean close of the process, and a second launch while it is already open.
    $old = @(Get-Process Ringside -ErrorAction SilentlyContinue); $oldIds = @($old | ForEach-Object Id)
    $old | Stop-Process -Force; foreach ($p in $old) { $null = $p.WaitForExit(15000) }
    if (-not (Until { -not (Get-Process Ringside -ErrorAction SilentlyContinue) } 15)) { throw 'The old process is still running.' }
    Write-Output "Stopped: $($oldIds -join ', ')"
    Start-Process explorer.exe "shell:AppsFolder\$($pkg.PackageFamilyName)!App"
    $again = Until { Get-Process Ringside -ErrorAction SilentlyContinue | Where-Object { $_.Id -notin $oldIds } | Select-Object -First 1 } 60
    if (-not $again) { throw 'The Store app did not reopen.' }
    $null = $again.Handle; Write-Output "Reopened: $($again.Id)"
    Start-Sleep 12
    Write-Output ('Running now: ' + ((Get-Process Ringside* -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Name) $($_.Id)" }) -join ', '))
    if ($again.HasExited) {
        Write-Output "Exit code $($again.ExitCode)"
        Get-ChildItem $env:APPDATA, (Join-Path $env:LOCALAPPDATA "Packages\$($pkg.PackageFamilyName)") -Recurse -Filter '*.log' -ErrorAction SilentlyContinue | Where-Object FullName -Match 'Ringside' | ForEach-Object { Write-Output $_.FullName; Get-Content $_.FullName -Tail 30 }
        Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = (Get-Date).AddMinutes(-3); Level = 1, 2 } -ErrorAction SilentlyContinue | Select-Object -First 5 | ForEach-Object { Write-Output ($_.ProviderName + ': ' + $_.Message) }
        throw 'The reopened Store app closed.' }
    if (-not (Until { $n = Names $again.Id; ($n -ccontains 'Codex' -and $n -ccontains '41%') } 40)) { throw 'The reopened app did not show the reading.' }
    Shot 'reopened'; Write-Output 'PASS reopened with the reading and no welcome cards'
    Start-Process explorer.exe "shell:AppsFolder\$($pkg.PackageFamilyName)!App"; Start-Sleep 12
    $count = @(Get-Process Ringside -ErrorAction SilentlyContinue).Count
    if ($again.HasExited -or $count -ne 1) { throw "A second launch left $count copies running." }
    Write-Output 'PASS second launch keeps one copy running'
} finally {
    Shot 'final'
    Get-Process Ringside* -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep 2; Get-AppxPackage KnightAIAV.RingsideAIUsageMonitor | Remove-AppxPackage
}
if (Get-AppxPackage KnightAIAV.RingsideAIUsageMonitor) { throw 'Package was not removed.' }
Write-Output 'PASS removed'
