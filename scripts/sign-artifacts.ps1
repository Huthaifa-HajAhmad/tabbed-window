param(
    [Parameter(Mandatory = $true)]
    [string[]]$Files,
    [string]$TimestampUrl = "http://timestamp.digicert.com",
    [switch]$RequireSigning
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Find-SignTool {
    $cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $sdkRoot = "C:\Program Files (x86)\Windows Kits\10\bin"
    if (Test-Path $sdkRoot) {
        $match = Get-ChildItem -Path $sdkRoot -Filter signtool.exe -Recurse -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\signtool\.exe$' } |
            Sort-Object FullName -Descending |
            Select-Object -First 1
        if ($match) { return $match.FullName }
    }
    return $null
}

$validFiles = @($Files | Where-Object { Test-Path $_ })
if ($validFiles.Count -eq 0) {
    throw "No existing files were provided to sign-artifacts.ps1."
}

$pfxBase64 = $env:WT_SIGN_CERT_PFX_BASE64
$pfxPassword = $env:WT_SIGN_CERT_PASSWORD
$thumbprint = $env:WT_SIGN_THUMBPRINT
$trustedMeta = $env:WT_TRUSTED_SIGNING_METADATA
$trustedDlib = $env:WT_TRUSTED_SIGNING_DLIB

$hasCert = (-not [string]::IsNullOrWhiteSpace($pfxBase64)) -or
           (-not [string]::IsNullOrWhiteSpace($thumbprint)) -or
           ((-not [string]::IsNullOrWhiteSpace($trustedMeta)) -and (-not [string]::IsNullOrWhiteSpace($trustedDlib)))

if (-not $hasCert) {
    if ($RequireSigning) {
        throw "Authenticode signing is required (-RequireSigning), but no signing secrets were found (set WT_SIGN_CERT_PFX_BASE64 + WT_SIGN_CERT_PASSWORD, WT_SIGN_THUMBPRINT, or WT_TRUSTED_SIGNING_METADATA + WT_TRUSTED_SIGNING_DLIB)."
    }
    Write-Warning "UNSIGNED DEVELOPMENT BUILD: No Authenticode certificate configured. Artifacts were NOT signed."
    exit 0
}

$signTool = Find-SignTool
if (-not $signTool) {
    throw "signtool.exe was not found on PATH or under Windows Kits 10."
}

$tempPfx = $null
try {
    $signArgs = @("sign", "/fd", "SHA256", "/tr", $TimestampUrl, "/td", "SHA256")
    if (-not [string]::IsNullOrWhiteSpace($pfxBase64)) {
        $tempPfx = Join-Path ([System.IO.Path]::GetTempPath()) ("wt-sign-" + [Guid]::NewGuid().ToString("N") + ".pfx")
        [System.IO.File]::WriteAllBytes($tempPfx, [Convert]::FromBase64String($pfxBase64))
        $signArgs += @("/f", $tempPfx)
        if (-not [string]::IsNullOrWhiteSpace($pfxPassword)) {
            # Prefer WT_SIGN_THUMBPRINT or Azure Trusted Signing on shared build hosts so no password appears in argv.
            $signArgs += @("/p", $pfxPassword)
        }
    } elseif (-not [string]::IsNullOrWhiteSpace($thumbprint)) {
        $signArgs += @("/sha1", $thumbprint)
    } else {
        $signArgs += @("/dlib", $trustedDlib, "/dmdf", $trustedMeta)
    }

    foreach ($file in $validFiles) {
        Write-Output "Signing: $file"
        & $signTool @signArgs $file
        if ($LASTEXITCODE -ne 0) {
            throw "signtool sign failed for $file (exit $LASTEXITCODE)."
        }
        & $signTool verify /pa /all $file
        if ($LASTEXITCODE -ne 0) {
            throw "signtool verify failed for $file (exit $LASTEXITCODE)."
        }
    }

    Write-Output "Authenticode signing and verification succeeded for $($validFiles.Count) file(s)."
} finally {
    if ($tempPfx -and (Test-Path $tempPfx)) {
        Remove-Item $tempPfx -Force -ErrorAction SilentlyContinue
    }
}
