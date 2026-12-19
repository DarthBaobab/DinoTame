# PowerShell 7, Windows, .NET 10 SDK
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
$oldKey = $env:DINOTAME_ADMIN_KEY
$server = $null
try {
    dotnet build DinoTame.slnx -c Debug
    if ($LASTEXITCODE) { throw 'Build fehlgeschlagen' }
    dotnet run --no-build --project DinoTame.Tests
    if ($LASTEXITCODE) { throw 'Regeltest fehlgeschlagen' }
    $env:DINOTAME_ADMIN_KEY = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    $server = Start-Process -FilePath dotnet -ArgumentList 'DinoTame.Server/bin/Debug/net10.0/DinoTame.Server.dll' -WindowStyle Hidden -PassThru
    $headers = @{ Authorization = "Bearer $env:DINOTAME_ADMIN_KEY" }
    $ready = $false
    for ($i=0; $i -lt 50; $i++) {
        if ($server.HasExited) { throw 'Server beendet. Ist Port 5178 bereits belegt?' }
        try {
            $null = Invoke-RestMethod -Uri 'http://127.0.0.1:5178/settings' -Headers $headers -TimeoutSec 1
            $ready = $true
            break
        } catch { Start-Sleep -Milliseconds 200 }
    }
    if (!$ready) { throw 'Server nicht erreichbar' }
    dotnet run --project DinoTame.Admin --no-build
    if ($LASTEXITCODE) { throw 'Admin konnte nicht gestartet werden' }
} finally {
    if ($server -and !$server.HasExited) { $server.Kill() }
    $env:DINOTAME_ADMIN_KEY = $oldKey
    Pop-Location
}
