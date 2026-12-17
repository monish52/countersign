# Starts Countersign: the server (with the screens) and the practice bench box. Press Ctrl+C to stop both.
# Needs the .NET 10 SDK and Docker, for the Postgres database. Node.js is needed to build the screens: the first time, and after they change.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$built = Get-Item 'src/Countersign.Server/wwwroot/index.html' -ErrorAction SilentlyContinue
$newest = Get-ChildItem 'web/src' -Recurse -File | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $built -or $newest.LastWriteTime -gt $built.LastWriteTime) {
    Write-Host 'Building the screens...'
    npm --prefix web install --no-fund --no-audit
    npm --prefix web run build
    if ($LASTEXITCODE -ne 0) { throw 'The screens did not build. See the messages above.' }
}
Write-Host 'Starting the database...'
docker compose up -d --wait db
if ($LASTEXITCODE -ne 0) { throw 'The database did not start. Is Docker running?' }
Write-Host 'Building the programs...'
dotnet build Countersign.slnx -v quiet -nologo
if ($LASTEXITCODE -ne 0) { throw 'The build failed. See the messages above.' }

$server = Start-Process dotnet -ArgumentList 'run', '--no-build', '--project', 'src/Countersign.Server' -NoNewWindow -PassThru
$box = $null
try {
    Write-Host 'Setting up the practice lab...'
    $ready = $false
    foreach ($i in 1..120) {
        try { Invoke-RestMethod 'http://localhost:5200/api/people' | Out-Null; $ready = $true; break } catch { Start-Sleep -Milliseconds 500 }
    }
    if (-not $ready) { throw 'The server did not start. Is something else using port 5200?' }
    $box = Start-Process dotnet -ArgumentList 'run', '--no-build', '--project', 'src/Countersign.Box' -NoNewWindow -PassThru
    Start-Process 'http://localhost:5200'
    Write-Host 'Countersign is open at http://localhost:5200. Every practice PIN is 1234. Press Ctrl+C here to stop.'
    Wait-Process -Id $server.Id
}
finally {
    foreach ($p in $server, $box) { if ($p -and -not $p.HasExited) { taskkill /T /F /PID $p.Id | Out-Null } }
}
