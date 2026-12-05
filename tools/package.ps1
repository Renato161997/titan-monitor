# Builds Titan Monitor and packs dist\TitanMon-<version>.zip (+ .sha256).
param([Parameter(Mandatory)] [string] $Version, [string] $Out = 'dist')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$bin  = Join-Path $root 'src\TitanMon\bin\Release'

dotnet build (Join-Path $root 'src\TitanMon\TitanMon.csproj') -c Release -p:Version=$Version -nologo -v:minimal
if ($LASTEXITCODE) { throw "build failed" }

$stage = Join-Path $root "$Out\TitanMon-$Version"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null
# WebView2Loader.dll sits next to the exe (x64 build), so runtimes\ and the WPF control are not needed.
Get-ChildItem $bin -File | Where-Object { $_.Extension -in '.exe', '.dll', '.config' -and $_.Name -ne 'Microsoft.Web.WebView2.Wpf.dll' } |
    Copy-Item -Destination $stage
Copy-Item (Join-Path $bin 'ui') -Destination $stage -Recurse
Copy-Item (Join-Path $root 'installer\*') -Destination $stage
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $stage 'LICENSE.txt')
Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md') -Destination $stage

$zip = Join-Path $root "$Out\TitanMon-$Version.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  TitanMon-$Version.zip" | Set-Content -Encoding ascii "$zip.sha256"
Get-ChildItem $stage -Recurse | Select-Object -ExpandProperty FullName | ForEach-Object { $_.Substring($stage.Length + 1) }
Write-Host "$zip  $hash"
