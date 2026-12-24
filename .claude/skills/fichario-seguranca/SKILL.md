---
name: fichario-seguranca
description: Revisa a segurança de uma mudança no Fichário (login Google, convites, sessões, fichários públicos, mensagens, admin, scraper, CSP e rate limit). Usar ao criar ou alterar rota, POST, consulta SQL, cookie, cabeçalho, upload, chamada externa ou hub SignalR, e antes de abrir PR que toque nesses pontos.
---

# Segurança do Fichário

Leia `.claude/rules/seguranca-web.md` antes. Para dúvidas de OWASP, use a skill `owasp-security`; para
workflows, `gha-security-review`.

## O que precisa ser protegido

| Ativo | Proteção atual | Onde |
|---|---|---|
| Nome, e-mail e id do Google | AES-256-GCM e índice cego HMAC | `Infrastructure/Security/UserDataProtector.cs` |
| Sessão | cookie `__Host-` e sessão revogável no banco | `SessionService.cs`, `ServiceCollectionExtensions.cs` |
| Entrada no site | convite de uso único | `Data/InviteRepository.cs` |
| Dados de outro usuário | filtro pelo dono em cada consulta | `Data/*Repository.cs` |
| Navegador | CSP sem inline, antiforgery global | `SecurityHeadersMiddleware.cs` |
| Servidor de casa | runner isolado | `deploy/README.md` |

## Revisão

1. Liste cada entrada nova: rota, parâmetro, corpo, cabeçalho, mensagem do hub, resposta de site externo.
2. Para cada uma, responda com arquivo e linha:
   - **Quem pode chamar?** Política explícita (`MemberPolicy`, `AdminPolicy` ou `AllowAnonymous` justificado).
   - **De quem é o dado?** O id do usuário vem de `User.GetUserId()` e entra no `WHERE`. Id de outro dono responde 404.
   - **O formato é validado?** Regex ou limite antes de usar, inclusive tamanho.
   - **Quanto pode chamar?** Rate limit certo: `Auth`, `Mutations`, `Search` ou `Public`.
   - **O que sai?** Nada de e-mail, id interno, exceção ou segredo em página pública, log ou JSON.
3. Escreva o teste do ataque, não só o do caminho feliz: anônimo, outro usuário, membro em rota de admin
   e POST sem token.
4. Rode os testes e relate só o que for explorável, com o passo a passo e a correção.

## Alertas deste projeto

- `Html.Raw`, `innerHTML`, `style=""` e `<script>` inline quebram a CSP ou abrem XSS.
- Origem nova de imagem ou API exige mudar a CSP; libere só o domínio exato.
- URL que vem de fora e será baixada pelo servidor: valide esquema e domínio antes (SSRF).
- O scraper abre páginas externas num Chromium. Trate o HTML dele como hostil.
- `/dev/login` só pode existir em `Development`.
