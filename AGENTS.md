# Fichário

Fichário digital de cartas Pokémon TCG: ASP.NET Core MVC (.NET 10), Razor, MySQL e um scraper em Python.
Responda e escreva textos, comentários e commits em português.

## Comandos

- Rodar: `scripts/dev.sh` (MySQL local e site em http://localhost:5018, com `/dev/login`)
- Preparar o clone: `scripts/preparar.sh` (liga os hooks do Git)
- Conferir antes de entregar: `scripts/checar.sh`

## Regras por assunto

Antes de alterar um arquivo, leia a regra dele. O Claude Code carrega sozinho; outros agentes devem abrir.

| Ao mexer em | Leia |
|---|---|
| qualquer `.cs` | `.claude/rules/arquitetura.md` |
| Controllers, Infrastructure, Program.cs, Views, site.js | `.claude/rules/seguranca-web.md` |
| Data e consultas SQL | `.claude/rules/banco.md` |
| Views e `wwwroot` | `.claude/rules/frontend.md` e `DESIGN.md` |
| `.github`, `deploy`, Dockerfile, compose | `.claude/rules/github-actions.md` |
| commit ou PR | `.claude/rules/commits.md` |

## Skills

Ficam em `.claude/skills/<nome>/SKILL.md`. Outros agentes podem abrir o arquivo direto.

- `fichario-seguranca`: revisão de rota, SQL, sessão ou cabeçalho
- `fichario-entrega`: do código ao PR
- `aspnet-core`, `test-authoring`, `testcontainers`: ASP.NET e testes
- `owasp-security`, `gha-security-review`: segurança web e de workflows
- `impeccable`, `webapp-testing`: telas

## Limites

- O repositório é público: nunca escreva segredo, e-mail, IP ou caminho pessoal em arquivo versionado.
- Não leia nem imprima `.env` e `.env.local`; use os `.example`.
- Não faça commit nem push na `master`, nem force push. O merge é do dono do projeto.
- Não use `self-hosted` fora do job de deploy.
