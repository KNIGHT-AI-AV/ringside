param(
    [Parameter(Mandatory)][string]$Payload,
    [Parameter(Mandatory)][string]$Output,
    [Parameter(Mandatory)][string]$IdentityPath,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$LogoPath
)
$ErrorActionPreference = 'Stop'

# Use the reserved identity the Store operator copies from Partner Center.
$identity = Get-Content -LiteralPath $IdentityPath -Raw | ConvertFrom-Json
if ($identity.Name -notmatch '^[A-Za-z0-9][A-Za-z0-9.-]{2,49}$' -or
    $identity.Publisher -notmatch '^CN=.+$' -or
    [string]::IsNullOrWhiteSpace($identity.PublisherDisplayName)) {
    throw 'Supply Name, Publisher and PublisherDisplayName exactly as shown in Partner Center.'
}
if ($identity.Name -eq 'KnightAIAV.RingsideAIUsageMonitor' -and
    ($identity.DisplayName -isnot [string] -or $identity.DisplayName -cne 'Ringside AI Usage Monitor')) {
    throw 'Supply the reserved Store display name for Ringside in DisplayName.'
}
$versionNumber = $null
if ($Version -notmatch '^\d+\.\d+\.\d+$' -or
    ![version]::TryParse($Version, [ref]$versionNumber) -or
    $versionNumber.Major -lt 1 -or $versionNumber.Major -gt 65535 -or
    $versionNumber.Minor -gt 65535 -or $versionNumber.Build -gt 65535) {
    throw 'MSIX needs a three-part app version with components within the Store limits.'
}
$packageVersion = $versionNumber.ToString(3) + '.0'

$tool = (Get-Command makeappx.exe -ErrorAction SilentlyContinue).Source
if (!$tool) {
    $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    if (Test-Path -LiteralPath $kits) {
        $tool = Get-ChildItem -LiteralPath $kits -Directory |
            Where-Object Name -Match '^\d+\.\d+\.\d+\.\d+$' |
            Sort-Object { [version]$_.Name } -Descending |
            ForEach-Object { Join-Path $_.FullName 'x64\makeappx.exe' } |
            Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } |
            Select-Object -First 1
    }
}
if (!$tool) { throw 'MakeAppx.exe was not found. Install the Windows SDK or add its x64 tools to PATH.' }

$manifest = [xml](Get-Content -LiteralPath (Join-Path $PSScriptRoot 'AppxManifest.xml') -Raw)
$manifest.Package.Identity.SetAttribute('Name', $identity.Name)
$manifest.Package.Identity.SetAttribute('Publisher', $identity.Publisher)
$manifest.Package.Identity.SetAttribute('Version', $packageVersion)
$manifest.Package.Properties.PublisherDisplayName = $identity.PublisherDisplayName
# Partner Center requires the package name displayed in Store metadata to be reserved.
if (-not [string]::IsNullOrWhiteSpace($identity.DisplayName)) {
    $manifest.Package.Properties.DisplayName = $identity.DisplayName
}
$manifest.Save((Join-Path $Payload 'AppxManifest.xml'))
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '../../LICENSE') -Destination $Payload

Add-Type -AssemblyName System.Drawing
$assets = Join-Path $Payload 'StoreAssets'
New-Item -ItemType Directory -Path $assets -Force | Out-Null
$logo = [System.Drawing.Image]::FromFile($LogoPath)
try {
    foreach ($spec in @(@{Name = 'StoreLogo'; Size = 50}, @{Name = 'Square44x44Logo'; Size = 44}, @{Name = 'Square150x150Logo'; Size = 150})) {
        $bitmap = [System.Drawing.Bitmap]::new($logo, $spec.Size, $spec.Size)
        try { $bitmap.Save((Join-Path $assets ($spec.Name + '.png')), [System.Drawing.Imaging.ImageFormat]::Png) }
        finally { $bitmap.Dispose() }
    }
}
finally { $logo.Dispose() }

New-Item -ItemType Directory -Path $Output -Force | Out-Null
$package = Join-Path $Output "Ringside-$packageVersion-x64.msix"
& $tool pack /d $Payload /p $package /o /h SHA256
if ($LASTEXITCODE -ne 0) { throw "MakeAppx pack failed with exit code $LASTEXITCODE." }
Get-FileHash -LiteralPath $package -Algorithm SHA256
