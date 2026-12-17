$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $composeArgs = $args
    if (!$composeArgs.Count) {
        $composeArgs = 'up', '-d', '--build', '--wait'
    }
    if ($composeArgs[0] -eq 'up') {
        if (!(Test-Path deployment/local -PathType Container)) {
            & "$PSScriptRoot/init-local.ps1"
        }
        foreach ($project in @(
            'Academic/SGS.Academic.Api'
            'DocumentProcessing/SGS.DocumentProcessing.Service'
            'SemanticAnalysis/SGS.SemanticAnalysis.Service'
        )) {
            $settings = "src/$project/appsettings.Development.json"
            if (!(Test-Path $settings)) {
                New-Item -ItemType File -Path $settings -Value '{}' | Out-Null
            }
        }
    }
    docker compose --env-file deployment/local/compose.env -f compose.yaml -f deployment/compose.development.yaml @composeArgs
    exit $LASTEXITCODE
} finally {
    Pop-Location
}
