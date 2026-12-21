#Requires -Version 7.2
[CmdletBinding()]
param(
    [string] $Executable = (Join-Path $PSScriptRoot 'dist\MeetRecorder.exe')
)

$ErrorActionPreference = 'Stop'
$releaseFile = Get-Item -LiteralPath $Executable
$version = $releaseFile.VersionInfo.ProductVersion.Split('+')[0]
if ($version -notmatch '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$') {
    throw 'The executable must have a stable three-part product version.'
}
if ($releaseFile.Length -le 0 -or $releaseFile.Length -gt 512MB) {
    throw 'The executable is outside the update size limit.'
}

$keyName = 'xinun.simple_recording_tool.update-signing.v1'
$provider = [System.Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider
$key = [System.Security.Cryptography.CngKey]::Open($keyName, $provider)
try {
    $signer = [System.Security.Cryptography.ECDsaCng]::new($key)
    try {
        $trustedKey = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'UpdateSigningPublicKey.txt') -Raw).Trim()
        if ([Convert]::ToBase64String($signer.ExportSubjectPublicKeyInfo()) -cne $trustedKey) {
            throw 'The signing key does not match the public key embedded in the app.'
        }

        $payload = [System.Text.Encoding]::UTF8.GetBytes((@{
            app = 'MeetRecorder'
            runtime = 'win-x64'
            version = $version
            size = $releaseFile.Length
            sha256 = (Get-FileHash -LiteralPath $releaseFile.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        } | ConvertTo-Json -Compress))
        $signature = $signer.SignData($payload, [System.Security.Cryptography.HashAlgorithmName]::SHA256,
            [System.Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)
        $manifest = @{
            payload = [Convert]::ToBase64String($payload)
            signature = [Convert]::ToBase64String($signature)
        } | ConvertTo-Json -Compress
        $output = Join-Path $releaseFile.DirectoryName 'latest.json'
        [System.IO.File]::WriteAllText($output, $manifest)
        Write-Host "Signed v$version update: $output"
    } finally {
        $signer.Dispose()
    }
} finally {
    $key.Dispose()
}
