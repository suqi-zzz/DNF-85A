param(
    [Parameter(Mandatory)][string]$Compiler,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\..\artifacts\font85')
)
$ErrorActionPreference = 'Stop'
$compilerPath = (Get-Command $Compiler -CommandType Application | Select-Object -First 1).Source
$target = & $compilerPath -dumpmachine
if ($LASTEXITCODE -ne 0 -or $target -ne 'i686-w64-mingw32') {
    throw "Expected an x86 Windows compiler, got '$target' from $compilerPath."
}
$output = [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory))
$source = Join-Path $PSScriptRoot 'font85.cpp'
$scratch = $output.CreateSubdirectory([guid]::NewGuid().ToString('N'))
try {
    Copy-Item -LiteralPath $source,(Join-Path $PSScriptRoot 'font85.h') -Destination $scratch.FullName
    Push-Location -LiteralPath $scratch.FullName
    try {
        & $compilerPath -std=c++11 -Wall -Wextra -Werror -O2 -s -shared -static-libgcc -static-libstdc++ '-Wl,--kill-at,--no-insert-timestamp' font85.cpp -lgdi32 -o Dnf85Font.dll
        if ($LASTEXITCODE -ne 0) { throw "Dnf85Font.dll build exited with $LASTEXITCODE." }
        Copy-Item -LiteralPath Dnf85Font.dll -Destination $output.FullName -Force
    } finally { Pop-Location }
} finally { $scratch.Delete($true) }
