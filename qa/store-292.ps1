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
if (-not $pkg -or $pkg.Version -ne '2.9.2.0') { throw 'Package is not registered.' }
Write-Output "PASS registered $($pkg.PackageFullName)"
$physical = Join-Path $env:LOCALAPPDATA "Packages\$($pkg.PackageFamilyName)\LocalCache\Roaming\Ringside"
$claude = Join-Path $env:USERPROFILE '.claude\settings.json'
$aliasPath = (Join-Path $env:LOCALAPPDATA 'Microsoft\WindowsApps\ringside-statusline-store.exe').Replace('\', '/')
New-Item -ItemType Directory -Force $physical, (Split-Path $claude) | Out-Null
$utf8 = New-Object Text.UTF8Encoding $false
$mine = @{ type = 'command'; command = "printf '%s' 'my own line'" }
[IO.File]::WriteAllText((Join-Path $physical 'statusline-previous.json'), ($mine | ConvertTo-Json), $utf8)
[IO.File]::WriteAllText($claude, (@{ statusLine = @{ type = 'command'; command = "'$aliasPath'" }; env = @{ CLAUDE_CODE_PLUGIN_DIRS = (Join-Path $env:APPDATA 'Ringside\claude-plugin') }; theme = 'dark' } | ConvertTo-Json -Depth 6), $utf8)
$bash = 'C:\Program Files\Git\bin\bash.exe'
$status = @{ rate_limits = @{ five_hour = @{ used_percentage = 23; resets_at = $now.AddHours(2).ToUnixTimeSeconds() } } } | ConvertTo-Json -Depth 6 -Compress
function StatusLine {
    $c = (Get-Content $claude -Raw | ConvertFrom-Json).statusLine.command
    $f = Join-Path $env:RUNNER_TEMP 'line.sh'; [IO.File]::WriteAllText($f, $c + "`n", $utf8)
    $o = $status | & $bash $f 2>&1; return ($o -join "`n")
}
try {
    # A fresh hosted profile can sit on the Windows privacy page, which hides the desktop from screenshots.
    Get-Process WWAHost, UserOOBEBroker, CloudExperienceHostBroker, StartMenuExperienceHost -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep 3; (New-Object -ComObject Shell.Application).MinimizeAll(); Start-Sleep 1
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
    if ($v.Code -ne 0 -or $v.Out -cne 'ringside 2.9.2') { throw 'Terminal command reports the wrong version.' }
    $u = Until { $r = Alias 'ringside.exe' @('usage', '--json'); if ($r.Out -match '41') { $r } } 60
    if (-not $u) { $u = Alias 'ringside.exe' @('usage', '--json'); Write-Output "usage: [$($u.Code)] $($u.Out) $($u.Err)"; $h = Alias 'ringside.exe' @('--help'); Write-Output $h.Out; throw 'Terminal command did not return the sample reading.' }
    Write-Output "PASS terminal reading [$($u.Code)] $($u.Out.Substring(0, [Math]::Min(400, $u.Out.Length)))"
    Shot 'after-reading'
    # The link 2.9.1 left is repaired: a folder Claude Code can see, and a status line that survives an uninstall.
    $fixed = Get-Content $claude -Raw | ConvertFrom-Json
    Write-Output "status line: $($fixed.statusLine.command)"; Write-Output "plugin folder: $($fixed.env.CLAUDE_CODE_PLUGIN_DIRS)"
    if ($fixed.env.CLAUDE_CODE_PLUGIN_DIRS -ne (Join-Path $physical 'claude-plugin') -or $fixed.theme -ne 'dark') { throw 'The plugin folder was not repaired.' }
    $hook = Join-Path $physical 'claude-plugin\hooks\register.js'
    if (-not (Test-Path $hook) -or (Get-Content $hook -Raw) -match 'storeFeed = null') { throw 'The plugin does not know the Store folder.' }
    $line = StatusLine; Write-Output "status line prints: [$line]"
    if ($line -cne 'my own line') { throw 'The earlier status line no longer runs through Ringside.' }
    Write-Output 'PASS status line still shows the earlier line'
    # The plugin itself, run the way Claude Code runs it, must reach the meter.
    $js = Join-Path $env:RUNNER_TEMP 'hook.mjs'
    [IO.File]::WriteAllText($js, @'
import fs from 'node:fs'; import { pathToFileURL } from 'node:url'
const src = process.env.RUNNER_TEMP + '/register.mjs'; fs.copyFileSync(process.argv[2], src)
const m = await import(pathToFileURL(src)); let run; m.register((_, f) => { run = f })
const wrote = []; const $ = { env: { get: async n => process.env[n] }, clock: { now: async () => Date.now() }, fs: { exists: async p => fs.existsSync(p), write: async (p, s) => { wrote.push(p); fs.writeFileSync(p, s) } } }
await run($, { rateLimits: [{ kind: 'five_hour', percentUsed: 67, resetsAt: new Date(Date.now() + 7200000).toISOString() }] }, async e => e)
console.log(wrote.join())
'@, $utf8)
    Write-Output "plugin wrote: $(& node $js $hook)"
    if (-not (Until { (Names $app.Id) -ccontains '67%' } 60)) { throw 'The plugin reading did not reach the meter.' }
    Shot 'plugin-reading'; Write-Output 'PASS the plugin reading reaches the Store edition (67%)'
    & npm.cmd install --silent --prefix (Join-Path $env:RUNNER_TEMP 'cc') '@anthropic-ai/claude-code' 2>&1 | Out-Null
    $cc = Join-Path $env:RUNNER_TEMP 'cc\node_modules\.bin\claude.cmd'
    if (Test-Path $cc) { Write-Output 'Claude Code plugin list while installed:'; & $cc plugin list 2>&1 | ForEach-Object { "  $_" } }
    # Settings, About
    Alias 'RingsideStore.exe' @('--controls') | Out-Null; Start-Sleep 3
    $all = { foreach ($w in $e::RootElement.FindAll([Windows.Automation.TreeScope]::Children, $mineProc)) { foreach ($x in $w.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition)) { $x } } }
    $mineProc = New-Object Windows.Automation.PropertyCondition($e::ProcessIdProperty, $app.Id)
    function Press([string]$name) {
        $x = Until { & $all | Where-Object { $_.Current.Name -ceq $name -and $_.Current.ControlType.ProgrammaticName -match 'Button|RadioButton|MenuItem' } | Select-Object -First 1 } 15
        if (-not $x) { throw "No $name control. Shown: $((Names $app.Id | Select-Object -Unique) -join ' | ')" }
        $p = $null; if ($x.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern, [ref]$p)) { $p.Invoke() } else { $x.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select() }
        Start-Sleep 2 }
    Press 'Settings'; Press 'About'; Shot 'about'
    Press 'Check for updates'; Start-Sleep 12; Shot 'about-checked'
    Write-Output ('About says: ' + ((Names $app.Id | Where-Object { $_ -match 'Store|up to date|update' } | Select-Object -Unique) -join ' | '))
    Press "What's new"; Shot 'whats-new'; if (-not ((Names $app.Id) -ccontains '2.9.2')) { throw "What's new does not list 2.9.2." }
    Press 'Back to About'; Press 'License and notices'; Shot 'licences'; if (-not ((Names $app.Id) -ccontains 'Velopack')) { throw 'The licences page is empty.' }
    Write-Output "PASS About, What's new and licences"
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
    # What Windows does when the Store replaces a running copy: does Ringside come back?
    Start-Sleep 60
    $next = Join-Path $env:RUNNER_TEMP 'layout-next'; Copy-Item $layout $next -Recurse
    $m = Join-Path $next 'AppxManifest.xml'; [IO.File]::WriteAllText($m, [IO.File]::ReadAllText($m).Replace('Version="2.9.2.0"', 'Version="2.9.3.0"'), $utf8)
    $before = @(Get-Process Ringside | ForEach-Object Id)
    Add-AppxPackage -Register $m -ForceTargetApplicationShutdown
    Write-Output "Now registered: $((Get-AppxPackage KnightAIAV.RingsideAIUsageMonitor).Version)"
    $back = Until { Get-Process Ringside -ErrorAction SilentlyContinue | Where-Object { $_.Id -notin $before } | Select-Object -First 1 } 45
    Write-Output $(if ($back) { 'INFO Ringside came back by itself after the package was replaced' } else { 'INFO Ringside did not come back by itself after the package was replaced' })
} finally {
    Shot 'final'
    Get-Process Ringside* -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep 2; Get-AppxPackage KnightAIAV.RingsideAIUsageMonitor | Remove-AppxPackage
}
if (Get-AppxPackage KnightAIAV.RingsideAIUsageMonitor) { throw 'Package was not removed.' }
Write-Output 'PASS removed'
# Uninstalled without "Remove Ringside's changes": nothing of Claude Code may break.
$line = StatusLine; Write-Output "status line after uninstall: [$line]"
if ($line -cne 'my own line') { throw 'The earlier status line did not come back.' }
if (Test-Path $physical) { throw 'The package folder is still there.' }
Write-Output 'PASS after uninstalling, the earlier status line runs by itself'
if (Test-Path $cc) { Write-Output 'Claude Code plugin list after uninstall:'; & $cc plugin list 2>&1 | ForEach-Object { "  $_" } }
exit 0
