<#
.SYNOPSIS
    Tests and builds Ringside for Windows, Linux and macOS from one Windows machine.

.EXAMPLE
    ./build.ps1                                  # test, then build every platform
    ./build.ps1 -Version 2.0.0 -Pack             # plus installers and update packages
    ./build.ps1 -Version 2.0.0 -Target win -Pack # one platform
    ./build.ps1 -Version 2.2.0 -Target msix -MsixIdentityPath .\store-identity.json
    ./build.ps1 -Version 2.9.0 -Target mac -MacArch x64 # only the Intel Mac stage

.NOTES
    Needs the .NET 10 SDK (pass -Dotnet if it is not the dotnet on PATH), and Velopack's CLI
    for -Pack (dotnet tool install -g vpk).
    Windows: the status line bridge is compiled to native code, which needs Visual Studio's
    "Desktop development with C++" workload.
    Linux: packed here into an AppImage (vpk [linux] pack).
    macOS: built here into an unsigned Ringside.app plus a stage archive that keeps file
    modes, once for Apple silicon (osx-arm64) and once for Intel (osx-x64; -MacArch picks one).
    Each is signed, notarized and zipped on a Mac with packaging/macos/sign-and-notarize.sh.
#>
param(
    [string]$Version = '2.0.0',
    [ValidateSet('all', 'win', 'linux', 'mac', 'msix')][string]$Target = 'all',
    [switch]$Pack,
    [switch]$SkipTests,
    [string]$Dotnet = 'dotnet',
    [string]$MsixIdentityPath,
    # Which Mac builds -Target mac (or all) makes: both by default.
    [ValidateSet('all', 'arm64', 'x64')][string]$MacArch = 'all'
)
$ErrorActionPreference = 'Stop'
if ($Target -eq 'msix') {
    if ($Pack) { throw 'The MSIX target packages automatically. -Pack selects Velopack packaging.' }
    if ($Version -notmatch '^\d{1,5}\.\d{1,5}\.\d{1,5}$') { throw 'MSIX needs a three-part numeric app version.' }
    if ([string]::IsNullOrWhiteSpace($MsixIdentityPath)) { throw 'Pass -MsixIdentityPath with the reserved Partner Center identity.' }
    $MsixIdentityPath = (Resolve-Path -LiteralPath $MsixIdentityPath).Path
}
if ($Dotnet -ne 'dotnet') {
    # A side-by-side SDK: make every tool, NativeAOT included, use it and nothing else.
    $env:DOTNET_ROOT = Split-Path $Dotnet
}
$root = $PSScriptRoot
$out = Join-Path $root 'artifacts'
$releases = Join-Path $out 'releases'
$vpkCmd = Get-Command vpk -ErrorAction SilentlyContinue
$vpk = if ($vpkCmd) { $vpkCmd.Source } else { Join-Path $env:USERPROFILE '.dotnet\tools\vpk.exe' }

function Run([string]$exe, [string[]]$arguments) {
    # Tools write progress to stderr; in Windows PowerShell 5 that must not stop the build.
    $eap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    # vpk runs on the system .NET; only the build steps use the side-by-side SDK.
    $root = $env:DOTNET_ROOT
    if ($exe -eq $vpk) { [Environment]::SetEnvironmentVariable('DOTNET_ROOT', $null, 'Process') }
    try { & $exe @arguments }
    finally { $ErrorActionPreference = $eap; [Environment]::SetEnvironmentVariable('DOTNET_ROOT', $root, 'Process') }
    if ($LASTEXITCODE) { throw "$exe failed with exit code $LASTEXITCODE" }
}

function Reset-ArtifactDirectory([string]$dir) {
    if (Test-Path -LiteralPath $dir) {
        $resolved = (Resolve-Path -LiteralPath $dir).Path
        $artifactRoot = [IO.Path]::GetFullPath($out) + [IO.Path]::DirectorySeparatorChar
        if (!$resolved.StartsWith($artifactRoot, [StringComparison]::OrdinalIgnoreCase)) {
            throw "Publish directory is outside the artifacts directory: $resolved"
        }
        Remove-Item -Recurse -Force -LiteralPath $resolved
    }
}

function Publish([string]$rid, [string]$dir) {
    Reset-ArtifactDirectory $dir
    Run $Dotnet @('publish', 'src/Ringside', '-c', 'Release', '-r', $rid, '--self-contained', 'true',
        '-o', $dir, '--nologo', "-p:Version=$Version", '-p:DebugType=none')
}

function PublishWindowsHelper([string]$project, [string]$destination, [string]$vcvars) {
    $dotnetExe = (Get-Command $Dotnet -CommandType Application).Source
    $savedPath = $env:Path
    $savedPreference = $ErrorActionPreference
    try {
        # cmd.exe's environment expansion limit also applies inside the MSVC SDK script.
        if ($savedPath.Length -gt 6000) {
            $env:Path = "$env:SystemRoot\System32;$env:SystemRoot;$env:SystemRoot\System32\Wbem"
        }
        $ErrorActionPreference = 'Continue'
        & cmd.exe /d /c "call `"$vcvars`" && `"$dotnetExe`" publish $project -c Release -r win-x64 -o `"$destination`" --nologo -p:Version=$Version -p:IlcUseEnvironmentalTools=true -p:DebugType=none"
        if ($LASTEXITCODE) { throw "$project publish failed with exit code $LASTEXITCODE." }
    }
    finally {
        $env:Path = $savedPath
        $ErrorActionPreference = $savedPreference
    }
}

Push-Location $root
try {
    if (-not $SkipTests) { Run $Dotnet @('test', 'tests/Ringside.Tests', '-c', 'Release', '--nologo') }
    if ($Pack) { New-Item -ItemType Directory -Force $releases | Out-Null }

    if ($Target -in 'all', 'win', 'msix') {
        $windowsOut = if ($Target -eq 'msix') { Join-Path $out 'msix-build' } else { $out }
        # NativeAOT needs the MSVC linker on PATH; vcvars64.bat puts it there.
        $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
        $vcvars = & $vswhere -all -products * -find 'VC\Auxiliary\Build\vcvars64.bat' | Select-Object -First 1
        if (-not $vcvars) { throw 'MSVC not found: install the "Desktop development with C++" workload.' }
        $bridge = Join-Path $windowsOut 'bridge'
        PublishWindowsHelper 'src\Ringside.StatusLine' $bridge $vcvars
        # The `ringside` command for agents: a native console shim that relays to Ringside.exe --cli.
        $cli = Join-Path $windowsOut 'cli'
        PublishWindowsHelper 'src\Ringside.Cli' $cli $vcvars

        $app = Join-Path $windowsOut 'win'
        Publish 'win-x64' $app
        Copy-Item (Join-Path $bridge 'ringside-statusline.exe') $app -Force
        # Its own folder, so putting it on PATH exposes nothing else (Ringside.exe and ringside.exe would clash).
        New-Item -ItemType Directory -Force (Join-Path $app 'cli') | Out-Null
        Copy-Item (Join-Path $cli 'ringside.exe') (Join-Path $app 'cli') -Force
        if ($Target -eq 'msix') {
            $storeLauncher = Join-Path $windowsOut 'store-launcher'
            PublishWindowsHelper 'src\Ringside.StoreLauncher' $storeLauncher $vcvars
            Copy-Item (Join-Path $storeLauncher 'Ringside.StoreLauncher.exe') $app -Force
            & (Join-Path $root 'packaging/windows/pack-msix.ps1') -Payload $app -Output (Join-Path $out 'msix') `
                -IdentityPath $MsixIdentityPath -Version $Version -LogoPath (Join-Path $root 'assets/ringside.png')
        }
        if ($Pack) {
            Run $vpk @('pack', '--packId', 'Ringside', '--packVersion', $Version, '--packDir', $app,
                '--mainExe', 'Ringside.exe', '--runtime', 'win-x64', '--packTitle', 'Ringside', '--packAuthors', 'Knight AI+AV',
                '--icon', 'assets/ringside.ico', '--splashImage', 'assets/ringside.png',
                '--shortcuts', 'StartMenuRoot', '--releaseNotes', 'CHANGELOG.md', '--outputDir', $releases)
        }
    }

    if ($Target -in 'all', 'linux') {
        # macOS and Linux run the Claude Code bridge as `Ringside --statusline`, so no native helper.
        $app = Join-Path $out 'linux'
        Publish 'linux-x64' $app
        if ($Pack) {
            Run $vpk @('[linux]', 'pack', '--packId', 'Ringside', '--packVersion', $Version, '--packDir', $app,
                '--mainExe', 'Ringside', '--runtime', 'linux-x64', '--packTitle', 'Ringside', '--packAuthors', 'Knight AI+AV',
                '--icon', 'assets/ringside.png', '--releaseNotes', 'CHANGELOG.md', '--outputDir', $releases)
            # vpk leaves the squashfs unpadded; loop-device mounts (firejail --appimage, the AppImage
            # catalog's test) then refuse it. The download gets padded to whole 4 KiB blocks.
            Run python @('-I', 'tools/pad-appimage.py', (Join-Path $releases 'Ringside.AppImage'))
            Run python @('-I', 'tools/sync-linux-update.py', $releases, $Version)
        }
    }

    if ($Target -in 'all', 'mac') {
        # One app per CPU: osx-arm64 for Apple silicon, osx-x64 for Intel Macs. A universal app is
        # not practical here: every ReadyToRun .dll and native .dylib would need both slices.
        # The arm64 names are unchanged from single-arch builds; x64 files carry -osx-x64.
        $macDir = Join-Path $out 'mac'
        $arches = if ($MacArch -eq 'all') { @('arm64', 'x64') } else { @($MacArch) }
        foreach ($arch in $arches) {
            $arm = $arch -eq 'arm64'
            $publish = Join-Path $out $(if ($arm) { 'mac-publish' } else { "mac-publish-$arch" })
            Publish "osx-$arch" $publish
            $bundle = if ($arm) { Join-Path $macDir 'Ringside.app' } else { Join-Path $macDir "osx-$arch\Ringside.app" }
            # Preserve the other architecture's bundle, archive and manifest.
            Reset-ArtifactDirectory $bundle
            $macos = Join-Path $bundle 'Contents\MacOS'
            $res = Join-Path $bundle 'Contents\Resources'
            New-Item -ItemType Directory -Force $macos, $res | Out-Null
            Copy-Item (Join-Path $publish '*') $macos -Recurse -Force
            # Contents/MacOS holds code only; a folder of text files there fails strict codesign checks.
            Move-Item (Join-Path $macos 'claude-plugin') (Join-Path $res 'claude-plugin') -Force
            Copy-Item 'assets/ringside.icns' (Join-Path $res 'Ringside.icns')
            # Same plist for both CPUs (LSMinimumSystemVersion 12.0); only the version is filled in.
            $plist = (Get-Content 'packaging/macos/Info.plist' -Raw).Replace('{VERSION}', $Version)
            [IO.File]::WriteAllText((Join-Path $bundle 'Contents\Info.plist'), $plist.Replace("`r`n", "`n"), (New-Object Text.UTF8Encoding($false)))
            $stage = Join-Path $macDir "Ringside-$Version-osx-$arch-unsigned.tar.gz"
            $manifest = Join-Path $macDir $(if ($arm) { "MANIFEST-$Version.txt" } else { "MANIFEST-$Version-osx-$arch.txt" })
            # The stage script refuses a bundle whose Mach-O files lack this CPU.
            Run python @('-I', 'tools/make-mac-stage.py', $bundle, $stage, $manifest, $arch)
        }
    }

    if ($Pack) {
        Get-ChildItem $releases -File | Where-Object Name -ne 'SHA256SUMS.txt' | ForEach-Object {
            '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name
        } | Set-Content (Join-Path $releases 'SHA256SUMS.txt') -Encoding ascii
        Get-Content (Join-Path $releases 'SHA256SUMS.txt')
    }
}
finally {
    Pop-Location
}
