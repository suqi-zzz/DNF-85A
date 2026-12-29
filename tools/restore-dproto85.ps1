param([Parameter(Mandatory)][string]$Directory, [switch]$Client)
$ErrorActionPreference = 'Stop'
$directoryPath = [IO.Path]::GetFullPath($Directory)
$version = 'v1.0.1'
$entryRoot = 'Server/Data/dproto85'
$files = [ordered]@{
    'session.exe' = 'CDFA79539786D58510B54F68F0B96F62041DA41D2F05842DC030D828AC44B01E'
    'libantisvrimport.dll' = 'B1C958FBF7CFE669C65428E4BE6B023039C833337410A57665A6501627E361DA'
    'tss/dp_comm_config' = '885A217AA9F483F506FD13D6256D7D611F8D010D4F0AD98ACFD94C54E96AA653'
    'tss/dp_comm_config_head' = '8C5BBD041B993FBACF616744B2DF766868BACAAF5F7A5C0B5455D102C417F2F9'
    'tss/dp_code_config' = '51EB120D91411B6103DC5B46E059F96F87F8D19DB532DEAAA58104EFA38A8E6E'
}
if ($Client) {
    $version = 'v1.0.12'
    $entryRoot = 'Run'
    $files = [ordered]@{
        'dbghelp.dll' = 'E6DFD60708A54DED3D0CCED5CFB01651DAC12BEA4F1E167D6F9C15EBDF64BEC5'
        'db_ghelp.dll' = 'DEC81D213BF9C0A52896E06661783384D37DA8E64DCF0C6E470B7B1F41D6A58B'
        'DNFServer.dll' = '61F58A164E9742C2E6BAD877D92532F063725FE6DD9F69F68CA91567F3738730'
        'DNFServer.ini' = '6D868B6942864D09713C020B7438148FEAE6BA517E2598CD1D140A1FB31DF834'
    }
}
function Test-ComponentFiles([string]$Path) {
    foreach ($file in $files.Keys) {
        $actual = (Get-FileHash -LiteralPath (Join-Path $Path $file) -Algorithm SHA256).Hash
        if ($actual -ne $files[$file]) { throw "Hash mismatch for $entryRoot/$file in $Path (expected $($files[$file]), got $actual)." }
    }
}
if ([IO.Directory]::Exists($directoryPath)) {
    Test-ComponentFiles $directoryPath
    return
}
$parent = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($directoryPath))
$scratch = $parent.CreateSubdirectory('sdk-restore-' + [guid]::NewGuid().ToString('N'))
try {
    $zip = Join-Path $scratch.FullName 'release.zip'
    $uri = "https://github.com/suqi-zzz/DNF-85A/releases/download/$version/DNF-85A-Server-win-x64-$version.zip"
    Invoke-WebRequest -UseBasicParsing -Uri $uri -OutFile $zip
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $stage = $scratch.CreateSubdirectory('components')
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        foreach ($file in $files.Keys) {
            $entry = $archive.GetEntry("$entryRoot/$file")
            if (!$entry) { throw "Missing $entryRoot/$file in $uri" }
            $target = Join-Path $stage.FullName $file
            $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $target)
        }
    } finally { $archive.Dispose() }
    Test-ComponentFiles $stage.FullName
    try { [IO.Directory]::Move($stage.FullName, $directoryPath) }
    catch [IO.IOException] {
        if (![IO.Directory]::Exists($directoryPath)) { throw }
        Test-ComponentFiles $directoryPath # Another build published its verified cache first.
    }
} finally { $scratch.Delete($true) }
