param([switch]$Client,[switch]$Restart,[switch]$Deploy,[switch]$NoClientCompat,[string]$Account='codex85',[string]$ClientPath)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$runtime=Join-Path $root 'runtime85'
$sessionDirectory=Join-Path $root '_tmp'
if ($env:DNF85_TEST_RUNTIME) {
    $runtime=(Resolve-Path -LiteralPath $env:DNF85_TEST_RUNTIME).Path
    $testRoot = $sessionDirectory.TrimEnd('\') + '\'
    if (!$runtime.StartsWith($testRoot, [StringComparison]::OrdinalIgnoreCase)) {
        throw '隔离运行目录须位于工作区 _tmp 内。'
    }
    $sessionDirectory=$runtime
    # The optional local client helper supports the installed runtime session.
    $NoClientCompat=$true
}
$stateFile=Join-Path $sessionDirectory 'native-session.json'
$state=if(Test-Path -LiteralPath $stateFile){Get-Content -Raw -LiteralPath $stateFile|ConvertFrom-Json}else{[pscustomobject]@{serverPid=0;clientPid=0;testControl='user-manual'}}
$gamePath = Join-Path (Split-Path -Parent $runtime) 'Run\DNF.exe'
if ($env:DNF85_CLIENT_PATH) { $gamePath = [IO.Path]::GetFullPath($env:DNF85_CLIENT_PATH) }
$installedGame=$gamePath
if ($ClientPath) {
    $image=Get-Item -LiteralPath $ClientPath
    if ($image.PSIsContainer -or $image.Name -ne 'DNF.exe') { throw '请指定台服客户端的 DNF.exe 文件。' }
    if (!(Test-Path -LiteralPath (Join-Path $image.DirectoryName 'Script.pvf') -PathType Leaf)) { throw '请指定包含 Script.pvf 的客户端目录内的主程序。' }
    $gamePath=$image.FullName
    $Client=$true
    $NoClientCompat=$true
}
if ($Client -and !(Test-Path -LiteralPath $gamePath -PathType Leaf)) {
    throw "未找到客户端：$gamePath。请指定 -ClientPath 或 DNF85_CLIENT_PATH。"
}
$runningGames=@(Get-CimInstance Win32_Process -Filter "Name='DNF.exe' OR Name='DNF1.exe'" | Where-Object {
    $_.ExecutablePath -in @($gamePath,$installedGame) -or ($_.ProcessId -eq $state.clientPid -and $_.ExecutablePath -eq $state.clientImage)
})
if(($Restart -or $Deploy) -and $runningGames.Count){throw '客户端正在人工测试，不能覆盖或重启服务端。'}
function Save-State {$state|ConvertTo-Json|Set-Content -LiteralPath $stateFile -Encoding utf8}
$serverProcess = if ($state.serverPid) { Get-Process -Id $state.serverPid -ErrorAction SilentlyContinue }
if ($serverProcess -and ($serverProcess.ProcessName -ne 'dotnet' -or
    $serverProcess.StartTime.ToUniversalTime().Ticks -ne $state.serverStartTicks)) {
    # Windows can assign a saved PID to a different process after exit or reboot.
    if ($Deploy -or $Restart) { throw '服务端 PID 身份不符' }
    $serverProcess = $null
}
if($Restart -and $serverProcess){
    $serverProcess.Kill()
    $serverProcess.WaitForExit()
    $serverProcess=$null
    $state.serverPid=0;Save-State
}
if($Deploy){
    if($serverProcess){throw '运行中的独立服务端尚未停止'}
    $output=Join-Path $root 'src\Native85Server\bin\Release\net10.0'
    if(!(Test-Path -LiteralPath (Join-Path $output 'Native85Server.dll'))){throw '请先构建独立 Native85Server'}
    # Copy files by their build-relative path. Copying an existing directory
    # to its own destination otherwise produces runtimes/runtimes on redeploy.
    foreach($item in Get-ChildItem -LiteralPath $output -File -Recurse){
        $relative=$item.FullName.Substring($output.Length + 1)
        $destination=Join-Path $runtime $relative
        New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
        Copy-Item -LiteralPath $item.FullName -Destination $destination -Force -ErrorAction Stop
    }
}
if(!$serverProcess){
    $serverProcess=Start-Process -FilePath (Get-Command dotnet).Source -ArgumentList 'Native85Server.dll --serve ./Data/Pvf/Script.pvf' -WorkingDirectory $runtime -RedirectStandardOutput (Join-Path $sessionDirectory 'native-server-stdout.log') -RedirectStandardError (Join-Path $sessionDirectory 'native-server-stderr.log') -WindowStyle Hidden -PassThru
    $state.serverPid=$serverProcess.Id
    $state|Add-Member -NotePropertyName serverStartTicks -NotePropertyValue $serverProcess.StartTime.ToUniversalTime().Ticks -Force
    $state|Add-Member -NotePropertyName runtime -NotePropertyValue $runtime -Force
    Save-State
}
$ready=$false
for($i=0;$i -lt 40;$i++){
    if($serverProcess.HasExited){throw (Get-Content -Raw -LiteralPath (Join-Path $sessionDirectory 'native-server-stderr.log'))}
    $logFile=Get-Item -LiteralPath (Join-Path $runtime 'logs\server.log') -ErrorAction SilentlyContinue
    if($logFile -and $logFile.LastWriteTimeUtc -ge $serverProcess.StartTime.ToUniversalTime() -and
        (Select-String -LiteralPath $logFile.FullName -Pattern 'READY native85-only' -Quiet)){
        $ready=$true
        break
    }
    Start-Sleep -Seconds 1
}
if(!$ready){throw '独立服务端未达到 READY 状态'}
if($Client){
    if($Account -notmatch '^[A-Za-z0-9_-]{1,20}$'){throw '本地账号标识无效'}
    if($runningGames.Count){throw '游戏客户端已经运行，不重复启动'}
    $portMatch = Select-String -LiteralPath $logFile.FullName -Pattern 'READY native85-only .*channel-port=(\d+)\b' | Select-Object -Last 1
    if (!$portMatch) { throw '当前服务端就绪记录中缺少频道目录端口。' }
    $directoryPort = $portMatch.Matches[0].Groups[1].Value
    $directoryIp = if ($portMatch.Line -match '\bchannel-ip=(\S+)') { $Matches[1] } else { '127.0.0.1' }
    $arguments="1?${directoryIp}?${directoryPort}?$Account`?0:00000000000000000000000000000000:0:0:0?1?0?0?20?1?0?0?0?0?0?47316030"
    $gameProcess=Start-Process -FilePath $gamePath -ArgumentList $arguments -WorkingDirectory (Split-Path -Parent $gamePath) -PassThru
    $state.clientPid=$gameProcess.Id
    $state|Add-Member -NotePropertyName clientImage -NotePropertyValue $gamePath -Force
    $state|Add-Member -NotePropertyName clientStartTicks -NotePropertyValue $gameProcess.StartTime.ToUniversalTime().Ticks -Force
    Save-State
    if(!$NoClientCompat){
        $compatOut=Join-Path $sessionDirectory 'native-client-compat-stdout.log'
        $compatErr=Join-Path $sessionDirectory 'native-client-compat-stderr.log'
        $compatArgs='"'+(Join-Path $PSScriptRoot 'native_client_compat.py')+'" --state "'+$stateFile+'"'
        if (Select-String -LiteralPath $logFile.FullName -Pattern 'READY native85-only .* sdk-configured=True' -Quiet) {
            $compatArgs += ' --native-server-dproto'
        }
        $compatProcess=Start-Process -FilePath (Get-Command python).Source -ArgumentList $compatArgs -WorkingDirectory $root -WindowStyle Hidden -RedirectStandardOutput $compatOut -RedirectStandardError $compatErr -PassThru
        $state|Add-Member -NotePropertyName compatPid -NotePropertyValue $compatProcess.Id -Force
        $state|Add-Member -NotePropertyName compatStartTicks -NotePropertyValue $compatProcess.StartTime.ToUniversalTime().Ticks -Force
        Save-State
        $compatReady=$false
        for($i=0;$i -lt 30;$i++){
            if($compatProcess.HasExited){throw ('本地角色列表兼容层启动失败：'+(Get-Content -Raw -LiteralPath $compatErr))}
            $compatLog=Get-Content -Raw -LiteralPath $compatOut -ErrorAction SilentlyContinue
            if($compatLog -match '"ready": true'){$compatReady=$true;break}
            Start-Sleep -Milliseconds 250
        }
        if(!$compatReady){throw '本地角色列表兼容层未就绪；请检查日志'}
    }
    try {
        $origin = & (Join-Path $PSScriptRoot 'get-client-origin.ps1') -ImagePath $gameProcess.Path -ClientProcessId $gameProcess.Id -ServerPvf (Join-Path $runtime 'Data\Pvf\Script.pvf')
        $origin | Add-Member -NotePropertyName clientPid -NotePropertyValue $gameProcess.Id
        $origin | Add-Member -NotePropertyName time -NotePropertyValue (Get-Date -Format o)
        $origin | Add-Member -NotePropertyName clientCompatRequested -NotePropertyValue (!$NoClientCompat)
        $origin | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $sessionDirectory "client-origin-$($gameProcess.Id).json") -Encoding utf8
    }
    catch { Write-Warning "本次客户端来源未核实：$_" }
}
$state|Add-Member -NotePropertyName updated -NotePropertyValue (Get-Date -Format o) -Force
Save-State
$state|ConvertTo-Json -Compress
