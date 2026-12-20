[CmdletBinding()]
param(
    [switch]$Kraken,
    [switch]$Paddle,
    [switch]$DownloadKrakenModel
)

$ErrorActionPreference = 'Stop'
$root = if (Test-Path (Join-Path $PSScriptRoot 'worker')) {
    $PSScriptRoot
} else {
    Split-Path -Parent $PSScriptRoot
}
$python = $env:PAGESMITH_PYTHON
if ([string]::IsNullOrWhiteSpace($python)) {
    $candidate = Join-Path $env:LOCALAPPDATA 'Programs\Python\Python312\python.exe'
    if (Test-Path $candidate) {
        $python = $candidate
    }
}
if ([string]::IsNullOrWhiteSpace($python)) {
    $commandPath = Get-Command python -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty Source
    if ($commandPath -and $commandPath -notlike '*\WindowsApps\*') {
        $python = $commandPath
    }
}
if ([string]::IsNullOrWhiteSpace($python) -or -not (Test-Path $python)) {
    throw 'Python 3.12 was not found. Install it or set PAGESMITH_PYTHON.'
}

$venv = Join-Path $root '.venv'
if (-not (Test-Path $venv)) {
    & $python -m venv $venv
    if ($LASTEXITCODE -ne 0) {
        throw 'The base PageSmith Python environment could not be created.'
    }
}

$venvPython = Join-Path $venv 'Scripts\python.exe'
& $venvPython -m pip install --upgrade pip
$requirements = if ($Kraken) { 'requirements-ocr.txt' } else { 'requirements.txt' }
& $venvPython -m pip install -r (Join-Path $root "worker\$requirements")
if ($LASTEXITCODE -ne 0) {
    throw 'The PageSmith base worker dependencies could not be installed.'
}

if ($DownloadKrakenModel) {
    if (-not $Kraken) {
        throw '-DownloadKrakenModel requires -Kraken.'
    }
    $request = '{"action":"prepare-model","engine":"kraken"}'
    $request | & $venvPython -u (Join-Path $root 'worker\main.py')
}

if ($Paddle) {
    $paddleVenv = Join-Path $root '.venv-paddle'
    if (-not (Test-Path $paddleVenv)) {
        & $python -m venv $paddleVenv
        if ($LASTEXITCODE -ne 0) {
            throw 'The PaddleOCR Python environment could not be created.'
        }
    }
    $paddlePython = Join-Path $paddleVenv 'Scripts\python.exe'
    & $paddlePython -m pip install --upgrade pip
    & $paddlePython -m pip install -r (Join-Path $root 'worker\requirements-paddle.txt')
    if ($LASTEXITCODE -ne 0) {
        throw 'The PaddleOCR worker dependencies could not be installed.'
    }
}

Write-Host 'PageSmith worker setup is complete.' -ForegroundColor Green
