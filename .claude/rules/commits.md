# Commits e PRs

Formato: `tipo(escopo): o que muda`, em português. O escopo é opcional.

- Tipos: `feat`, `fix`, `perf`, `refactor`, `test`, `docs`, `style`, `build`, `ci`, `chore`, `revert`.
- Escopos comuns: `auth`, `ficharios`, `cartas`, `mensagens`, `admin`, `precos`, `banco`, `deploy`.
- Até 100 caracteres, começando em minúscula e sem ponto final. Diga o efeito, não o arquivo.
- O corpo explica o porquê, quando não for óbvio. Quebra de compatibilidade leva `!` e `BREAKING CHANGE:`.
- Um assunto por commit e por PR. O merge é squash: o título do PR vira o commit na `master`.
- Não inclua segredo, e-mail nem detalhe explorável de falha ainda não corrigida.

Exemplo: `fix(auth): convite usado não abre mais uma segunda conta`
