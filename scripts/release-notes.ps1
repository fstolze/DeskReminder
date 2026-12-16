# Writes GitHub release notes for one version: its CHANGELOG.md section, then install notes and the
# SHA-256 checksums from the release package. Fails if the version has no dated CHANGELOG section, so a
# release can't go out with "Unreleased" notes.
param(
    [Parameter(Mandatory)] [string]$Version,
    [string]$Output = (Join-Path $PSScriptRoot '..\artifacts\release\release-notes.md'),
    [string]$Sums = (Join-Path $PSScriptRoot '..\artifacts\release\SHA256SUMS.txt'),
    [string]$Changelog = (Join-Path $PSScriptRoot '..\CHANGELOG.md')
)

$ErrorActionPreference = 'Stop'
# Note: PowerShell variable names ignore case, so the lines must not be stored in $changelog ([string] parameter).
$lines = @(Get-Content $Changelog)

$heading = [regex]::new("^## \[$([regex]::Escape($Version))\](.*)$")
$start = -1
for ($i = 0; $i -lt $lines.Count; $i++) {
    if ($heading.IsMatch($lines[$i])) { $start = $i; break }
}
if ($start -lt 0) { throw "CHANGELOG.md has no '## [$Version]' section." }
if ($lines[$start] -match 'Unreleased') {
    throw "CHANGELOG.md still says '$($lines[$start].Trim())'. Replace 'Unreleased' with the release date (YYYY-MM-DD) before tagging."
}

$end = $lines.Count
for ($i = $start + 1; $i -lt $lines.Count; $i++) {
    if ($lines[$i] -match '^## \[') { $end = $i; break }
}
# Repo-relative links in the changelog don't resolve on the release page; point them at the tagged files
# (full URLs in GitHub Actions, relative to the release page otherwise).
$blob = if ($env:GITHUB_SERVER_URL -and $env:GITHUB_REPOSITORY) { "$env:GITHUB_SERVER_URL/$env:GITHUB_REPOSITORY/blob/v$Version/" } else { "../../blob/v$Version/" }
$section = $lines[($start + 1)..($end - 1)] | ForEach-Object {
    $_ -replace '\]\((?!https?://|#)([^)]+)\)', "]($blob`$1)"
}

$notes = @()
$notes += ($section -join "`n").Trim()
$notes += ''
$notes += '## Install'
$notes += ''
$notes += "Download ``DeskReminder-$Version-win-x64.zip``, check it against the checksum below, unzip it to a folder you'll keep, and run ``DeskReminder.exe``. No installer, administrator rights or .NET installation are needed. The zip includes ``INSTALL.md`` and ``LIMITATIONS.md``."
$notes += ''
$notes += 'The program is **not code-signed**, so Windows SmartScreen may warn before the first run.'
if (Test-Path $Sums) {
    $notes += ''
    $notes += '## SHA-256 checksums'
    $notes += ''
    $notes += '```'
    $notes += Get-Content $Sums
    $notes += '```'
}

New-Item -ItemType Directory -Force (Split-Path $Output) | Out-Null
$notes -join "`n" | Set-Content $Output -Encoding utf8
Write-Host "Release notes: $Output"
