# Design do Fichário

Registro do visual em uso ("Álbum de figurinhas"). A fonte da verdade é `PokemonNotionApi/wwwroot/app/site.css`.

## Ideia

O site é um álbum de figurinhas aberto na mesa. Cada coleção tem uma cor de capa, a carta que você tem está
colada, e a que falta é um espaço com número e nome. A ousadia está nas capas chapadas com anéis impressos e no
momento de colar; o resto fica quieto.

## Cores

| Variável | Valor | Uso |
|---|---|---|
| `--tinta`, `--tinta2` | `#1b1140`, `#5a5378` | texto, topo e botões; texto secundário |
| `--mesa`, `--papel` | `#eeecf6`, `#fff` | fundo e páginas |
| `--traco`, `--campo` | `#d3cfe4`, `#8a83a8` | divisórias; borda de campo |
| `--sol`, `--sol2` | `#ffc21a`, `#ffd45c` | marca, ação sobre capa escura e avisos |
| `--erro`, `--ok` | `#b3122a`, `#00694a` | erro e sucesso |
| `--cor`, `--sobre`, `--vaga` | da classe `.c-*` | cor da página ou do álbum, texto sobre ela e espaço vazio |

- As capas são `c-vermelho`, `c-azul`, `c-verde`, `c-roxo`, `c-petroleo` e `c-sol`; `c-tinta` é a neutra.
- A cor de um álbum sai do id, em `AlbumColor.For`, e é sempre a mesma. A View define a da página em `ViewData["Cor"]`.
- Página sem capa (admin) usa `ViewData["Lisa"] = true`.

## Tipografia

- Títulos, números e marca: Anybody, peso 800 a 900, larga (`font-stretch` de 96% a 130%).
- Texto: Figtree, 16 px, linha 1.5, até cerca de 60 caracteres por linha.
- Campos de texto têm 16 px ou mais, para o iPhone não dar zoom.
- As fontes são locais (`wwwroot/fonts`), com a licença OFL ao lado. Unbounded e Manrope só valem na carta ampliada.
- Os ícones são símbolos de `wwwroot/app/icones.svg`, usados com `<use href>`.

## Componentes

- **Topo:** abas; a da página atual pega a cor da capa. No celular vira uma barra embaixo com cinco ícones.
- **Capa (`.capa`):** título, resumo em uma frase e a ação principal.
- **Figurinha e espaço (`.figu`, `.vaga`):** o bolso do fichário traz os dois, e `.owned` ou `.missing` escolhe.
- **Álbum aberto (`.livro`):** duas páginas de 3×3 no desktop e uma no celular.
- **Lista do que falta (`.nums`):** todos os números, com os que faltam em destaque.
- **Estante (`.album`) e fichário (`.pub`):** capa da coleção e leque com as três primeiras cartas.
- **Tabela (`table.cartao`):** no celular cada linha vira uma ficha; o rótulo vem de `data-r`.
- **Carta ampliada (`.zoom`):** tela inteira e escura, com brilho holográfico. Mantém o visual anterior do site,
  isolado dentro de `.zoom`, por decisão do dono.
- **Botão (`.bt`):** uma ação principal por área; `vaz` é a secundária e `per`, a que apaga ou bane.

## Forma e movimento

- Conteúdo com até 1240 px. Cantos de 6 a 11 px; não há botão em pílula.
- A carta nova é colada ao fechar a carta ampliada, com aviso para desfazer. É a única animação de destaque.
- O toque responde com `scale(.97)`. Efeito de passar o mouse só vale com mouse de verdade.
- Com "menos movimento", nada anda sozinho nem salta; a resposta à interação continua.
- Temas sazonais mudam enfeites e saudação, não a paleta.
- Os cortes são em 1080, 820 e 400 px. O de 820 também está no `site.js`.

## Evitar

- Cor fora das variáveis e estado indicado só por cor.
- Brilho holográfico fora da carta ampliada.
- Etiqueta pequena acima do título, seta em texto de botão e cartão dentro de cartão.
- Trocar esta identidade sem decisão do dono do projeto.
