# Builds the Linux package of the portal (Machine Monitoring + Check Sheets) for a demo server: the web app, then a
# self-contained linux-x64 publish of the API (no .NET runtime needed on the server), zipped with the installer.
#   powershell -ExecutionPolicy Bypass -File deploy\linux\build-package.ps1
param([string]$Out = "$PSScriptRoot\..\..\artifacts")
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot\..\.."
$stage = Join-Path $env:TEMP "pds-stage"
$date = Get-Date -Format 'yyyy-MM-dd-HHmm'

Push-Location "$root\web"; npm run build; if ($LASTEXITCODE -ne 0) { throw 'web build failed' }; Pop-Location
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
dotnet publish "$root\src\PlantDigitalization.Api" -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=false -o "$stage\app"
if ($LASTEXITCODE -ne 0) { throw 'publish failed' }

# Local development settings, keys and logs never go on a server.
Remove-Item "$stage\app\appsettings.Development.json" -ErrorAction SilentlyContinue
Remove-Item "$stage\app\App_Data", "$stage\app\logs", "$stage\app\mail-pickup" -Recurse -ErrorAction SilentlyContinue
Copy-Item "$PSScriptRoot\install-pds.sh" "$stage\install-pds.sh"

New-Item -ItemType Directory -Force $Out | Out-Null
$zip = Join-Path (Resolve-Path $Out) "pds-$date.zip"
if (Test-Path $zip) { Remove-Item $zip }
# Windows' own bsdtar writes a real zip with -a (Git's GNU tar on the PATH does not).
& "$env:SystemRoot\System32\tar.exe" -a -cf $zip -C $stage app install-pds.sh
Copy-Item "$PSScriptRoot\install-pds.sh" (Join-Path (Resolve-Path $Out) 'install-pds.sh') -Force
Get-Item $zip | Select-Object FullName, Length
