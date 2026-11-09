param()
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.Security

function Decrypt-ChannelBody {
    param([byte[]]$Data, [string]$Key)
    $pos = 0
    # zlib: 78 9C header
    if ($Data.Length -ge 2 -and $Data[0] -eq 0x78) {
        $n = [int]$Data.Length - 2
        $ms = [System.IO.MemoryStream]::new([byte[]]$Data, 2, $n)
        $ds = New-Object System.IO.Compression.DeflateStream($ms, [System.IO.Compression.CompressionMode]::Decompress)
        $out = New-Object System.IO.MemoryStream
        $ds.CopyTo($out)
        $ds.Dispose(); $ms.Dispose()
        $Data = $out.ToArray()
        $out.Dispose()
    }
    $keyBytes = New-Object byte[] 16
    $utf8 = [System.Text.Encoding]::UTF8.GetBytes($Key)
    [Array]::Copy($utf8, $keyBytes, [Math]::Min(16, $utf8.Length))
    $aes = [System.Security.Cryptography.Aes]::Create()
    $aes.Mode = [System.Security.Cryptography.CipherMode]::ECB
    $aes.Padding = [System.Security.Cryptography.PaddingMode]::None
    $aes.Key = $keyBytes
    $dec = $aes.CreateDecryptor()
    $plain = $dec.TransformFinalBlock($Data, 0, $Data.Length)
    $aes.Dispose()
    return $plain
}

$key = (Get-Date -Format 'yyyyMMdd') + '000006'
Write-Host "key=$key"

# --- 手工构造请求：0x0B(43B) -> 0x09 -> 0x01 ---
$c = New-Object System.Net.Sockets.TcpClient
$c.Connect('127.0.0.1', 7001)
$s = $c.GetStream()
$s.ReadTimeout = 5000

function Send-Packet($stream, [byte]$msg, [byte[]]$body) {
    $len = 11 + $body.Length
    $pkt = New-Object byte[] $len
    $pkt[0] = 0x7C
    $pkt[1] = $msg
    [BitConverter]::GetBytes([uint32]$len).CopyTo($pkt, 2)
    [BitConverter]::GetBytes([uint32]0).CopyTo($pkt, 6)
    $pkt[10] = 0
    if ($body.Length -gt 0) { $body.CopyTo($pkt, 11) }
    $stream.Write($pkt, 0, $pkt.Length)
    $stream.Flush()
}

function Read-Packet($stream) {
    $h = New-Object byte[] 11
    $got = 0
    while ($got -lt 11) {
        $n = $stream.Read($h, $got, 11 - $got)
        if ($n -le 0) { return $null }
        $got += $n
    }
    $len = [BitConverter]::ToUInt32($h, 2)
    $body = New-Object byte[] ($len - 11)
    $got = 0
    while ($got -lt $body.Length) {
        $n = $stream.Read($body, $got, $body.Length - $got)
        if ($n -le 0) { break }
        $got += $n
    }
    return @{ Msg = $h[1]; Len = $len; Body = $body; Header = $h }
}

# 0x0B connect
Send-Packet $s 0x0B (New-Object byte[] 32)
$r = Read-Packet $s
Write-Host ("CONNECT reply: msg=0x{0:X2} len={1}" -f $r.Msg, $r.Len)

# 0x09 get script
Send-Packet $s 0x09 (New-Object byte[] 0)
$r = Read-Packet $s
Write-Host ("GETSCRIPT reply: msg=0x{0:X2} len={1} body={2} first4={3}" -f $r.Msg, $r.Len, $r.Body.Length, (($r.Body[0..3] | ForEach-Object { $_.ToString('X2') }) -join ' '))
$plain = Decrypt-ChannelBody -Data $r.Body -Key $key
Write-Host ("  decrypted len={0}" -f $plain.Length)
$txt = [System.Text.Encoding]::UTF8.GetString($plain).TrimEnd([char]0)
$lines = $txt -split "`r?`n"
Write-Host ("  first 12 lines:")
$lines | Select-Object -First 12 | ForEach-Object { Write-Host ("    |" + $_) }
Write-Host ("  total lines=" + $lines.Count)

# 0x01 ask channel info
Send-Packet $s 0x01 (New-Object byte[] 0)
$r = Read-Packet $s
Write-Host ("ASKCHANNEL reply: msg=0x{0:X2} len={1} body={2}" -f $r.Msg, $r.Len, $r.Body.Length)
$plain = Decrypt-ChannelBody -Data $r.Body -Key $key
Write-Host ("  decrypted len={0}" -f $plain.Length)
$count = [BitConverter]::ToInt32($plain, 0)
Write-Host ("  group_count=$count")
$off = 4
$gname = [System.Text.Encoding]::UTF8.GetString($plain, $off, 20).TrimEnd([char]0)
$gcount = [BitConverter]::ToInt32($plain, $off + 20)
Write-Host ("  group='$gname' channels=$gcount")
$off += 24
for ($i = 0; $i -lt [Math]::Min($gcount, 20); $i++) {
    $cn = [System.Text.Encoding]::UTF8.GetString($plain, $off, 20).TrimEnd([char]0)
    $max = [BitConverter]::ToInt32($plain, $off + 20)
    $cur = [BitConverter]::ToInt32($plain, $off + 24)
    $ip = [System.Text.Encoding]::UTF8.GetString($plain, $off + 28, 16).TrimEnd([char]0)
    $port = [BitConverter]::ToInt32($plain, $off + 44)
    Write-Host ("    ch='$cn' max=$max cur=$cur ip='$ip' port=$port")
    $off += 48
}
$s.Close(); $c.Close()
