#!/usr/bin/env bash
# Confere o projeto antes da entrega. --rapido pula os testes que sobem um MySQL.
set -euo pipefail
cd "$(dirname "$0")/.."

# O Claude só lê a configuração da pasta em que foi aberto, por isso ela existe na raiz e na subpasta.
cmp .claude/settings.json PokemonNotionApi/.claude/settings.json

filtro=()
[[ ${1:-} == --rapido ]] && filtro=(--filter-not-trait "Category=Integracao")

# Os testes completos sobem um MySQL. Sem Docker, usa o Podman do usuário.
podman_socket="${XDG_RUNTIME_DIR:-/run/user/$(id -u)}/podman/podman.sock"
if (( ! ${#filtro[@]} )) && [[ -z ${DOCKER_HOST:-} ]] && ! docker info >/dev/null 2>&1 && command -v podman >/dev/null 2>&1; then
  [[ -S $podman_socket ]] || systemctl --user start podman.socket
  export DOCKER_HOST="unix://$podman_socket" TESTCONTAINERS_RYUK_DISABLED=true
fi
dotnet test --project PokemonNotionApi.Tests --no-progress "${filtro[@]}"

# O uv monta um ambiente à parte com as dependências do scraper, sem instalar nada no sistema.
testes=(python -m unittest discover -s PokemonNotionApi/Scraping/tests)
if command -v uv >/dev/null 2>&1; then
  uv run --quiet --no-project --with-requirements PokemonNotionApi/Scraping/requirements.txt "${testes[@]}"
else
  "${PYTHON:-python3}" "${testes[@]:1}"
fi
echo "Tudo certo."
