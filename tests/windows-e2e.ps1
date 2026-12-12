# Installs the built app on this machine, feeds it sample data, uses it with the real
# mouse, takes screenshots and uninstalls. Meant for a throwaway CI machine.
param([Parameter(Mandatory)] [string] $Package, [Parameter(Mandatory)] [string] $Shots)
$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw 'This replaces your Claude Code settings. Run it on CI only.' }
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Win {
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, uint d, IntPtr e);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, int[] r);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
  public static string Front() {
    var h = GetForegroundWindow(); var s = new System.Text.StringBuilder(99); var r = new int[4];
    GetClassName(h, s, 99); GetWindowRect(h, r);
    return h + " " + s + " visible=" + IsWindowVisible(h) + " zoomed=" + IsZoomed(h) + " " + string.Join(",", r);
  }
}
'@
$Shots = (New-Item -ItemType Directory -Force $Shots).FullName
$mid = [int]([System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Width / 2)
$data = "$env:LOCALAPPDATA\ClaudeUsageNotch"
$settings = "$env:USERPROFILE\.claude\settings.json"
function Check($name, $ok) {
  if (-not $ok) {
    Shot 'failure'
    Write-Host "foreground: $([Win]::Front())"
    Get-Process ClaudeNotch -ErrorAction SilentlyContinue | Format-List Id, Responding, CPU, StartTime | Out-String | Write-Host
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; Level = 2 } -MaxEvents 3 -ErrorAction SilentlyContinue | ForEach-Object { Write-Host $_.Message }
    Get-ChildItem $data -ErrorAction SilentlyContinue | Out-String | Write-Host
    throw "FAILED: $name"
  }
  Write-Host "ok   $name" }
function Shot($name) {
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen(0, 0, 0, 0, $bmp.Size)
  $bmp.Save("$Shots\$name.png"); $g.Dispose(); $bmp.Dispose()
}
function Mouse($x, $y) { [Win]::SetCursorPos($x + 1, $y) | Out-Null; Start-Sleep -Milliseconds 80; [Win]::SetCursorPos($x, $y) | Out-Null; Start-Sleep -Milliseconds 900 }
function Click($x, $y) { Mouse $x $y; [Win]::mouse_event(2, 0, 0, 0, 0); Start-Sleep -Milliseconds 60; [Win]::mouse_event(4, 0, 0, 0, 0); Start-Sleep -Milliseconds 700 }
function Epoch { [DateTimeOffset]::UtcNow.ToUnixTimeSeconds() }
function Feed($pct, $left, $chat) {
  $script:json = @{ session_id = 'demo'; transcript_path = "$data\demo.jsonl"; model = @{ display_name = 'Opus 5.5' }
    context_window = @{ total_input_tokens = $chat; context_window_size = 1000000 }
    rate_limits = @{ five_hour = @{ used_percentage = $pct; resets_at = (Epoch) + $left }; seven_day = @{ used_percentage = 41.2; resets_at = (Epoch) + 200000 } }
  } | ConvertTo-Json -Depth 5 -Compress
  $command = (Get-Content $settings -Raw | ConvertFrom-Json).statusLine.command
  $out = $script:json | & 'C:\Program Files\Git\bin\bash.exe' -c $command
  Start-Sleep -Milliseconds 3200
  return $out
}

(New-Object -ComObject Shell.Application).MinimizeAll(); Start-Sleep 1
New-Item -ItemType Directory -Force (Split-Path $settings) | Out-Null
'{"theme":"dark","statusLine":{"type":"command","command":"cat | wc -c"}}' | Set-Content $settings -Encoding ascii
Mouse $mid 600
& "$Package\install.ps1"
Start-Sleep 3
Check 'app is running' (Get-Process ClaudeNotch)
Check 'other settings kept' ((Get-Content $settings -Raw | ConvertFrom-Json).theme -eq 'dark')

$out = Feed 68 3000 212000
Check 'previous status line still prints' ([int]("$out".Trim()) -gt 100)
$s = Get-Content "$data\status.json" -Raw | ConvertFrom-Json
Check 'limits saved through Git Bash' ($s.five_hour.used_percentage -eq 68 -and $s.chat_tokens -eq 212000)

# without a previous line it prints its own, also when Claude Code uses PowerShell
& "$data\app\claude-notch-status.exe" disconnect | Out-Null
Check 'disconnect restores the old line' ((Get-Content $settings -Raw | ConvertFrom-Json).statusLine.command -eq 'cat | wc -c')
'{"theme":"dark"}' | Set-Content $settings -Encoding ascii
& "$data\app\claude-notch-status.exe" connect | Out-Null
$command = (Get-Content $settings -Raw | ConvertFrom-Json).statusLine.command
Write-Host "command: $command"
$out = $json | powershell -NoProfile -Command $command
Check "own line through PowerShell: $out" ("$out" -match '^5h 68%, resets \d\d:\d\d \| chat 212K$')

# a user name with a space
$spaced = "$env:USERPROFILE\with space"; New-Item -ItemType Directory -Force $spaced | Out-Null
Copy-Item "$data\app\claude-notch-status.exe*" $spaced
& "$data\app\claude-notch-status.exe" disconnect | Out-Null
& "$spaced\claude-notch-status.exe" connect | Out-Null
$command = (Get-Content $settings -Raw | ConvertFrom-Json).statusLine.command
Write-Host "command: $command"
$viaBash = $json | & 'C:\Program Files\Git\bin\bash.exe' -c $command
$viaPs = $json | powershell -NoProfile -Command $command
Check "path with a space: bash '$viaBash', powershell '$viaPs'" ("$viaBash" -match '^5h 68%' -and "$viaPs" -match '^5h 68%')
& "$spaced\claude-notch-status.exe" disconnect | Out-Null
# what the command looks like when only the user name has a space
$viaBash = $json | & 'C:\Program Files\Git\bin\bash.exe' -c '~/AppData/Local/ClaudeUsageNotch/app/claude-notch-status.exe status'
$viaPs = $json | powershell -NoProfile -Command '~/AppData/Local/ClaudeUsageNotch/app/claude-notch-status.exe status'
Check "home shortcut: bash '$viaBash', powershell '$viaPs'" ("$viaBash" -match '^5h 68%' -and "$viaPs" -match '^5h 68%')
& "$data\app\claude-notch-status.exe" connect | Out-Null

# sample history for the bars and tips; a fresh stats run would replace it, so stop that one first
Start-Sleep 3
Write-Host "foreground: $([Win]::Front())"
Shot 'compact'
Mouse $mid 15; Start-Sleep 4
$start = (Epoch) + 3000 - 18000
$slots = 0.1, 6.2, 4.2, 3.2, 7.7, 1.7, 2.0, 0.1, 1.2 | ForEach-Object -Begin { $i = 0 } -Process { , @(($start + 60 + 1800 * $i++), [long]($_ * 1e6)) }
@{ generated_at = Epoch; slots = $slots; habits = @{ input = 1000; long = 620; returns = 24; reloaded = 2900000; prompts = 200; quick = 60; calls = 100; opus = 90 } } |
  ConvertTo-Json -Depth 5 | Set-Content "$data\stats.json" -Encoding ascii
Start-Sleep 3
Shot 'usage'
Click ($mid + 298) 47
Shot 'save'
Click ($mid + 273) 148
Check 'copy button' ((Get-Clipboard) -eq '/compact')
Mouse $mid 600; Start-Sleep 2

Feed 82 6000 310000 | Out-Null
Shot 'warning'
Click ($mid + 64) 134      # Later
Mouse $mid 600
Feed 100 3360 310000 | Out-Null
Shot 'limit'
Click $mid 143
[System.Windows.Forms.SendKeys]::SendWait('Fix the notch glow in extension.js'); Start-Sleep 1
Shot 'draft'
[System.Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1
Check 'draft saved' ((Get-Content "$data\notch.json" -Raw | ConvertFrom-Json).draft -eq 'Fix the notch glow in extension.js')
Click ($mid + 219) 194
Check 'notify saved' ((Get-Content "$data\notch.json" -Raw | ConvertFrom-Json).notify -gt 0)
Mouse $mid 600; Start-Sleep 2

# a maximised window: the notch shrinks to a thin strip
$np = Start-Process notepad -WindowStyle Maximized -PassThru; Start-Sleep 5
Shot 'tucked'
Stop-Process $np -Force -ErrorAction SilentlyContinue
Check 'still running' (Get-Process ClaudeNotch)

& "$data\app\uninstall.ps1"
Check 'uninstall removed everything' (-not (Test-Path $data) -and -not (Get-Process ClaudeNotch -ErrorAction SilentlyContinue))
$left = Get-Content $settings -Raw | ConvertFrom-Json
Check 'uninstall restored settings' ($left.theme -eq 'dark' -and -not $left.statusLine)
