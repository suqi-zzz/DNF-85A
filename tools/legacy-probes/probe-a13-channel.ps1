$ErrorActionPreference = 'Stop'

function Send-Ch([System.Net.Sockets.NetworkStream]$ns, [byte]$msg, [byte[]]$body) {
    $len = 11 + $body.Length
    $pkt = New-Object byte[] $len
    $pkt[0] = 0x7C
    $pkt[1] = $msg
    [BitConverter]::GetBytes([uint32]$len).CopyTo($pkt, 2)
    $pkt[10] = 0
    if ($body.Length -gt 0) { $body.CopyTo($pkt, 11) }
    $ns.Write($pkt, 0, $pkt.Length)
    $ns.Flush()
    Write-Host ("SENT msg=0x{0:X2} len={1}" -f $msg, $len)
}

function Recv-Ch([System.Net.Sockets.NetworkStream]$ns, [int]$timeoutMs = 3000) {
    $ns.ReadTimeout = $timeoutMs
    $hdr = New-Object byte[] 11
    $read = 0
    try {
        while ($read -lt 11) {
            $n = $ns.Read($hdr, $read, 11 - $read)
            if ($n -le 0) { Write-Host "EOF"; return $null }
            $read += $n
        }
    } catch { Write-Host ("recv timeout/fail: " + $_.Exception.Message); return $null }
    $cls = $hdr[0]; $msg = $hdr[1]
    $len = [BitConverter]::ToUInt32($hdr, 2)
    $bodyLen = [int]$len - 11
    $body = New-Object byte[] $bodyLen
    $r2 = 0
    try {
        while ($r2 -lt $bodyLen) {
            $n = $ns.Read($body, $r2, $bodyLen - $r2)
            if ($n -le 0) { break }
            $r2 += $n
        }
    } catch { }
    Write-Host ("RECV cls=0x{0:X2} msg=0x{1:X2} len={2} bodyLen={3} first8={4}" -f $cls, $msg, $len, $bodyLen, (($body[0..([Math]::Min(7,$bodyLen-1))] | ForEach-Object { $_.ToString('X2') }) -join ' '))
    return @{ Msg = $msg; Body = $body }
}

$t = New-Object System.Net.Sockets.TcpClient
$t.Connect('127.0.0.1', 7001)
$ns = $t.GetStream()
Write-Host "connected to 7001"

# 1) 先试 0x05 CHECK_SCRIPT_VERSION
Send-Ch $ns 0x05 ([byte[]]@())
$r = Recv-Ch $ns 2500

# 2) 试 0x0B CONNECT (32B zero)
Send-Ch $ns 0x0B (New-Object byte[] 32)
$r = Recv-Ch $ns 2500

# 3) 试 0x09 GET_SCRIPT
Send-Ch $ns 0x09 ([byte[]]@())
$r = Recv-Ch $ns 3000

# 4) 试 0x01 ASK_CHANNEL_INFO
Send-Ch $ns 0x01 ([byte[]]@())
$r = Recv-Ch $ns 3000
if ($r -and $r.Body.Length -gt 0) {
    Write-Host "=== 0x03 body hex (first 200) ==="
    ($r.Body[0..([Math]::Min(199,$r.Body.Length-1))] | ForEach-Object { $_.ToString('X2') }) -join ' '
    [System.IO.File]::WriteAllBytes('D:\Users\苏柒\Documents\DSH工作区\DOF\85A模拟端\_tmp\a13-0x03-body.bin', $r.Body)
    Write-Host "saved to _tmp\a13-0x03-body.bin"
}
$ns.Close(); $t.Close()
