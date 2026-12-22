# Makes dist\SpaceVault-Setup-<version>.exe. Run .\build.ps1 first.
# Uses Inno Setup in portable mode: kept in .tools, nothing is installed on the PC.
param([ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '1.0.0')
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot)
if (-not (Test-Path dist\SpaceVault.exe)) { throw 'Run .\build.ps1 first.' }
$iscc = '.tools\inno\ISCC.exe'
if (-not (Test-Path $iscc)) {
  New-Item -ItemType Directory -Force .tools | Out-Null
  $setup = Join-Path (Get-Location) '.tools\innosetup.exe'
  Invoke-WebRequest 'https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/innosetup-7.1.1-x64.exe' -OutFile $setup
  if ((Get-FileHash $setup -Algorithm SHA256).Hash -ne '8a5a6711c3766a6e5fb74f280ba0e3551e719ce94538d901fdbd1f8f9920b3f0') { throw 'The Inno Setup download does not match the expected file.' }
  $p = Start-Process $setup -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/CURRENTUSER','/PORTABLE=1',"/DIR=`"$(Join-Path (Get-Location) '.tools\inno')`"" -Wait -PassThru
  if ($p.ExitCode) { throw "Inno Setup failed ($($p.ExitCode))" }
}
& $iscc /Qp "/DVersion=$Version" installer\SpaceVault.iss
if ($LASTEXITCODE) { exit 1 }
$files = "dist\SpaceVault.exe", "dist\SpaceVault-Setup-$Version.exe"
$files | ForEach-Object { '{0}  {1}' -f (Get-FileHash $_ -Algorithm SHA256).Hash.ToLower(), (Split-Path $_ -Leaf) } | Set-Content dist\SHA256SUMS.txt
Get-Content dist\SHA256SUMS.txt
