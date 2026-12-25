---
paths:
  - "**/*.cs"
  - "**/*.csproj"
---

# Arquitetura

Um projeto só, em camadas. Não crie projetos novos nem adote Clean Architecture, MediatR ou EF Core sem decisão do dono.

| Pasta | Responsabilidade |
|---|---|
| `Controllers` | HTTP: valida a entrada, chama repositório ou serviço, escolhe a resposta |
| `Services` | regras, integrações (TCGdex, Liga, Obsidian) e tarefas em segundo plano |
| `Data` | todo o SQL, atrás de uma interface `I*Repository` |
| `Infrastructure` | segurança, tempo real, registro de serviços |
| `Models` / `ViewModels` | dados do domínio / dados de uma tela |
| `Options` | configuração tipada |

- Controller não tem SQL, `HttpClient` nem regra que outra tela reutilizaria.
- `Data` não conhece HTTP, `Controllers` nem `ViewModels`.
- SQL novo só em `Data`. `CardPriceHistoryRepository` e `SeasonalThemeService` são exceções antigas em `Services`; não as copie.
- Dependências entram pelo construtor e são registradas em `ServiceCollectionExtensions`.
- Singleton não recebe serviço scoped; use `IServiceScopeFactory`.
- Todo I/O é `async` e repassa o `CancellationToken`. Nada de `.Result` ou `.Wait()`.
- `Nullable` fica ligado; não silencie aviso com `!` sem garantia na linha anterior.
- Pacote novo precisa resolver algo que o .NET não resolve.
- Correção de bug vem com um teste que falhava antes.
