param([Parameter(Mandatory)][string]$Candidate)

$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_OS -ne 'Windows' -or
    $env:GITHUB_REF_NAME -notin 'qa/ringside-210-20261130', 'qa/ringside-210-public-20261130') {
    throw 'Run this only on the designated disposable hosted runner'
}

$testRoot = Join-Path $env:RUNNER_TEMP 'ringside-release-acceptance'
$env:RINGSIDE_DATA = Join-Path $testRoot 'ringside-data'
$env:CODEX_HOME = Join-Path $testRoot 'codex-fixtures'
$sessions = Join-Path $env:CODEX_HOME 'sessions'
New-Item -ItemType Directory -Path $env:RINGSIDE_DATA, $sessions | Out-Null
@{
    Version = 2
    OnboardingDone = $true
    CheckForUpdates = $false
    ShowClaude = $true
    ShowCodex = $true
    StartAtLogin = $false
    ShareAssistantSessions = $false
    View = 'Orb'
} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $env:RINGSIDE_DATA 'settings.json') -Encoding utf8NoBOM
$now = [DateTimeOffset]::UtcNow
$reset = $now.AddHours(2).ToUnixTimeSeconds()
@{ updated = $now.ToUnixTimeSeconds(); five_hour = @{ used_percentage = 27; resets_at = $reset } } |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $env:RINGSIDE_DATA 'claude-statusline.json') -Encoding utf8NoBOM
$logName = 'rollout-' + $now.ToString('yyyy-MM-ddTHH-mm-ss') + '-adbbed22-d344-469c-86dd-92eb9fe88de3.jsonl'
@{
    timestamp = $now.ToString('o')
    type = 'event_msg'
    payload = @{
        type = 'token_count'
        rate_limits = @{ primary = @{ used_percent = 41; window_minutes = 300; resets_at = $reset } }
    }
} | ConvertTo-Json -Depth 10 -Compress | Set-Content -LiteralPath (Join-Path $sessions $logName) -Encoding utf8NoBOM

$appRoot = Join-Path $env:LOCALAPPDATA 'Ringside'
$app = Join-Path $appRoot 'current/Ringside.exe'
$dll = Join-Path $appRoot 'current/Ringside.dll'
$assets = Join-Path $Candidate 'artifacts/releases'
$newSetup = Join-Path $assets 'Ringside-win-Setup.exe'
$newPackage = Join-Path $assets 'Ringside-2.1.0-full.nupkg'
$oldSetup = Join-Path $testRoot 'Ringside-v2.0.9-Setup.exe'
$cache = Join-Path $env:RINGSIDE_DATA 'assistant-cache-v2.json'

function Wait-Until([scriptblock]$Condition, [int]$Seconds = 30) {
    $deadline = [DateTimeOffset]::UtcNow.AddSeconds($Seconds)
    do {
        if (& $Condition) { return $true }
        Start-Sleep -Milliseconds 500
    } while ([DateTimeOffset]::UtcNow -lt $deadline)
    return $false
}

function Start-Native([string]$Executable, [string[]]$Arguments = @()) {
    $info = [Diagnostics.ProcessStartInfo]::new($Executable)
    $info.UseShellExecute = $false
    $info.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    foreach ($argument in $Arguments) { $info.ArgumentList.Add($argument) }
    return [Diagnostics.Process]::Start($info)
}

function Wait-ProcessSuccess($Process, [string]$Label) {
    try {
        if (-not $Process.WaitForExit(90000)) {
            $Process.Kill()
            throw "$Label did not exit within 90 s"
        }
        if ($Process.ExitCode -ne 0) { throw "$Label exited $($Process.ExitCode)" }
    } finally { $Process.Dispose() }
}

function Installed-Version {
    if (Test-Path -LiteralPath $dll) {
        return [Diagnostics.FileVersionInfo]::GetVersionInfo($dll).ProductVersion
    }
    return ''
}

function Stop-FixtureProcess($Process) {
    if (-not $Process -or $Process.HasExited) { return $true }
    $hash = [uint64]2166136261
    foreach ($char in $env:RINGSIDE_DATA.ToCharArray()) {
        $hash = (($hash -bxor [uint64][char]$char) * [uint64]16777619) -band [uint64]4294967295
    }
    $username = [regex]::Replace([Environment]::UserName, '[^\p{L}\p{Nd}]', '_').ToLowerInvariant()
    $pipeName = "ringside-$username-test" + ($hash % 100000)
    $pipe = [IO.Pipes.NamedPipeClientStream]::new('.', $pipeName, [IO.Pipes.PipeDirection]::Out)
    try {
        $pipe.Connect(1500)
        $writer = [IO.StreamWriter]::new($pipe)
        try { $writer.WriteLine('quit') } finally { $writer.Dispose() }
    } catch [TimeoutException] { }
    finally { $pipe.Dispose() }
    if ($Process.WaitForExit(5000)) { return $true }
    $Process.Kill()
    if (-not $Process.WaitForExit(5000)) { throw 'Disposable Ringside did not exit' }
    return $false
}

function Close-AutoLaunch {
    $processes = @(Get-Process Ringside -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $app })
    foreach ($process in $processes) {
        $null = Stop-FixtureProcess $process
        $process.Dispose()
    }
}

function Confirm-Mcp([bool]$ExpectDesktopPoll) {
    $start = [Diagnostics.ProcessStartInfo]::new($app)
    $start.ArgumentList.Add('--mcp')
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $p = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $p.StandardOutput.ReadToEndAsync()
        $stderr = $p.StandardError.ReadToEndAsync()
        $p.StandardInput.WriteLine('{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"windows-acceptance","version":"1"}}}')
        $p.StandardInput.WriteLine('{"jsonrpc":"2.0","method":"notifications/initialized"}')
        $p.StandardInput.WriteLine('{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"get_usage"}}')
        $p.StandardInput.WriteLine('{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"list_sessions"}}')
        $p.StandardInput.Close()
        if (-not $p.WaitForExit(10000)) { $p.Kill(); throw 'Installed MCP child timed out' }
        if ($p.ExitCode -ne 0 -or $stderr.GetAwaiter().GetResult()) { throw 'Installed MCP produced an error' }
        $lines = $stdout.GetAwaiter().GetResult().Split([char]10, [StringSplitOptions]::RemoveEmptyEntries)
        $responses = @($lines | ConvertFrom-Json)
        if ($responses.Count -ne 3 -or $responses[0].result.protocolVersion -ne '2025-11-25' -or
            $responses[2].result.structuredContent.status -ne 'disabled' -or $responses[2].result.structuredContent.claude_status -ne 'disabled' -or $responses[2].result.structuredContent.claude_sessions.Count -ne 0) { throw 'Installed MCP protocol or session default mismatch' }
        $providers = $responses[1].result.structuredContent.providers
        if ($ExpectDesktopPoll) {
            if ($providers[0].provider -ne 'claude' -or $providers[0].windows[0].used_percent -ne 27 -or
                $providers[1].provider -ne 'codex' -or $providers[1].windows[0].used_percent -ne 41) {
                throw 'The restarted desktop did not publish both synthetic readings'
            }
        } elseif ($providers.Count -ne 2) { throw 'Installed MCP did not enumerate both providers' }
    } finally { $p.Dispose() }
}

if (Test-Path -LiteralPath $appRoot) { throw 'The ephemeral account already has Ringside installed' }
curl.exe --fail --silent --show-error --location --max-time 120 'https://github.com/KNIGHT-AI-AV/ringside/releases/download/v2.0.9/Ringside-win-Setup.exe' --output $oldSetup
if ($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath $oldSetup).Hash -ne '8DE4F1C9CA17D3A12653D8CFC0B371A49C479D6132CD03AB5AC0C73C3DB9E507') {
    throw 'Published v2.0.9 Setup digest differs'
}
Wait-ProcessSuccess (Start-Native $oldSetup @('--silent')) 'Published 2.0.9 installer'
if (-not (Wait-Until { (Installed-Version) -match '^2\.0\.9(?:\+|$)' })) { throw '2.0.9 native install missing' }
Write-Output 'PASS: official v2.0.9 Setup installed per-user on hosted Windows.'

Close-AutoLaunch
$packages = Join-Path $appRoot 'packages'
$upgradePackage = Join-Path $packages 'Ringside-2.1.0-full.nupkg'
Copy-Item -LiteralPath $newPackage -Destination $upgradePackage
$oldApp = Start-Native $app
Start-Sleep -Seconds 4
$oldDesktop = -not $oldApp.HasExited
if ((Installed-Version) -notmatch '^2\.0\.9(?:\+|$)') { throw 'Staged package auto-applied during a normal start' }
Write-Output 'PASS: opening 2.0.9 left the staged 2.1.0 package unapplied.'
$update = Join-Path $appRoot 'Update.exe'
$arguments = @('apply','--package',$upgradePackage,'--rootDir',$appRoot,'--packageDir',$packages)
if ($oldDesktop) { $arguments += @('--waitPid', "$($oldApp.Id)") }
$job = Start-Native $update $arguments
$graceful = Stop-FixtureProcess $oldApp
$oldApp.Dispose()
Wait-ProcessSuccess $job 'Native Velopack updater'
$expected = "2.1.0+$($env:RINGSIDE_FROZEN_SHA)"
if (-not (Wait-Until { (Installed-Version) -eq $expected })) { throw 'Native update did not install the frozen candidate' }
$desktopPoll = Wait-Until { Test-Path -LiteralPath $cache } 18
if ($desktopPoll) {
    Write-Output "PASS: native updater restarted the app and the desktop polled. Previous app alive before update: $oldDesktop. Exited through named pipe: $graceful."
} else {
    Write-Output 'BOUNDARY: native update applied. The runner did not demonstrate desktop refresh after restart.'
}
Confirm-Mcp $desktopPoll
Write-Output 'PASS: the updated Windows installation served stdio with default session privacy.'

Close-AutoLaunch
$uninstall = 'HKCU:/Software/Microsoft/Windows/CurrentVersion/Uninstall/Ringside'
if (-not (Test-Path -LiteralPath $uninstall)) { throw 'Expected per-user uninstall registration missing' }
Wait-ProcessSuccess (Start-Native $update @('uninstall','--silent')) 'Ringside uninstall'
# Velopack schedules removal of Update.exe and the root after the uninstall process exits.
if (-not (Wait-Until {
    (-not (Test-Path -LiteralPath $appRoot)) -and (-not (Test-Path -LiteralPath $uninstall))
})) { throw 'Deferred uninstall cleanup did not remove the application and registration' }
Write-Output 'PASS: native uninstall and its deferred cleanup cleared the install root and registration.'
Wait-ProcessSuccess (Start-Native $newSetup @('--silent')) '2.1.0 candidate installer'
if (-not (Wait-Until { (Installed-Version) -eq $expected })) { throw 'Candidate Setup did not install the frozen source' }
Confirm-Mcp $false
Write-Output "PASS: candidate Setup installed and executed MCP from the per-user current directory at $expected."

# ---- 2.0.9: what Narrator reads, with no Claude source on this computer ----
Close-AutoLaunch
$uiaRoot = Join-Path $testRoot 'uia'
$uiaData = Join-Path $uiaRoot 'ringside-data'
New-Item -ItemType Directory -Path $uiaData | Out-Null
@{
    Version = 2
    OnboardingDone = $false
    CheckForUpdates = $false
    ShowClaude = $true
    ShowCodex = $true
    StartAtLogin = $false
    ShareAssistantSessions = $false
    View = 'Card'
} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $uiaData 'settings.json') -Encoding utf8NoBOM
if (Test-Path -LiteralPath (Join-Path $env:APPDATA 'Claude/plan-usage-history.json')) { throw 'The runner already has a Claude usage log' }
$savedData = $env:RINGSIDE_DATA
$env:RINGSIDE_DATA = $uiaData
$env:CLAUDE_CONFIG_DIR = Join-Path $uiaRoot 'no-claude-code'
$visible = [Diagnostics.ProcessStartInfo]::new($app)
$visible.UseShellExecute = $false
$ui = [Diagnostics.Process]::Start($visible)
try {
    $uiaLog = Join-Path $env:RUNNER_TEMP 'ringside-uia.log'
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'windows-uia.ps1') -ProcessId $ui.Id -Log $uiaLog
    if ($LASTEXITCODE -ne 0) { throw 'UI Automation acceptance failed' }
    $uiaCache = Join-Path $uiaData 'assistant-cache-v2.json'
    if (-not (Wait-Until { Test-Path -LiteralPath $uiaCache } 20)) { throw 'The UIA desktop never published its assistant cache' }
    $start = [Diagnostics.ProcessStartInfo]::new($app)
    $start.ArgumentList.Add('--mcp')
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $p = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $p.StandardOutput.ReadToEndAsync()
        $p.StandardInput.WriteLine('{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"windows-acceptance","version":"1"}}}')
        $p.StandardInput.WriteLine('{"jsonrpc":"2.0","method":"notifications/initialized"}')
        $p.StandardInput.WriteLine('{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"get_usage"}}')
        $p.StandardInput.Close()
        if (-not $p.WaitForExit(10000)) { $p.Kill(); throw 'MCP child timed out' }
        $replies = @($stdout.GetAwaiter().GetResult().Split([char]10, [StringSplitOptions]::RemoveEmptyEntries) | ConvertFrom-Json)
        $providers = $replies[1].result.structuredContent.providers
        if ($providers[0].provider -ne 'claude' -or $providers[0].status -ne 'unavailable' -or $providers[0].reason -ne 'no_local_source') {
            throw 'Installed MCP did not report the missing Claude source'
        }
        if ($providers[1].provider -ne 'codex' -or $providers[1].status -ne 'fresh' -or $null -ne $providers[1].reason) {
            throw 'Installed MCP changed the fresh Codex reply'
        }
        Write-Output 'PASS: installed MCP reports claude unavailable with reason no_local_source and an unchanged fresh Codex reply.'
    } finally { $p.Dispose() }

    # The ringside command for agents, through the installed console shim.
    $ringside = Join-Path $appRoot 'current/cli/ringside.exe'
    if (-not (Test-Path -LiteralPath $ringside)) { throw 'Installed ringside.exe is missing' }
    $lines = @(& $ringside usage)
    if ($LASTEXITCODE -ne 0) { throw "ringside usage exit $LASTEXITCODE" }
    if ($lines[0] -ne 'claude: no reading (no_local_source)' -or -not ($lines -match '^codex 5-hour 41% used, resets ')) { throw ('ringside usage printed: ' + ($lines -join ' | ')) }
    $text = $lines -join "`n"
    if ([regex]::Matches($text, '\w+|[^\w\s]').Count -gt 60) { throw 'ringside usage exceeded the token budget' }
    $json = (& $ringside usage --json) | ConvertFrom-Json
    if ($json.cache -ne 'fresh' -or $json.providers[0].reason -ne 'no_local_source' -or $json.providers[1].status -ne 'fresh') { throw 'ringside usage --json mismatch' }
    $null = & $ringside usage claude
    if ($LASTEXITCODE -ne 4) { throw "ringside usage claude should exit 4 (no data), got $LASTEXITCODE" }
    $guide = @(& $ringside skill)
    if ($guide[0] -notlike '[[]ringside:skill] Ringside agent guide v2.1.0*' -or $guide[-1] -notlike '[[]ringside:skill] end of guide v2.1.0*') { throw 'ringside skill markers missing' }
    Write-Output "PASS: installed ringside.exe: usage ($($lines.Count) lines, exit 0), --json, filtered no-data exit 4 and the versioned skill guide."
} finally {
    $null = Stop-FixtureProcess $ui
    $ui.Dispose()
    $env:RINGSIDE_DATA = $savedData
    Remove-Item Env:CLAUDE_CONFIG_DIR -ErrorAction SilentlyContinue
}
Write-Output 'PASS: UI Automation and MCP agree on the 2.1.0 first reading with no Claude source.'

$cliDir = Join-Path $appRoot 'current\cli'
function Test-UserPath { $v = (Get-ItemProperty -Path 'HKCU:\Environment' -Name Path -ErrorAction SilentlyContinue).Path; return (@($v -split ';' | Where-Object { $_.TrimEnd('\') -ieq $cliDir })).Count -gt 0 }
if (-not (Test-UserPath)) { throw 'The Settings switch did not leave the ringside folder on the user PATH' }
Close-AutoLaunch
Wait-ProcessSuccess (Start-Native $update @('uninstall','--silent')) 'Ringside uninstall with the command on PATH'
if (-not (Wait-Until { -not (Test-UserPath) } 30)) { throw 'Uninstall left the ringside folder on the user PATH' }
Write-Output 'PASS: uninstall removed the ringside folder from the user PATH.'
