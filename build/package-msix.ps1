<#
.SYNOPSIS
  Builds IpDash.msix for the Microsoft Store (or for local sideload testing).

.DESCRIPTION
  Publishes the app, fills build/msix/AppxManifest.xml and packs it with makeappx.
  The Store re-signs the package, so it is left unsigned unless -SignWithDevCert is given.
  Identity values come from Partner Center > Product identity; the defaults only work for local tests.
#>
param(
    [string]$Version = "0.1.0.0",
    [string]$AppVersion = "",
    [string]$IdentityName = $(if ($env:STORE_IDENTITY_NAME) { $env:STORE_IDENTITY_NAME } else { "IpDash.Dev" }),
    [string]$Publisher = $(if ($env:STORE_PUBLISHER) { $env:STORE_PUBLISHER } else { "CN=IpDash Dev" }),
    [string]$PublisherDisplayName = $(if ($env:STORE_PUBLISHER_DISPLAY_NAME) { $env:STORE_PUBLISHER_DISPLAY_NAME } else { "IpDash" }),
    [string]$OutDir = "artifacts",
    [switch]$SignWithDevCert
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent

if ($Version -notmatch '^\d+\.\d+\.\d+\.0$') { throw "La versión debe tener la forma X.Y.Z.0 (la Store exige 0 al final)." }

$layout = Join-Path $root "$OutDir/msix-layout"
Remove-Item $layout -Recurse -Force -ErrorAction SilentlyContinue

# Self-contained folder publish (not single-file: MSIX already ships every file).
$versionArgs = @()
if ($AppVersion) { $versionArgs = @("-p:Version=$AppVersion") }
dotnet publish (Join-Path $root "src/IpDash.App") -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=false -p:DebugType=none @versionArgs -o $layout
if ($LASTEXITCODE -ne 0) { throw "dotnet publish falló." }

Copy-Item (Join-Path $PSScriptRoot "msix/Images") (Join-Path $layout "Images") -Recurse

$manifest = Get-Content (Join-Path $PSScriptRoot "msix/AppxManifest.xml") -Raw -Encoding UTF8
$manifest = $manifest.Replace('$IDENTITY_NAME$', $IdentityName).Replace('$PUBLISHER$', $Publisher).
    Replace('$PUBLISHER_DISPLAY_NAME$', $PublisherDisplayName).Replace('$VERSION$', $Version)
[IO.File]::WriteAllText((Join-Path $layout "AppxManifest.xml"), $manifest, [Text.UTF8Encoding]::new($false))

$sdk = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\makeappx.exe" |
    Sort-Object { [version]($_.Directory.Parent.Name) } -Descending | Select-Object -First 1
if (-not $sdk) { throw "No se encontró makeappx.exe (instalá el Windows SDK)." }

$msix = Join-Path $root "$OutDir/IpDash_$($Version)_x64.msix"
& $sdk.FullName pack /o /d $layout /p $msix
if ($LASTEXITCODE -ne 0) { throw "makeappx falló." }

if ($SignWithDevCert) {
    # Local testing only: a self-signed certificate whose subject matches -Publisher.
    $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $Publisher -CertStoreLocation Cert:\CurrentUser\My `
        -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}")
    $signtool = Join-Path $sdk.Directory "signtool.exe"
    & $signtool sign /fd SHA256 /sha1 $cert.Thumbprint $msix
    Write-Host "Para instalarlo, confiá en el certificado $($cert.Thumbprint) (Personas de confianza) y abrí el .msix."
}

Write-Host "Paquete: $msix"
