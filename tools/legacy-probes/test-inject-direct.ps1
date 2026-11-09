$ErrorActionPreference = 'Continue'
$dir = 'D:\网单\DNF\85A汉化客户端(修复输入法问题)'
$log = Join-Path $dir 'DNFServer.log'
$before = (Get-Content $log -ErrorAction SilentlyContinue).Count
Write-Host "DNFServer.log lines before: $before"

$p = Start-Process -FilePath (Join-Path $dir 'DNF.exe') -WorkingDirectory $dir -PassThru
Write-Host "started pid=$($p.Id)"

Start-Sleep -Seconds 12
$p.Refresh()
if ($p.HasExited) { Write-Host "EXITED code=$($p.ExitCode)" } else { Write-Host "ALIVE title=$($p.MainWindowTitle)" }

Write-Host "`n=== DNF.exe TCP connections ==="
Get-NetTCPConnection -OwningProcess $p.Id -ErrorAction SilentlyContinue | Select-Object LocalPort,RemoteAddress,RemotePort,State | Format-Table -AutoSize

$after = (Get-Content $log -ErrorAction SilentlyContinue).Count
Write-Host "DNFServer.log lines after: $after (+$($after - $before))"
if ($after -gt $before) { Get-Content $log | Select-Object -Skip $before | ForEach-Object { Write-Host $_ } }

# cleanup
if (-not $p.HasExited) { $p.CloseMainWindow() | Out-Null; Start-Sleep -Seconds 3; if (-not $p.HasExited) { $p.Kill() } }
Write-Host "cleanup done"
