param(
    [string]$GroupName = "1",
    [string]$Format = "1",
    [string]$Limit = "1",
    [string]$Tag = "test"
)
$ErrorActionPreference = 'Continue'
$p = 'D:\Users\苏柒\Documents\DSH工作区\DOF\85A模拟端\_tmp'
$run = 'D:\网单\DNF\85A\DNF\Run'

Get-Process -Name DfoServer,DNF -ErrorAction SilentlyContinue | ForEach-Object { $_.Kill() }
Start-Sleep -Seconds 2

$env:DFO_ADVERTISE_LOOPBACK = '1'
if ($GroupName) { $env:DFO_GROUP_NAME = $GroupName } else { Remove-Item Env:DFO_GROUP_NAME -ErrorAction SilentlyContinue }
if ($Format -eq '12') { $env:DFO_FORMAT = '12' } else { Remove-Item Env:DFO_FORMAT -ErrorAction SilentlyContinue }
if ($Limit) { $env:DFO_CHANNEL_LIMIT = $Limit } else { Remove-Item Env:DFO_CHANNEL_LIMIT -ErrorAction SilentlyContinue }

if (Test-Path "$p\probe-85a\server.log") { Remove-Item "$p\probe-85a\server.log" -Force }
$srv = Start-Process "$p\probe-85a\DfoServer.exe" -ArgumentList '--server-ip 127.0.0.1' -WorkingDirectory "$p\probe-85a" -RedirectStandardOutput "$p\probe-85a\probe-stdout.log" -RedirectStandardError "$p\probe-85a\probe-stderr.log" -PassThru -WindowStyle Hidden
Start-Sleep -Seconds 17

$before = (Get-Date).AddSeconds(-2)
$argLine = "1?127.0.0.1?7001?testuser?0:00000000000000000000000000000000:0:0:0?1?0?0?20?1?0?0?0?0?0?47316030"
$c = Start-Process (Join-Path $run 'DNF.exe') -ArgumentList $argLine -WorkingDirectory $run -PassThru
Start-Sleep -Seconds 24
$c.Refresh()

$crashed = $false
$crashInfo = ''
try {
    $ev = Get-WinEvent -FilterHashtable @{LogName='Application'; StartTime=$before; Id=1000} -ErrorAction SilentlyContinue |
          Where-Object { $_.Message -match 'DNF\.exe' } | Select-Object -First 1
    if ($ev) {
        $crashed = $true
        $m = $ev.Message
        $code = ([regex]::Match($m, '异常代码：\s*(\S+)')).Groups[1].Value
        $off  = ([regex]::Match($m, '错误偏移：\s*(\S+)')).Groups[1].Value
        $crashInfo = "code=$code offset=$off"
    }
} catch { }

$log = ''
if (Test-Path "$p\probe-85a\server.log") {
    $log = (Get-Content "$p\probe-85a\server.log" -Tail 4) -join ' | '
}
Write-Host ("RESULT tag={0} group={1} format={2} limit={3} crashed={4} alive={5} {6}" -f $Tag,$GroupName,$Format,$Limit,$crashed,(-not $c.HasExited),$crashInfo)
if ($crashed) { Write-Host "  server: $log" }
