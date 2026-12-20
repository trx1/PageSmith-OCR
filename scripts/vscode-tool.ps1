[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('Build', 'Test', 'Run', 'Health')]
    [string]$Task
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

function Find-DotNet {
    $system = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
    if (Test-Path $system) {
        $sdk = & $system --list-sdks | Where-Object { $_ -like '11.*' } | Select-Object -First 1
        if ($sdk) {
            return $system
        }
    }

    $local = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
    if (Test-Path $local) {
        $sdk = & $local --list-sdks | Where-Object { $_ -like '11.*' } | Select-Object -First 1
        if ($sdk) {
            return $local
        }
    }

    $command = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($command) {
        return $command.Source
    }

    throw 'The .NET 11 SDK was not found. Install it or set DOTNET_ROOT.'
}

function Find-Python {
    $virtualEnvironment = Join-Path $root '.venv\Scripts\python.exe'
    if (Test-Path $virtualEnvironment) {
        return $virtualEnvironment
    }

    $configured = $env:PAGESMITH_PYTHON
    if (-not [string]::IsNullOrWhiteSpace($configured) -and (Test-Path $configured)) {
        return $configured
    }

    $local = Join-Path $env:LOCALAPPDATA 'Programs\Python\Python312\python.exe'
    if (Test-Path $local) {
        return $local
    }

    throw 'Python 3.12 was not found. Run scripts\bootstrap-worker.ps1 first.'
}

Push-Location $root
try {
    $dotnet = Find-DotNet
    $env:DOTNET_ROOT = Split-Path -Parent $dotnet
    switch ($Task) {
        'Build' {
            & $dotnet build PageSmith.sln
            exit $LASTEXITCODE
        }
        'Test' {
            & $dotnet test PageSmith.sln --no-restore
            if ($LASTEXITCODE -ne 0) {
                exit $LASTEXITCODE
            }

            $python = Find-Python
            $env:PYTHONPATH = Join-Path $root 'worker'
            & $python -m unittest discover -s worker\tests -t worker -v
            exit $LASTEXITCODE
        }
        'Run' {
            & $dotnet run --project src\PageSmith.App\PageSmith.App.csproj
            exit $LASTEXITCODE
        }
        'Health' {
            $python = Find-Python
            '{"action":"health"}' | & $python -u worker\main.py
            exit $LASTEXITCODE
        }
    }
}
finally {
    Pop-Location
}
