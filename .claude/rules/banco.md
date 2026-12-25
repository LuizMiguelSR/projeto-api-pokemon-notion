---
paths:
  - "PokemonNotionApi/Data/**"
  - "PokemonNotionApi/Services/CardPriceHistoryRepository.cs"
  - "PokemonNotionApi/Services/SeasonalThemeService.cs"
---

# Banco

- MySQL 8.4 com `MySqlConnector`, sem ORM.
- Todo valor vai por parâmetro (`@nome`). Interpolação só para constante do código ou lista de nomes de parâmetro.
- Consulta sobre dado de usuário leva `user_id = @user` no próprio SQL, também em `UPDATE` e `DELETE`.
- Abra a conexão com `await using` e repasse o `CancellationToken`.
- Mais de uma gravação dependente usa transação. Limite por usuário é conferido dentro dela.
- Listagem que cresce tem `LIMIT`; coluna usada em filtro tem índice.
- O esquema nasce em `Database.cs`, roda a cada início e precisa ser idempotente (`IF NOT EXISTS`, `AddColumnIfMissingAsync`).
- O rollback do deploy não desfaz o banco: coluna nova é opcional ou tem padrão. Remover ou renomear exige dois deploys.
- Dado pessoal novo é gravado cifrado; para buscar por ele, use o índice cego.
