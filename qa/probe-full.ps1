if ($env:GITHUB_ACTIONS -cne 'true' -or $env:RUNNER_ENVIRONMENT -cne 'github-hosted') { throw 'Hosted runner only.' }
$shots = "$env:RUNNER_TEMP\shots"; New-Item -ItemType Directory -Force $shots | Out-Null
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type @"
using System; using System.Text; using System.Runtime.InteropServices;
public static class P {
  [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int s);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out R r);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder b, int n);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
  public struct R { public int l, t, r, b; }
  public static string Say() { int s; int hr = SHQueryUserNotificationState(out s); var h = GetForegroundWindow(); R r; GetWindowRect(h, out r); var c = new StringBuilder(200); GetClassName(h, c, 200); uint p; GetWindowThreadProcessId(h, out p);
    return "hr=" + hr + " state=" + s + " front=" + c + " pid=" + p + " rect=" + r.l + "," + r.t + "," + r.r + "," + r.b; }
}
"@
"screen $([Windows.Forms.Screen]::PrimaryScreen.Bounds) os $([Environment]::OSVersion.Version) explorer $(@(Get-Process explorer -ErrorAction SilentlyContinue).Count)"
"before: $([P]::Say())"
$body = { param($top, $hidden)
@"
Add-Type -AssemblyName System.Windows.Forms
`$f = New-Object Windows.Forms.Form; `$f.FormBorderStyle = 'None'; `$f.WindowState = 'Maximized'; `$f.TopMost = `$$top; `$f.BackColor = 'Black'
`$f.Add_Shown({ `$f.Activate() }); `$t = New-Object Windows.Forms.Timer; `$t.Interval = 2000; `$t.Add_Tick({ `$f.Activate() }); `$t.Start(); [Windows.Forms.Application]::Run(`$f)
"@ }
foreach ($top in 'true', 'false') { foreach ($hidden in $false, $true) {
  & $body $top | Set-Content "$env:RUNNER_TEMP\full.ps1"
  $a = @{ FilePath = 'powershell.exe'; ArgumentList = "-NoProfile -File `"$env:RUNNER_TEMP\full.ps1`""; PassThru = $true }; if ($hidden) { $a.WindowStyle = 'Hidden' }
  $p = Start-Process @a
  foreach ($i in 1..5) { Start-Sleep 5; "top=$top hiddenConsole=$hidden pid=$($p.Id) $($i*5)s: $([P]::Say())" }
  $b = [Windows.Forms.SystemInformation]::VirtualScreen; $m = New-Object Drawing.Bitmap $b.Width, $b.Height; [Drawing.Graphics]::FromImage($m).CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size); $m.Save("$shots\probe-$top-$hidden.png")
  Stop-Process $p.Id -Force; Start-Sleep 3
} }
