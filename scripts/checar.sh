#!/usr/bin/env bash
# Confere o projeto antes da entrega. --rapido pula os testes que sobem um MySQL.
set -euo pipefail
cd "$(dirname "$0")/.."

# O Claude só lê a configuração da pasta em que foi aberto, por isso ela existe na raiz e na subpasta.
cmp .claude/settings.json PokemonNotionApi/.claude/settings.json

filtro=()
[[ ${1:-} == --rapido ]] && filtro=(--filter "Category!=Integracao")

if [[ -f PokemonNotionApi.Tests/PokemonNotionApi.Tests.csproj ]]; then
  dotnet test PokemonNotionApi.Tests --nologo -v quiet "${filtro[@]}"
else
  dotnet build PokemonNotionApi --nologo -v quiet
fi

# O uv monta um ambiente à parte com as dependências do scraper, sem instalar nada no sistema.
testes=(python -m unittest discover -s PokemonNotionApi/Scraping/tests)
if command -v uv >/dev/null 2>&1; then
  uv run --quiet --no-project --with-requirements PokemonNotionApi/Scraping/requirements.txt "${testes[@]}"
else
  "${PYTHON:-python3}" "${testes[@]:1}"
fi
echo "Tudo certo."
