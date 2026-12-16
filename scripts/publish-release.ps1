# Builds the DeskReminder release package (spec §4, M3):
#   artifacts/release/DeskReminder-<version>-win-x64.zip
#     DeskReminder.exe  - self-contained single-file win-x64 executable (no .NET install needed)
#     INSTALL.md, LIMITATIONS.md, CHANGELOG.md
#   artifacts/release/SHA256SUMS.txt - checksums of the zip and the exe
# Runs the tests first unless -SkipTests. Publishes nothing anywhere; it only writes local files.
param(
    [string]$Output = (Join-Path $PSScriptRoot '..\artifacts\release'),
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$project = Join-Path $root 'src\DeskReminder.Windows\DeskReminder.Windows.csproj'

# Arguments are passed as an explicit string array: forwarding "-p:Name=Value" through @args splits it in
# two under PowerShell 7 (CI) but not under Windows PowerShell 5.1.
function Invoke-Dotnet([string[]]$Arguments) {
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($Arguments -join ' ') failed with exit code $LASTEXITCODE" }
}

[xml]$csproj = Get-Content $project
$version = ($csproj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ }) | Select-Object -First 1
if (-not $version) { throw "No <Version> in $project" }
$name = "DeskReminder-$version-win-x64"

if (-not $SkipTests) {
    Invoke-Dotnet @('test', (Join-Path $root 'DeskReminder.slnx'), '--configuration', 'Release')
}

$staging = Join-Path $Output $name
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
New-Item -ItemType Directory -Force $staging | Out-Null

# The self-contained publish restore adds publish-only entries (win-x64 runtime packs, ILLink tasks) to the
# lock files. Keep those out of the committed lock files, which pin the build-and-test restore that CI runs
# in locked mode: save them first and put them back afterwards.
$lockFiles = Get-ChildItem $root -Recurse -Filter packages.lock.json | Where-Object { $_.FullName -notmatch '\\(bin|obj|artifacts)\\' }
$saved = @{}
foreach ($f in $lockFiles) { $saved[$f.FullName] = [IO.File]::ReadAllBytes($f.FullName) }
try {
    Invoke-Dotnet @('publish', $project, '--configuration', 'Release', '--runtime', 'win-x64', '--self-contained', 'true',
        '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:DebugType=none',
        '--output', $staging)
}
finally {
    foreach ($path in $saved.Keys) { [IO.File]::WriteAllBytes($path, $saved[$path]) }
}

Copy-Item (Join-Path $root 'docs\install.md') (Join-Path $staging 'INSTALL.md')
Copy-Item (Join-Path $root 'docs\limitations.md') (Join-Path $staging 'LIMITATIONS.md')
Copy-Item (Join-Path $root 'CHANGELOG.md') (Join-Path $staging 'CHANGELOG.md')
$license = Join-Path $root 'LICENSE'
if (Test-Path $license) { Copy-Item $license (Join-Path $staging 'LICENSE.txt') }

$unexpected = Get-ChildItem $staging -File | Where-Object { $_.Name -notin 'DeskReminder.exe', 'INSTALL.md', 'LIMITATIONS.md', 'CHANGELOG.md', 'LICENSE.txt' }
if ($unexpected) { throw "Unexpected files in package: $($unexpected.Name -join ', ')" }

$zip = Join-Path $Output "$name.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $staging '*') -DestinationPath $zip

$exe = Join-Path $staging 'DeskReminder.exe'
$sums = foreach ($file in $zip, $exe) {
    "$((Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant())  $(Split-Path $file -Leaf)"
}
$sums | Set-Content (Join-Path $Output 'SHA256SUMS.txt') -Encoding ascii

$signature = (Get-AuthenticodeSignature $exe).Status
Write-Host ""
Write-Host "Package:   $zip"
Write-Host "Version:   $version"
Write-Host "Exe size:  $([math]::Round((Get-Item $exe).Length / 1MB, 1)) MB"
Write-Host "Signature: $signature"
$sums | ForEach-Object { Write-Host "SHA-256:   $_" }
