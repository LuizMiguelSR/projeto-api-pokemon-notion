---
paths:
  - ".github/**"
  - "deploy/**"
  - "**/Dockerfile"
  - "docker-compose*.yml"
---

# GitHub Actions e deploy

O repositório é público e o deploy chega a um servidor doméstico. Leia `deploy/README.md`.

- `self-hosted` só no job de deploy, só em push na `master`. PR roda em `ubuntu-latest`.
- Nunca use `pull_request_target` nem `workflow_run` com código do PR.
- `permissions: {}` no topo e o mínimo em cada job.
- Action fixada pelo SHA completo, com a versão em comentário. O Dependabot atualiza.
- Dado do evento (título, branch, corpo) entra por `env:`, nunca por `${{ }}` dentro de `run:`.
- `actions/checkout` com `persist-credentials: false`. Todo job tem `timeout-minutes`.
- Segredo não vai para log, artefato, camada da imagem nem job de PR.
- O deploy publica o SHA do commit, confere `/health` e volta à versão anterior se falhar.
- O workflow não altera arquivos do servidor. Mudança em `deploy/` ou no compose é copiada à mão.
- O contêiner não roda como root nem recebe o socket do Docker.
- Depois de mudar um workflow, rode `zizmor` e a skill `gha-security-review`.
