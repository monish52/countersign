# Starts Relay. Press Ctrl+C to stop.
# Needs the .NET 10 SDK. Node.js is needed to build the screens: the first time, and after they change.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$built = Get-Item 'src/Relay/wwwroot/index.html' -ErrorAction SilentlyContinue
$newest = Get-ChildItem 'web/src' -Recurse -File | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $built -or $newest.LastWriteTime -gt $built.LastWriteTime) {
    Write-Host 'Building the screens...'
    npm --prefix web install --no-fund --no-audit
    npm --prefix web run build
    if ($LASTEXITCODE -ne 0) { throw 'The screens could not be built. See the messages above.' }
}
Write-Host 'Building the program...'
dotnet build Relay.slnx -v quiet -nologo
if ($LASTEXITCODE -ne 0) { throw 'The build failed. See the messages above.' }

$server = Start-Process dotnet -ArgumentList 'run', '--no-build', '--project', 'src/Relay' -NoNewWindow -PassThru
try {
    $ready = $false
    foreach ($i in 1..60) {
        try { Invoke-RestMethod 'http://localhost:5210/api/recipes' | Out-Null; $ready = $true; break } catch { Start-Sleep -Milliseconds 500 }
    }
    if (-not $ready) { throw 'Relay did not start. Is something else using port 5210?' }
    Start-Process 'http://localhost:5210'
    Write-Host 'Relay is open at http://localhost:5210. Press Ctrl+C here to stop.'
    Wait-Process -Id $server.Id
}
finally { if (-not $server.HasExited) { taskkill /T /F /PID $server.Id | Out-Null } }
