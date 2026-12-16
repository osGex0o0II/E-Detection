[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^v[0-9]+[.][0-9]+[.][0-9]+$')][string]$Tag,
    [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$ExpectedSha256
)

$ErrorActionPreference = 'Stop'
$repo = 'osGex0o0II/E-Detection'
# Preserve UTF-8 release notes even when the Windows console uses a legacy code page.
$encoded = gh api "repos/$repo/releases/latest" --jq '@base64'
if ($LASTEXITCODE) { throw 'Could not fetch release metadata.' }
$release = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($encoded)) | ConvertFrom-Json
$asset = @($release.assets)[0]
if ($LASTEXITCODE -or !$release.immutable -or $release.tag_name -cne $Tag -or
    $release.assets.Count -ne 1 -or $asset.name -cne 'E-Detection-Setup.exe' -or
    $asset.browser_download_url -cne "https://github.com/$repo/releases/download/$Tag/E-Detection-Setup.exe" -or
    $asset.size -le 0 -or $asset.digest -ne "sha256:$ExpectedSha256") {
    throw 'Latest release does not match the tested installer.'
}

$manifest = [ordered]@{
    tag_name = $release.tag_name
    published_at = ([DateTimeOffset]$release.published_at).ToUniversalTime().ToString('o')
    immutable = $true
    body = ($release.body -split '\[完整更新日志\]', 2)[0].Trim()
    assets = @($asset | Select-Object name, size, digest, browser_download_url)
}
$dir = New-Item -ItemType Directory -Force -Path (Join-Path $PSScriptRoot '../updates')
$manifest | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $dir 'latest.json') -Encoding utf8NoBOM
