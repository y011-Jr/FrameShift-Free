$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$src = Join-Path $root 'src'
$dist = Join-Path $root 'dist'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler -PathType Leaf)) { throw 'Microsoft .NET Framework x64 compiler unavailable.' }
New-Item -ItemType Directory -Path $dist -Force | Out-Null
$exe = Join-Path $dist 'FrameShift-Free-v0.3.1.exe'
$arguments = @('/nologo','/target:winexe','/platform:x64','/optimize+','/warn:4','/warnaserror+',"/out:$exe",
  "/win32manifest:$src\app.manifest","/win32icon:$src\FrameShift.ico",
  '/reference:System.Core.dll','/reference:System.Drawing.dll','/reference:System.Windows.Forms.dll',
  '/reference:System.Management.dll','/reference:System.Web.Extensions.dll','/reference:System.Xml.dll',
  "$src\FrameShift.cs")
& $compiler @arguments
if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Compilation failed.' }
$test = Start-Process -FilePath $exe -ArgumentList '--self-test' -PassThru -Wait
if ($test.ExitCode -ne 0) { throw "Self-test failed: $($test.ExitCode)" }
$hash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  FrameShift-Free-v0.3.1.exe" | Set-Content -LiteralPath (Join-Path $dist 'SHA256SUMS.txt') -Encoding Ascii
Write-Host "Build and self-test passed. Unsigned candidate: $exe SHA256 $hash"
