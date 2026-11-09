param([string]$Compiler)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$workspace=Split-Path -Parent $root
if(!$Compiler){$Compiler=Join-Path $workspace '_tmp\toolchain\w64devkit\bin\g++.exe'}
if(!(Test-Path -LiteralPath $Compiler)){throw "Compiler not found: $Compiler"}
$env:TEMP='D:\devtools\tmp\codex85-native'
$env:TMP=$env:TEMP
if(!(Test-Path -LiteralPath $env:TEMP)){New-Item -ItemType Directory -Path $env:TEMP | Out-Null}
Push-Location $PSScriptRoot
try {
    $sources=@('native85_cipher.cpp')
    $sources+=Get-ChildItem -File -LiteralPath 'infra\security\crypto' -Filter '*.cpp' | ForEach-Object {'infra/security/crypto/'+$_.Name}
    $sources+='infra/security/policy/pi_sender_manager.cpp'
    & $Compiler -std=c++11 -O2 -shared -static -static-libgcc -static-libstdc++ -I. '-Wl,--no-insert-timestamp' @sources -o native85_cipher.dll
    if($LASTEXITCODE -ne 0){throw "Native cipher build failed: $LASTEXITCODE"}
    Get-FileHash -LiteralPath 'native85_cipher.dll' -Algorithm SHA256
} finally {Pop-Location}
