#!/bin/sh
set -eu

cd "$(dirname "$0")/.."

if [ "$#" -eq 0 ]; then
    set -- up -d --build --wait
fi

if [ "$1" = up ]; then
    if [ ! -d deployment/local ]; then
        sh deployment/init-local.sh
    fi

    for project in Academic/SGS.Academic.Api \
        DocumentProcessing/SGS.DocumentProcessing.Service \
        SemanticAnalysis/SGS.SemanticAnalysis.Service; do
        settings="src/$project/appsettings.Development.json"
        if [ ! -e "$settings" ]; then
            (set -C; printf '{}\n' > "$settings")
        fi
    done
fi

exec docker compose --env-file deployment/local/compose.env \
    -f compose.yaml -f deployment/compose.development.yaml "$@"
