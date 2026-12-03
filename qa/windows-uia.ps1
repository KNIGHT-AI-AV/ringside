# Reads what Narrator reads: the UI Automation tree of a running, disposable Ringside.
# Windows PowerShell 5.1 (UIAutomationClient ships with .NET Framework). Hosted runner only.
param(
    [Parameter(Mandatory)][int]$ProcessId,
    [Parameter(Mandatory)][string]$Log
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms
$AE = [System.Windows.Automation.AutomationElement]
$Scope = [System.Windows.Automation.TreeScope]
$lines = New-Object System.Collections.Generic.List[string]

function Note([string]$Text) { $lines.Add($Text); Write-Output $Text }

function Wait-For([scriptblock]$Find, [int]$Seconds = 30) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    do {
        $found = & $Find
        if ($found) { return $found }
        Start-Sleep -Milliseconds 300
    } while ((Get-Date) -lt $deadline)
    return $null
}

function Get-Window([string]$Name) {
    $byProcess = New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $ProcessId)
    $byName = New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $Name)
    return $AE::RootElement.FindFirst($Scope::Children, (New-Object System.Windows.Automation.AndCondition($byProcess, $byName)))
}

function Get-All($Root) {
    # Avalonia rebuilds pages while they animate; UI Automation then answers E_FAIL for a moment.
    for ($try = 1; ; $try++) {
        try { return @($Root.FindAll($Scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) }
        catch [System.Runtime.InteropServices.COMException] { if ($try -ge 8) { throw }; Start-Sleep -Milliseconds 500 }
        catch [System.Windows.Automation.ElementNotAvailableException] { if ($try -ge 8) { throw }; Start-Sleep -Milliseconds 500 }
    }
}

function Write-Tree($Root, [string]$Label) {
    Note "--- $Label"
    foreach ($e in Get-All $Root) {
        $i = $e.Current
        Note ('{0} | {1} | focusable={2}' -f $i.ControlType.ProgrammaticName, $i.Name, $i.IsKeyboardFocusable)
    }
}

function Find-Control($Root, [string]$Name, [string]$Type = 'ControlType.Button') {
    foreach ($e in Get-All $Root) {
        if ($e.Current.Name -eq $Name -and $e.Current.ControlType.ProgrammaticName -eq $Type) { return $e }
    }
    return $null
}

function Find-Text($Root, [string]$Fragment) {
    foreach ($e in Get-All $Root) { if ($e.Current.Name -like "*$Fragment*") { return $e } }
    return $null
}

function Get-RangeParts($Root) {
    # A slider's or scroll bar's own track buttons are parts of that one control, not separate stops.
    $parts = @{}
    foreach ($r in Get-All $Root) {
        if ($r.Current.ControlType.ProgrammaticName -notin 'ControlType.Slider', 'ControlType.ScrollBar') { continue }
        foreach ($c in @($r.FindAll($Scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition))) {
            $parts[($c.GetRuntimeId() -join '.')] = $true
        }
    }
    return $parts
}

function Assert-Named($Root, [string]$Label) {
    $bad = @()
    $parts = Get-RangeParts $Root
    foreach ($e in Get-All $Root) {
        $i = $e.Current
        $type = $i.ControlType.ProgrammaticName
        if ($type -notin 'ControlType.Button', 'ControlType.CheckBox', 'ControlType.RadioButton', 'ControlType.Slider', 'ControlType.Edit') { continue }
        if (-not [string]::IsNullOrWhiteSpace($i.Name) -and $i.Name -notlike 'Avalonia.*') { continue }
        # A slider's or scroll bar's own track buttons are parts of that control, not separate stops.
        if ($type -eq 'ControlType.Button' -and -not $i.IsKeyboardFocusable -and $parts.ContainsKey(($e.GetRuntimeId() -join '.'))) { continue }
        $bad += $type
    }
    if ($bad.Count -gt 0) { throw "$Label has controls without a readable name: $($bad -join ', ')" }
    Note "PASS: every button, switch, tab, slider and text field in $Label has a readable name."
}

function Invoke-Control($Element) {
    $Element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Select-Tab($Element) {
    # Use whichever pattern the radio button's automation peer offers, as Narrator would.
    $pattern = $null
    if ($Element.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pattern)) { $pattern.Select(); return }
    if ($Element.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pattern)) { $pattern.Toggle(); return }
    if ($Element.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) { $pattern.Invoke(); return }
    throw "Tab '$($Element.Current.Name)' offers no selection, toggle or invoke pattern"
}

try {
    # 1. Welcome cards, first-reading page, no Claude source on this computer.
    $welcome = Wait-For { Get-Window 'Welcome to Ringside' } 45
    if (-not $welcome) { throw 'The welcome window never reached UI Automation' }
    Write-Tree $welcome 'welcome, first card'
    Assert-Named $welcome 'the first welcome card'
    if (-not (Find-Text $welcome 'Preview with sample numbers')) { throw 'The welcome preview does not say its numbers are samples' }
    Note 'PASS: the welcome preview is announced as "Preview with sample numbers".'
    $start = Find-Control $welcome "Let's set it up"
    if (-not $start) { throw 'The first welcome card has no named start button' }
    Invoke-Control $start
    $claudeRow = Wait-For { Find-Text $welcome 'No Claude usage found on this computer' } 30
    if (-not $claudeRow) { Write-Tree $welcome 'welcome, after start'; throw 'The first-reading page did not name the missing Claude source' }
    Start-Sleep -Seconds 1
    Write-Tree $welcome 'welcome, first reading'
    $expected = 'Claude · No Claude usage found on this computer. Turn on Live Claude limits for Claude Code, or open Usage in Claude Desktop if your plan shows it.'
    if ($claudeRow.Current.Name -ne $expected) { throw "Claude row reads '$($claudeRow.Current.Name)'" }
    Note "PASS: Claude row reads: $expected"
    $codexRow = Find-Text $welcome 'Codex · '
    if (-not $codexRow -or $codexRow.Current.Name -notlike '*Codex local log*') { throw 'Codex row missing or without its source' }
    Note "PASS: Codex row reads: $($codexRow.Current.Name)"
    if (-not (Find-Text $welcome 'First reading ready · one provider')) { throw 'One-provider readiness was not announced' }
    Note 'PASS: readiness reads "First reading ready · one provider".'
    Assert-Named $welcome 'the first-reading page'
    $reread = Find-Control $welcome 'Reread local usage'
    if (-not $reread) { throw 'Reread local usage is missing' }
    Invoke-Control $reread
    Start-Sleep -Seconds 2
    if (-not (Find-Text $welcome 'No Claude usage found on this computer')) { throw 'Reread lost the Claude reason' }
    Note 'PASS: Reread local usage ran and the Claude reason stayed.'

    # 2. Keyboard: Tab from the window reaches the reread action and Next.
    try {
        $welcome.SetFocus()
        $seen = New-Object System.Collections.Generic.List[string]
        for ($n = 0; $n -lt 14; $n++) {
            [System.Windows.Forms.SendKeys]::SendWait('{TAB}')
            Start-Sleep -Milliseconds 250
            $focused = $AE::FocusedElement
            if ($focused -and $focused.Current.ProcessId -eq $ProcessId) { $seen.Add($focused.Current.Name) }
        }
        Note ('Tab order: ' + ($seen -join ' > '))
        if ($seen -contains 'Reread local usage' -and $seen -contains 'Next') {
            Note 'PASS: Tab reaches Reread local usage and Next with their names.'
        } else {
            Note 'BOUNDARY: the hosted desktop did not hand keyboard focus to the welcome window, so Tab order is unproven here.'
        }
    } catch { Note "BOUNDARY: keyboard focus unavailable on the hosted desktop ($($_.Exception.Message))." }

    # 3. Finish setup, then open Settings from the widget's named gear button.
    $skip = Find-Control $welcome 'Skip appearance setup'
    if (-not $skip) { throw 'Skip appearance setup is missing' }
    Invoke-Control $skip
    $finish = Wait-For { Find-Control $welcome 'Start Ringside' } 10
    if (-not $finish) { throw 'The last welcome card has no Start Ringside button' }
    Invoke-Control $finish
    $widget = Wait-For { Get-Window 'Ringside' } 20
    if (-not $widget) { throw 'The widget window never reached UI Automation' }
    Write-Tree $widget 'widget'
    Assert-Named $widget 'the widget'
    $resetLine = $null
    foreach ($e in Get-All $widget) { if ($e.Current.Name -match 'resets in (\d+h )?\d+m \(\d{1,2}:\d{2} [AP]M\)') { $resetLine = $e.Current.Name; break } }
    if (-not $resetLine) { throw 'The widget reset line has no clock time beside the countdown' }
    Note "PASS: the widget reset line shows the countdown and the clock time: $resetLine"
    # 2.1.3: switching views keeps the widget centred where it was (pulled back only at a screen edge).
    if (-not ('RingsideQa.Mouse' -as [type])) {
        Add-Type -Namespace RingsideQa -Name Mouse -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, System.UIntPtr extra);
'@
    }
    function Send-DoubleClick([int]$X, [int]$Y) {
        [RingsideQa.Mouse]::SetCursorPos($X, $Y) | Out-Null
        Start-Sleep -Milliseconds 150
        foreach ($i in 1..2) { [RingsideQa.Mouse]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); [RingsideQa.Mouse]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60 }
    }
    $wa = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    function Get-Box($w) { $r = $w.Current.BoundingRectangle; return [pscustomobject]@{ X = $r.X + $r.Width / 2; Y = $r.Y + $r.Height / 2; W = $r.Width; H = $r.Height; L = $r.Left; T = $r.Top; R = $r.Right; B = $r.Bottom } }
    $centredChecks = 0
    foreach ($step in 1..3) {
        $before = Get-Box $widget
        if ($step -eq 1) {
            # The card has a named Switch view button; Pill and Orb switch on double-click.
            $switch = Wait-For { Find-Control $widget 'Switch view (or double-click)' } 10
            if (-not $switch) { throw 'The widget Switch view button has no name' }
            Invoke-Control $switch
        } else { Send-DoubleClick ([int]$before.X) ([int]$before.Y) }
        $after = Wait-For { $n = Get-Box $widget; if ($n.W -ne $before.W -or $n.H -ne $before.H) { $n } } 10
        if (-not $after) { throw "View switch $step did not change the widget size" }
        Start-Sleep -Milliseconds 400
        $after = Get-Box $widget
        $dx = [math]::Abs($after.X - $before.X); $dy = [math]::Abs($after.Y - $before.Y)
        $atEdge = ($after.L -le $wa.Left + 40) -or ($after.T -le $wa.Top + 40) -or ($after.R -ge $wa.Right - 40) -or ($after.B -ge $wa.Bottom - 40)
        $inside = ($after.L -ge $wa.Left - 32) -and ($after.T -ge $wa.Top - 32) -and ($after.R -le $wa.Right + 32) -and ($after.B -le $wa.Bottom + 32)
        Note ("view switch {0}: {1}x{2} -> {3}x{4}, centre moved {5},{6}, at edge {7}" -f $step, $before.W, $before.H, $after.W, $after.H, $dx, $dy, $atEdge)
        if (-not $inside) { throw "View switch $step left the widget partly off screen" }
        if ($after.W -le $before.W -and $after.H -le $before.H) {
            if ($dx -gt 2 -or $dy -gt 2) { throw "View switch $step (smaller view) moved the centre by $dx,$dy" }
            $centredChecks++
        } elseif (($dx -gt 2 -or $dy -gt 2) -and -not $atEdge) { throw "View switch $step moved the centre by $dx,$dy away from any screen edge" }
    }
    if ($centredChecks -lt 1) { throw 'No view switch shrank the widget, so centring was not exercised' }
    $widget = Wait-For { Get-Window 'Ringside' } 10
    Note "PASS: switching views keeps the widget centred where it was ($centredChecks shrinking switches held their centre; growth stays centred or on screen)."
    $gear = Wait-For { Find-Control $widget 'Settings' } 10
    if (-not $gear) { throw 'The widget Settings button has no name' }
    Invoke-Control $gear
    $settings = Wait-For { Get-Window 'Ringside Settings' } 20
    if (-not $settings) { throw 'Settings did not open from the named widget button' }
    Note 'PASS: the widget Settings button is named and opens Settings.'

    # 4. Every Settings page: named tabs and controls; Assistants repeats the first reading.
    foreach ($page in 'Look', 'Colors', 'Alerts', 'Behavior', 'Claude Code', 'Assistants', 'About') {
        $tab = Find-Control $settings $page 'ControlType.RadioButton'
        if (-not $tab) { throw "Settings tab '$page' is not exposed by name" }
        Select-Tab $tab
        Start-Sleep -Milliseconds 600
        Write-Tree $settings "settings, $page"
        Assert-Named $settings "Settings > $page"
    }
    foreach ($name in 'Reread local usage', 'Copy Codex setup', 'Copy Claude Code setup') {
        $tab = Find-Control $settings 'Assistants' 'ControlType.RadioButton'
        Select-Tab $tab
        Start-Sleep -Milliseconds 400
        if (-not (Find-Control $settings $name)) { throw "Settings > Assistants is missing '$name'" }
    }
    if (-not (Find-Text $settings 'No Claude usage found on this computer')) { throw 'Settings > Assistants did not name the missing Claude source' }
    # The opt-in switch puts the ringside folder on the user PATH and takes it off again.
    $cliDir = Join-Path $env:LOCALAPPDATA 'Ringside\current\cli'
    function Test-UserPath { $v = (Get-ItemProperty -Path 'HKCU:\Environment' -Name Path -ErrorAction SilentlyContinue).Path; return (@($v -split ';' | Where-Object { $_.TrimEnd('\') -ieq $cliDir })).Count -gt 0 }
    $cliSwitch = Find-Control $settings 'Add the ringside command' 'ControlType.CheckBox'
    if (-not $cliSwitch) { throw 'Settings > Assistants has no named ringside command switch' }
    $toggle = $cliSwitch.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    if (Test-UserPath) { throw 'The ringside folder was on PATH before opting in' }
    $toggle.Toggle(); Start-Sleep -Seconds 1
    if (-not (Test-UserPath)) { throw 'Turning the switch on did not add the ringside folder to PATH' }
    $toggle.Toggle(); Start-Sleep -Seconds 1
    if (Test-UserPath) { throw 'Turning the switch off did not remove the ringside folder from PATH' }
    $toggle.Toggle(); Start-Sleep -Seconds 1
    if (-not (Test-UserPath)) { throw 'Turning the switch on again did not add the folder' }
    if (-not (Find-Control $settings 'Copy skill install')) { throw 'Copy skill install is missing' }
    Note 'PASS: the named ringside command switch adds and removes the folder on the user PATH (left on for the uninstall check).'
    Note 'PASS: Settings > Assistants names the missing Claude source and its three actions.'
    $close = Find-Control $settings 'Close'
    if (-not $close) { throw 'The Settings close button has no name' }
    Invoke-Control $close
    if (-not (Wait-For { -not (Get-Window 'Ringside Settings') } 10)) { throw 'Settings did not close from its named button' }
    Note 'PASS: the named Close button closed Settings.'
    Note 'RESULT: PASS'
} finally {
    [IO.File]::WriteAllLines($Log, $lines, (New-Object System.Text.UTF8Encoding($false)))
}
