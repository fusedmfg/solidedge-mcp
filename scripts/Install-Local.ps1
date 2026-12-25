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

# Install/update the permanent hot-swapping stdio proxy.
# - Filter running proxy processes strictly to executables living under $proxyDir.
# - Whenever a matching proxy process is running, stage to a temp directory and swap via
#   rename-aside (.old with unique GUID) with rollback on partial failure.
$proxyDir = Join-Path $InstallRoot "proxy"
$proxyExe = Join-Path $proxyDir "solidedge-mcp-proxy.exe"
$normalizedProxyDir = [System.IO.Path]::GetFullPath($proxyDir).TrimEnd('\') + '\'
$runningProxies = @(Get-Process -Name "solidedge-mcp-proxy" -ErrorAction SilentlyContinue | Where-Object {
    try {
        $procPath = $_.Path
        if ([string]::IsNullOrWhiteSpace($procPath)) { return $true }
        [System.IO.Path]::GetFullPath($procPath).StartsWith($normalizedProxyDir, [StringComparison]::OrdinalIgnoreCase)
    } catch {
        # Conservatively treat unreadable process path as matching
        return $true
    }
})
$proxyRunning = $runningProxies.Count -gt 0

if (Test-Path -LiteralPath $proxyProjectPath) {
    $shouldPublishProxy = $UpdateProxy -or (-not (Test-Path -LiteralPath $proxyExe)) -or (-not $proxyRunning)
    if ($shouldPublishProxy) {
        New-Item -ItemType Directory -Path $proxyDir -Force | Out-Null
        # Clean up any leftover .old files from a previous staged upgrade (best-effort)
        Get-ChildItem -LiteralPath $proxyDir -Filter "*.old" -Recurse -ErrorAction SilentlyContinue | ForEach-Object {
            try { Remove-Item -LiteralPath $_.FullName -Force -ErrorAction Stop } catch { }
        }

        $stagingDir = if ($proxyRunning) {
            Join-Path $InstallRoot ("proxy-staging-" + [Guid]::NewGuid().ToString("N"))
        } else {
            $proxyDir
        }

        Write-Host "Publishing hot-swap stdio proxy -> $stagingDir" -ForegroundColor Cyan
        New-Item -ItemType Directory -Path $stagingDir -Force | Out-Null
        $proxyPublishArgs = @(
            "publish", $proxyProjectPath,
            "-c", $Configuration,
            "-r", "win-x64",
            "-o", $stagingDir,
            "--nologo", "-v", "q"
        )
        if ($SelfContained) {
            $proxyPublishArgs += @("--self-contained", "true", "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true")
        } else {
            $proxyPublishArgs += @("--self-contained", "false")
        }
        & dotnet @proxyPublishArgs
        if ($LASTEXITCODE -ne 0) {
            if ($stagingDir -ne $proxyDir -and (Test-Path -LiteralPath $stagingDir)) {
                try { Remove-Item -LiteralPath $stagingDir -Recurse -Force -ErrorAction SilentlyContinue } catch { }
            }
            throw "dotnet publish for CadMcp.Proxy failed with exit code $LASTEXITCODE."
        }

        $stagedProxyExe = Join-Path $stagingDir "solidedge-mcp-proxy.exe"
        if (-not (Test-Path -LiteralPath $stagedProxyExe)) {
            if ($stagingDir -ne $proxyDir -and (Test-Path -LiteralPath $stagingDir)) {
                try { Remove-Item -LiteralPath $stagingDir -Recurse -Force -ErrorAction SilentlyContinue } catch { }
            }
            throw "Expected published proxy binary not found at '$stagedProxyExe'."
        }

        if ($stagingDir -ne $proxyDir) {
            $movedBackups = New-Object System.Collections.Generic.List[hashtable]
            $copiedNew = New-Object System.Collections.Generic.List[string]
            try {
                $stamp = Get-Date -Format "yyyyMMdd-HHmmss"
                $shortId = [Guid]::NewGuid().ToString("N").Substring(0, 8)
                $stagingFull = [System.IO.Path]::GetFullPath($stagingDir).TrimEnd('\') + '\'
                foreach ($stagedFile in Get-ChildItem -LiteralPath $stagingDir -Recurse -File) {
                    $relPath = [System.IO.Path]::GetFullPath($stagedFile.FullName).Substring($stagingFull.Length)
                    $destFile = Join-Path $proxyDir $relPath
                    $destDir = Split-Path -Parent $destFile
                    if (-not (Test-Path -LiteralPath $destDir)) {
                        New-Item -ItemType Directory -Path $destDir -Force | Out-Null
                    }
                    if (Test-Path -LiteralPath $destFile) {
                        try {
                            Copy-Item -LiteralPath $stagedFile.FullName -Destination $destFile -Force -ErrorAction Stop
                        } catch {
                            # Rename locked file aside with unique suffix so the new binary lands at the canonical path
                            $oldPath = "$destFile.$stamp.$shortId.old"
                            Move-Item -LiteralPath $destFile -Destination $oldPath -Force -ErrorAction Stop
                            $movedBackups.Add(@{ Original = $destFile; Backup = $oldPath })
                            Copy-Item -LiteralPath $stagedFile.FullName -Destination $destFile -Force -ErrorAction Stop
                        }
                    } else {
                        Copy-Item -LiteralPath $stagedFile.FullName -Destination $destFile -Force -ErrorAction Stop
                        $copiedNew.Add($destFile)
                    }
                }
                if (-not (Test-Path -LiteralPath $proxyExe)) {
                    throw "Expected proxy binary missing at '$proxyExe' after staged swap."
                }
                Write-Host "Staged hot-swap proxy update into '$proxyDir'. Restart your MCP client once to load the updated proxy binary." -ForegroundColor Yellow
            } catch {
                # Roll back newly copied files and moved backups on partial failure
                foreach ($newFile in $copiedNew) {
                    try { if (Test-Path -LiteralPath $newFile) { Remove-Item -LiteralPath $newFile -Force -ErrorAction SilentlyContinue } } catch { }
                }
                foreach ($entry in $movedBackups) {
                    try {
                        if (Test-Path -LiteralPath $entry.Original) { Remove-Item -LiteralPath $entry.Original -Force -ErrorAction SilentlyContinue }
                        if (Test-Path -LiteralPath $entry.Backup) { Move-Item -LiteralPath $entry.Backup -Destination $entry.Original -Force -ErrorAction SilentlyContinue }
                    } catch { }
                }
                throw "Failed to swap updated proxy into '$proxyDir' while proxy is running (rolled back partial changes). Close MCP sessions and re-run Install-Local.ps1 -UpdateProxy. Detail: $($_.Exception.Message)"
            } finally {
                if (Test-Path -LiteralPath $stagingDir) {
                    try { Remove-Item -LiteralPath $stagingDir -Recurse -Force -ErrorAction SilentlyContinue } catch { }
                }
            }
        } else {
            if (-not (Test-Path -LiteralPath $proxyExe)) {
                throw "Expected proxy binary missing at '$proxyExe' after publish."
            }
            $proxyVerOut = & $proxyExe --version
            if ($LASTEXITCODE -ne 0) {
                throw "Verification failed: '$proxyExe --version' exited with code $LASTEXITCODE."
            }
            Write-Host "Hot-swap proxy ready & verified: $proxyExe ($proxyVerOut)" -ForegroundColor Green
        }
    } else {
        Write-Host "Note: solidedge-mcp-proxy is currently running; leaving proxy binary untouched. Run 'scripts\Install-Local.ps1 -UpdateProxy' to stage an updated proxy binary." -ForegroundColor Yellow
    }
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
