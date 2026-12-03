param([Parameter(Mandatory)][string]$SetupPath)

$ErrorActionPreference = 'Stop'
$expectedSha = '4d52278e99f29bed81176425aa2a474282213b503c711eee1fc8bbc09a384f07'
$expectedVersion = '2.2.0+e58a1ef6157a935060ebcacf2e014f70888e604a'
if ($env:GITHUB_ACTIONS -cne 'true' -or $env:RUNNER_ENVIRONMENT -cne 'github-hosted' -or
    $env:RUNNER_OS -cne 'Windows' -or $env:GITHUB_REPOSITORY -ine 'KNIGHT-AI-AV/ringside') {
    throw 'Run only in an ephemeral GitHub-hosted Windows job in the Ringside repository.'
}

$setup = (Resolve-Path -LiteralPath $SetupPath).Path
if ((Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expectedSha) {
    throw 'Setup differs from the pinned 2.2.0 release artifact.'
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

function Confirm-DesktopRun([string]$Label) {
    $probeStart = [DateTime]::UtcNow
    $process = Start-ProbeProcess $app
    try {
        $cache = Join-Path $env:RINGSIDE_DATA 'assistant-cache-v2.json'
        if (-not (Wait-Condition {
            if ($process.HasExited -or -not (Test-Path -LiteralPath $cache)) { return $false }
            return (Get-Item -LiteralPath $cache).LastWriteTimeUtc -ge $probeStart
        })) { throw "The installed desktop did not publish a fresh local cache for $Label." }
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
    if ($LASTEXITCODE -ne 0 -or $reportedVersion -notmatch '^ringside 2\.2\.0$') {
        throw 'The installed command did not report Ringside 2.2.0.'
    }
    Stop-ExactDesktopProcesses
    Confirm-DesktopRun 'first launch'
    Confirm-DesktopRun 'restart'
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
    nativeUninstallPassed = $true
} | ConvertTo-Json -Compress
