[CmdletBinding(SupportsShouldProcess)]
param()

$ErrorActionPreference = 'Stop'
$clientDirectory = 'D:\网单\DNF\85A\DNF\Run'
$now = [DateTime]::UtcNow
$cutoff = $now.AddDays(-14)
$stableBefore = $now.AddDays(-1)
$dumps = @(Get-ChildItem -LiteralPath $clientDirectory -File -Filter '*.dmp.z' | Where-Object {
    $_.Name -cmatch '^(?:Thread)?[0-9]{4}(?:-[0-9]{2}){5}\.dmp\.z$' -and
    -not ($_.Attributes -band [IO.FileAttributes]::ReparsePoint)
} | Sort-Object LastWriteTimeUtc, Name -Descending)
$samples = @{}
$eligible = 0
$removed = 0
foreach ($dump in $dumps) {
    if ($dump.LastWriteTimeUtc -lt $cutoff) {
        $reason = '清理超过 14 天的客户端转储'
    } elseif ($dump.Length -eq 16 -and $dump.LastWriteTimeUtc -lt $stableBefore) {
        # Both filename forms can contain the same 16-byte payload.
        $bytes = [IO.File]::ReadAllBytes($dump.FullName)
        if ($bytes.Length -ne 16) { continue }
        $key = [Convert]::ToHexString($bytes)
        if (-not $samples.ContainsKey($key)) {
            $samples[$key] = $true
            continue
        }
        $reason = '清理内容相同的 16 字节客户端转储'
    } else {
        continue
    }
    $eligible++
    if ($PSCmdlet.ShouldProcess($dump.FullName, $reason)) {
        Remove-Item -LiteralPath $dump.FullName -ErrorAction Stop
        $removed++
    }
}
[pscustomobject]@{ Eligible = $eligible; Removed = $removed; RetentionDays = 14 }
