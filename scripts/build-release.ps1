param(
    [string]$Version = "1.0.0",
    [string]$RepositorySlug = "Huthaifa-HajAhmad/tabbed-window",
    # The exact name on the signing certificate. Without it, the app opens the download page and installs nothing.
    [string]$TrustedPublisher = $env:TW_TRUSTED_PUBLISHER,
    [switch]$SkipTests,
    [switch]$Sign,
    [switch]$RequireSigning,
    [switch]$SkipInstaller,
    [switch]$SkipSmokeTest
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$releaseRoot = Join-Path $repoRoot "artifacts\release"
$agentOut = Join-Path $releaseRoot "agent-aot"
$settingsOut = Join-Path $releaseRoot "settings-winui"
$stageDir = Join-Path $releaseRoot "stage"
$symbolsDir = Join-Path $releaseRoot "symbols"

function Ensure-VsWhereOnPath {
    $vsInstaller = "C:\Program Files (x86)\Microsoft Visual Studio\Installer"
    if ((Test-Path $vsInstaller) -and ($env:PATH -notlike "*$vsInstaller*")) {
        $env:PATH = "$vsInstaller;$env:PATH"
    }
}

function Find-Iscc {
    $cmd = Get-Command iscc.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $candidates = @(
        "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
        "C:\Program Files\Inno Setup 6\ISCC.exe",
        (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe")
    )
    foreach ($c in $candidates) {
        if (Test-Path $c) { return $c }
    }
    return $null
}

function Invoke-SmokeTest {
    param([string]$StagedPath)
    $agentExe = Join-Path $StagedPath "TabbedWindow.Agent.exe"
    $settingsExe = Join-Path $StagedPath "TabbedWindow.Settings.exe"
    if (-not (Test-Path $agentExe)) { throw "Missing staged Agent executable: $agentExe" }
    if (-not (Test-Path $settingsExe)) { throw "Missing staged Settings executable: $settingsExe" }

    $tmp = Join-Path ([System.IO.Path]::GetTempPath()) ("wt-rel-smoke-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $tmp | Out-Null
    $pipeName = "wt-rel-pipe-" + [Guid]::NewGuid().ToString("N")
    $settingsJson = Join-Path $tmp "settings.json"
    $workspacesJson = Join-Path $tmp "workspaces.json"
    $journalJson = Join-Path $tmp "journal.json"
    $agentProc = $null
    $settingsProc = $null
    try {
        # PowerShell waits for a windowed program only when its output goes into a pipe.
        $agentVer = (& $agentExe --version | Out-String).Trim()
        if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($agentVer)) {
            throw "Staged Agent --version check failed."
        }
        Write-Output "Staged Agent version: $agentVer"

        $agentArgs = @("--no-tray", "--no-hotkeys", "--no-single-instance", "--pipe-name", $pipeName, "--settings-path", $settingsJson, "--workspaces-path", $workspacesJson, "--journal-path", $journalJson, "--exit-after-ms", "4500")
        $agentProc = Start-Process -FilePath $agentExe -ArgumentList $agentArgs -PassThru -WindowStyle Hidden
        Start-Sleep -Milliseconds 600

        $settingsArgs = @("--pipe-name", $pipeName, "--settings-path", $settingsJson, "--workspaces-path", $workspacesJson, "--page", "status", "--smoke-test-exit-ms", "800")
        $settingsProc = Start-Process -FilePath $settingsExe -ArgumentList $settingsArgs -PassThru
        if (-not $settingsProc.WaitForExit(15000)) {
            $settingsProc.Kill()
            throw "Staged Settings smoke test timed out."
        }
        if ($settingsProc.ExitCode -ne 0) {
            throw "Staged Settings smoke test exited with code $($settingsProc.ExitCode)."
        }
        if (-not $agentProc.WaitForExit(10000)) {
            $agentProc.Kill()
            throw "Staged Agent smoke test did not exit cleanly."
        }
        if ($agentProc.ExitCode -ne 0) {
            throw "Staged Agent smoke test exited with code $($agentProc.ExitCode)."
        }
        Write-Output "Co-located AOT Agent + self-contained WinUI 3 Settings smoke test PASSED."
    } finally {
        if ($settingsProc -and -not $settingsProc.HasExited) { $settingsProc.Kill() }
        if ($agentProc -and -not $agentProc.HasExited) { $agentProc.Kill() }
        if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }
    }
}

Push-Location $repoRoot
# MSBuild also reads properties from environment variables. On its command line, a comma in the name would split it.
$previousPublisher = $env:TrustedPublisher
$env:TrustedPublisher = $TrustedPublisher
try {
    Ensure-VsWhereOnPath
    if (Test-Path $releaseRoot) { Remove-Item $releaseRoot -Recurse -Force }
    New-Item -ItemType Directory -Path $agentOut, $settingsOut, $stageDir, $symbolsDir | Out-Null

    Write-Output "=== 1. Solution Build (Release) ==="
    dotnet build TabbedWindow.sln -c Release -p:VersionPrefix=$Version --nologo
    if ($LASTEXITCODE -ne 0) { throw "Release build failed." }

    if (-not $SkipTests) {
        Write-Output "=== 2. Solution Tests ==="
        dotnet test TabbedWindow.sln -c Release --no-build --nologo
        if ($LASTEXITCODE -ne 0) { throw "Test suite failed." }
    }

    Write-Output "=== 3. Publish Native AOT Agent ==="
    dotnet publish src\TabbedWindow.Agent\TabbedWindow.Agent.csproj -c Release -r win-x64 -p:PublishAot=true -p:VersionPrefix=$Version -o $agentOut --nologo
    if ($LASTEXITCODE -ne 0) { throw "Native AOT Agent publish failed." }

    Write-Output "=== 4. Publish Self-Contained Unpackaged WinUI 3 Settings ==="
    dotnet publish src\TabbedWindow.Settings\TabbedWindow.Settings.csproj -c Release -r win-x64 -p:Platform=x64 -p:SelfContained=true -p:WindowsAppSDKSelfContained=true -p:VersionPrefix=$Version -o $settingsOut --nologo
    if ($LASTEXITCODE -ne 0) { throw "WinUI 3 Settings publish failed." }

    Write-Output "=== 5. Stage Co-Located Payload ==="
    Copy-Item (Join-Path $settingsOut "*") $stageDir -Recurse -Force
    # Unpackaged WinUI 3 with EnableMsixTooling=false emits app .xbf and .pri files in bin/, not publish/.
    $settingsBin = Join-Path $repoRoot "src\TabbedWindow.Settings\bin\x64\Release\net10.0-windows10.0.26100.0\win-x64"
    Get-ChildItem $settingsBin -Filter "*.xbf" -ErrorAction SilentlyContinue | ForEach-Object {
        Copy-Item $_.FullName (Join-Path $stageDir $_.Name) -Force
    }
    $appPri = Join-Path $settingsBin "TabbedWindow.Settings.pri"
    if (Test-Path $appPri) {
        Copy-Item $appPri (Join-Path $stageDir "TabbedWindow.Settings.pri") -Force
    }
    Copy-Item (Join-Path $agentOut "*") $stageDir -Recurse -Force
    Get-ChildItem $stageDir -Filter "*.pdb" -Recurse | ForEach-Object {
        Move-Item $_.FullName (Join-Path $symbolsDir $_.Name) -Force
    }

    if (($Sign -or $RequireSigning) -and [string]::IsNullOrWhiteSpace($TrustedPublisher)) {
        Write-Warning "Signed build without -TrustedPublisher: the app will open the download page instead of installing updates."
    }

    if ($Sign -or $RequireSigning) {
        Write-Output "=== 6. Sign Staged Executables ==="
        $exes = @((Join-Path $stageDir "TabbedWindow.Agent.exe"), (Join-Path $stageDir "TabbedWindow.Settings.exe"))
        & (Join-Path $PSScriptRoot "sign-artifacts.ps1") -Files $exes -RequireSigning:$RequireSigning
    } else {
        Write-Warning "UNSIGNED DEVELOPMENT BUILD: Pass -Sign (with cert env vars) for Authenticode signing."
    }

    if (-not $SkipSmokeTest) {
        Write-Output "=== 7. Co-Located Live Smoke Test ==="
        Invoke-SmokeTest -StagedPath $stageDir
    } else {
        Write-Output "=== 7. Co-Located Live Smoke Test (skipped via -SkipSmokeTest) ==="
    }

    $zipName = "TabbedWindow-$Version-win-x64-portable.zip"
    $zipPath = Join-Path $releaseRoot $zipName
    Write-Output "=== 8. Create Portable ZIP: $zipName ==="
    Compress-Archive -Path (Join-Path $stageDir "*") -DestinationPath $zipPath -CompressionLevel Optimal -Force

    $setupName = "TabbedWindow-$Version-win-x64-setup.exe"
    $setupPath = Join-Path $releaseRoot $setupName
    $builtInstaller = $false
    if (-not $SkipInstaller) {
        $iscc = Find-Iscc
        if ($iscc) {
            Write-Output "=== 9. Compile Inno Setup Installer: $setupName ==="
            $numericVersion = ($Version -split '-')[0]
            & $iscc "/DAppVersion=$Version" "/DNumericVersion=$numericVersion" "/DStageDir=$stageDir" "/DOutputDir=$releaseRoot" (Join-Path $repoRoot "installer\TabbedWindow.iss")
            if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed." }
            $builtInstaller = $true
            if ($Sign -or $RequireSigning) {
                & (Join-Path $PSScriptRoot "sign-artifacts.ps1") -Files @($setupPath) -RequireSigning:$RequireSigning
            }
        } else {
            Write-Warning "ISCC.exe (Inno Setup 6) not found locally; skipped setup .exe compilation. Install JRSoftware.InnoSetup or run in CI."
        }
    }

    Write-Output "=== 10. Generate SHA256SUMS.txt & update-manifest.json ==="
    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
    $zipHash = (Get-FileHash $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $sumLines = @(
        "# Tabbed Window $Version ($(if ($Sign -or $RequireSigning) { 'Signed release check enabled' } else { 'UNSIGNED DEVELOPMENT BUILD' }))",
        "$zipHash  $zipName"
    )
    $installerHash = ""
    if ($builtInstaller -and (Test-Path $setupPath)) {
        $installerHash = (Get-FileHash $setupPath -Algorithm SHA256).Hash.ToLowerInvariant()
        $sumLines += "$installerHash  $setupName"
    }
    [System.IO.File]::WriteAllText((Join-Path $releaseRoot "SHA256SUMS.txt"), (($sumLines -join "`r`n") + "`r`n"), $utf8NoBom)

    if (-not [string]::IsNullOrWhiteSpace($installerHash)) {
        $manifest = [ordered]@{
            schemaVersion = 1
            version = $Version
            publishedAtUtc = [DateTimeOffset]::UtcNow.ToString("O")
            installerUrl = "https://github.com/$RepositorySlug/releases/download/v$Version/$setupName"
            installerSha256 = $installerHash
            portableZipUrl = "https://github.com/$RepositorySlug/releases/download/v$Version/$zipName"
            portableZipSha256 = $zipHash
            releaseNotesUrl = "https://github.com/$RepositorySlug/releases/tag/v$Version"
            minimumOsBuild = 22000
        }
        $manifestJson = $manifest | ConvertTo-Json -Depth 4
        [System.IO.File]::WriteAllText((Join-Path $releaseRoot "update-manifest.json"), $manifestJson, $utf8NoBom)
    } else {
        Write-Warning "Skipped update-manifest.json because no installer .exe was compiled."
    }

    Write-Output "Release artifacts generated under: $releaseRoot"
    Get-ChildItem $releaseRoot -File | Select-Object Name,Length | Format-Table -AutoSize
} finally {
    $env:TrustedPublisher = $previousPublisher
    Pop-Location
}
