# Run in Windows PowerShell 5.1 as the user running Erapkey.
[CmdletBinding(SupportsShouldProcess)]
param(
    [string] $ExternalLocation,
    [ValidateSet('Debug', 'Release')] [string] $Configuration = 'Debug',
    [string] $SdkBin,
    [switch] $Unregister,
    [switch] $TrustOnThisMachine
)

$ErrorActionPreference = 'Stop'
$desktop = Join-Path (Split-Path -Parent $PSScriptRoot) 'Erapkey.Desktop'
$isDebug = $Configuration -eq 'Debug'
$exeManifest = if ($isDebug) { 'Erapkey.Dev.manifest' } else { 'Erapkey.manifest' }
[xml] $identityManifest = Get-Content -Raw -LiteralPath (Join-Path $desktop "Package\$exeManifest")
$identity = $identityManifest.SelectSingleNode("//*[local-name()='msix']")
$packageName = $identity.GetAttribute('packageName')
$publisher = $identity.GetAttribute('publisher')

if ($Unregister) {
    $installed = Get-AppxPackage -Name $packageName
    if ($installed -and $PSCmdlet.ShouldProcess($packageName, 'Remove passkey identity package')) {
        $installed | Remove-AppxPackage
    }
    return
}

if (-not $ExternalLocation) {
    $ExternalLocation = Join-Path $desktop "bin\$Configuration\win-x64"
}
$ExternalLocation = (Resolve-Path -LiteralPath $ExternalLocation).Path
if (-not (Test-Path -LiteralPath (Join-Path $ExternalLocation 'Erapkey.exe') -PathType Leaf)) {
    throw "Erapkey.exe is missing from $ExternalLocation. Build Erapkey first."
}

if (-not $SdkBin) {
    $kits = (Get-ItemProperty 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows Kits\Installed Roots' -ErrorAction SilentlyContinue).KitsRoot10
    if (-not $kits) { $kits = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Windows Kits\10' }
    $SdkBin = Get-ChildItem -LiteralPath (Join-Path $kits 'bin') -Directory -ErrorAction SilentlyContinue |
        Sort-Object { try { [version] $_.Name } catch { [version] '0.0' } } -Descending |
        ForEach-Object { Join-Path $_.FullName 'x64' } |
        Where-Object {
            (Test-Path (Join-Path $_ 'makeappx.exe')) -and
            (Test-Path (Join-Path $_ 'makepri.exe')) -and
            (Test-Path (Join-Path $_ 'signtool.exe'))
        } |
        Select-Object -First 1
}
if (-not $SdkBin) { throw 'Install the Windows SDK or use -SdkBin to specify a directory with MakeAppx, MakePri and SignTool.' }
$makeAppx = (Resolve-Path -LiteralPath (Join-Path $SdkBin 'makeappx.exe')).Path
$makePri = (Resolve-Path -LiteralPath (Join-Path $SdkBin 'makepri.exe')).Path
$signTool = (Resolve-Path -LiteralPath (Join-Path $SdkBin 'signtool.exe')).Path
$trustStore = 'Cert:\LocalMachine\TrustedPeople'
$certificates = @(Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Where-Object {
    $_.Subject -eq $publisher -and $_.Issuer -eq $publisher -and $_.HasPrivateKey -and
    $_.NotBefore -le (Get-Date) -and $_.NotAfter -gt (Get-Date).AddDays(1)
} | Sort-Object NotAfter -Descending)
$cert = $certificates | Where-Object {
    Test-Path -LiteralPath (Join-Path $trustStore $_.Thumbprint)
} | Select-Object -First 1
if (-not $cert -and -not $TrustOnThisMachine) {
    throw "The signing certificate for $publisher is not trusted in $trustStore. Run this script with -TrustOnThisMachine in Windows PowerShell started as Administrator, using the same Windows account."
}

$action = "Sign and register $packageName for the current user"
if (-not $cert) { $action += " and trust the signing certificate in $trustStore" }
if (-not $PSCmdlet.ShouldProcess($ExternalLocation, $action)) { return }
if ($TrustOnThisMachine) {
    $principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw '-TrustOnThisMachine requires Windows PowerShell started as Administrator.'
    }
}

$tempRoot = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path
$temp = Join-Path $tempRoot ("erapkey-identity-" + [guid]::NewGuid())
$package = Join-Path $temp 'Package'
$assets = Join-Path $desktop 'Package\Assets'
New-Item -ItemType Directory -Path (Join-Path $package 'Assets') | Out-Null
try {
    [xml] $manifest = Get-Content -Raw -LiteralPath (Join-Path $desktop 'Package\AppxManifest.xml')
    $manifest.Package.Identity.Name = $packageName
    $manifest.Package.Identity.Publisher = $publisher
    if ($isDebug) {
        $manifest.Package.Properties.DisplayName = 'Erapkey (Dev)'
        $manifest.SelectSingleNode("//*[local-name()='VisualElements']").SetAttribute('DisplayName', 'Erapkey (Dev)')
        $manifest.SelectSingleNode("//*[local-name()='Class']").SetAttribute('Id', 'bd413a83-0fea-4367-8cf7-196ce1b53efb')
    }
    $manifest.Save((Join-Path $package 'AppxManifest.xml'))
    Copy-Item -Path (Join-Path $assets '*.png') -Destination (Join-Path $package 'Assets')

    $priConfigPath = Join-Path $temp 'priconfig.xml'
    & $makePri createconfig /cf $priConfigPath /dq en-US
    if ($LASTEXITCODE -ne 0) { throw "MakePri createconfig failed ($LASTEXITCODE)." }
    [xml] $priConfig = Get-Content -LiteralPath $priConfigPath -Raw
    # Keep every DPI and theme variant in the main package instead of generating resource packs.
    $packaging = $priConfig.SelectSingleNode('/resources/packaging')
    if ($packaging) { [void]$packaging.ParentNode.RemoveChild($packaging) }
    $priConfig.Save($priConfigPath)
    & $makePri new /pr $package /cf $priConfigPath /of (Join-Path $package 'resources.pri')
    if ($LASTEXITCODE -ne 0) { throw "MakePri new failed ($LASTEXITCODE)." }

    $msix = Join-Path $temp "$packageName.msix"
    & $makeAppx pack /nv /d $package /p $msix
    if ($LASTEXITCODE -ne 0) { throw "MakeAppx failed ($LASTEXITCODE)." }

    if (-not $cert) { $cert = $certificates | Select-Object -First 1 }
    if (-not $cert) {
        $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $publisher -CertStoreLocation Cert:\CurrentUser\My -KeyExportPolicy NonExportable
    }
    & $signTool sign /fd SHA256 /sha1 $cert.Thumbprint $msix
    if ($LASTEXITCODE -ne 0) { throw "SignTool failed ($LASTEXITCODE)." }

    $trustPath = Join-Path $trustStore $cert.Thumbprint
    $imported = -not (Test-Path -LiteralPath $trustPath)
    if ($imported -and -not $TrustOnThisMachine) {
        throw "The signing certificate for $publisher is no longer trusted in $trustStore. Run with -TrustOnThisMachine from an elevated Windows PowerShell."
    }
    if ($imported) {
        $cer = Join-Path $temp 'signing.cer'
        Export-Certificate -Cert $cert -FilePath $cer | Out-Null
        Import-Certificate -FilePath $cer -CertStoreLocation $trustStore | Out-Null
    }
    try {
        # AppX resolves the logos against the external location for a sparse package.
        $externalAssets = Join-Path $ExternalLocation 'Assets'
        New-Item -ItemType Directory -Path $externalAssets -Force | Out-Null
        Copy-Item -Path (Join-Path $assets '*.png') -Destination $externalAssets -Force
        Add-AppxPackage -Path $msix -ExternalLocation $ExternalLocation -DeferRegistrationWhenPackagesAreInUse
    }
    catch {
        if ($imported) { Remove-Item -LiteralPath $trustPath -ErrorAction Continue }
        throw
    }
    $installed = Get-AppxPackage -Name $packageName
    if ($installed -and $installed.Version -lt [version]$manifest.Package.Identity.Version) {
        Write-Warning 'The package update is pending. Exit Erapkey so Windows can finish registering it.'
    }
    $installed | Select-Object Name, PackageFullName
}
finally {
    $actualTemp = (Resolve-Path -LiteralPath $temp).Path
    if ($actualTemp -eq $temp -and (Split-Path -Parent $actualTemp) -eq $tempRoot) {
        Remove-Item -LiteralPath $actualTemp -Recurse -Force
    }
}
