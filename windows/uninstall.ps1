# Removes Claude Usage Notch and puts the previous Claude Code status line back.
$ErrorActionPreference = 'Stop'
$data = Join-Path $env:LOCALAPPDATA 'ClaudeUsageNotch'
Get-Process ClaudeNotch -ErrorAction SilentlyContinue | Stop-Process -Force -PassThru | Wait-Process
$status = Join-Path $data 'app\claude-notch-status.exe'
if (Test-Path $status) {
  & $status disconnect
  if ($LASTEXITCODE) { throw 'Could not change the Claude Code settings. Nothing was removed.' }
}
Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' ClaudeUsageNotch -ErrorAction SilentlyContinue
Set-Location $env:TEMP
Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue
Write-Host 'Removed.'
