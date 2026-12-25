# Deploy do Fichário

O push na `master` gera a imagem `:<sha do commit>` no GHCR. Depois, o runner do servidor executa
`fichario-deploy <sha>`, que baixa a imagem, troca o contêiner e confere `/health`. Se a versão nova
não responder, ele volta à anterior e o job falha.

## Por que o runner é isolado

O repositório é público e o runner fica num servidor doméstico. Um PR de fork pode trazer um workflow
que peça `self-hosted`. As barreiras são:

1. **GitHub:** workflows de qualquer colaborador externo esperam aprovação. Antes de aprovar, leia o
   diff de `.github/`. Não aprove um PR externo que use `self-hosted`.
2. **Servidor:** o usuário `fichario-runner` não está nos grupos `docker`, `sudo` nem `lxd`, não enxerga
   `/home` e `/mnt` e só acessa a internet, não a rede local.
3. **sudo:** só `/usr/local/sbin/fichario-deploy`, que pertence ao root e aceita apenas um SHA.

## Arquivos

| Arquivo | Destino no servidor | Dono e modo |
|---|---|---|
| `fichario-deploy` | `/usr/local/sbin/fichario-deploy` | root, 755 |
| `fichario-runner.sudoers` | `/etc/sudoers.d/fichario-runner` | root, 440 |
| `fichario-runner.service` | `/etc/systemd/system/fichario-runner.service` | root, 644 |

O deploy **não** atualiza esses arquivos nem o `docker-compose.yml` do servidor. Isso é proposital: se
atualizasse, quem controlasse o runner controlaria o servidor. Depois de mudá-los, copie à mão
(`sudo install -o root -g root -m <modo> ...`) e rode `sudo systemctl daemon-reload`.

## Voltar a uma versão

```sh
sudo fichario-deploy <sha completo de um commit que já foi publicado>
```

O rollback troca só o app. Mudanças no banco precisam funcionar também com a versão anterior:
adicione colunas opcionais e só remova as antigas em um deploy posterior.

Para subir o contêiner à mão, use `docker compose up -d --pull never`. A tag `latest` local acompanha a
versão no ar, mas a do GHCR não é mais atualizada.
