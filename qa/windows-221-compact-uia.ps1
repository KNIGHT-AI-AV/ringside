param(
    [Parameter(Mandatory)][int]$ProcessId,
    [Parameter(Mandatory)][ValidateSet('Pill','Orb')][string]$View
)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -cne 'true' -or $env:RUNNER_ENVIRONMENT -cne 'github-hosted' -or
    $env:RUNNER_OS -cne 'Windows' -or $env:GITHUB_REPOSITORY -ine 'KNIGHT-AI-AV/ringside') {
    throw 'Run Windows accessibility checks only in the disposable hosted Ringside job.'
}
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$element = [System.Windows.Automation.AutomationElement]
$scope = [System.Windows.Automation.TreeScope]
$byPid = New-Object System.Windows.Automation.PropertyCondition($element::ProcessIdProperty, $ProcessId)
$byTitle = New-Object System.Windows.Automation.PropertyCondition($element::NameProperty, 'Ringside')
$windowFilter = New-Object System.Windows.Automation.AndCondition($byPid, $byTitle)
$expected = @('Claude: Unavailable','Codex: 41% used')
$deadline = [DateTime]::UtcNow.AddSeconds(22)
$names = @()
do {
    try {
        $window = $element::RootElement.FindFirst($scope::Children, $windowFilter)
        if ($window) {
            $names = @($window.FindAll($scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition) |
                ForEach-Object { $_.Current.Name })
            if (-not @($expected | Where-Object { $_ -cnotin $names }).Count) {
                Write-Output "PASS Windows UI Automation $View exposed 'Claude: Unavailable' and 'Codex: 41% used'."
                exit 0
            }
        }
    } catch [System.Runtime.InteropServices.COMException] {}
      catch [System.Windows.Automation.ElementNotAvailableException] {}
    Start-Sleep -Milliseconds 300
} while ([DateTime]::UtcNow -lt $deadline)
$matching = @($names | Where-Object { $_ -match 'Claude|Codex' } | Select-Object -First 8)
throw "$View exact provider names missing from native UI Automation. Observed: $($matching -join ' | ')"
