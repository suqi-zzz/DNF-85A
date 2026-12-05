param([Parameter(Mandatory)][string]$Directory)
$ErrorActionPreference = 'Stop'
$directoryPath = [IO.Path]::GetFullPath($Directory)
$files = [ordered]@{
    'session.exe' = 'CDFA79539786D58510B54F68F0B96F62041DA41D2F05842DC030D828AC44B01E'
    'libantisvrimport.dll' = 'B1C958FBF7CFE669C65428E4BE6B023039C833337410A57665A6501627E361DA'
    'tss/dp_comm_config' = '885A217AA9F483F506FD13D6256D7D611F8D010D4F0AD98ACFD94C54E96AA653'
    'tss/dp_comm_config_head' = '8C5BBD041B993FBACF616744B2DF766868BACAAF5F7A5C0B5455D102C417F2F9'
    'tss/dp_code_config' = '51EB120D91411B6103DC5B46E059F96F87F8D19DB532DEAAA58104EFA38A8E6E'
}
function Test-SdkFiles([string]$Path) {
    foreach ($file in $files.Keys) {
        $actual = (Get-FileHash -LiteralPath (Join-Path $Path $file) -Algorithm SHA256).Hash
        if ($actual -ne $files[$file]) { throw "SDK hash mismatch for $file in $Path (expected $($files[$file]), got $actual)." }
    }
}
if ([IO.Directory]::Exists($directoryPath)) {
    Test-SdkFiles $directoryPath
    return
}
$parent = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($directoryPath))
$scratch = $parent.CreateSubdirectory('sdk-restore-' + [guid]::NewGuid().ToString('N'))
try {
    $zip = Join-Path $scratch.FullName 'release.zip'
    $uri = 'https://github.com/suqi-zzz/DNF-85A/releases/download/v1.0.1/DNF-85A-Server-win-x64-v1.0.1.zip'
    Invoke-WebRequest -UseBasicParsing -Uri $uri -OutFile $zip
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $stage = $scratch.CreateSubdirectory('dproto85')
    $null = $stage.CreateSubdirectory('tss')
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        foreach ($file in $files.Keys) {
            $entry = $archive.GetEntry("Server/Data/dproto85/$file")
            if (!$entry) { throw "Missing Server/Data/dproto85/$file in $uri" }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $stage.FullName $file))
        }
    } finally { $archive.Dispose() }
    Test-SdkFiles $stage.FullName
    try { [IO.Directory]::Move($stage.FullName, $directoryPath) }
    catch [IO.IOException] {
        if (![IO.Directory]::Exists($directoryPath)) { throw }
        Test-SdkFiles $directoryPath # Another build published its verified cache first.
    }
} finally { $scratch.Delete($true) }
