$ErrorActionPreference = 'Continue'
$exe = 'D:\网单\DNF\85A\DNF\DNFLauncher.exe'
$workDir = 'D:\网单\DNF\85A\DNF'

Write-Host "starting launcher..."
$p = Start-Process -FilePath $exe -WorkingDirectory $workDir -PassThru
Write-Host "launcher pid=$($p.Id)"

$found = $null
for ($i = 0; $i -lt 120; $i++) {
    Start-Sleep -Milliseconds 500
    $dnf = Get-CimInstance Win32_Process -Filter "Name='DNF.exe'" -ErrorAction SilentlyContinue
    if ($dnf) {
        Write-Host "`n=== DNF.exe found at iteration $i ==="
        foreach ($d in $dnf) {
            Write-Host "PID=$($d.ProcessId)"
            Write-Host "CMD=$($d.CommandLine)"
        }
        $found = $dnf
        break
    }
    if ($p.HasExited -and -not (Get-Process -Name DNF -ErrorAction SilentlyContinue)) {
        Write-Host "launcher exited (code=$($p.ExitCode)) and no DNF.exe; iteration $i"
        break
    }
}

if (-not $found) {
    Write-Host "`nno DNF.exe spawned within timeout"
    Write-Host "launcher state: exited=$($p.HasExited)"
    Get-Process -Name DNF,DNFLauncher -ErrorAction SilentlyContinue | Select-Object Id,ProcessName,MainWindowTitle | Format-Table -AutoSize
}

# 清理：先关 DNF，再关 launcher
Get-Process -Name DNF -ErrorAction SilentlyContinue | ForEach-Object { $_.CloseMainWindow() | Out-Null }
Start-Sleep -Seconds 2
Get-Process -Name DNF -ErrorAction SilentlyContinue | ForEach-Object { $_.Kill() }
Get-Process -Name DNFLauncher,DNFLauncherUpdator -ErrorAction SilentlyContinue | ForEach-Object { $_.Kill() }
Write-Host "cleanup done"
