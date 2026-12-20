[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dotnet = $env:DOTNET_ROOT
if (-not [string]::IsNullOrWhiteSpace($dotnet)) {
    $dotnet = Join-Path $dotnet 'dotnet.exe'
}
if ([string]::IsNullOrWhiteSpace($dotnet) -or -not (Test-Path $dotnet)) {
    $system = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
    if (Test-Path $system) {
        $dotnet = $system
    }
}
if ([string]::IsNullOrWhiteSpace($dotnet) -or -not (Test-Path $dotnet)) {
    $local = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
    if (Test-Path $local) {
        $dotnet = $local
    }
}
if ([string]::IsNullOrWhiteSpace($dotnet) -or -not (Test-Path $dotnet)) {
    $dotnet = Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
}
if ([string]::IsNullOrWhiteSpace($dotnet) -or -not (Test-Path $dotnet)) {
    throw 'The .NET 11 SDK was not found. Install it or set DOTNET_ROOT.'
}

$publish = Join-Path $root 'artifacts\publish'
if (Test-Path $publish) {
    Remove-Item $publish -Recurse -Force
}

& $dotnet publish (Join-Path $root 'src\PageSmith.App\PageSmith.App.csproj') `
    --configuration $Configuration `
    --runtime win-x64 `
    --self-contained true `
    --output $publish `
    /p:PublishSingleFile=false
if ($LASTEXITCODE -ne 0) {
    throw 'The WPF application could not be published.'
}

Copy-Item (Join-Path $root 'scripts\bootstrap-worker.ps1') (Join-Path $publish 'bootstrap-worker.ps1')
Copy-Item (Join-Path $root 'README.md') (Join-Path $publish 'README.md')
Copy-Item (Join-Path $root 'OCR_SPEC.md') (Join-Path $publish 'OCR_SPEC.md')
Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md') (Join-Path $publish 'THIRD-PARTY-NOTICES.md')

$archive = Join-Path $root "artifacts\PageSmith-win-x64-$Configuration.zip"
if (Test-Path $archive) {
    Remove-Item $archive -Force
}
Compress-Archive -Path (Join-Path $publish '*') -DestinationPath $archive
Write-Host "Created $archive" -ForegroundColor Green
