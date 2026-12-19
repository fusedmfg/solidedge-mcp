<#
.SYNOPSIS
    Zero-downtime side-by-side local installer for solidedge-mcp on Windows.

.DESCRIPTION
    Publishes CadMcp.Server into an immutable versioned directory under:
      %LOCALAPPDATA%\SolidEdgeMcp\versions\<version>-<sha>[-<timestamp>]\
    and flips the NTFS directory junction:
      %LOCALAPPDATA%\SolidEdgeMcp\current -> versions\<version>-<sha>\

    Because Windows resolves directory junctions at CreateProcess time, already-running
    solidedge-mcp.exe processes lock only their own version directory and never block
    re-pointing the 'current' junction. Running MCP sessions stay undisturbed, and any
    newly spawned session immediately picks up the new build.

.PARAMETER InstallRoot
    Root directory for versioned installs and the 'current' junction.
    Defaults to "$env:LOCALAPPDATA\SolidEdgeMcp".

.PARAMETER Configuration
    Build configuration (default: Release).

.PARAMETER SelfContained
    Publish as a self-contained win-x64 build instead of framework-dependent.

.PARAMETER KeepPrevious
    Number of previous unlocked version folders to retain for quick rollback (default: 2).

.PARAMETER SkipPathUpdate
    Do not modify the user PATH environment variable.

.PARAMETER UpdateProxy
    Force re-publishing the thin hot-swapping proxy (solidedge-mcp-proxy.exe).
    By default the proxy is installed once when missing and left untouched on server upgrades.
#>
[CmdletBinding()]
param(
    [string]$InstallRoot = (Join-Path $env:LOCALAPPDATA "SolidEdgeMcp"),
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [switch]$SelfContained,
    [ValidateRange(0, 20)]
    [int]$KeepPrevious = 2,
    [switch]$SkipPathUpdate,
    [switch]$UpdateProxy
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repoRoot "src\CadMcp.Server\CadMcp.Server.csproj"
$proxyProjectPath = Join-Path $repoRoot "src\CadMcp.Proxy\CadMcp.Proxy.csproj"
$propsPath = Join-Path $repoRoot "Directory.Build.props"

if (-not (Test-Path $projectPath)) {
    throw "Could not find CadMcp.Server.csproj at '$projectPath'."
}

# Read SemVer from Directory.Build.props
[xml]$propsXml = Get-Content -LiteralPath $propsPath
$version = ($propsXml.Project.PropertyGroup.Version | Select-Object -First 1)
if ([string]::IsNullOrWhiteSpace($version)) {
    $version = "0.0.0-local"
}
$version = $version.Trim()

# Read short git SHA (if inside a git repo)
$shortSha = "nogit"
try {
    $shaOut = & git -C $repoRoot rev-parse --short HEAD 2>$null
    if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($shaOut)) {
        $shortSha = $shaOut.Trim()
    }
} catch { }

$versionsRoot = Join-Path $InstallRoot "versions"
$currentLink = Join-Path $InstallRoot "current"
New-Item -ItemType Directory -Path $versionsRoot -Force | Out-Null

# Pick an immutable target folder name; append timestamp if the base folder already exists
# (guarantees we never overwrite a locked folder even when re-installing the same commit).
$baseFolderName = "$version-$shortSha"
$targetDir = Join-Path $versionsRoot $baseFolderName
if (Test-Path -LiteralPath $targetDir) {
    $stamp = Get-Date -Format "yyyyMMdd-HHmmss"
    $targetDir = Join-Path $versionsRoot "$baseFolderName-$stamp"
}
New-Item -ItemType Directory -Path $targetDir -Force | Out-Null

Write-Host "Publishing solidedge-mcp ($version+$shortSha) -> $targetDir" -ForegroundColor Cyan

$publishArgs = @(
    "publish", $projectPath,
    "-c", $Configuration,
    "-r", "win-x64",
    "-o", $targetDir,
    "--nologo", "-v", "q"
)
if ($SelfContained) {
    $publishArgs += @("--self-contained", "true", "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true")
} else {
    $publishArgs += @("--self-contained", "false")
}

& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    try { Remove-Item -LiteralPath $targetDir -Recurse -Force -ErrorAction SilentlyContinue } catch { }
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

$exeInTarget = Join-Path $targetDir "solidedge-mcp.exe"
if (-not (Test-Path -LiteralPath $exeInTarget)) {
    throw "Expected published binary not found at '$exeInTarget'."
}

# Flip the NTFS directory junction 'current' -> $targetDir
if (Test-Path -LiteralPath $currentLink) {
    $item = Get-Item -LiteralPath $currentLink -Force
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        # Removes ONLY the junction reparse point (never deletes target contents or blocks on locked target files)
        [System.IO.Directory]::Delete($currentLink)
    } else {
        throw "'$currentLink' exists and is not a directory junction/symlink. Remove or rename it before installing."
    }
}

New-Item -ItemType Junction -Path $currentLink -Target $targetDir | Out-Null
Write-Host "Updated junction: $currentLink -> $targetDir" -ForegroundColor Green

# Install the permanent hot-swapping stdio proxy once (or when -UpdateProxy is requested)
$proxyDir = Join-Path $InstallRoot "proxy"
$proxyExe = Join-Path $proxyDir "solidedge-mcp-proxy.exe"
if ((Test-Path -LiteralPath $proxyProjectPath) -and ($UpdateProxy -or -not (Test-Path -LiteralPath $proxyExe))) {
    Write-Host "Publishing hot-swap stdio proxy -> $proxyDir" -ForegroundColor Cyan
    New-Item -ItemType Directory -Path $proxyDir -Force | Out-Null
    $proxyPublishArgs = @(
        "publish", $proxyProjectPath,
        "-c", $Configuration,
        "-r", "win-x64",
        "-o", $proxyDir,
        "--nologo", "-v", "q"
    )
    if ($SelfContained) {
        $proxyPublishArgs += @("--self-contained", "true", "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true")
    } else {
        $proxyPublishArgs += @("--self-contained", "false")
    }
    & dotnet @proxyPublishArgs
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish for CadMcp.Proxy failed with exit code $LASTEXITCODE."
    }
    Write-Host "Hot-swap proxy ready: $proxyExe" -ForegroundColor Green
}

# Ensure $currentLink is ahead of %USERPROFILE%\.dotnet\tools in User PATH
if (-not $SkipPathUpdate) {
    $userPath = [Environment]::GetEnvironmentVariable("Path", "User")
    if ($null -eq $userPath) { $userPath = "" }
    $entries = @($userPath -split ';' | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    $normalizedCurrent = $currentLink.TrimEnd('\')
    $filtered = @($entries | Where-Object { $_.TrimEnd('\') -ine $normalizedCurrent })
    # Prepend $currentLink so it takes precedence over any legacy .dotnet\tools global tool shim
    $newEntries = @($normalizedCurrent) + $filtered
    $newUserPath = $newEntries -join ';'
    if ($newUserPath -ne $userPath) {
        [Environment]::SetEnvironmentVariable("Path", $newUserPath, "User")
        Write-Host "Prepended '$normalizedCurrent' to User PATH." -ForegroundColor Green
    }
    # Also update current process PATH for immediate verification
    if (($env:Path -split ';' | Select-Object -First 1).TrimEnd('\') -ine $normalizedCurrent) {
        $env:Path = "$normalizedCurrent;$env:Path"
    }
}

# Best-effort prune old unlocked version folders (keeps current + $KeepPrevious most recent)
$resolvedTarget = [System.IO.Path]::GetFullPath($targetDir).TrimEnd('\')
$oldDirs = @(Get-ChildItem -LiteralPath $versionsRoot -Directory |
    Where-Object { [System.IO.Path]::GetFullPath($_.FullName).TrimEnd('\') -ine $resolvedTarget } |
    Sort-Object LastWriteTimeUtc -Descending)

if ($oldDirs.Count -gt $KeepPrevious) {
    $toPrune = $oldDirs | Select-Object -Skip $KeepPrevious
    foreach ($dir in $toPrune) {
        try {
            Remove-Item -LiteralPath $dir.FullName -Recurse -Force -ErrorAction Stop
            Write-Host "Pruned old version: $($dir.Name)" -ForegroundColor DarkGray
        } catch {
            Write-Host "Skipped locked version (still in use): $($dir.Name)" -ForegroundColor Yellow
        }
    }
}

# Verify the newly active binary through the junction
$activeExe = Join-Path $currentLink "solidedge-mcp.exe"
$verOut = & $activeExe --version
if ($LASTEXITCODE -ne 0) {
    throw "Verification failed: '$activeExe --version' exited with code $LASTEXITCODE."
}
Write-Host "Active install verified: $verOut" -ForegroundColor Cyan

# Remind if a legacy .dotnet\tools shim still exists
$legacyShim = Join-Path $env:USERPROFILE ".dotnet\tools\solidedge-mcp.exe"
if (Test-Path -LiteralPath $legacyShim) {
    Write-Host "Note: Legacy .NET global tool shim still exists at '$legacyShim'. New shells/MCP launches will use '$activeExe' first; you can run 'dotnet tool uninstall -g FusedMfg.SolidEdgeMcp' once old sessions exit." -ForegroundColor DarkYellow
}
