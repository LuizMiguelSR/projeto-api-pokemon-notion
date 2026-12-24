#!/usr/bin/env bash
# Usa o gitleaks instalado ou, na falta dele, o do mise.
set -euo pipefail
versao=8.30.1
if gitleaks version >/dev/null 2>&1; then exec gitleaks "$@"; fi
if command -v mise >/dev/null 2>&1; then exec mise x "gitleaks@$versao" -- gitleaks "$@"; fi
echo "Instale o gitleaks $versao para conferir segredos: https://github.com/gitleaks/gitleaks/releases" >&2
exit 1
