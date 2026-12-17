<#
.SYNOPSIS
    Builds the self-contained win-x64 SolidEdge-MCP binary, Windows Installer (.exe), SHA256 checksum, and NuGet tool package.
.DESCRIPTION
    Reads <Version> from Directory.Build.props unless -Version is explicitly specified.
    Requires .NET 10 SDK and Inno Setup 6 (ISCC.exe) to compile the installer.
#>
[CmdletBinding()]
param(
    [string]$Version,
    [switch]$SkipNuPkg
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot

# 1. Resolve version from Directory.Build.props if not passed
if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$props = Get-Content (Join-Path $RepoRoot "Directory.Build.props")
    $Version = $props.Project.PropertyGroup.Version
    if ([string]::IsNullOrWhiteSpace($Version)) {
        throw "Could not read <Version> from Directory.Build.props."
    }
}
Write-Host "Building SolidEdge-MCP v$Version..." -ForegroundColor Cyan

$PublishDir   = Join-Path $RepoRoot "artifacts\publish\win-x64"
$InstallerDir = Join-Path $RepoRoot "artifacts\installer"
$NuPkgDir     = Join-Path $RepoRoot "artifacts\nupkg"

if (Test-Path $PublishDir) { Remove-Item -Recurse -Force $PublishDir }
New-Item -ItemType Directory -Force -Path $PublishDir, $InstallerDir | Out-Null

# 2. Publish self-contained single-file win-x64 executable (zero .NET SDK required on target machine)
Write-Host "Publishing self-contained win-x64 binary..."
dotnet publish (Join-Path $RepoRoot "src\CadMcp.Server\CadMcp.Server.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=none `
    -p:Version=$Version `
    -o $PublishDir `
    --nologo -v q

if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }

$ExePath = Join-Path $PublishDir "solidedge-mcp.exe"
if (-not (Test-Path $ExePath)) { throw "Expected published binary not found at $ExePath." }

# Smoke-test published binary
$verOut = & $ExePath --version
if ($LASTEXITCODE -ne 0) { throw "Published binary --version smoke test failed." }
Write-Host "Verified binary: $verOut" -ForegroundColor Green

# 3. Locate Inno Setup 6 compiler (ISCC.exe)
$iscc = Get-Command iscc -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source
if (-not $iscc) {
    $candidates = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles}\Inno Setup 6\ISCC.exe",
        "${env:LOCALAPPDATA}\Programs\Inno Setup 6\ISCC.exe"
    )
    $iscc = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $iscc) {
    throw "Inno Setup 6 (ISCC.exe) not found. Install via: winget install -e --id JRSoftware.InnoSetup"
}

# 4. Compile Windows Installer (.exe)
$IssFile = Join-Path $RepoRoot "installer\SolidEdgeMcp.iss"
Write-Host "Compiling Windows installer with $iscc..."
& $iscc "/DMyAppVersion=$Version" "/DPublishDir=$PublishDir" "/DOutputDir=$InstallerDir" $IssFile
if ($LASTEXITCODE -ne 0) { throw "ISCC failed with exit code $LASTEXITCODE." }

$SetupExe = Join-Path $InstallerDir "SolidEdgeMcp-Setup-$Version-win-x64.exe"
if (-not (Test-Path $SetupExe)) { throw "Expected installer not found at $SetupExe." }

# 5. Generate SHA256 checksum
$hash = (Get-FileHash -Algorithm SHA256 -Path $SetupExe).Hash.ToLowerInvariant()
$hashLine = "$hash  $(Split-Path -Leaf $SetupExe)"
Set-Content -Path "$SetupExe.sha256" -Value $hashLine -Encoding ascii
Write-Host "Installer built: $SetupExe ($((Get-Item $SetupExe).Length / 1MB -as [int]) MB)" -ForegroundColor Green
Write-Host "SHA256: $hashLine"

# 6. Optionally pack .NET global tool NuGet package
if (-not $SkipNuPkg) {
    New-Item -ItemType Directory -Force -Path $NuPkgDir | Out-Null
    Write-Host "Packing .NET global tool (.nupkg)..."
    dotnet pack (Join-Path $RepoRoot "src\CadMcp.Server\CadMcp.Server.csproj") `
        -c Release `
        -p:Version=$Version `
        -o $NuPkgDir `
        --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "dotnet pack failed with exit code $LASTEXITCODE." }
}

Write-Host "Done! Artifacts available under artifacts\installer\ and artifacts\nupkg\." -ForegroundColor Cyan
