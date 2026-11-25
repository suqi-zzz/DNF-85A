param([switch]$Client,[switch]$Restart,[switch]$Deploy,[switch]$NoClientCompat,[string]$Account='codex85')
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$runtime=Join-Path $root 'runtime85'
$stateFile=Join-Path $root '_tmp\native-session.json'
$state=if(Test-Path -LiteralPath $stateFile){Get-Content -Raw -LiteralPath $stateFile|ConvertFrom-Json}else{[pscustomobject]@{serverPid=0;clientPid=0;testControl='user-manual'}}
$gamePath='D:\网单\DNF\85A\DNF\Run\DNF.exe'
$runningGames=@(Get-CimInstance Win32_Process|Where-Object {$_.Name -eq 'DNF.exe' -and $_.ExecutablePath -eq $gamePath})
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
        $relative=[IO.Path]::GetRelativePath($output,$item.FullName)
        $destination=Join-Path $runtime $relative
        New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
        Copy-Item -LiteralPath $item.FullName -Destination $destination -Force -ErrorAction Stop
    }
}
if(!$serverProcess){
    $serverProcess=Start-Process -FilePath (Get-Command dotnet).Source -ArgumentList 'Native85Server.dll --serve ./Data/Pvf/Script.pvf' -WorkingDirectory $runtime -RedirectStandardOutput (Join-Path $root '_tmp\native-server-stdout.log') -RedirectStandardError (Join-Path $root '_tmp\native-server-stderr.log') -WindowStyle Hidden -PassThru
    $state.serverPid=$serverProcess.Id
    $state|Add-Member -NotePropertyName serverStartTicks -NotePropertyValue $serverProcess.StartTime.ToUniversalTime().Ticks -Force
    $state|Add-Member -NotePropertyName runtime -NotePropertyValue $runtime -Force
    Save-State
}
$ready=$false
for($i=0;$i -lt 40;$i++){
    if($serverProcess.HasExited){throw (Get-Content -Raw -LiteralPath (Join-Path $root '_tmp\native-server-stderr.log'))}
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
    $arguments="1?127.0.0.1?7001?$Account`?0:00000000000000000000000000000000:0:0:0?1?0?0?20?1?0?0?0?0?0?47316030"
    $gameProcess=Start-Process -FilePath $gamePath -ArgumentList $arguments -WorkingDirectory (Split-Path -Parent $gamePath) -PassThru
    $state.clientPid=$gameProcess.Id
    $state|Add-Member -NotePropertyName clientStartTicks -NotePropertyValue $gameProcess.StartTime.ToUniversalTime().Ticks -Force
    Save-State
    if(!$NoClientCompat){
        $compatOut=Join-Path $root '_tmp\native-client-compat-stdout.log'
        $compatErr=Join-Path $root '_tmp\native-client-compat-stderr.log'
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
}
$state|Add-Member -NotePropertyName updated -NotePropertyValue (Get-Date -Format o) -Force
Save-State
$state|ConvertTo-Json -Compress
