$ErrorActionPreference = 'Continue'
$serverLog = 'D:\Users\苏柒\Documents\DSH工作区\DOF\85A模拟端\_tmp\probe-85a\server.log'
$before = (Get-Content $serverLog -ErrorAction SilentlyContinue).Count
Write-Host "server.log lines before: $before"

$exe = 'D:\网单\DNF\85A\DNF\Run\DNF.exe'
$workDir = 'D:\网单\DNF\85A\DNF\Run'
$ticket = '0:00000000000000000000000000000000:0:0:0'
$argLine = "1?127.0.0.1?7001?testuser?${ticket}?1?0?0?20?1?0?0?0?0?0?47316030"
Write-Host "args: $argLine"

$p = Start-Process -FilePath $exe -ArgumentList $argLine -WorkingDirectory $workDir -PassThru
Write-Host "started pid=$($p.Id)"

Start-Sleep -Seconds 10
$p.Refresh()
if ($p.HasExited) {
    Write-Host "EXITED code=0x{0:X8} ({1})" -f $p.ExitCode, $p.ExitCode
} else {
    Write-Host "STILL RUNNING pid=$($p.Id) title=$($p.MainWindowTitle)"
}

Write-Host "`n=== new server.log lines ==="
$after = (Get-Content $serverLog -ErrorAction SilentlyContinue).Count
Write-Host "lines after: $after (+$($after - $before))"
if ($after -gt $before) {
    Get-Content $serverLog | Select-Object -Skip $before | ForEach-Object { Write-Host $_ }
}
