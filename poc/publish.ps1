# Publishes the M0 prototype as a self-contained, single-file win-x64 executable
# and prints its SHA-256 checksum. Output: artifacts\poc\DeskReminder.Poc.exe
param(
    [string]$Output = (Join-Path $PSScriptRoot '..\artifacts\poc')
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'DeskReminder.Poc\DeskReminder.Poc.csproj'

dotnet publish $project -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $Output
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

$exe = Join-Path $Output 'DeskReminder.Poc.exe'
$hash = Get-FileHash $exe -Algorithm SHA256
"$($hash.Hash.ToLowerInvariant())  DeskReminder.Poc.exe" | Set-Content (Join-Path $Output 'SHA256SUMS.txt') -Encoding ascii
Write-Host "Published $exe"
Write-Host "SHA-256 $($hash.Hash.ToLowerInvariant())"
