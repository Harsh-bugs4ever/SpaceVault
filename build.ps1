# Builds dist\SpaceVault.exe with the C# compiler that is part of Windows. Nothing to install.
#   .\build.ps1                    build the app
#   .\build.ps1 -TestIn <folder>   also run the tests, using a new folder for sample files
param([string]$TestIn, [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '1.0.0')
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"; $csc = "$fw\csc.exe"
$refs = 'System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll','Microsoft.CSharp.dll' | ForEach-Object { "/r:$_" }
$common = @('/nologo','/unsafe','/optimize+','/platform:x64','/warn:4') + $refs
New-Item -ItemType Directory -Force dist | Out-Null
if ($TestIn) {
  New-Item -ItemType Directory $TestIn | Out-Null
  $src = Get-ChildItem src\*.cs | Where-Object Name -ne 'Program.cs' | ForEach-Object FullName
  & $csc @common /target:exe "/win32manifest:assets\app.manifest" "/out:$TestIn\Tests.exe" @src tests\Tests.cs
  if ($LASTEXITCODE) { exit 1 }
  & "$TestIn\Tests.exe" "$TestIn\work"; if ($LASTEXITCODE) { exit 1 }
}
$res = 'src\ui\index.html','src\ui\app.css','src\ui\charts.js','src\ui\app.js','assets\icon.ico','lib\WebView2Loader.dll','lib\Microsoft.Web.WebView2.Core.dll','lib\Microsoft.Web.WebView2.WinForms.dll' | ForEach-Object { "/resource:$_,$(Split-Path $_ -Leaf)" }
New-Item -ItemType Directory -Force .tools | Out-Null
"[assembly: System.Reflection.AssemblyVersion(`"$Version.0`")]" | Set-Content .tools\Version.cs
$src = @(Get-ChildItem src\*.cs | ForEach-Object FullName) + '.tools\Version.cs'
& $csc @common /target:winexe /out:dist\SpaceVault.exe /win32icon:assets\icon.ico /win32manifest:assets\app.manifest /r:lib\Microsoft.Web.WebView2.Core.dll /r:lib\Microsoft.Web.WebView2.WinForms.dll @res @src
if ($LASTEXITCODE) { exit 1 }
"Built dist\SpaceVault.exe ({0:N1} MB)" -f ((Get-Item dist\SpaceVault.exe).Length / 1MB)
