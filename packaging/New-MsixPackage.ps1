<#
.SYNOPSIS
Packs a self-contained Kaikukirjuri build into an unsigned MSIX package for the Microsoft Store.

.DESCRIPTION
Copies the build output, the package manifest and the logos into a layout folder, writes the
release version into the manifest and runs makeappx from the Windows SDK. The Store signs the
package during certification, so the result is not signed and cannot be installed by double-click.

.PARAMETER BuildFolder
Output folder of `dotnet publish -r win-x64 --self-contained true`.

.PARAMETER Version
Release version in the form 1.2.3. The Store requires the fourth part to be 0, so it is appended.

.PARAMETER OutputPath
Path of the .msix file to create.

.EXAMPLE
.\packaging\New-MsixPackage.ps1 -BuildFolder out\win-x64\Kaikukirjuri -Version 1.0.2 -OutputPath Kaikukirjuri-1.0.2-win-x64.msix
#>
param(
    [Parameter(Mandatory)] [string] $BuildFolder,
    [Parameter(Mandatory)] [ValidatePattern('^\d+\.\d+\.\d+$')] [string] $Version,
    [Parameter(Mandatory)] [string] $OutputPath
)

$ErrorActionPreference = 'Stop'

function Main {
    $layout = Join-Path ([IO.Path]::GetTempPath()) "kaikukirjuri-msix-$([guid]::NewGuid())"
    try {
        Copy-Item $BuildFolder $layout -Recurse
        Copy-Item (Join-Path $PSScriptRoot 'Images') $layout -Recurse
        Write-Manifest -Destination (Join-Path $layout 'AppxManifest.xml')
        & (Find-MakeAppx) pack /d $layout /p $OutputPath /o
        if ($LASTEXITCODE -ne 0) { throw "makeappx failed with exit code $LASTEXITCODE." }
    }
    finally {
        Remove-Item $layout -Recurse -Force -ErrorAction SilentlyContinue
    }
}

function Write-Manifest([string] $Destination) {
    $manifest = [xml](Get-Content (Join-Path $PSScriptRoot 'AppxManifest.xml') -Raw -Encoding utf8)
    $manifest.Package.Identity.Version = "$Version.0"
    $manifest.Save($Destination)
}

function Find-MakeAppx {
    $found = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\makeappx.exe" -ErrorAction SilentlyContinue |
        Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1
    if (-not $found) { throw 'makeappx.exe not found; install the Windows SDK.' }
    return $found.FullName
}

Main
