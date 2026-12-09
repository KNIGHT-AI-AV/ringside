param(
    [Parameter(Mandatory)][string]$SetupPath,
    [Parameter(Mandatory)][string]$UpgradePath,
    [Parameter(Mandatory)][string]$RollbackPath
)

$ErrorActionPreference = 'Stop'
$expectedSha = '01544344a2b3dc58bd0148839e39649d6e52c96382bf887b05addee5571c5f39'
$expectedVersion = '2.2.2+b8ebc36c0315d574b111baf757cbc9083fd95dbf'
if ($env:GITHUB_ACTIONS -cne 'true' -or $env:RUNNER_ENVIRONMENT -cne 'github-hosted' -or
    $env:RUNNER_OS -cne 'Windows' -or $env:GITHUB_REPOSITORY -ine 'KNIGHT-AI-AV/ringside') {
    throw 'Run only in an ephemeral GitHub-hosted Windows job in the Ringside repository.'
}

$setup = (Resolve-Path -LiteralPath $SetupPath).Path
if ((Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expectedSha) {
    throw 'Setup differs from the pinned 2.2.2 candidate artifact.'
}
$installRoot = Join-Path $env:LOCALAPPDATA 'Ringside'
$current = Join-Path $installRoot 'current'
$app = Join-Path $current 'Ringside.exe'
$assembly = Join-Path $current 'Ringside.dll'
$cli = Join-Path $current 'cli/ringside.exe'
$update = Join-Path $installRoot 'Update.exe'
$startMenu = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::Programs)) 'Ringside.lnk'
$registration = 'HKCU:/Software/Microsoft/Windows/CurrentVersion/Uninstall/Ringside'
if ((Test-Path -LiteralPath $installRoot) -or (Test-Path -LiteralPath $registration) -or
    (Get-Process -Name Ringside -ErrorAction SilentlyContinue)) {
    throw 'The runner is not a clean Ringside installation profile.'
}

$scratch = Join-Path $env:RUNNER_TEMP ('ringside-clean-setup-' + [guid]::NewGuid().ToString('N'))
New-Item -Path $scratch -ItemType Directory | Out-Null
$env:RINGSIDE_DATA = $scratch
$env:CODEX_HOME = Join-Path $scratch 'codex'
$env:CLAUDE_CONFIG_DIR = Join-Path $scratch 'claude'
$sessionDir = Join-Path $env:CODEX_HOME 'sessions'
New-Item -ItemType Directory -Path $sessionDir,$env:CLAUDE_CONFIG_DIR | Out-Null
Set-Content -LiteralPath (Join-Path $scratch 'claude-statusline.json') -Value 'invalid synthetic Claude Code feed' -Encoding utf8NoBOM
$now = [DateTimeOffset]::UtcNow
@{
    timestamp = $now.ToString('o')
    type = 'event_msg'
    payload = @{ type = 'token_count'; rate_limits = @{ primary = @{
        used_percent = 41; window_minutes = 300; resets_at = $now.AddHours(1).ToUnixTimeSeconds()
    } } }
} | ConvertTo-Json -Depth 8 -Compress | Set-Content -LiteralPath (Join-Path $sessionDir 'rollout-fixture.jsonl') -Encoding utf8NoBOM
@{
    Version = 2
    OnboardingDone = $true
    CheckForUpdates = $false
    StartAtLogin = $false
    ShareAssistantSessions = $false
    ShowClaude = $true
    ShowCodex = $true
    View = 'Card'
} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $scratch 'settings.json') -Encoding utf8NoBOM

function Wait-Condition([scriptblock]$Condition, [int]$TimeoutSeconds = 25) {
    $deadline = [DateTimeOffset]::UtcNow.AddSeconds($TimeoutSeconds)
    do {
        if (& $Condition) { return $true }
        Start-Sleep -Milliseconds 300
    } while ([DateTimeOffset]::UtcNow -lt $deadline)
    return $false
}

function Start-ProbeProcess([string]$Executable, [string[]]$Arguments = @()) {
    $launch = [Diagnostics.ProcessStartInfo]::new($Executable)
    $launch.UseShellExecute = $false
    $launch.CreateNoWindow = $true
    foreach ($argument in $Arguments) { $launch.ArgumentList.Add($argument) }
    return [Diagnostics.Process]::Start($launch)
}

function Invoke-NativeInstaller([string]$Executable, [string[]]$Arguments) {
    $process = Start-ProbeProcess $Executable $Arguments
    try {
        if (-not $process.WaitForExit(90000)) {
            $process.Kill()
            throw 'The native installer command timed out.'
        }
        if ($process.ExitCode -ne 0) { throw "The native installer command exited $($process.ExitCode)." }
    } finally { $process.Dispose() }
}

function Stop-ExactDesktopProcesses {
    $processes = @(Get-Process -Name Ringside -ErrorAction SilentlyContinue | Where-Object Path -IEQ $app)
    foreach ($process in $processes) {
        try {
            if (-not $process.HasExited) {
                $null = $process.CloseMainWindow()
                if (-not $process.WaitForExit(2500)) {
                    $process.Kill()
                    if (-not $process.WaitForExit(5000)) { throw 'The isolated desktop process could not be stopped.' }
                }
            }
        } finally { $process.Dispose() }
    }
}

function Confirm-DesktopRun([string]$Label, [string]$View) {
    $settingsFile = Join-Path $scratch 'settings.json'
    $settings = Get-Content -LiteralPath $settingsFile -Raw | ConvertFrom-Json
    $settings.View = $View
    $settings | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $settingsFile -Encoding utf8NoBOM
    $probeStart = [DateTime]::UtcNow
    $process = Start-ProbeProcess $app
    try {
        $cache = Join-Path $env:RINGSIDE_DATA 'assistant-cache-v2.json'
        if (-not (Wait-Condition {
            if ($process.HasExited -or -not (Test-Path -LiteralPath $cache)) { return $false }
            return (Get-Item -LiteralPath $cache).LastWriteTimeUtc -ge $probeStart
        })) { throw "The installed desktop did not publish a fresh local cache for $Label." }
        $sample = Get-Content -LiteralPath $cache -Raw | ConvertFrom-Json
        if ($sample.claude.reason -cne 'claude_code_feed_unreadable' -or $sample.codex.windows[0].used_percent -ne 41) {
            throw "The exact installed $View app did not produce the expected synthetic provider states."
        }
        $uia = Join-Path $PSScriptRoot 'windows-221-compact-uia.ps1'
        powershell.exe -NoProfile -File $uia -ProcessId $process.Id -View $View
        if ($LASTEXITCODE) { throw "Native UI Automation failed in $View." }
    } finally { $process.Dispose() }
    Stop-ExactDesktopProcesses
}

try {
    Invoke-NativeInstaller $setup @('--silent')
    if (-not (Wait-Condition { (Test-Path -LiteralPath $assembly) -and (Test-Path -LiteralPath $registration) -and
                (Test-Path -LiteralPath $update) -and (Test-Path -LiteralPath $startMenu) })) {
        throw 'Setup did not create the application, updater, Start Menu shortcut and per-user uninstall registration.'
    }
    $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($assembly).ProductVersion
    if ($version -cne $expectedVersion) { throw 'Installed source version differs from the pinned candidate.' }
    if (-not (Test-Path -LiteralPath $cli)) { throw 'The packaged command-line executable was not installed.' }
    $reportedVersion = (& $cli --version | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or $reportedVersion -notmatch '^ringside 2\.2\.2$') {
        throw 'The installed command did not report Ringside 2.2.2.'
    }
    Stop-ExactDesktopProcesses
    Confirm-DesktopRun 'first launch' 'Pill'
    Confirm-DesktopRun 'restart' 'Orb'

    $settingsHash = (Get-FileHash -LiteralPath (Join-Path $scratch 'settings.json')).Hash
    $packages = Join-Path $installRoot 'packages'
    foreach ($operation in @(
        @{ Name = 'rollback'; Input = $RollbackPath; Filename = 'Ringside-2.2.0-full.nupkg'; Hash = '3ddace0853638cb40076fc0537702b9e4942f1594149b10e7bbdc14ed73eae74'; Version = '2.2.0+e58a1ef6157a935060ebcacf2e014f70888e604a' },
        @{ Name = 're-upgrade'; Input = $UpgradePath; Filename = 'Ringside-2.2.2-full.nupkg'; Hash = '294f240c15664de327c8d798958a84dc28e7973edebe65f5a288541a0e470dd3'; Version = $expectedVersion }
    )) {
        if ((Get-FileHash -LiteralPath $operation.Input).Hash -ine $operation.Hash) { throw "Exact $($operation.Name) asset differs" }
        $bundle = Join-Path $packages $operation.Filename
        Copy-Item -LiteralPath $operation.Input -Destination $bundle -Force
        Invoke-NativeInstaller $update @('--silent','apply','--norestart','--package',$bundle,'--rootDir',$installRoot,'--packageDir',$packages)
        $actual = [Diagnostics.FileVersionInfo]::GetVersionInfo($assembly).ProductVersion
        if ($actual -cne $operation.Version -or (Get-FileHash -LiteralPath (Join-Path $scratch 'settings.json')).Hash -ne $settingsHash) {
            throw "Native $($operation.Name) did not preserve the exact version and profile."
        }
        $registered = Get-ItemProperty -LiteralPath $registration
        if ($registered.DisplayVersion -ne ($operation.Version -split '\+', 2)[0] -or -not (Test-Path -LiteralPath $startMenu)) {
            throw "Native $($operation.Name) did not reconcile installed registration and shortcut."
        }
        Write-Output "PASS native $($operation.Name) to $actual; profile bytes and shell registration verified."
    }
} finally {
    Stop-ExactDesktopProcesses
    if (Test-Path -LiteralPath $update) {
        Invoke-NativeInstaller $update @('uninstall','--silent')
        if (-not (Wait-Condition { -not (Test-Path -LiteralPath $installRoot) -and -not (Test-Path -LiteralPath $registration) -and
                    -not (Test-Path -LiteralPath $startMenu) })) {
            throw 'Native uninstall did not clear the installation, registration and Start Menu shortcut.'
        }
    }
}

[pscustomobject]@{
    setupSha256 = $expectedSha
    installedVersion = $expectedVersion
    cleanSetupPassed = $true
    freshDesktopLaunchAndRestart = $true
    compactUiaPassed = $true
    installedRollbackAndReupgradePassed = $true
    nativeUninstallPassed = $true
} | ConvertTo-Json -Compress
