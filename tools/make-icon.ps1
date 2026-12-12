# Pillow exports Windows, Linux and macOS icons on every host.
param(
    [string]$Out = (Join-Path (Split-Path $PSScriptRoot) 'assets/ringside.ico'),
    [string]$Png = (Join-Path (Split-Path $PSScriptRoot) 'assets/ringside.png'))

$parameters = @()
if ($PSBoundParameters.Count) {
    $parameters = @('--ico', $Out, '--png', $Png)
}
& python (Join-Path $PSScriptRoot 'make-icon.py') @parameters
if ($LASTEXITCODE -ne 0) { throw "Icon export failed ($LASTEXITCODE)." }
