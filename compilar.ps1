$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
& $compiler /nologo /codepage:65001 /optimize+ /target:winexe /out:MonitorArMidea.exe /reference:System.Windows.Forms.dll,System.Drawing.dll,System.Net.Http.dll,System.Web.Extensions.dll,System.Security.dll MonitorArMidea.cs
if ($LASTEXITCODE -ne 0) { throw 'Falha ao compilar Monitor Ar Midea.' }
