# Installs Claude Usage Notch for the current user. No administrator rights needed.
$ErrorActionPreference = 'Stop'
$app = Join-Path $env:LOCALAPPDATA 'ClaudeUsageNotch\app'
foreach ($f in 'ClaudeNotch.exe', 'claude-notch-status.exe') {
  if (-not (Test-Path (Join-Path $PSScriptRoot $f))) { throw "$f is missing. Extract the whole zip first." }
}
Get-Process ClaudeNotch -ErrorAction SilentlyContinue | Stop-Process -Force -PassThru | Wait-Process
New-Item -ItemType Directory -Force $app | Out-Null
Copy-Item (Join-Path $PSScriptRoot '*') $app -Include '*.exe', '*.config', 'uninstall.ps1' -Force
Get-ChildItem $app | Unblock-File
& (Join-Path $app 'claude-notch-status.exe') connect
if ($LASTEXITCODE) { throw 'Could not connect to Claude Code.' }
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if (-not (Test-Path $run)) { New-Item $run -Force | Out-Null }   # missing on a new account
Set-ItemProperty $run ClaudeUsageNotch "`"$app\ClaudeNotch.exe`""
Start-Process (Join-Path $app 'ClaudeNotch.exe')
Write-Host 'Installed. Start Claude Code in a terminal and the notch appears at the top of the screen.'
