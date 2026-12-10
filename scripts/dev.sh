#!/usr/bin/env bash
# Sobe o MySQL local (Podman ou Docker) e roda o site em http://localhost:5018 com hot reload.
# Login local: http://localhost:5018/dev/login (entra como admin, sem Google).
set -euo pipefail
cd "$(dirname "$0")/.."

if command -v podman >/dev/null 2>&1; then
  engine=podman
elif docker info >/dev/null 2>&1; then
  engine=docker
else
  echo "Instale o Podman ou dê acesso ao Docker para subir o MySQL." >&2
  exit 1
fi

if ! $engine ps --format '{{.Names}}' | grep -qx fichario-mysql-local; then
  echo "Subindo MySQL local com $engine…"
  if $engine ps -a --format '{{.Names}}' | grep -qx fichario-mysql-local; then
    $engine start fichario-mysql-local >/dev/null
  else
    $engine run -d --name fichario-mysql-local \
      -e TZ=America/Sao_Paulo -e MYSQL_ROOT_PASSWORD=root-local -e MYSQL_DATABASE=fichario \
      -e MYSQL_USER=fichario -e MYSQL_PASSWORD=fichario-local \
      -p 127.0.0.1:3307:3306 -v fichario_mysql_local:/var/lib/mysql \
      docker.io/library/mysql:8.4 >/dev/null
  fi
fi

echo -n "Aguardando o MySQL"
for _ in $(seq 1 60); do
  if $engine exec fichario-mysql-local mysqladmin ping -h 127.0.0.1 -ufichario -pfichario-local --silent >/dev/null 2>&1; then
    echo " ok"; break
  fi
  echo -n "."; sleep 1
done

# Configuração local opcional (caminhos do cofre etc.)
if [ -f .env.local ]; then
  set -a; . ./.env.local; set +a
fi
# Conta dona (admin que não pode ser banido/excluído), igual à produção
if [ -n "${ADMIN_EMAIL:-}" ]; then
  export Authentication__AdminEmails__0="$ADMIN_EMAIL"
fi
if [ -n "${OBSIDIAN_POKEMON_DIR:-}" ]; then
  export ObsidianImport__CardsDirectory="$OBSIDIAN_POKEMON_DIR/Cartas"
  if [ "${OBSIDIAN_LOG_LOCAL:-false}" = "true" ]; then
    export ObsidianLog__Directory="$OBSIDIAN_POKEMON_DIR/Log API"
  fi
fi

# Pesquisa de preço (Liga Pokémon) usa Scrapling num venv próprio.
SCRAPLING_VENV="$HOME/.cache/fichario-scrapling"
if [ ! -x "$SCRAPLING_VENV/bin/python" ] && [ "${1:-}" = "--instalar-precos" ]; then
  echo "Instalando Scrapling em $SCRAPLING_VENV (só na primeira vez)…"
  python3 -m venv "$SCRAPLING_VENV"
  "$SCRAPLING_VENV/bin/pip" install -q -r PokemonNotionApi/Scraping/requirements.txt
  "$SCRAPLING_VENV/bin/patchright" install chromium
fi
if [ -x "$SCRAPLING_VENV/bin/python" ]; then
  export LigaPokemon__ScraplingPythonExecutable="$SCRAPLING_VENV/bin/python"
  # Com o Scrapling instalado, liga o ciclo de preços também no local (uma vez por dia por carta + cartas novas).
  export AutomaticSync__Enabled="${PRECOS_LOCAL:-true}"
else
  echo "Aviso: pesquisa de preço desligada localmente. Rode ./scripts/dev.sh --instalar-precos para ativar."
fi

cd PokemonNotionApi
export ASPNETCORE_ENVIRONMENT=Development
export ASPNETCORE_URLS=http://localhost:5018
echo "Abra http://localhost:5018/dev/login"
exec dotnet watch run --no-launch-profile
