[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

# Führt die Agent Evals gegen ein laufendes Ollama aus (docs/AGENT-EVALS.md).
# Bewusst getrennt von test.ps1 und der CI: Ergebnisse hängen von Hardware und Modell ab.

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $root 'Astra.slnx'
$project = Join-Path $root 'tests/Astra.AgentEvals/Astra.AgentEvals.csproj'
$configurationDirectory = $Configuration.ToLowerInvariant()
$evalHost = Join-Path $root "artifacts/bin/Astra.AgentEvals/$configurationDirectory/Astra.AgentEvals.exe"

if (-not (Test-Path $solution)) {
    throw 'Astra.slnx wurde nicht gefunden.'
}

Push-Location $root
try {
    dotnet build $project --configuration $Configuration
    if ($LASTEXITCODE -ne 0) {
        throw "Build der Evals ist mit Exitcode $LASTEXITCODE fehlgeschlagen."
    }

    & $evalHost
    $exitCode = $LASTEXITCODE
    $report = Get-ChildItem -Path (Join-Path $root 'artifacts/evals') -Filter 'evals-*.md' -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime | Select-Object -Last 1
    if ($report) {
        "Bericht: $($report.FullName)"
    }

    if ($exitCode -ne 0) {
        throw "Evals sind mit Exitcode $exitCode fehlgeschlagen."
    }
}
finally {
    Pop-Location
}
