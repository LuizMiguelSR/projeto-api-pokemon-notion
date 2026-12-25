#!/usr/bin/env bash
# Rode uma vez por clone: liga os hooks do Git só neste repositório.
set -euo pipefail
cd "$(dirname "$0")/.."
git config --local core.hooksPath .githooks
scripts/gitleaks.sh version >/dev/null
echo "Hooks ligados."
