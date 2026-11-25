param(
    [Parameter(Mandatory)][string]$Compiler,
    [Parameter(Mandatory)][string]$SdkDll,
    [Parameter(Mandatory)][string]$ConfigDirectory,
    [Parameter(Mandatory)][string]$Destination
)
$ErrorActionPreference = 'Stop'
$compilerPath = (Get-Command $Compiler).Source
$dllPath = (Resolve-Path -LiteralPath $SdkDll).Path
$configs = foreach ($name in 'dp_comm_config','dp_comm_config_head','dp_code_config') {
    Get-Item -LiteralPath (Join-Path $ConfigDirectory $name)
}
if (Test-Path -LiteralPath $Destination) { throw '请指定新的输出目录以保留现有 SDK。' }
$package = New-Item -ItemType Directory -Path $Destination
$configOutput = New-Item -ItemType Directory -Path (Join-Path $package.FullName 'tss')
& $compilerPath '-std=c++17' '-O2' '-static' '-municode' (Join-Path $PSScriptRoot 'session.cpp') '-o' (Join-Path $package.FullName 'session.exe')
if ($LASTEXITCODE -ne 0) { throw "32 位 SDK 会话程序构建失败，退出码 $LASTEXITCODE" }
Copy-Item -LiteralPath $dllPath -Destination (Join-Path $package.FullName 'libantisvrimport.dll')
foreach ($config in $configs) { Copy-Item -LiteralPath $config.FullName -Destination $configOutput.FullName }
