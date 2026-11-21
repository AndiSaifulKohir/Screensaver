# Builds dist\QdOledSaver.scr using the C# compiler that ships with Windows (no SDK needed).
$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "C# compiler not found at $csc (.NET Framework 4.x is required)." }

$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$out = Join-Path $dist 'QdOledSaver.scr'
$src = Join-Path $PSScriptRoot 'src\QdOledSaver.cs'

& $csc /nologo /target:winexe /optimize+ /unsafe "/out:$out" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll $src
if ($LASTEXITCODE -ne 0) { throw "Build failed." }
Write-Host "Built $out"
