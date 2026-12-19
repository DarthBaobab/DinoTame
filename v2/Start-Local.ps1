# PowerShell 7, Windows, .NET 10 SDK
param([switch]$EnableStreamerBot, [switch]$EnableTwitch)
$ErrorActionPreference = 'Stop'
if ($env:DINOTAME_SERVER_IP -or $env:DINOTAME_SERVER_SHA256 -or $env:DINOTAME_ADMIN_BIND -or $env:DINOTAME_ADMIN_PC -or $env:DINOTAME_TLS_DIR) {
    throw 'Lokalen Test ohne Remote-Konfiguration starten.'
}
Push-Location $PSScriptRoot
$oldKey = $env:DINOTAME_ADMIN_KEY
$oldImportKey = $env:DINOTAME_STREAMERBOT_KEY
$oldTwitchEnabled = $env:DINOTAME_TWITCH_ENABLED
$server = $null
try {
    dotnet build DinoTame.slnx -c Debug
    if ($LASTEXITCODE) { throw 'Build fehlgeschlagen' }
    dotnet run --no-build --project DinoTame.Tests
    if ($LASTEXITCODE) { throw 'Regel-, Administrations- oder Speichertest fehlgeschlagen' }
    $env:DINOTAME_ADMIN_KEY = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    $env:DINOTAME_STREAMERBOT_KEY = $null
    $env:DINOTAME_TWITCH_ENABLED = if ($EnableTwitch) { '1' } else { $null }
    if ($EnableStreamerBot) {
        $keyFile = Join-Path $PSScriptRoot 'data/streamerbot.key'
        if (!(Test-Path -LiteralPath $keyFile)) {
            New-Item -ItemType Directory -Path (Split-Path -Parent $keyFile) -Force | Out-Null
            [IO.File]::WriteAllText($keyFile, [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)))
        }
        $env:DINOTAME_STREAMERBOT_KEY = (Get-Content -Raw -LiteralPath $keyFile).Trim()
        if ($env:DINOTAME_STREAMERBOT_KEY.Length -lt 32) { throw 'Streamer.bot-Schlüsseldatei ist ungültig.' }
        Write-Host "Streamer.bot-Import aktiviert. Schlüsseldatei: $keyFile"
    }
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
    $env:DINOTAME_STREAMERBOT_KEY = $oldImportKey
    $env:DINOTAME_TWITCH_ENABLED = $oldTwitchEnabled
    Pop-Location
}
