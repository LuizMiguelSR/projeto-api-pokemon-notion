---
name: fichario-entrega
description: Leva uma mudança do Fichário até um PR pronto para merge, com branch, testes, commit, checks e plano de volta. Usar quando pedirem para entregar, commitar, subir, abrir PR ou publicar neste projeto.
---

# Entregar uma mudança

1. **Branch:** saia da `master` atualizada. Nunca faça commit nela; o merge é do dono do projeto.
2. **Regras:** leia em `.claude/rules/` as que o `AGENTS.md` indica para os arquivos tocados.
3. **Provar:** rode `scripts/checar.sh`. Se mudou tela, abra o site com `scripts/dev.sh` e confira em celular
   e desktop, com teclado e com "menos movimento".
4. **Segurança:** se tocou rota, SQL, sessão, cabeçalho ou workflow, siga a skill `fichario-seguranca`.
5. **Banco:** a versão anterior do app precisa funcionar com o banco novo, porque o rollback não desfaz o banco.
6. **Commit:** siga `.claude/rules/commits.md`. Não use `--no-verify`.
7. **PR:** o título vira o commit na `master`, então segue o mesmo formato. No corpo: o que muda para quem usa,
   como foi testado e o que pode dar errado.
8. **Checks:** acompanhe até o fim e corrija o que falhar. Não desligue check para passar.
9. **Depois do merge:** o deploy é automático. Confirme o job "Deploy ARETA" e o `/health`. Se ele voltou à
   versão anterior, veja `docker logs pokemon-notion-api` antes de tentar de novo.

Se o PR mexe em `deploy/` ou no `docker-compose.yml`, avise que a cópia no servidor é manual.
