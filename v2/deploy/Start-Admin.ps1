#requires -Version 7.0
param(
    [Parameter(Mandatory)][ipaddress]$Server,
    [Parameter(Mandatory)][string]$Fingerprint
)
$ErrorActionPreference = 'Stop'
$pin = $Fingerprint.Replace(':','').Trim()
if ($pin -notmatch '^[a-fA-F0-9]{64}$' -or $Server.AddressFamily -ne 'InterNetwork' -or $Server.Equals([ipaddress]::Any)) {
    throw 'Feste IPv4-Adresse und SHA-256-Fingerabdruck erforderlich.'
}
$start = [Diagnostics.ProcessStartInfo]::new((Join-Path $PSScriptRoot 'DinoTame.Admin.exe'))
$start.UseShellExecute = $false
$start.WorkingDirectory = $PSScriptRoot
$start.Environment['DINOTAME_SERVER_IP'] = $Server.ToString()
$start.Environment['DINOTAME_SERVER_SHA256'] = $pin
$key = Read-Host 'Admin-Schlüssel' -MaskInput
if ($key -notmatch '^[a-fA-F0-9]{64}$') { throw '64-stelliger Admin-Schlüssel erwartet.' }
$start.Environment['DINOTAME_ADMIN_KEY'] = $key
try { $process = [Diagnostics.Process]::Start($start); $process.Dispose() }
finally { $start.Environment.Remove('DINOTAME_ADMIN_KEY') | Out-Null; $key = $null }
