# Titan Monitor - installazione. Si rilancia come amministratore (UAC).
$ErrorActionPreference = 'Stop'
$src = Split-Path -Parent $MyInvocation.MyCommand.Path
$me = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Start-Process powershell.exe -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$($MyInvocation.MyCommand.Path)`""
    exit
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

$dest = Join-Path $env:ProgramFiles 'TitanMon'
$exe  = Join-Path $dest 'TitanMon.exe'
$user = "$env:USERDOMAIN\$env:USERNAME"
$version = (Get-Item (Join-Path $src 'TitanMon.exe')).VersionInfo.ProductVersion -replace '\+.*$', ''

Write-Host "Titan Monitor $version" -ForegroundColor Cyan

Write-Host "  chiudo l'app in esecuzione"
Get-Process TitanMon -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 600

Write-Host "  copio i file in $dest"
if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
New-Item -ItemType Directory -Force -Path $dest | Out-Null
Copy-Item (Join-Path $src '*') -Destination $dest -Recurse -Force -Exclude 'Installa.cmd', 'install.ps1'
Get-ChildItem $dest -File -Recurse | Unblock-File

Write-Host "  driver PawnIO (temperatura CPU e ventole della scheda madre)"
$pawn = Get-ChildItem 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall' -ErrorAction SilentlyContinue |
        Get-ItemProperty | Where-Object { $_.DisplayName -like 'PawnIO*' }
if ($pawn) {
    Write-Host "    presente ($($pawn.DisplayVersion))"
    sc.exe start PawnIO 2>&1 | Out-Null
} else {
    try { winget install --id namazso.PawnIO -e --silent --accept-source-agreements --accept-package-agreements | Out-Null }
    catch { Write-Warning "Installa PawnIO a mano: winget install --id namazso.PawnIO -e" }
}

Write-Host "  avvio automatico"
$settings  = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances Parallel `
             -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable
$principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Highest
Register-ScheduledTask -TaskName 'TitanMon' -Force -Settings $settings -Principal $principal `
    -Trigger (New-ScheduledTaskTrigger -AtLogOn -User $user) `
    -Action (New-ScheduledTaskAction -Execute $exe -Argument '--tray' -WorkingDirectory $dest) | Out-Null
Register-ScheduledTask -TaskName 'TitanMon Apri' -Force -Settings $settings -Principal $principal `
    -Action (New-ScheduledTaskAction -Execute $exe -WorkingDirectory $dest) | Out-Null

$lnk = Join-Path ([Environment]::GetFolderPath('Programs')) 'Titan Monitor.lnk'
Remove-Item $lnk -ErrorAction SilentlyContinue
$sh = (New-Object -ComObject WScript.Shell).CreateShortcut($lnk)
$sh.TargetPath = $exe; $sh.WorkingDirectory = $dest; $sh.IconLocation = "$exe,0"
$sh.Description = 'Temperature, ventole e carico di CPU, GPU e dissipatore'
$sh.Save()
Update-Icons $exe

# Voce in "App installate", con la disinstallazione.
$key = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\TitanMon'
New-Item -Path $key -Force | Out-Null
Set-ItemProperty $key -Name DisplayName -Value 'Titan Monitor'
Set-ItemProperty $key -Name DisplayVersion -Value $version
Set-ItemProperty $key -Name Publisher -Value 'Renato161997'
Set-ItemProperty $key -Name DisplayIcon -Value "$exe,0"
Set-ItemProperty $key -Name InstallLocation -Value $dest
Set-ItemProperty $key -Name URLInfoAbout -Value 'https://github.com/Renato161997/titan-monitor'
Set-ItemProperty $key -Name UninstallString -Value "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$dest\uninstall.ps1`""
Set-ItemProperty $key -Name NoModify -Value 1 -Type DWord
Set-ItemProperty $key -Name NoRepair -Value 1 -Type DWord

Start-ScheduledTask -TaskName 'TitanMon Apri'
Write-Host ""
Write-Host "Fatto. Gli aggiornamenti arrivano da soli." -ForegroundColor Green
Start-Sleep -Seconds 3
