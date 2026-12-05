param(
    [Parameter(Mandatory)][string]$ImagePath,
    [Parameter(Mandatory)][string]$ServerPvf,
    [string]$ProjectImage,
    [string]$ArchivePath,
    [int]$ClientProcessId
)
$ErrorActionPreference = 'Stop'
$image = (Get-Item -LiteralPath $ImagePath).FullName
$directory = Split-Path -Parent $image
$clientPvf = Join-Path $directory 'Script.pvf'
$serverFile = Get-Item -LiteralPath $ServerPvf
$files = [ordered]@{}
foreach ($name in @('DNF.exe', 'Script.pvf', 'dbghelp.dll', 'DNFServer.dll', 'DNFServer.ini')) {
    $path = Join-Path $directory $name
    $files[$name] = if (Test-Path -LiteralPath $path -PathType Leaf) { (Get-FileHash -LiteralPath $path).Hash }
}
$imageHash = if ((Split-Path -Leaf $image) -eq 'DNF.exe') { $files['DNF.exe'] } else { (Get-FileHash -LiteralPath $image).Hash }
$signature = Get-AuthenticodeSignature -LiteralPath $image
$serverHash = (Get-FileHash -LiteralPath $serverFile.FullName).Hash
$loadedModules = $null
if ($PSBoundParameters.ContainsKey('ClientProcessId')) {
    $game = Get-Process -Id $ClientProcessId -ErrorAction Stop
    if ($game.Path -ne $image) { throw "进程 $ClientProcessId 的实际映像与待核对文件不同。" }
    $loadedModules = @($game.Modules | Where-Object { $_.ModuleName -in @('dbghelp.dll', 'DNFServer.dll') } |
        ForEach-Object { $_.FileName })
}
$archiveHashes = $null
$matchedExecutable = $null
if ($ArchivePath -and (Test-Path -LiteralPath $ArchivePath -PathType Leaf)) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archiveHashes = [ordered]@{}
    $archive = [IO.Compression.ZipFile]::OpenRead($ArchivePath)
    try {
        foreach ($name in @('DNF.exe', 'DNF1.exe', 'Script.pvf', 'dbghelp.dll')) {
            $entry = $archive.GetEntry("Run/$name")
            if (!$entry -and $name -eq 'DNF1.exe') { continue }
            if ($null -eq $entry) { throw "客户端压缩包缺少 Run/$name" }
            $stream = $entry.Open()
            try { $archiveHashes[$name] = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
            finally { $stream.Dispose() }
            if ($name -in @('DNF.exe', 'DNF1.exe') -and $imageHash -eq $archiveHashes[$name]) {
                $matchedExecutable = $entry.FullName
            }
        }
    }
    finally { $archive.Dispose() }
}
[pscustomobject]@{
    image = $image
    imageSha256 = $imageHash
    imageSignatureStatus = $signature.Status.ToString()
    imageSigner = $signature.SignerCertificate.Subject
    matchedArchiveExecutable = $matchedExecutable
    clientPvf = $clientPvf
    clientPvfSha256 = $files['Script.pvf']
    serverPvf = $serverFile.FullName
    serverPvfSha256 = $serverHash
    clientAndServerPvfMatch = $serverHash -eq $files['Script.pvf']
    projectImagePathMatches = if ($ProjectImage) { $image -eq [IO.Path]::GetFullPath($ProjectImage) }
    archive = $ArchivePath
    archiveHashes = $archiveHashes
    gameExeAndPvfMatchArchive = if ($archiveHashes) {
        [bool]$matchedExecutable -and $files['Script.pvf'] -eq $archiveHashes['Script.pvf']
    }
    dbghelpMatchesArchive = if ($archiveHashes) { $files['dbghelp.dll'] -eq $archiveHashes['dbghelp.dll'] }
    localConnectionFilesPresent = @('DNFServer.dll', 'DNFServer.ini' | Where-Object { $files[$_] })
    loadedConnectionModulesAtCheck = $loadedModules
    installedHashes = $files
}
