# Builds the zip people download: ClaudeUsageNotch-windows.zip
$ErrorActionPreference = 'Stop'
$out = Join-Path $PSScriptRoot 'bin\ClaudeUsageNotch'
Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $out | Out-Null
foreach ($p in 'ClaudeNotch', 'Status') {
  dotnet build (Join-Path $PSScriptRoot $p) -c Release
  if ($LASTEXITCODE) { throw "$p did not build" }
  Copy-Item (Join-Path $PSScriptRoot "$p\bin\Release\net48\*") $out -Include '*.exe', '*.config'
}
Copy-Item (Join-Path $PSScriptRoot '*install.ps1'), (Join-Path $PSScriptRoot '..\LICENSE') $out
Compress-Archive "$out\*" (Join-Path $PSScriptRoot 'bin\ClaudeUsageNotch-windows.zip') -Force
