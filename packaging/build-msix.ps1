<#
  Builds pxd Notepad for the Microsoft Store: pxdNotepad-<version>.msix in -Out (default packaging\out).

    .\packaging\build-msix.ps1                       # placeholders for the identity: fine for a local test
    .\packaging\build-msix.ps1 -IdentityName 12345pxd.pxdNotepad -Publisher "CN=…" -PublisherDisplayName pxd

  It publishes the app self-contained (the Store can't install .NET 10 for customers), draws the logos with
  --store-assets, fills in AppxManifest.xml and packs it with makeappx. The Store signs the upload.

  Local test without signing (Developer Mode on): -Register registers the layout in place. Remove it again with
    Get-AppxPackage *pxdNotepad* | Remove-AppxPackage
#>
param(
    [string]$IdentityName = "pxd.pxdNotepad.Placeholder",
    [string]$Publisher = "CN=00000000-0000-0000-0000-000000000000",
    [string]$PublisherDisplayName = "pxd",
    [string]$Out = (Join-Path $PSScriptRoot "out"),
    [string]$MakeAppx = "C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\makeappx.exe",
    [switch]$Register
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$layout = Join-Path $Out "layout"
if (Test-Path $Out) { Remove-Item $Out -Recurse -Force }
New-Item -ItemType Directory -Force $layout | Out-Null

# 1. The app, with .NET in it
dotnet publish (Join-Path $root "pxdNotepad.csproj") -c Release -r win-x64 --self-contained true -p:SelfContained=true -o $layout
if ($LASTEXITCODE) { throw "publish failed" }

# 2. Logos, drawn by the app itself
$assets = Join-Path $layout "Assets"
$p = Start-Process (Join-Path $layout "pxdNotepad.exe") -ArgumentList '--store-assets', "`"$assets`"" -Wait -PassThru
if ($p.ExitCode -or -not (Test-Path (Join-Path $assets "StoreLogo.scale-200.png"))) { throw "store-assets failed" }
Get-ChildItem $assets -Filter "*.scale-200.png" | ForEach-Object {
    Copy-Item $_.FullName (Join-Path $assets ($_.Name -replace "\.scale-200", "")) -Force   # plain names as a fallback
}

# 3. The manifest
[xml]$proj = Get-Content (Join-Path $root "pxdNotepad.csproj")
$v = [version](($proj.Project.PropertyGroup | Where-Object Version | Select-Object -First 1).Version)
$version = "{0}.{1}.{2}.0" -f $v.Major, $v.Minor, [math]::Max(0, $v.Build)
(Get-Content (Join-Path $PSScriptRoot "AppxManifest.xml") -Raw -Encoding utf8).
    Replace("{{IDENTITY_NAME}}", $IdentityName).Replace("{{PUBLISHER}}", $Publisher).
    Replace("{{PUBLISHER_DISPLAY_NAME}}", $PublisherDisplayName).Replace("{{VERSION}}", $version) |
    Set-Content (Join-Path $layout "AppxManifest.xml") -Encoding utf8

# 4. resources.pri, so Windows picks the scale and target-size logos
$makePri = Join-Path (Split-Path $MakeAppx) "makepri.exe"
$priConfig = Join-Path $Out "priconfig.xml"
& $makePri createconfig /cf $priConfig /dq en-US /pv 10.0.0 /o | Out-Null
& $makePri new /pr $layout /cf $priConfig /mn (Join-Path $layout "AppxManifest.xml") /of (Join-Path $layout "resources.pri") /o | Out-Null
if ($LASTEXITCODE) { throw "makepri failed" }

if ($Register) {
    Add-AppxPackage -Register (Join-Path $layout "AppxManifest.xml")
    Write-Host "Registered."
    return
}

# 5. Pack
$msix = Join-Path $Out "pxdNotepad-$version.msix"
& $MakeAppx pack /o /d $layout /p $msix | Select-Object -Last 2
if ($LASTEXITCODE) { throw "makeappx failed" }
Write-Host ("Done: {0} ({1:0.0} MB)" -f $msix, ((Get-Item $msix).Length / 1MB))
