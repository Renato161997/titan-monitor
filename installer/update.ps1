# Run by Titan Monitor (elevated) to install a verified release, then restores the
# previous version if the new one does not report a good reading within 90 seconds.
param(
    [Parameter(Mandatory)] [string] $Source,
    [Parameter(Mandatory)] [string] $Target,
    [Parameter(Mandatory)] [string] $Version,
    [int] $WaitPid = 0,
    [switch] $Open
)
$ErrorActionPreference = 'Stop'
$staging  = Split-Path -Parent $Source
$previous = "$Target.previous"
$health   = Join-Path $staging 'health.ok'
$log      = Join-Path $staging 'update.log'
function Log($m) { "$(Get-Date -Format s)  $m" | Out-File -Append -Encoding utf8 $log }

function Copy-Tree($from, $to) {
    robocopy $from $to /MIR /R:3 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy ${from} -> ${to}: exit ${LASTEXITCODE}" }
}

# Windows keeps the old executable's icon in its cache: point the shortcuts at the
# new one again and rebuild the cache.
function Update-Icons($exe) {
    $shell = New-Object -ComObject WScript.Shell
    $places = @(
        (Join-Path $env:APPDATA 'Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar'),
        [Environment]::GetFolderPath('Desktop'),
        [Environment]::GetFolderPath('CommonDesktopDirectory'),
        [Environment]::GetFolderPath('Programs'))
    foreach ($dir in $places) {
        Get-ChildItem $dir -Filter *.lnk -ErrorAction SilentlyContinue | ForEach-Object {
            try {
                $l = $shell.CreateShortcut($_.FullName)
                if ($l.TargetPath -ieq $exe) { $l.IconLocation = "$exe,0"; $l.Save() }
            } catch { }
        }
    }
    try { Start-Process ie4uinit.exe -ArgumentList '-show' -WindowStyle Hidden -Wait } catch { }
}

# With -Open the update was started from the window: bring it back, not just the tray icon.
function Start-App {
    $task = if ($Open) { 'TitanMon Apri' } else { 'TitanMon' }
    Start-ScheduledTask -TaskName $task -ErrorAction SilentlyContinue
}

try {
    Log "update to $Version$(if ($Open) { ' (window)' })"
    if ($WaitPid) {
        $p = Get-Process -Id $WaitPid -ErrorAction SilentlyContinue
        if ($p -and -not $p.WaitForExit(20000)) { $p.Kill() }
    }
    Get-Process TitanMon -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 800

    Copy-Tree $Target $previous
    Remove-Item $health -ErrorAction SilentlyContinue
    Copy-Tree $Source $Target
    Get-ChildItem $Target -File -Recurse | Unblock-File
    Set-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\TitanMon' -Name DisplayVersion -Value $Version -ErrorAction SilentlyContinue
    Start-App

    $deadline = (Get-Date).AddSeconds(90)
    while ((Get-Date) -lt $deadline -and -not (Test-Path $health)) { Start-Sleep -Seconds 2 }
    if (Test-Path $health) {
        Log "healthy"
        Update-Icons (Join-Path $Target 'TitanMon.exe')
        Remove-Item $Source -Recurse -Force -ErrorAction SilentlyContinue
        exit 0
    }

    Log "no reading from ${Version}: restoring the previous version"
    Get-Process TitanMon -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 800
    Copy-Tree $previous $Target
    Start-App
    exit 1
}
catch {
    Log "failed: $_"
    if (Test-Path (Join-Path $previous 'TitanMon.exe')) {
        Get-Process TitanMon -ErrorAction SilentlyContinue | Stop-Process -Force
        Copy-Tree $previous $Target
    }
    Start-App
    exit 1
}
