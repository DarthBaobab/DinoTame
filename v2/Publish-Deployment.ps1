# PowerShell 7, Windows, .NET 10 SDK
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $out = Join-Path $PSScriptRoot ('publish/' + [guid]::NewGuid().ToString('N'))
    $package = New-Item -ItemType Directory -Path "$out/linux" -Force
    dotnet publish DinoTame.Server -c Release -p:UseAppHost=false -o "$package/server"
    if ($LASTEXITCODE) { throw 'Server-Publish fehlgeschlagen' }
    if (!(Test-Path "$package/server/runtimes/linux-x64/native/libe_sqlite3.so")) { throw 'Linux SQLite fehlt' }
    foreach ($name in 'install.sh','dinotame.service') {
        $content = [IO.File]::ReadAllText("$PSScriptRoot/deploy/$name").Replace("`r`n", "`n")
        [IO.File]::WriteAllText("$package/$name", $content)
    }
    tar.exe -czf "$out/dinotame-linux.tar.gz" -C $package.FullName server install.sh dinotame.service
    if ($LASTEXITCODE) { throw 'Archivierung fehlgeschlagen' }
    dotnet publish DinoTame.Admin -c Release -o "$out/admin"
    if ($LASTEXITCODE) { throw 'Admin-Publish fehlgeschlagen' }
    Copy-Item deploy/Start-Admin.ps1 "$out/admin/"
    Copy-Item deploy/README.md "$out/"
    dotnet publish DinoTame.Viewer -c Release -r linux-x64 --self-contained false -p:UseAppHost=false -o "$package/viewer"
    if ($LASTEXITCODE) { throw 'Viewer-Publish fehlgeschlagen' }
    foreach ($name in 'dinotame-viewer.service','viewer.env.example','Viewer.md') {
        $content = [IO.File]::ReadAllText("$PSScriptRoot/deploy/$name").Replace("`r`n", "`n")
        [IO.File]::WriteAllText("$package/$name", $content)
    }
    Copy-Item deploy/Viewer.md "$out/"
    tar.exe -czf "$out/dinotame-viewer-linux-x64.tar.gz" -C $package.FullName viewer dinotame-viewer.service viewer.env.example Viewer.md
    if ($LASTEXITCODE) { throw 'Viewer-Archivierung fehlgeschlagen' }
    Write-Host "Paket und Windows-Administration unter $out"
} finally { Pop-Location }
