# Fichário — coleção Pokémon TCG

Site em ASP.NET Core MVC (.NET 10) para organizar cartas Pokémon em fichários por coleção, no estilo de um álbum: marque o que tem, veja o que falta, acompanhe o preço (Liga Pokémon) e compartilhe o fichário por link. O Notion não é mais usado.

## Arquitetura

```
PokemonNotionApi/
├── Controllers/            MVC: Home, Colecoes, Cartas, Compartilhado, Conta, Admin, Erro, Dev
│   └── Api/                JSON: MeController (quantidades, compartilhar), JobsController (admin)
├── Views/                  Razor (.cshtml) por controller + Shared (_Layout, _Binder, _SetCard…)
├── ViewModels/             Modelos de cada tela
├── Models/                 Domínio: CardSet, Card, OwnedCard, AppUser, Roles…
├── Data/                   Repositórios MySQL com interface (ICatalogRepository, IUserRepository) e schema
├── Services/               Importação (TCGdex), preços (Liga Pokémon), jobs, logs no Obsidian
├── Infrastructure/
│   ├── Security/           Criptografia de dados de usuário, middleware de cabeçalhos/anti-IA
│   └── Extensions/         Registro de DI, autenticação, rate limit, helpers
├── Options/                Classes de configuração (IOptions)
└── wwwroot/app/            site.css e site.js (sem scripts inline)
```

`Program.cs` só monta o pipeline; a configuração fica nas extensões de `Infrastructure/Extensions`.

## Rodar localmente

Requisitos: .NET 10 SDK e Podman ou Docker.

```bash
./scripts/dev.sh
```

O script sobe um MySQL em `127.0.0.1:3307` (container `fichario-mysql-local`) e roda o site com hot reload em http://localhost:5018.

Configuração local opcional: copie `.env.local.example` para `.env.local` (fica fora do git) e informe `OBSIDIAN_POKEMON_DIR`, a pasta `Coleções/Pokemon` do cofre. Assim o botão **Importar minhas cartas do Obsidian** aparece no admin.

Pesquisa de preço local: `./scripts/dev.sh --instalar-precos` instala o Scrapling em `~/.cache/fichario-scrapling` (só na primeira vez). Sem ele o site funciona, mas não consulta a Liga.

Abra **http://localhost:5018/dev/login**: entra como administrador sem Google e, se o banco estiver vazio, importa a coleção `sv03.5` (151) da TCGdex. O `/dev/login` só existe com `ASPNETCORE_ENVIRONMENT=Development` e `DevAuth:Enabled=true`. Para testar convites, `/dev/login?as=ana&convite=CODIGO` simula uma conta Google nova chegando pelo link (sem o código, ela é recusada como na produção).

Para testar o login Google localmente, configure as credenciais com `dotnet user-secrets` (`Authentication:Google:ClientId` e `ClientSecret`) e cadastre `http://localhost:5018/signin-google` como redirect no Google Cloud.

Para gravar os logs locais no cofre do Obsidian, defina `ObsidianLog__Directory` com o caminho da pasta `Coleções/Pokemon/Log API`. Por padrão o ambiente local não grava, para não misturar logs de teste com os de produção.

Parar o banco: `podman stop fichario-mysql-local` (ou `docker stop`).

## Produção

Copie `.env.example` para `.env` no servidor e preencha. Pontos obrigatórios:

- `DATA_ENCRYPTION_KEY` e `DATA_INDEX_KEY`: `openssl rand -base64 32`, uma para cada. Sem elas o app não sobe em produção. Guarde as duas: perder a `DataKey` torna os e-mails e nomes ilegíveis.
- `ADMIN_EMAIL`: o e-mail Google que vira administrador. É a conta dona: entra sem convite, não pode ser banida nem excluída e, no primeiro login sem cartas, recebe automaticamente as cartas do cofre (`Cartas`). As outras contas precisam de um link gerado em **Convites**.
- `OBSIDIAN_POKEMON_HOST_DIR`: caminho no servidor da pasta `Coleções/Pokemon` do cofre (logs em `Log API`, importação de `Cartas`).
- `PROXY_NETWORK`: rede do proxy reverso, para o rate limit enxergar o IP real.

```bash
docker compose up -d
```

## Funcionalidades

- **Adicionar cartas:** busca pelo nome em todas as coleções da TCGdex, com botões +Normal, +Foil e +Reverse. Dá para buscar com o número impresso na carta: "Mew ex (152/128)", "Mew ex 152/128", "Mew ex #152" ou só "152/128" (o total filtra a coleção). Sem resultado em português, a busca tenta em inglês. As coleções das cartas encontradas que ainda não estão no app entram no catálogo em segundo plano (até 3 por busca) e passam a aparecer em Coleções.
- **Importar do Obsidian:** no admin, lê as notas de `Coleções/Pokemon/Cartas` (Set, Número, Qtde Normal/Foil/Reverse, link e preços da Liga) e coloca na sua coleção. Pode rodar de novo: as quantidades das notas substituem as do app. O histórico de preço antigo (gravado com o id do Notion) é religado à carta.
- **Coleções e fichário:** páginas 3×3 em pares, filtros Tenho, Faltam e Repetidas, busca por nome ou número e setas do teclado. Clique numa carta para marcar normal, foil e reverse; a carta nova é colada no álbum, com opção de desfazer. Abaixo do álbum fica a lista dos números que faltam, e **Copiar lista para trocar** leva essa lista para a área de transferência.
- **Minhas cartas:** lista com valores ou agrupada por coleção. O detalhe da carta mostra o histórico de preço (gráfico SVG gerado no servidor).
- **Fichários personalizados:** em **Fichários**, monte quantos quiser (até 50) com cartas que você tem, de qualquer coleção. Escolha as cartas num seletor com busca, ou use "Pôr no fichário" na página da carta. Se você deixar de ter uma carta, ela aparece apagada.
- **Compartilhar:** coleções em `/b/{slug}` e fichários personalizados em `/f/{slug}`, só leitura. O slug é aleatório e o dono aparece como "Nome S.".
- **Cartas que você já tem:** quem abre o fichário compartilhado de outra pessoa logado vê as cartas que também tem com o selo "Você tem", um contador no topo e os filtros **Eu tenho** e **Me faltam**.
- **Mensagens:** a página mostra a lista de conversas à esquerda e a conversa aberta à direita (no celular, uma de cada vez). No fichário compartilhado de alguém, **Propor troca** abre um texto (até 1000 caracteres) e um seletor para marcar até 20 cartas daquele fichário. As conversas ficam em **Mensagens** (contador de não lidas no menu, "lida" para quem enviou, resposta na própria conversa). O texto é guardado cifrado (AES-256-GCM). Até 30 mensagens por hora; ninguém escreve para si mesmo nem para conta banida, e conta banida não escreve.
- **Filtro de palavrões:** mensagens, nomes e descrições de fichários passam por uma lista em português e inglês. O filtro ignora acentos, maiúsculas, letras repetidas (`poorrraa`), troca de letras por números (`p0rr4`) e letras separadas (`p.o.r.r.a`). Compara a palavra inteira, para não barrar "computador" ou "disputa". O texto é recusado com aviso; nada é publicado com asteriscos.
- **Denúncias:** dá para denunciar uma mensagem recebida ou um fichário público, com um motivo (ofensa, assédio, discriminação, golpe, spam, conteúdo impróprio, outro) e detalhes opcionais, cifrados. Repetir a mesma denúncia aberta não cria outra. Em **Admin, Denúncias** o admin lê a mensagem ou abre o fichário denunciado, vê quantas denúncias a pessoa já teve e escolhe: **Banir** (fecha todas as denúncias abertas contra ela e derruba as sessões), **Resolver sem banir** ou **Descartar**. O histórico fica em "Ver histórico".
- **Tempo real:** o site mantém uma conexão aberta (SignalR sobre WebSocket, em `/tempo-real`) enquanto você navega. Mensagem nova aparece na conversa aberta sem recarregar, o "lida" surge para quem enviou, e o contador do menu e o título da aba ("(2) Fichário") se atualizam em todas as abas. Fora da conversa, chega um aviso flutuante. Com **Ativar notificações** (menu do usuário ou página de mensagens), o aviso vira notificação do sistema quando o site está em outra aba. Admins recebem na hora as denúncias novas, e quem tem uma carta é avisado quando a atualização diária muda o preço dela. A conexão exige login, só recebe o que é da própria pessoa e cai na hora quando a sessão é encerrada ou a conta é banida.
- **Página da carta:** o bloco **Na sua coleção** tem + e − para Normal, Foil e Reverse, com total e valor atualizados na hora. "Pôr no fichário" aparece assim que você passa a ter a carta.
- **Gráfico de preço:** passe o mouse (ou o dedo) para ver a data e os preços Normal, Foil e Reverse de cada captura. Com o gráfico em foco, as setas e Home/End navegam pelas datas.
- **Visual:** um álbum de figurinhas: cada coleção tem uma cor de capa, a carta que você tem está colada e a que falta é um espaço com número e nome. Os detalhes estão no [DESIGN.md](DESIGN.md). Fontes servidas pelo próprio site (licença OFL em `wwwroot/fonts`).
- **Carta ampliada:** clique numa carta (ou Enter) para abrir em tela cheia, com o foil e a inclinação seguindo o mouse, logo da coleção, raridade, preços e quantas você tem. As setas passam de carta e Esc fecha. Funciona no fichário compartilhado, no seu próprio fichário (nas coleções, + e − de Normal, Foil e Reverse ao lado de cada preço, gravados na hora; nos fichários personalizados, **Opções da carta**), nas cartas da página inicial e na imagem da página da carta. A carta que falta também abre ampliada, em cinza, e ganha cor quando você soma a primeira cópia. A carta vira ao abrir e inclina com o mouse mesmo com "menos movimento" ligado (no Windows, "Efeitos de animação" desligado), porque só se move quando você clica ou mexe o mouse; nesse modo para apenas o brilho que passa sozinho pela carta.
- **Logos das coleções:** vêm da TCGdex em português. Quando faltam, o app tenta a TCGdex em inglês e depois a [pokemontcg.io](https://pokemontcg.io) (casando nome em inglês, total impresso e data de lançamento), ao importar a coleção e a cada 12 horas para as que ainda estão sem logo. Sem logo em nenhuma fonte (ou se a imagem não carregar), aparece o nome da coleção escrito no lugar.
- **Janelas:** clicar fora de uma janela (novo fichário, quantidades, compartilhar, denúncia etc.) fecha, como o botão Cancelar.
- **Regras:** `/regras`, com link no rodapé, no envio de mensagem e na denúncia.
- **Temas:** Natal (1 a 26/12), Ano Novo (27/12 a 6/1), Páscoa (10 dias antes até 1 dia depois, data calculada), Halloween (15/10 a 2/11), Verão (21/12 a 20/3) e Inverno (21/6 a 22/9). As cores do site não mudam: cada tema tem enfeites animados desenhados em `wwwroot/fx` (Natal: neve, gorros de Papai Noel e gorro no logo; Ano Novo: fogos coloridos; Páscoa: ovos coloridos e coelhos espiando nos cantos; Verão: bolas de praia quicando e guarda-sol; Halloween: morcegos e abóboras espiando; Inverno: neve e boneco de neve), que some para quem prefere menos movimento. No admin: automático pelo calendário, tema fixo ou sem tema; admin vê a prévia com `/?tema=natal`.
- **Usuários (admin):** banir tira o acesso na hora, encerra as sessões, esconde os fichários públicos e invalida os convites da pessoa, mas guarda os dados (dá para desbanir). Excluir apaga a conta com cartas, fichários, avaliações, convites e sessões. Ninguém bane ou exclui a própria conta nem a conta dona.
- **Sessões:** em **Sessões e segurança** (menu do usuário) cada um vê onde está logado (navegador, sistema, começo do IP) e encerra uma sessão ou todas as outras. O admin encerra as sessões de qualquer usuário.
- **Avaliação:** fichários compartilhados (de coleção ou personalizados) recebem nota de 1 a 5 estrelas de usuários logados; cada um vota uma vez (pode trocar) e ninguém avalia o próprio. A página inicial mostra os **mais bem avaliados**, ordenados por média bayesiana (como se cada fichário começasse com 2 votos de nota 3), para um único voto 5 não passar na frente de quem tem muitas notas altas. Fichários sem nota aparecem depois, por visitas.
- **Convites:** o cadastro é fechado e o login é só pelo Google. Cada usuário gera links de convite (uso único, 7 dias, até 10 pendentes) e vê quem entrou por eles. O banco guarda só o hash do código, e o link aparece uma vez.
- **Admin:** usuários (e-mail mascarado), bloquear e reativar, cartas de cada usuário, importar coleção pelo código da TCGdex, disparar a atualização de preços.
- **Preços:** cada carta que algum usuário tem é consultada na Liga Pokémon uma vez por dia (`AutomaticSync`). Carta nova não espera o dia seguinte: quando alguém soma a primeira cópia, o preço é pedido à Liga na hora (alguns segundos) e aparece no resultado da busca sem recarregar, junto com o aviso "Preço atualizado"; cartas que entram por importação ou fichário são consultadas em até 5 minutos. Depois disso seguem no ciclo diário. A busca já mostra o preço das cartas que o app conhece. Reiniciar o app não refaz o que já foi consultado nas últimas 20 h. O botão do admin força todas. O resultado da rodada diária vira nota em `Log API` no Obsidian.

## Segurança

| Tema | Como |
|---|---|
| XSS | Razor codifica toda saída; CSP `script-src 'self'` sem inline; o JS só usa `textContent` |
| CSRF | Antiforgery em todo POST (forms e `fetch` com header `RequestVerificationToken`); cookie `SameSite=Strict` |
| Rate limit | Global 300/min por IP; login 10/min; ações do usuário 120/min; rotas públicas 60/min |
| Dados de usuário | E-mail e nome cifrados com AES-256-GCM (amarrados ao id do usuário); busca por HMAC-SHA256; o cookie só leva id, nome e papel |
| CORS | Só origens em `Cors:AllowedOrigins` (vazio = nenhuma) |
| Cabeçalhos | CSP, HSTS, X-Frame-Options DENY, nosniff, Referrer-Policy, Permissions-Policy, COOP |
| Anti-IA | `robots.txt` bloqueando crawlers de IA, 403 por User-Agent, `X-Robots-Tag: noai, noimageai` |
| Sessão | Usuário bloqueado perde o acesso em até 1 min; `returnUrl` só aceita caminho local (sem open redirect) |
| Sessões | Cada login é uma sessão no banco; o cookie só leva o id dela. Conferida a cada acesso: sair, “encerrar sessões”, ban e exclusão valem na hora. 14 dias sem uso ou 30 no total; até 10 ativas por conta |
| Cookies | Só essenciais (`/cookies`): HttpOnly, Secure, prefixo `__Host-` em produção, SameSite Strict (CSRF) e Lax (login/mensagens). Aviso de cookies lembrado no `localStorage`, sem cookie extra |
| Chaves | Data Protection persistido no volume `dataprotection_keys`: recriar o container não desloga ninguém |
| Tempo real | WebSocket só para logados, recusa origem de outro site, recebe no máximo 4 KB por mensagem e só aceita "li a conversa X" de quem participa dela. Encerrar sessão, banir ou excluir derruba a conexão aberta. O cliente SignalR é servido pelo próprio site (CSP sem CDN) |
| Mensagens | Texto e detalhes de denúncia cifrados com AES-256-GCM; só os dois participantes abrem a conversa (outro usuário recebe 404); denunciar só vale para mensagem recebida |
| Cadastro | Só por convite: o código viaja no `state` protegido do OAuth e é consumido na mesma transação que cria a conta; convite usado, vencido ou de autor bloqueado é recusado |

## Logs no Obsidian

Cada tarefa (sincronização de preços, importação) grava uma nota em `Coleções/Pokemon/Log API` com frontmatter `base`, `Status` e `Data` e o JSON do resultado no corpo, o mesmo formato que a base `Log API Pokemon.base` já lista. Erros da aplicação vão para uma nota por dia, `Erros AAAA-MM-DD.md`.
