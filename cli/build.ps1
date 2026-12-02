# Builds pxd.exe (the terminal editor) natively and puts it in -Out. The native linker can't work on a network drive,
# so it builds from a copy in %TEMP%. Needs the Visual Studio C++ tools (vswhere finds them).
param([Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path ([IO.Path]::GetTempPath()) 'pxd-build'
if (Test-Path $src) { Remove-Item $src -Recurse -Force }
New-Item -ItemType Directory -Force (Join-Path $src 'cli'), (Join-Path $src 'Data') | Out-Null
Copy-Item (Join-Path $here '*.cs'), (Join-Path $here 'pxd.csproj') (Join-Path $src 'cli')
Copy-Item (Join-Path $here '..\Data\TextFile.cs') (Join-Path $src 'Data')
if (Test-Path (Join-Path $here '..\app.ico')) { Copy-Item (Join-Path $here '..\app.ico') $src }
$env:PATH += ';' + (Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer')
$outDir = Join-Path $src 'out'
dotnet publish (Join-Path $src 'cli\pxd.csproj') -c Release -o $outDir -nologo -v q
if ($LASTEXITCODE) { throw 'pxd.exe did not build' }
$exe = Join-Path $outDir 'pxd.exe'
$result = & $exe --self-test
$code = $LASTEXITCODE
$result | Select-Object -Last 3 | ForEach-Object { Write-Host "pxd: $_" }
if ($code) { throw 'pxd.exe failed its self-test' }
Copy-Item $exe (Join-Path $Out 'pxd.exe') -Force
Remove-Item $src -Recurse -Force
