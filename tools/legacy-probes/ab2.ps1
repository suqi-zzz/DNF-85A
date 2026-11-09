param(
    [string]$Groups = "",
    [string]$ScriptEmpty = "",
    [string]$Limit = "",
    [string]$Tag = "t"
)
$ErrorActionPreference = 'Continue'
$p = 'D:\Users\苏柒\Documents\DSH工作区\DOF\85A模拟端\_tmp'
$run = 'D:\网单\DNF\85A\DNF\Run'

Get-Process -Name DfoServer,DNF -ErrorAction SilentlyContinue | ForEach-Object { $_.Kill() }
Start-Sleep -Seconds 2

Remove-Item Env:DFO_FORMAT,Env:DFO_GROUP_NAME,Env:DFO_GROUPS,Env:DFO_CHANNEL_LIMIT,Env:DFO_SCRIPT_EMPTY,Env:DFO_EXPERIMENT_A -ErrorAction SilentlyContinue
$env:DFO_ADVERTISE_LOOPBACK = '1'
if ($Groups) { $env:DFO_GROUPS = $Groups }
if ($ScriptEmpty -eq '1') { $env:DFO_SCRIPT_EMPTY = '1' }
if ($Limit) { $env:DFO_CHANNEL_LIMIT = $Limit }

if (Test-Path "$p\probe-85a\server.log") { Remove-Item "$p\probe-85a\server.log" -Force }
$srv = Start-Process "$p\probe-85a\DfoServer.exe" -ArgumentList '--server-ip 127.0.0.1' -WorkingDirectory "$p\probe-85a" -RedirectStandardOutput "$p\probe-85a\probe-stdout.log" -RedirectStandardError "$p\probe-85a\probe-stderr.log" -PassThru -WindowStyle Hidden
Start-Sleep -Seconds 17

$before = (Get-Date).AddSeconds(-2)
$argLine = "1?127.0.0.1?7001?testuser?0:00000000000000000000000000000000:0:0:0?1?0?0?20?1?0?0?0?0?0?47316030"
$c = Start-Process (Join-Path $run 'DNF.exe') -ArgumentList $argLine -WorkingDirectory $run -PassThru
Start-Sleep -Seconds 24
$c.Refresh()

$crashed = $false
try {
    $ev = Get-WinEvent -FilterHashtable @{LogName='Application'; StartTime=$before; Id=1000} -ErrorAction SilentlyContinue |
          Where-Object { $_.Message -match 'DNF\.exe' } | Select-Object -First 1
    if ($ev) { $crashed = $true }
} catch { }

# 连接时长（从客户端日志读）
$connDur = ''
$cl = Join-Path $run 'DNFServer_Connection.log'
if (Test-Path $cl) {
    $line = Get-Content $cl -Tail 20 | Where-Object { $_ -match 'Disconnected by (\w+).*Duration: (\d+)ms' } | Select-Object -Last 1
    if ($line) { $connDur = $line.Trim() }
}
$log = ''
if (Test-Path "$p\probe-85a\server.log") { $log = ((Get-Content "$p\probe-85a\server.log" -Tail 3) -join ' | ') }

Write-Host ("RESULT tag={0} groups='{1}' scriptEmpty={2} limit={3} crashed={4} alive={5}" -f $Tag,$Groups,$ScriptEmpty,$Limit,$crashed,(-not $c.HasExited))
Write-Host ("  conn: " + $connDur)
