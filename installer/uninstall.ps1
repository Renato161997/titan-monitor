# Titan Monitor - disinstallazione (PawnIO resta: si toglie da App installate).
$me = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
if (-not $me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Start-Process powershell.exe -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$($MyInvocation.MyCommand.Path)`""
    exit
}
$dest = Join-Path $env:ProgramFiles 'TitanMon'
Get-Process TitanMon -ErrorAction SilentlyContinue | Stop-Process -Force
'TitanMon', 'TitanMon Apri' | ForEach-Object { Unregister-ScheduledTask -TaskName $_ -Confirm:$false -ErrorAction SilentlyContinue }
Remove-Item (Join-Path ([Environment]::GetFolderPath('Programs')) 'Titan Monitor.lnk') -ErrorAction SilentlyContinue
Remove-Item 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\TitanMon' -Recurse -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 600
Set-Location $env:TEMP
Remove-Item $dest, "$dest.update", "$dest.previous" -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "Titan Monitor rimosso."
Start-Sleep -Seconds 2
