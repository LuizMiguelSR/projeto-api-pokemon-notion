---
paths:
  - "PokemonNotionApi/Views/**"
  - "PokemonNotionApi/wwwroot/**"
---

# Frontend

- Razor, um `site.css` e um `site.js`. Sem framework, bundler nem CDN; a CSP bloqueia origem externa.
- Siga o `DESIGN.md`. Cores, fontes e raio vêm das variáveis de `:root`.
- A página funciona sem JavaScript no essencial; o script melhora o que o Razor já entregou.
- Comportamento liga por atributo `data-*`, não por classe de estilo nem `onclick`.
- Texto dinâmico entra com `textContent`. Nada de `innerHTML`, `style=""` ou `<script>` inline.
- Todo controle funciona por teclado, tem foco visível e nome acessível. Imagem de carta tem `alt`.
- Animação automática respeita `prefers-reduced-motion`; a resposta ao toque ou ao mouse continua.
- Confira em 360 px e em desktop, com os temas sazonais.
- Use a skill `impeccable` para lapidar, sem trocar a identidade visual. Use `webapp-testing` para conferir.
