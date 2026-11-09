$ErrorActionPreference = 'Continue'
$run = 'D:\网单\DNF\85A\DNF\Run'
$srvLog = 'D:\Users\苏柒\Documents\DSH工作区\DOF\85A模拟端\_tmp\probe-85a\server.log'
$clientLog = Join-Path $run 'DNFServer.log'

$srvBefore = (Get-Content $srvLog -ErrorAction SilentlyContinue).Count
if (Test-Path $clientLog) { Remove-Item $clientLog -Force }
Write-Host "server.log before: $srvBefore"

$p = Start-Process -FilePath (Join-Path $run 'DNF.exe') -WorkingDirectory $run -PassThru
Write-Host "started pid=$($p.Id)"

Start-Sleep -Seconds 18
$p.Refresh()
Write-Host "state: exited=$($p.HasExited) title=$($p.MainWindowTitle)"

Write-Host "`n=== DNF.exe TCP connections ==="
Get-NetTCPConnection -OwningProcess $p.Id -ErrorAction SilentlyContinue | Select-Object LocalPort,RemoteAddress,RemotePort,State | Format-Table -AutoSize

Write-Host "=== DNFServer.log (client side) ==="
if (Test-Path $clientLog) { Get-Content $clientLog } else { Write-Host "NOT CREATED -- hook DLL was not loaded" }

Write-Host "`n=== DNFServer_Connection.log ==="
$connLog = Join-Path $run 'DNFServer_Connection.log'
if (Test-Path $connLog) { Get-Content $connLog } else { Write-Host "not created" }

Write-Host "`n=== server.log new lines ==="
$srvAfter = (Get-Content $srvLog -ErrorAction SilentlyContinue).Count
Write-Host "after: $srvAfter (+$($srvAfter - $srvBefore))"
if ($srvAfter -gt $srvBefore) { Get-Content $srvLog | Select-Object -Skip $srvBefore | ForEach-Object { Write-Host $_ } }

if (-not $p.HasExited) { $p.CloseMainWindow() | Out-Null; Start-Sleep -Seconds 3; if (-not $p.HasExited) { $p.Kill() } }
Write-Host "`ncleanup done"
