param([ValidatePattern('^[a-z0-9-]+$')][string]$Label = 'native-offline')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $root
$lockPath = Join-Path $root '_tmp/.running'
$lockStream = [IO.File]::Open($lockPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)
try {
    $lockBytes = [Text.Encoding]::UTF8.GetBytes((@{
        pid=$PID; purpose=$Label; startedUtc=[DateTime]::UtcNow.ToString('o')
    } | ConvertTo-Json))
    $lockStream.Write($lockBytes, 0, $lockBytes.Length)
    $lockStream.Flush()
    $database = Join-Path $root 'runtime85/Data/native85.db'
    $before = & python tools/snapshot_native_data.py $database
    if ($LASTEXITCODE -ne 0) { throw 'Cannot read runtime data before offline checks' }
    & dotnet build src/Native85Server/Native85Server.csproj -c Release *> "_tmp/$Label-build.log"
    if ($LASTEXITCODE -ne 0) { Get-Content "_tmp/$Label-build.log" -Tail 60; throw 'Release build failed' }
    & dotnet run --project src/Native85Server/Native85Server.csproj -c Release --no-build -- --selftest runtime85/Data/Pvf/Script.pvf *> "_tmp/$Label-selftest.log"
    if ($LASTEXITCODE -ne 0) { Get-Content "_tmp/$Label-selftest.log" -Tail 18; throw 'Isolated native selftest failed' }
    $after = & python tools/snapshot_native_data.py $database
    if ($LASTEXITCODE -ne 0 -or $before -ne $after) { throw 'Runtime data changed during offline checks; no rollback was attempted' }
    [pscustomobject]@{
        label=$Label; verifiedUtc=[DateTime]::UtcNow.ToString('o'); build='passed'; selftest='passed'
        dataUnchanged=$true; dataSnapshot=($after | ConvertFrom-Json); deployed=$false; clientStarted=$false
    } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath "_tmp/$Label-validation.json" -Encoding utf8
    Get-Content "_tmp/$Label-build.log" -Tail 6
    Get-Content "_tmp/$Label-selftest.log" -Tail 6
    Write-Output "Offline checks passed; runtime data is unchanged. Report: _tmp/$Label-validation.json"
} finally {
    $lockStream.Dispose()
    Remove-Item -LiteralPath $lockPath
}
