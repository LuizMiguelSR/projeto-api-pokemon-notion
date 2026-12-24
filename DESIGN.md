# Design do Fichário

Registro do visual em uso ("Holo + carta"). A fonte da verdade é `PokemonNotionApi/wwwroot/app/site.css`.

## Ideia

Um fichário de cartas à noite: fundo azul-violeta escuro, e as cartas são o que brilha. O painel claro imita
uma carta, com moldura escura e miolo claro. O efeito holográfico é reservado às cartas.

## Cores

| Variável | Valor | Uso |
|---|---|---|
| `--bg`, `--bg-2` | `#11122f`, `#14153a` | fundo |
| `--panel`, `--panel-2` | `#1b1d4a`, `#23255a` | superfícies |
| `--line`, `--line-2` | `#2a2c66`, `#3a3d80` | bordas |
| `--ink`, `--muted` | `#eceeff`, `#a3a6d6` | texto e texto secundário |
| `--accent`, `--accent-ink` | `#c4b5fd`, `#11122f` | destaque, foco e texto sobre ele |
| `--btn`, `--btn-hover`, `--btn-line` | `#2c2f73`, `#3a3d80`, `#4a4e9a` | botões |
| `--card-panel` | gradiente `#f4f1ff` a `#e4e8f7` | painel com cara de carta |
| `--card-ink`, `--card-muted` | `#14163a`, `#434773` | texto no painel claro |
| `--star`, `--red`, `--ok` | `#fde68a`, `#f87171`, `#5eead4` | avaliação, erro e sucesso |

## Tipografia

- Títulos e marca: Unbounded, pesos 700 e 800, espaçamento `-.02em`.
- Texto: Manrope, 15 px, linha 1.5. Texto corrido até 60 caracteres por linha.
- As fontes são locais (`wwwroot/fonts`).

## Forma e movimento

- Raio padrão de 16 px (`--radius`). Conteúdo com até 1320 px.
- A carta inclina, vira e brilha com o mouse ou o toque. Botões e textos ficam quietos.
- Com "menos movimento", param os efeitos que rodam sozinhos; a resposta à interação continua.
- Temas sazonais mudam efeitos e saudação, não a paleta do site.

## Componentes

- **Fichário:** duas páginas no desktop e uma no celular, com bolsos de capa plástica.
- **Carta que falta:** apagada, em cinza, com o número.
- **Carta ampliada:** tela inteira, com as quantidades editáveis ali mesmo.
- **Botão:** azul-escuro sólido. Uma ação principal por área.

## Evitar

- Cor fora das variáveis, brilho holográfico em botão ou menu e fonte nova.
- Cartão dentro de cartão e texto claro no painel claro.
- Trocar esta identidade sem decisão do dono do projeto.
