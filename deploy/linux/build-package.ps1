# Builds the Linux package for the GNA demo server: the web app, then a self-contained linux-x64
# publish of the API (no .NET runtime needed on the server), zipped with the install script.
#   powershell -ExecutionPolicy Bypass -File deploy\linux\build-package.ps1
param([string]$Out = "$PSScriptRoot\..\..\artifacts")
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot\..\.."
$stage = Join-Path $env:TEMP "gna-demo-stage"
$date = Get-Date -Format 'yyyy-MM-dd'

Push-Location "$root\web"; npm run build; Pop-Location
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
dotnet publish "$root\src\PlantDigitalization.Api" -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=false -o "$stage\app"
if ($LASTEXITCODE -ne 0) { throw 'publish failed' }

# Another customer's logo and local development settings never go on the demo server.
Remove-Item "$stage\app\branding\customer-logo.png", "$stage\app\appsettings.Development.json" -ErrorAction SilentlyContinue
Remove-Item "$stage\app\App_Data", "$stage\app\logs" -Recurse -ErrorAction SilentlyContinue
Copy-Item "$PSScriptRoot\install-gna-demo.sh" "$stage\install-gna-demo.sh"

New-Item -ItemType Directory -Force $Out | Out-Null
$zip = Join-Path (Resolve-Path $Out) "gna-demo-$date.zip"
if (Test-Path $zip) { Remove-Item $zip }
# Windows' own bsdtar writes a real zip with -a (Git's GNU tar on the PATH does not).
& "$env:SystemRoot\System32\tar.exe" -a -cf $zip -C $stage app install-gna-demo.sh
Copy-Item "$PSScriptRoot\install-gna-demo.sh" (Join-Path (Resolve-Path $Out) 'install-gna-demo.sh') -Force
Get-Item $zip | Select-Object FullName, Length
