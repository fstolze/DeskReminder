# Publishes the WPF popup prototype as a self-contained, single-file win-x64 executable
# and prints its SHA-256 checksum. Output: artifacts\wpf-poc\DeskReminder.WpfPoc.exe
param(
    [string]$Output = (Join-Path $PSScriptRoot '..\artifacts\wpf-poc')
)

$ErrorActionPreference = 'Stop'
$projectDir = Join-Path $PSScriptRoot 'DeskReminder.WpfPoc'
$project = Join-Path $projectDir 'DeskReminder.WpfPoc.csproj'
$lock = Join-Path $projectDir 'packages.lock.json'

# A runtime-specific publish rewrites the lock file; keep the committed one.
$savedLock = Get-Content $lock -Raw
try {
    dotnet publish $project -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $Output
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }
}
finally {
    [IO.File]::WriteAllText($lock, $savedLock)
}

$exe = Join-Path $Output 'DeskReminder.WpfPoc.exe'
$hash = Get-FileHash $exe -Algorithm SHA256
"$($hash.Hash.ToLowerInvariant())  DeskReminder.WpfPoc.exe" | Set-Content (Join-Path $Output 'SHA256SUMS.txt') -Encoding ascii
Write-Host "Published $exe"
Write-Host "SHA-256 $($hash.Hash.ToLowerInvariant())"
