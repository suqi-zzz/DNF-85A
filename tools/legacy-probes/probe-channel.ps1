$ErrorActionPreference = 'Stop'
$ip = '127.0.0.1'
$port = 7001

$client = New-Object System.Net.Sockets.TcpClient
$client.Connect($ip, $port)
$stream = $client.GetStream()
Write-Host "connected to $ip`:$port"

function Send-ChannelPacket([byte]$msgNo, [byte[]]$body) {
    $len = 11 + $body.Length
    $buf = New-Object byte[] $len
    $buf[0] = 0x7C
    $buf[1] = $msgNo
    [BitConverter]::GetBytes([uint32]$len).CopyTo($buf, 2)
    [BitConverter]::GetBytes([uint32]0).CopyTo($buf, 6)
    $buf[10] = 0
    if ($body.Length -gt 0) { $body.CopyTo($buf, 11) }
    $stream.Write($buf, 0, $len)
    $stream.Flush()
    Write-Host ("SEND msg=0x{0:X2} totalLen={1} bodyLen={2}" -f $msgNo, $len, $body.Length)
}

function Receive-ChannelPacket([int]$timeoutMs = 3000) {
    $client.ReceiveTimeout = $timeoutMs
    try {
        $hdr = New-Object byte[] 11
        $n = 0
        while ($n -lt 11) {
            $r = $stream.Read($hdr, $n, 11 - $n)
            if ($r -le 0) { Write-Host "peer closed"; return $null }
            $n += $r
        }
        $len = [BitConverter]::ToUInt32($hdr, 2)
        $bodyLen = [int]$len - 11
        $body = New-Object byte[] ([Math]::Max($bodyLen, 0))
        $n = 0
        while ($n -lt $bodyLen) {
            $r = $stream.Read($body, $n, $bodyLen - $n)
            if ($r -le 0) { break }
            $n += $r
        }
        Write-Host ("RECV msg=0x{0:X2} cls=0x{1:X2} len={2} ack={3} bodyLen={4}" -f $hdr[1], $hdr[0], $len, $hdr[10], $n)
        if ($n -gt 0) {
            $show = [Math]::Min($n, 64)
            $hex = ($body[0..($show - 1)] | ForEach-Object { $_.ToString('X2') }) -join ' '
            Write-Host "  body[$show]: $hex"
        }
        return ,$body
    }
    catch {
        Write-Host "RECV timeout/error: $($_.Exception.Message)"
        return $null
    }
}

# 1. CS_CONNECT (0x0B) — 0828 客户端的首包，43 字节（11 头 + 32 密文）
Write-Host "`n--- step1: CS_CONNECT 0x0B ---"
$body1 = New-Object byte[] 32
[System.Random]::new(12345).NextBytes($body1)
Send-ChannelPacket 0x0B $body1
$r1 = Receive-ChannelPacket

# 2. CS_GET_SCRIPT (0x09) — 0828 客户端第二包
Write-Host "`n--- step2: CS_GET_SCRIPT 0x09 ---"
Send-ChannelPacket 0x09 (New-Object byte[] 0)
$r2 = Receive-ChannelPacket 8000

# 3. CS_ASK_CHANNEL_INFO (0x01) — 0828 客户端的旧式频道查询，A21 未实现
Write-Host "`n--- step3: CS_ASK_CHANNEL_INFO 0x01 (A21 未实现) ---"
Send-ChannelPacket 0x01 (New-Object byte[] 0)
$r3 = Receive-ChannelPacket 3000

# 4. CS_ASK_CHANNEL_INFO_NEW (0x11) — A21 实现的版本
Write-Host "`n--- step4: CS_ASK_CHANNEL_INFO_NEW 0x11 ---"
Send-ChannelPacket 0x11 (New-Object byte[] 0)
$r4 = Receive-ChannelPacket 5000

$client.Close()
Write-Host "`ndone"
