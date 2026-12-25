---
paths:
  - "PokemonNotionApi/Controllers/**"
  - "PokemonNotionApi/Infrastructure/**"
  - "PokemonNotionApi/Program.cs"
  - "PokemonNotionApi/Services/**"
  - "PokemonNotionApi/Views/**"
  - "PokemonNotionApi/wwwroot/app/**"
  - "PokemonNotionApi/Scraping/**"
---

# Segurança web

- **Acesso:** toda rota tem `[Authorize(Policy = ...)]` ou `[AllowAnonymous]` explícito.
- **Dono do dado:** use `User.GetUserId()` e filtre no SQL. Nunca aceite id de usuário vindo do cliente. Dado de outra pessoa responde 404, não 403.
- **Mudança de dados:** só por POST, com antiforgery. Nunca use `[IgnoreAntiforgeryToken]` (só a página de erro tem). Em `fetch`, mande o header `RequestVerificationToken`.
- **Rate limit:** `Auth` para login e convite, `Mutations` para gravação, `Search` para busca externa, `Public` para página aberta.
- **Entrada:** valide formato e tamanho antes de usar. Redirecionamento só com `UrlSafety.IsLocalUrl`.
- **Saída:** deixe o Razor codificar. Proibidos `Html.Raw` com dado, `innerHTML`, script e estilo inline.
- **CSP:** não use `unsafe-inline`, `unsafe-eval` nem `*`. Origem nova entra pelo domínio exato.
- **Cookies:** `HttpOnly`, `Secure`, `SameSite` e prefixo `__Host-` em produção, via `CookieName`.
- **Dados pessoais:** passam por `UserDataProtector`. Não vão para log, URL, página pública nem mensagem de erro.
- **Chamada externa:** domínio fixo na configuração, timeout e limite de tamanho. O servidor não baixa URL enviada pelo usuário.
- **Processo externo:** use `ArgumentList`, nunca uma linha de comando montada com texto.
- **Pipeline:** a ordem em `Program.cs` faz parte da segurança. Só mude com teste.
- **Segredos:** variável de ambiente ou `dotnet user-secrets`; em `appsettings*.json`, só valor vazio.
