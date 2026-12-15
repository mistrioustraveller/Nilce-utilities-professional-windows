param([Parameter(Mandatory)][string]$Path)
$ErrorActionPreference = 'Stop'
$bytes = [IO.File]::ReadAllBytes((Resolve-Path $Path))
if ($bytes.Length -lt 1MB) { throw "Installer is suspiciously small: $($bytes.Length) bytes" }
# A Windows executable starts with 'MZ'; a renamed ZIP starts with 'PK'.
if ($bytes[0] -ne 0x4D -or $bytes[1] -ne 0x5A) { throw "Not a Windows executable (missing MZ header)" }
Write-Host "OK: PE executable, $([math]::Round($bytes.Length/1MB,1)) MB"
