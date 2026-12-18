#requires -Version 7.2
<#
Check a trusted unpacked MSIX or the current user's already installed Store package.
Never installs, registers, starts the desktop UI, or changes the user's PATH.
Examples:
  ./Test-StorePackage.ps1 -Payload .\unpacked -ExpectedVersion 2.2.2.0
  ./Test-StorePackage.ps1 -Installed -ExpectedVersion 2.2.2.0
#>
[CmdletBinding(DefaultParameterSetName='Payload')]
param(
    [Parameter(Mandatory, ParameterSetName='Payload')][string]$Payload,
    [Parameter(Mandatory, ParameterSetName='Installed')][switch]$Installed,
    [Parameter(Mandatory)][version]$ExpectedVersion,
    [ValidateRange(1,120)][int]$TimeoutSeconds = 15
)
$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'Windows is required.' }
if ($ExpectedVersion.Revision -lt 0) { throw 'Use the four-part MSIX version.' }
$name = 'KnightAIAV.RingsideAIUsageMonitor'
if ($Installed) {
    if (-not (Get-Command Get-AppxPackage -ErrorAction SilentlyContinue)) { throw 'Appx lookup unavailable.' }
    $matchesByName = @(Get-AppxPackage -Name $name | Where-Object { $_.Name -ceq $name })
    if ($matchesByName.Count -ne 1) { throw 'Expected one current-user installation.' }
    $package = $matchesByName[0]
    if ($package.SignatureKind -ne 'Store' -or [version]$package.Version -ne $ExpectedVersion -or
        $package.Architecture -ne 'X64') { throw 'Unexpected installed identity, architecture, version or signature kind.' }
    $Payload = $package.InstallLocation
}
$root = (Resolve-Path -LiteralPath $Payload).ProviderPath
[xml]$manifest = Get-Content -LiteralPath (Join-Path $root 'AppxManifest.xml') -Raw
$id = $manifest.Package.Identity
if ($id.Name -cne $name -or $id.ProcessorArchitecture -ne 'x64' -or [version]$id.Version -ne $ExpectedVersion) {
    throw 'Unexpected manifest name, architecture or version.'
}
if ($Installed -and $package.Publisher -cne $id.Publisher) { throw 'Installed publisher differs from manifest.' }
if ($manifest.Package.Properties.DisplayName -cne 'Ringside AI Usage Monitor') {
    throw 'Unexpected reserved Store display name.'
}
$app = $manifest.Package.Applications.Application
if ($app.VisualElements.DisplayName -cne 'Ringside') { throw 'Unexpected Start display name.' }
if (@($app).Count -ne 1 -or $app.Id -cne 'App' -or $app.Executable -cne 'Ringside.exe') { throw 'Unexpected desktop entry point.' }
$startup = @($app.Extensions.Extension | Where-Object { $_.Category -eq 'windows.startupTask' })
if ($startup.Count -ne 1 -or $startup[0].Executable -cne 'Ringside.exe' -or
    $startup[0].StartupTask.TaskId -cne 'RingsideStartup') { throw 'Unexpected startup entry point.' }
$extension = @($app.Extensions.Extension | Where-Object { $_.Category -eq 'windows.appExecutionAlias' })
if ($extension.Count -ne 1 -or $extension[0].Executable -cne 'Ringside.StoreLauncher.exe' -or
    $extension[0].AppExecutionAlias.Subsystem -ne 'console') { throw 'Expected one console alias launcher.' }
$aliases = @($extension[0].AppExecutionAlias.ExecutionAlias.Alias)
$expectedAliases = @('RingsideStore.exe','ringside.exe','ringside-statusline-store.exe')
if (Compare-Object -ReferenceObject $expectedAliases -DifferenceObject $aliases -CaseSensitive) { throw 'Unexpected execution aliases.' }
function Test-RingsideExecutable([string]$Path, [int]$Subsystem) {
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($Path))
    try {
        $stream = $reader.BaseStream
        if ($stream.Length -lt 64 -or $reader.ReadUInt16() -ne 0x5a4d) { throw "Missing DOS header in $Path" }
        $stream.Position = 0x3c
        $pe = $reader.ReadUInt32()
        if ($pe -lt 64 -or $pe -gt $stream.Length - 94) { throw "Invalid PE offset in $Path" }
        $stream.Position = $pe
        if ($reader.ReadUInt32() -ne 0x4550 -or $reader.ReadUInt16() -ne 0x8664) { throw "Expected x64 PE in $Path" }
        $stream.Position = $pe + 20
        $optional = $reader.ReadUInt16()
        if ($optional -lt 70 -or $pe + 24 + $optional -gt $stream.Length) { throw "Invalid optional header in $Path" }
        $stream.Position = $pe + 24
        if ($reader.ReadUInt16() -ne 0x20b) { throw "Expected PE32+ in $Path" }
        $stream.Position = $pe + 24 + 68
        if ($reader.ReadUInt16() -ne $Subsystem) { throw "Unexpected Windows subsystem in $Path" }
    } finally { $reader.Dispose() }
}

foreach ($file in @('Ringside.exe','cli\ringside.exe','Ringside.StoreLauncher.exe','ringside-statusline.exe')) {
    if (-not (Test-Path -LiteralPath (Join-Path $root $file) -PathType Leaf)) { throw "Missing $file" }
    $subsystem = if ($file -ceq 'Ringside.exe') { 2 } else { 3 }
    Test-RingsideExecutable (Join-Path $root $file) $subsystem
}

function Test-RingsideCommand([string]$File, [string[]]$Arguments, [int]$ExitCode, [string]$Output, [string]$ErrorText, [string]$InputText = '', [switch]$KeepInputOpen) {
    $start = [System.Diagnostics.ProcessStartInfo]::new($File)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $start.RedirectStandardError = $start.RedirectStandardInput = $true
    $start.Environment['RINGSIDE_DATA'] = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N'))
    $start.Environment['RINGSIDE_FIXTURES_ONLY'] = '1'
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $testData = $start.Environment['RINGSIDE_DATA']
    $quotaPath = Join-Path $testData 'copilot-quota.json'
    $copilot = $Arguments -contains '--copilot-quota'
    $process = $null
    try {
        if ($copilot) {
            [IO.Directory]::CreateDirectory($testData) | Out-Null
            $consent = @{ Consent = [guid]::NewGuid().ToString(); Rows = @() }
            [IO.File]::WriteAllText($quotaPath, ($consent | ConvertTo-Json -Compress))
        }
        $process = [System.Diagnostics.Process]::Start($start)
        if ($InputText) { $process.StandardInput.WriteLine($InputText) }
        if (!$KeepInputOpen) { $process.StandardInput.Close() }
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            $process.Kill($true)
            throw 'Command timed out.'
        }
        if (-not [System.Threading.Tasks.Task]::WaitAll(@($stdout, $stderr), $TimeoutSeconds * 1000)) { throw 'Output timed out.' }
        if ($process.ExitCode -ne $ExitCode -or $stdout.Result.Trim() -cne $Output -or $stderr.Result.Trim() -cne $ErrorText) {
            throw "Incorrect output or exit code for $($Arguments -join ' ') (exit $($process.ExitCode))."
        }
        if ($copilot) {
            $result = [IO.File]::ReadAllText($quotaPath) | ConvertFrom-Json
            if ($result.Rows.Count -ne 1 -or $result.Rows[0].Group -cne 'Chat' -or
                $result.Rows[0].RemainingPercentage -ne 41) { throw 'Copilot standard input was not forwarded.' }
        }
    } finally {
        if ($process) { $process.Dispose() }
        # Clear only the synthetic files in this probe's directory.
        if ($InputText -and [IO.Directory]::Exists($testData)) {
            if ($copilot) { [IO.File]::Delete($quotaPath) }
            else { [IO.File]::Delete((Join-Path $testData 'claude-statusline.json')) }
            [IO.Directory]::Delete($testData, $false)
        }
    }
}
function Test-RingsideCli([string]$File) {
    Test-RingsideCommand $File @('version') 0 "ringside $($ExpectedVersion.ToString(3))" '' -KeepInputOpen
    Test-RingsideCommand $File @('usage','invalid-provider') 1 '' "ringside: unknown option 'invalid-provider'. Use claude, codex or --json."
    Test-RingsideCommand $File @('usage','--json') 3 '{"v":1,"cache":"unavailable"}' ''
}

Test-RingsideCli (Join-Path $root 'cli\ringside.exe')
$sample = '{"rate_limits":{"five_hour":{"used_percentage":41}}}'
Test-RingsideCommand (Join-Path $root 'ringside-statusline.exe') @() 0 '5h 41%' '' -InputText $sample
Test-RingsideCommand (Join-Path $root 'Ringside.StoreLauncher.exe') @('--cli','version') 0 "ringside $($ExpectedVersion.ToString(3))" '' -KeepInputOpen
Write-Output "$name $ExpectedVersion x64 manifest, launcher, status line and payload CLI passed."
if ($Installed) {
    $aliasRoot = Join-Path $env:LOCALAPPDATA 'Microsoft\WindowsApps'
    foreach ($aliasName in $expectedAliases) {
        $item = Get-Item -LiteralPath (Join-Path $aliasRoot $aliasName) -Force
        if (-not ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Missing registration for $aliasName" }
    }
    $aliasPath = Join-Path $aliasRoot 'ringside.exe'
    if ((Get-Command ringside.exe -CommandType Application | Select-Object -First 1).Source -ne $aliasPath) {
        throw 'Another executable shadows the registered CLI alias.'
    }
    Test-RingsideCli $aliasPath
    Write-Output 'Registered CLI alias passed. Start activation and first reading require interactive verification.'
} else {
    $quota = '{"quotaSnapshots":{"chat":{"entitlementRequests":100,"remainingPercentage":41}}}'
    Test-RingsideCommand (Join-Path $root 'Ringside.StoreLauncher.exe') @('--copilot-quota') 0 '' '' -InputText $quota
    Test-RingsideCommand (Join-Path $root 'Ringside.StoreLauncher.exe') @('--cli','--copilot-quota') 0 '' '' -InputText $quota
    Test-RingsideCommand (Join-Path $root 'cli\ringside.exe') @('--copilot-quota') 0 '' '' -InputText $quota
    Write-Output 'Unpacked only. Registration, activation and first reading were not tested.'
}
