param(
    [string]$Compiler,
    [string]$OutputDirectory = $PSScriptRoot
)
$ErrorActionPreference = 'Stop'
if (!$Compiler) {
    $Compiler = (Get-Command x86_64-w64-mingw32-g++.exe, g++.exe -CommandType Application -ErrorAction SilentlyContinue |
        Select-Object -First 1).Source
    if (!$Compiler) { throw 'Install x64 MinGW-w64 GCC and put g++.exe on PATH, or set NativeCompiler.' }
}
$compilerPath = (Get-Command $Compiler -CommandType Application).Source
$target = & $compilerPath -dumpmachine
if ($LASTEXITCODE -ne 0 -or $target -notlike 'x86_64-w64-mingw32*') {
    throw "Expected x64 MinGW-w64 GCC, got '$target' from $compilerPath."
}

$output = New-Item -Type Directory -Path ([IO.Path]::GetFullPath($OutputDirectory)) -Force
$scratch = New-Item -Type Directory -Path (Join-Path $output.FullName ([guid]::NewGuid().ToString('N')))
$savedTmp = $env:TMP
$savedTemp = $env:TEMP
$savedPath = $env:PATH
try {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'native85_cipher.cpp'), (Join-Path $PSScriptRoot 'infra') -Destination $scratch.FullName -Recurse
    Push-Location -LiteralPath $scratch.FullName
    try {
        $sources = @('native85_cipher.cpp', 'infra/security/policy/pi_sender_manager.cpp')
        $sources += Get-ChildItem -File -LiteralPath 'infra\security\crypto' -Filter '*.cpp' |
            ForEach-Object { 'infra/security/crypto/' + $_.Name }
        # Relative source, output and scratch paths also work with MinGW's narrow-path tools.
        $env:TMP = '.'
        $env:TEMP = '.'
        # MSYS2's compiler workers load their support DLLs from the toolchain's bin directory.
        $env:PATH = (Split-Path -Parent $compilerPath) + ';' + $savedPath
        & $compilerPath -std=c++11 -O2 -shared -static -static-libgcc -static-libstdc++ -I. '-Wl,--no-insert-timestamp' @sources -o native85_cipher.dll
        if ($LASTEXITCODE -ne 0) { throw "Native cipher build failed with exit code $LASTEXITCODE." }
    }
    finally { Pop-Location }
    Copy-Item -LiteralPath (Join-Path $scratch.FullName 'native85_cipher.dll') -Destination $output.FullName -Force
}
finally {
    $env:TMP = $savedTmp
    $env:TEMP = $savedTemp
    $env:PATH = $savedPath
    $resolvedScratch = (Resolve-Path -LiteralPath $scratch.FullName).ProviderPath
    if ((Split-Path -Parent $resolvedScratch) -eq $output.FullName -and (Split-Path -Leaf $resolvedScratch) -eq $scratch.Name) {
        Remove-Item -LiteralPath $resolvedScratch -Recurse -Force
    }
}
