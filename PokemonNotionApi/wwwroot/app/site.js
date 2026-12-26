"use strict";
// Regras de segurança deste arquivo: nada de innerHTML com dados; só textContent, atributos e nós
// já renderizados (e codificados) pelo Razor. Toda chamada que altera dados manda o token antiforgery.

(() => {
  const csrf = document.querySelector('meta[name="csrf-token"]')?.content ?? "";
  const narrow = window.matchMedia("(max-width: 820px)");

  async function postJson(url, body) {
    const response = await fetch(url, {
      method: "POST",
      credentials: "same-origin",
      headers: { "Content-Type": "application/json", "RequestVerificationToken": csrf },
      body: JSON.stringify(body),
    });
    if (response.status === 429) throw new Error("Muitas alterações seguidas. Espere um pouco.");
    if (response.status === 401) { window.location.href = "/entrar"; throw new Error("Sessão expirada."); }
    if (response.status === 503) throw new Error("Catálogo de cartas fora do ar. Tente de novo em instantes.");
    if (!response.ok) throw new Error("Não foi possível salvar. Tente de novo.");
    return response.json();
  }

  /** Total de cópias de um bolso, somando as versões. */
  const copies = (pocket) => Number(pocket.dataset.normal) + Number(pocket.dataset.foil) + Number(pocket.dataset.reverse);

  // ---------- Fichário ----------
  document.querySelectorAll("[data-binder]").forEach((binder) => {
    const left = binder.querySelector("[data-page-left]");
    if (!left) return;
    const right = binder.querySelector("[data-page-right]");
    const label = binder.querySelector("[data-page-label]");
    const prev = binder.querySelector("[data-prev]");
    const next = binder.querySelector("[data-next]");
    const search = binder.querySelector("[data-search]");
    const perPage = Number(binder.dataset.perPage) || 9;
    const folios = [binder.querySelector("[data-folio-left]"), binder.querySelector("[data-folio-right]")];
    const noResults = binder.querySelector("[data-no-results]");
    const all = Array.from(left.children);
    let filter = "all";
    let term = "";
    let spread = 0;

    binder.classList.add("is-paged");

    const visible = () => all.filter((el) =>
      (filter === "all" || el.dataset.state === filter || el.dataset.viewer === filter || (filter === "repeated" && copies(el) > 1)) &&
      (!term || el.dataset.name.includes(term)));

    const render = () => {
      const items = visible();
      const pagesPerSpread = narrow.matches ? 1 : 2;
      const perSpread = perPage * pagesPerSpread;
      const totalPages = Math.max(1, Math.ceil(items.length / perPage));
      const maxSpread = Math.max(0, Math.ceil(items.length / perSpread) - 1);
      spread = Math.min(spread, maxSpread);

      const start = spread * perSpread;
      left.replaceChildren(...items.slice(start, start + perPage));
      right.replaceChildren(...(pagesPerSpread === 2 ? items.slice(start + perPage, start + perSpread) : []));

      const first = spread * pagesPerSpread + 1;
      const last = Math.min(first + pagesPerSpread - 1, totalPages);
      label.textContent = first === last ? `Página ${first} de ${totalPages}` : `Páginas ${first} e ${last} de ${totalPages}`;
      folios[0].textContent = String(first);
      folios[1].textContent = last > first ? String(last) : "";
      noResults.hidden = items.length > 0;
      prev.disabled = spread === 0;
      next.disabled = spread >= maxSpread;
    };
    binder.render = render;

    prev.addEventListener("click", () => { spread--; render(); });
    next.addEventListener("click", () => { spread++; render(); });
    binder.querySelectorAll("[data-filter]").forEach((btn) => btn.addEventListener("click", () => {
      binder.querySelectorAll("[data-filter]").forEach((b) => b.setAttribute("aria-pressed", String(b === btn)));
      filter = btn.dataset.filter;
      spread = 0;
      render();
    }));
    search?.addEventListener("input", () => {
      term = search.value.trim().toLowerCase().slice(0, 60);
      spread = 0;
      render();
    });
    document.addEventListener("keydown", (e) => {
      if (e.target instanceof HTMLInputElement || document.querySelector("dialog[open]") || document.body.classList.contains("zoom-open")) return;
      if (e.key === "ArrowLeft" && !prev.disabled) prev.click();
      if (e.key === "ArrowRight" && !next.disabled) next.click();
    });
    narrow.addEventListener("change", render);
    render();

    if (binder.dataset.editable === "quantities") setupQuantityEditor(binder, all);
    if (binder.dataset.editable === "custom") setupSlotDialog(binder);
  });

  // O bolso é um link para a página da carta; o clique comum abre ali mesmo, e Ctrl/Shift/meio abrem outra aba.
  const pocketClick = (e) =>
    e.ctrlKey || e.metaKey || e.shiftKey || e.altKey ? null : e.target.closest("[data-pocket-open]")?.closest(".pocket");

  // Fichário personalizado: clicar na carta abre "ver carta" / "tirar do fichário".
  function setupSlotDialog(binder) {
    const dialog = document.querySelector("[data-slot-dialog]");
    if (!dialog) return;
    const openSlot = (pocket) => {
      dialog.querySelector("[data-slot-title]").textContent = pocket.dataset.cardName;
      dialog.querySelector("[data-slot-card]").value = pocket.dataset.cardId;
      dialog.querySelector("[data-slot-detail]").href = "/cartas/" + encodeURIComponent(pocket.dataset.cardId);
      dialog.showModal();
    };
    // Carta com imagem abre ampliada (com "Opções da carta"); as outras abrem o diálogo direto.
    binder.editPocket = openSlot;
    binder.editLabel = "Opções da carta";
    binder.addEventListener("click", (e) => {
      const pocket = pocketClick(e);
      if (pocket && !(pocket.classList.contains("owned") && pocket.dataset.imgLarge)) { e.preventDefault(); openSlot(pocket); }
    });
  }

  function setupQuantityEditor(binder, pockets) {
    const dialog = document.querySelector("[data-qty-dialog]");
    if (!dialog) return;
    const form = dialog.querySelector("[data-qty-form]");
    const title = dialog.querySelector("[data-qty-title]");
    const error = dialog.querySelector("[data-qty-error]");
    const detail = dialog.querySelector("[data-qty-detail]");
    const count = document.querySelector("[data-owned-count]");
    const missing = document.querySelectorAll("[data-missing-count]");
    const bar = document.querySelector("[data-owned-bar]");
    const numbers = document.querySelector("[data-numbers]");
    const copyMissing = document.querySelector("[data-copy-missing]");
    const before = new Map(); // bolsos alterados desde a última vez que o álbum ficou à vista: quantidades de antes
    let current = null;

    const openQty = (pocket) => {
      current = pocket;
      title.textContent = pocket.dataset.cardName;
      detail.href = "/cartas/" + encodeURIComponent(pocket.dataset.cardId);
      form.elements.normal.value = pocket.dataset.normal;
      form.elements.foil.value = pocket.dataset.foil;
      form.elements.reverse.value = pocket.dataset.reverse;
      error.hidden = true;
      dialog.showModal();
      form.elements.normal.focus();
    };
    // Carta que você tem abre ampliada (com "Editar quantidades"); a que falta abre o diálogo direto.
    binder.editPocket = openQty;
    binder.editLabel = "Editar quantidades";
    binder.addEventListener("click", (e) => {
      const pocket = pocketClick(e);
      if (pocket && !pocket.dataset.imgLarge) { e.preventDefault(); openQty(pocket); }
    });
    dialog.querySelector("[data-close]").addEventListener("click", () => dialog.close());

    form.addEventListener("submit", async (e) => {
      e.preventDefault();
      if (!current || !form.reportValidity()) return;
      const clamp = (v) => Math.max(0, Math.min(99, Number.parseInt(v, 10) || 0));
      const body = {
        normal: clamp(form.elements.normal.value),
        foil: clamp(form.elements.foil.value),
        reverse: clamp(form.elements.reverse.value),
      };
      try {
        await saveQty(current, body);
        dialog.close();
        paste();
      } catch (err) {
        error.textContent = err.message;
        error.hidden = false;
      }
    });
    // Grava as quantidades de um bolso e atualiza o fichário (usado também na carta ampliada).
    async function saveQty(pocket, body) {
      const ds = pocket.dataset;
      const old = { normal: Number(ds.normal), foil: Number(ds.foil), reverse: Number(ds.reverse) };
      const result = await postJson("/api/me/cards/" + encodeURIComponent(ds.cardId), body);
      if (!before.has(pocket)) before.set(pocket, old);
      ds.normal = String(result.normal);
      ds.foil = String(result.foil);
      ds.reverse = String(result.reverse);
      const owned = result.quantity > 0;
      ds.state = owned ? "owned" : "missing";
      pocket.classList.toggle("owned", owned);
      pocket.classList.toggle("missing", !owned);
      const qty = pocket.querySelector(".pocket-qty");
      qty.textContent = "×" + result.quantity;
      qty.hidden = result.quantity < 2;
      paintNumber(ds.cardId, owned);
      const total = pockets.filter((p) => p.dataset.state === "owned").length;
      if (count) count.textContent = String(total);
      if (bar) bar.value = total;
      missing.forEach((m) => { m.textContent = String(pockets.length - total); });
      if (copyMissing) copyMissing.disabled = total === pockets.length;
      binder.render();
      return result;
    }
    function paintNumber(cardId, owned) {
      const li = numbers?.querySelector(`[data-number-of="${CSS.escape(cardId)}"]`);
      if (!li) return;
      li.classList.toggle("f", !owned);
      li.querySelector(".sr")?.remove();
      if (!owned) li.append(el("span", "sr", "falta"));
    }
    // Quando o álbum volta a aparecer, as cartas novas são coladas, e o aviso deixa desfazer.
    function paste() {
      const added = [...before].filter(([p, old]) => old.normal + old.foil + old.reverse === 0 && copies(p) > 0);
      before.clear();
      if (added.length === 0) return;
      for (const [pocket] of added) {
        const card = pocket.querySelector(".figu");
        card.classList.add("colou");
        card.addEventListener("animationend", () => card.classList.remove("colou"), { once: true });
      }
      const text = added.length === 1 ? `${added[0][0].dataset.cardName} colada no álbum` : `${added.length} cartas coladas no álbum`;
      toast(text, null, null, {
        label: "Desfazer",
        run: async () => {
          try {
            for (const [pocket, old] of added) await saveQty(pocket, old);
          } catch (err) { toast("Não deu para desfazer", err.message); }
          before.clear();
        },
      });
    }
    document.addEventListener("fichario:zoom-fechou", paste);
    copyMissing?.addEventListener("click", () => {
      const list = Array.from(numbers.querySelectorAll(".f > span:first-child"), (n) => n.textContent).join(", ");
      copy(`${copyMissing.dataset.copyMissing} ${list}`, copyMissing);
    });
    binder.saveQty = saveQty;
  }

  // ---------- Compartilhar ----------
  const share = document.querySelector("[data-share-dialog]");
  if (share) {
    const toggle = share.querySelector("[data-share-toggle]");
    const row = share.querySelector("[data-share-row]");
    const url = share.querySelector("[data-share-url]");
    const error = share.querySelector("[data-share-error]");
    document.querySelector("[data-open-share]")?.addEventListener("click", () => share.showModal());
    toggle.addEventListener("change", async () => {
      error.hidden = true;
      toggle.disabled = true;
      try {
        const result = await postJson(share.dataset.shareEndpoint, { isPublic: toggle.checked });
        if (!/^\/[bf]\/[a-z0-9-]{3,40}$/.test(result.path)) throw new Error("Resposta inesperada.");
        url.value = result.isPublic ? new URL(result.path, window.location.origin).href : "";
        row.hidden = !result.isPublic;
        share.querySelector("[data-copy]").hidden = !result.isPublic;
      } catch (err) {
        toggle.checked = !toggle.checked;
        error.textContent = err.message;
        error.hidden = false;
      } finally {
        toggle.disabled = false;
      }
    });
    share.querySelector("[data-copy]").addEventListener("click", (e) => copy(url.value, e.currentTarget));
  }

  document.querySelectorAll("[data-copy-text]").forEach((btn) =>
    btn.addEventListener("click", () => copy(btn.dataset.copyText, btn)));

  async function copy(text, button) {
    try {
      await navigator.clipboard.writeText(text);
      const original = button.textContent;
      button.textContent = "Copiado!";
      setTimeout(() => { button.textContent = original; }, 1600);
    } catch {
      window.prompt("Copie o texto:", text);
    }
  }

  // ---------- Adicionar cartas (busca) ----------
  document.querySelectorAll("[data-add-card]").forEach((card) => {
    const error = card.querySelector("[data-add-error]");
    card.querySelectorAll("[data-variant]").forEach((btn) => btn.addEventListener("click", async () => {
      const buttons = card.querySelectorAll("[data-variant]");
      buttons.forEach((b) => { b.disabled = true; });
      card.classList.add("is-busy");
      error.hidden = true;
      try {
        const result = await postJson(`/api/me/cards/${encodeURIComponent(card.dataset.addCard)}/adjust`,
          { variant: btn.dataset.variant, delta: 1 });
        for (const [variant, n] of [["Normal", result.normal], ["Foil", result.foil], ["Reverse", result.reverse]]) {
          const output = card.querySelector(`[data-count="${variant}"]`);
          output.textContent = String(n);
          output.closest("button").classList.toggle("tem", n > 0);
        }
        // Carta sem preço: o servidor já pediu à Liga; o valor chega pelo aviso "price" em tempo real.
        if (card.dataset.hasPrice !== "true" && result.quantity > 0) {
          card.querySelector("[data-add-price]").textContent = "Buscando o preço na Liga…";
          card.querySelector("[data-add-price]").classList.add("is-loading");
        }
        card.classList.add("is-added");
        setTimeout(() => card.classList.remove("is-added"), 700);
      } catch (err) {
        error.textContent = err.message;
        error.hidden = false;
      } finally {
        buttons.forEach((b) => { b.disabled = false; });
        card.classList.remove("is-busy");
      }
    }));
  });

  // ---------- Página da carta: + / − por versão ----------
  document.querySelectorAll("[data-card-copies]").forEach((box) => {
    const id = box.dataset.cardCopies;
    const summary = box.querySelector("[data-copies-summary]");
    const error = box.querySelector("[data-copies-error]");
    const ownedOnly = document.querySelector("[data-owned-only]");
    const money = new Intl.NumberFormat("pt-BR", { style: "currency", currency: "BRL" });
    const price = (k) => { const v = Number.parseFloat(box.dataset[k]); return Number.isFinite(v) ? v : null; };
    const pn = price("priceNormal"), pf = price("priceFoil"), pr = price("priceReverse");
    const buttons = box.querySelectorAll("[data-copy-variant]");
    buttons.forEach((btn) => btn.addEventListener("click", async () => {
      buttons.forEach((b) => { b.disabled = true; });
      error.hidden = true;
      let result = null;
      try {
        result = await postJson(`/api/me/cards/${encodeURIComponent(id)}/adjust`,
          { variant: btn.dataset.copyVariant, delta: Number(btn.dataset.delta) });
      } catch (err) {
        error.textContent = err.message;
        error.hidden = false;
      }
      const counts = result
        ? { Normal: result.normal, Foil: result.foil, Reverse: result.reverse }
        : Object.fromEntries(["Normal", "Foil", "Reverse"].map((v) => [v, Number(box.querySelector(`[data-copy-count="${v}"]`).textContent)]));
      for (const [v, n] of Object.entries(counts)) box.querySelector(`[data-copy-count="${v}"]`).textContent = String(n);
      buttons.forEach((b) => { b.disabled = b.dataset.delta === "-1" && counts[b.dataset.copyVariant] === 0; });
      if (!result) return;
      const total = result.quantity;
      const value = result.normal * (pn ?? 0) + result.foil * (pf ?? pn ?? 0) + result.reverse * (pr ?? pn ?? 0);
      summary.textContent = total > 0 ? `${total} ${total === 1 ? "cópia" : "cópias"} · ${money.format(value)}` : "Você ainda não tem esta carta";
      if (ownedOnly) ownedOnly.hidden = total === 0;
      box.classList.add("is-added");
      setTimeout(() => box.classList.remove("is-added"), 600);
    }));
  });

  // ---------- Logo de coleção que não carrega: mostra o nome escrito ----------
  const logoFallback = (img) => {
    const text = document.createElement("span");
    text.className = "logo-text";
    text.textContent = img.dataset.logoName || img.alt || "";
    img.replaceWith(text);
  };
  document.querySelectorAll("img[data-logo-name]").forEach((img) => {
    if (img.complete && img.naturalWidth === 0) logoFallback(img);
    else img.addEventListener("error", () => logoFallback(img), { once: true });
  });

  // ---------- Clicar fora de uma janela fecha ----------
  // Só fecha se o clique começou e terminou fora da caixa (arrastar ao selecionar texto não fecha).
  let downOutside = null;
  const outside = (dialog, e) => {
    const r = dialog.getBoundingClientRect();
    return e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom;
  };
  document.addEventListener("pointerdown", (e) => {
    downOutside = e.target instanceof HTMLDialogElement && e.target.open && outside(e.target, e) ? e.target : null;
  });
  document.addEventListener("click", (e) => {
    const d = e.target;
    if (d instanceof HTMLDialogElement && d.open && d === downOutside && outside(d, e)) d.close();
    downOutside = null;
  });

  // ---------- Menu da conta: fecha com Esc ou ao clicar fora ----------
  const menu = document.querySelector("[data-menu]");
  if (menu) {
    document.addEventListener("click", (e) => { if (!menu.contains(e.target)) menu.open = false; });
    menu.addEventListener("keydown", (e) => {
      if (e.key !== "Escape" || !menu.open) return;
      menu.open = false;
      menu.querySelector("summary").focus();
    });
  }

  // ---------- Diálogos simples e confirmações ----------
  document.querySelectorAll("[data-open-dialog]").forEach((btn) => btn.addEventListener("click", () => {
    const dialog = document.querySelector(btn.dataset.openDialog);
    if (dialog instanceof HTMLDialogElement) dialog.showModal();
  }));
  document.querySelectorAll("[data-close-dialog]").forEach((btn) =>
    btn.addEventListener("click", () => btn.closest("dialog")?.close()));
  document.querySelectorAll("form[data-confirm]").forEach((form) => form.addEventListener("submit", (e) => {
    if (!window.confirm(form.dataset.confirm)) e.preventDefault();
  }));

  // ---------- Denunciar mensagem: o mesmo diálogo, com o id da mensagem na URL do form ----------
  const reportDialog = document.querySelector("[data-report-dialog]");
  if (reportDialog) {
    const form = reportDialog.querySelector("[data-report-form]");
    // Delegação: vale também para mensagens que chegam em tempo real.
    document.addEventListener("click", (e) => {
      const btn = e.target.closest?.("[data-report-message]");
      if (!btn) return;
      const id = btn.dataset.reportMessage;
      if (!/^[0-9]{1,18}$/.test(id)) return;
      form.action = "/mensagens/denunciar/" + id;
      reportDialog.showModal();
    });
  }
  // Conversa abre já no fim.
  document.querySelector(".chat-reply textarea")?.scrollIntoView({ block: "end" });

  // ---------- Seletor de cartas do fichário personalizado ----------
  document.querySelectorAll("[data-pick-form]").forEach((form) => {
    const search = form.querySelector("[data-pick-search]");
    const count = form.querySelector("[data-pick-count]");
    const submit = form.querySelector("[data-pick-submit]");
    const items = Array.from(form.querySelectorAll("[data-pick-text]"));
    const optional = form.hasAttribute("data-pick-optional"); // mensagem: cartas são opcionais (máx. 20)
    const update = () => {
      const boxes = Array.from(form.querySelectorAll('input[name="cardIds"]'));
      const n = boxes.filter((b) => b.checked).length;
      if (optional) {
        boxes.forEach((b) => { b.disabled = !b.checked && n >= 20; });
        count.textContent = n === 0 ? "Nenhuma carta marcada" : n === 1 ? "1 carta marcada" : `${n} cartas marcadas`;
        return;
      }
      count.textContent = n === 0 ? "Nenhuma selecionada" : n === 1 ? "1 selecionada" : `${n} selecionadas`;
      submit.disabled = n === 0;
      submit.textContent = n > 1 ? `Pôr ${n} no fichário` : "Pôr no fichário";
    };
    form.addEventListener("change", update);
    search?.addEventListener("input", () => {
      const q = search.value.trim().toLowerCase().slice(0, 60);
      items.forEach((li) => { li.hidden = q !== "" && !li.dataset.pickText.includes(q); });
    });
    update();
  });

  // ---------- Aviso de cookies (lembrado no localStorage, sem criar cookie) ----------
  const notice = document.querySelector("[data-cookie-notice]");
  if (notice) {
    let seen = false;
    try { seen = localStorage.getItem("fichario.cookies") === "ok"; } catch { /* modo privado */ }
    if (!seen) notice.hidden = false;
    notice.querySelector("[data-cookie-ok]").addEventListener("click", () => {
      try { localStorage.setItem("fichario.cookies", "ok"); } catch { /* ignora */ }
      notice.hidden = true;
    });
  }

  // ---------- Filtro de tabelas ----------
  document.querySelectorAll("[data-table-filter]").forEach((input) => {
    const table = document.querySelector(input.dataset.tableFilter);
    if (!table) return;
    const rows = Array.from(table.tBodies[0].rows);
    input.addEventListener("input", () => {
      const q = input.value.trim().toLowerCase();
      rows.forEach((row) => { row.hidden = q !== "" && !row.textContent.toLowerCase().includes(q); });
    });
  });

  // ---------- Admin: progresso das tarefas ----------
  const running = document.querySelectorAll("[data-job-id]");
  if (running.length > 0) {
    const poll = async () => {
      let stillRunning = false;
      for (const item of running) {
        const response = await fetch("/api/jobs/" + encodeURIComponent(item.dataset.jobId), { credentials: "same-origin" });
        if (!response.ok) continue;
        const job = await response.json();
        item.querySelector("[data-job-message]").textContent = job.message ?? job.state;
        if (job.state === "running") stillRunning = true;
      }
      if (stillRunning) setTimeout(poll, 3000);
      else window.location.reload();
    };
    setTimeout(poll, 3000);
  }

  // ---------- Gráfico de preço: preço da data sob o mouse/dedo, ou pelas setas do teclado ----------
  document.querySelectorAll("[data-chart]").forEach((wrap) => {
    let points;
    try { points = JSON.parse(wrap.dataset.chart); } catch { return; }
    if (!Array.isArray(points) || points.length === 0) return;
    const width = Number(wrap.dataset.chartWidth) || 720;
    const svg = wrap.querySelector("svg");
    const hover = wrap.querySelector("[data-chart-hover]");
    const guide = wrap.querySelector("[data-guide]");
    const tip = wrap.querySelector("[data-chart-tip]");
    const money = new Intl.NumberFormat("pt-BR", { style: "currency", currency: "BRL" });
    const dateFmt = new Intl.DateTimeFormat("pt-BR", { day: "2-digit", month: "2-digit", year: "numeric", hour: "2-digit", minute: "2-digit" });
    let index = points.length - 1;

    const show = (i) => {
      index = Math.max(0, Math.min(points.length - 1, i));
      const p = points[index];
      guide.setAttribute("x1", p.x); guide.setAttribute("x2", p.x);
      hover.querySelectorAll("[data-dot]").forEach((dot) => {
        const y = p[dot.dataset.dot];
        dot.style.display = typeof y === "number" ? "" : "none";
        if (typeof y === "number") { dot.setAttribute("cx", p.x); dot.setAttribute("cy", y); }
      });
      tip.querySelector("[data-tip-date]").textContent = dateFmt.format(new Date(p.at));
      for (const key of ["n", "f", "r"]) {
        const row = tip.querySelector(`[data-tip="${key}"]`);
        row.hidden = typeof p[key] !== "number";
        if (!row.hidden) row.querySelector("b").textContent = money.format(p[key]);
      }
      hover.hidden = false; tip.hidden = false;
      // Caixinha acompanha o ponto, sem sair do gráfico.
      const box = svg.getBoundingClientRect();
      const px = (p.x / width) * box.width;
      const tipW = tip.offsetWidth;
      tip.style.left = `${Math.max(0, Math.min(box.width - tipW, px - tipW / 2))}px`;
    };
    const hide = () => { hover.hidden = true; tip.hidden = true; };
    const nearest = (clientX) => {
      const box = svg.getBoundingClientRect();
      const x = ((clientX - box.left) / box.width) * width;
      let best = 0;
      for (let i = 1; i < points.length; i++) if (Math.abs(points[i].x - x) < Math.abs(points[best].x - x)) best = i;
      return best;
    };
    svg.addEventListener("pointermove", (e) => show(nearest(e.clientX)));
    svg.addEventListener("pointerdown", (e) => show(nearest(e.clientX)));
    svg.addEventListener("pointerleave", (e) => { if (e.pointerType === "mouse") hide(); });
    svg.addEventListener("focus", () => show(index));
    svg.addEventListener("blur", hide);
    svg.addEventListener("keydown", (e) => {
      if (e.key === "ArrowLeft") { e.preventDefault(); show(index - 1); }
      else if (e.key === "ArrowRight") { e.preventDefault(); show(index + 1); }
      else if (e.key === "Home") { e.preventDefault(); show(0); }
      else if (e.key === "End") { e.preventDefault(); show(points.length - 1); }
      else if (e.key === "Escape") hide();
    });
  });

  // ---------- Tempo real (SignalR/WebSocket): mensagens, "lida", contadores, denúncias e preços ----------
  const hubPath = document.querySelector('meta[name="live-hub"]')?.content;
  const toasts = document.querySelector("[data-toasts]");
  const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
  const CARD_ID = /^[a-z0-9.\-]{1,48}$/i;
  const BINDER_PATH = /^\/[bf]\/[a-z0-9-]{3,40}$/;
  const baseTitle = document.title.replace(/^\(\d+\) /, "");
  const brl = new Intl.NumberFormat("pt-BR", { style: "currency", currency: "BRL" });
  const fmtTime = (iso) => {
    const d = new Date(iso);
    if (Number.isNaN(d.getTime())) return "";
    const p = (n) => String(n).padStart(2, "0");
    return `${p(d.getDate())}/${p(d.getMonth() + 1)} ${p(d.getHours())}:${p(d.getMinutes())}`;
  };
  const el = (tag, cls, text) => {
    const n = document.createElement(tag);
    if (cls) n.className = cls;
    if (text != null) n.textContent = text;
    return n;
  };

  const toast = (title, body, href, action) => {
    if (!toasts) return;
    const t = el(href ? "a" : "div", "toast");
    if (href) t.href = href;
    const text = el("div");
    text.append(el("strong", null, title));
    if (body) text.append(el("span", null, body));
    t.append(text);
    if (action) {
      const run = el("button", null, action.label);
      run.type = "button";
      run.addEventListener("click", () => { t.remove(); action.run(); });
      t.append(run);
    }
    const close = el("button", "toast-close", "×");
    close.type = "button";
    close.setAttribute("aria-label", "Fechar aviso");
    close.addEventListener("click", (e) => { e.preventDefault(); t.remove(); });
    t.append(close);
    toasts.append(t);
    while (toasts.children.length > 4) toasts.firstElementChild.remove();
    setTimeout(() => t.classList.add("is-leaving"), 7000);
    setTimeout(() => t.remove(), 7600);
  };

  const setBadge = (nav, count, label) => {
    const link = document.querySelector(`[data-nav="${nav}"]`);
    if (!link) return;
    let badge = link.querySelector(".badge-count");
    if (count > 0) {
      if (!badge) { badge = el("span", "badge-count"); link.append(badge); }
      badge.textContent = String(count);
      badge.setAttribute("aria-label", `${count} ${label}`);
    } else badge?.remove();
  };
  const setUnread = (count) => {
    setBadge("messages", count, "não lidas");
    document.title = count > 0 ? `(${count}) ${baseTitle}` : baseTitle;
  };
  const initialUnread = Number(document.querySelector('[data-nav="messages"] .badge-count')?.textContent ?? 0);
  if (initialUnread > 0) setUnread(initialUnread);

  // Notificação do sistema (só se a pessoa ativar; o navegador exige um clique para pedir).
  const canNotify = "Notification" in window && window.isSecureContext;
  const notifyButtons = document.querySelectorAll("[data-enable-notifications]");
  const refreshNotifyButtons = () => {
    const show = canNotify && Notification.permission === "default";
    notifyButtons.forEach((b) => { b.hidden = !show; });
    document.querySelectorAll("[data-notify-hint]").forEach((h) => { h.hidden = !show; });
  };
  notifyButtons.forEach((b) => b.addEventListener("click", async () => {
    try { await Notification.requestPermission(); } catch { /* navegador sem suporte */ }
    refreshNotifyButtons();
    if (Notification.permission === "granted") toast("Notificações ativadas", "Você vai ser avisado de mensagens novas.");
  }));
  refreshNotifyButtons();
  const systemNotify = (title, body, href, tag) => {
    if (!canNotify || Notification.permission !== "granted" || document.visibilityState === "visible") return false;
    try {
      const n = new Notification(title, { body, tag, icon: "/pokeball.svg" });
      n.onclick = () => { window.focus(); if (href) window.location.href = href; n.close(); };
      return true;
    } catch { return false; }
  };

  const chat = document.querySelector("[data-conversation-id]");
  const chatId = chat?.dataset.conversationId;
  const chatList = chat?.querySelector(".chat-list");

  // A conversa rola dentro do painel: abre já na última mensagem.
  if (chatList) chatList.scrollTop = chatList.scrollHeight;

  const renderMessage = (m) => {
    const li = el("li", "chat-msg" + (m.mine ? " is-mine" : ""));
    li.dataset.messageId = String(m.id);
    const bubble = el("div", "chat-bubble");
    bubble.append(el("p", "chat-text", m.body));
    const cards = (m.cards || []).filter((c) => CARD_ID.test(c.id));
    if (cards.length) {
      const ul = el("ul", "chat-cards");
      for (const c of cards) {
        const a = el("a");
        a.href = "/cartas/" + encodeURIComponent(c.id);
        a.title = c.name;
        if (typeof c.imageUrl === "string" && c.imageUrl.startsWith("https://")) {
          const img = el("img");
          img.src = c.imageUrl; img.alt = c.name; img.width = 245; img.height = 342; img.loading = "lazy";
          a.append(img);
        }
        a.append(el("span", null, c.name));
        const item = el("li"); item.append(a); ul.append(item);
      }
      bubble.append(ul);
    }
    const meta = el("div", "chat-meta");
    meta.append(el("span", null, fmtTime(m.createdAt)));
    if (typeof m.contextPath === "string" && BINDER_PATH.test(m.contextPath)) {
      const via = el("a", null, "via fichário"); via.href = m.contextPath; meta.append(via);
    }
    if (m.mine) {
      const read = el("span", null, "· lida"); read.dataset.readMark = ""; read.hidden = true; meta.append(read);
    } else {
      const rep = el("button", "link-btn", "Denunciar"); rep.type = "button"; rep.dataset.reportMessage = String(m.id);
      meta.append(rep);
    }
    bubble.append(meta);
    li.append(bubble);
    return li;
  };

  const updateConversationList = (m, open = false) => {
    if (!window.location.pathname.startsWith("/mensagens")) return false;
    const list = document.querySelector("[data-conversation-list]");
    if (!list) { window.location.reload(); return true; } // primeira conversa: lista ainda vazia
    const link = list.querySelector(`[data-conversation="${m.conversationId}"]`);
    if (!link) { window.location.reload(); return true; }
    link.querySelector("[data-preview]").textContent = (m.mine ? "Você: " : "") + m.body.slice(0, 90) + (m.body.length > 90 ? "…" : "");
    link.querySelector("[data-time]").textContent = fmtTime(m.createdAt);
    if (!m.mine && !open) {
      link.classList.add("is-unread");
      const metaBox = link.querySelector(".conversation-meta");
      let b = metaBox.querySelector(".badge-count");
      if (!b) { b = el("span", "badge-count", "0"); metaBox.append(b); }
      b.textContent = String(Number(b.textContent) + 1);
    }
    list.prepend(link.closest("li"));
    return true;
  };

  if (hubPath && window.signalR) {
    const connection = new signalR.HubConnectionBuilder()
      .withUrl(hubPath)
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000, 60000])
      .configureLogging(signalR.LogLevel.None)
      .build();

    connection.on("message", (m) => {
      if (!m || !GUID.test(m.conversationId) || typeof m.body !== "string") return;
      if (chatId && chatId === m.conversationId && chatList) {
        if (chatList.querySelector(`[data-message-id="${m.id}"]`)) return; // já está (ex.: minha própria resposta)
        chatList.append(renderMessage(m));
        chatList.scrollTo({ top: chatList.scrollHeight, behavior: "smooth" });
        updateConversationList(m, true);
        if (!m.mine && document.visibilityState === "visible") connection.invoke("MarkRead", m.conversationId).catch(() => {});
        if (!m.mine) systemNotify(`Mensagem de ${m.senderName}`, m.body.slice(0, 120), "/mensagens/" + m.conversationId, m.conversationId);
        return;
      }
      updateConversationList(m);
      if (m.mine) return;
      const href = "/mensagens/" + m.conversationId;
      const preview = m.body.length > 120 ? m.body.slice(0, 120) + "…" : m.body;
      const cards = (m.cards || []).length;
      const extra = cards ? ` (${cards} ${cards === 1 ? "carta marcada" : "cartas marcadas"})` : "";
      if (!systemNotify(`Mensagem de ${m.senderName}`, preview + extra, href, m.conversationId))
        toast(`Nova mensagem de ${m.senderName}`, preview + extra, href);
    });

    // Conversa aberta em segundo plano: marca como lida ao voltar para a aba.
    document.addEventListener("visibilitychange", () => {
      if (chatId && document.visibilityState === "visible" && connection.state === "Connected")
        connection.invoke("MarkRead", chatId).catch(() => {});
    });

    connection.on("read", (conversationId) => {
      if (chatId !== conversationId) return;
      chat.querySelectorAll(".chat-msg.is-mine [data-read-mark]").forEach((r) => { r.hidden = false; });
    });
    connection.on("unread", (count) => { if (Number.isInteger(count)) setUnread(count); });
    connection.on("reports", (open) => {
      if (!Number.isInteger(open)) return;
      const before = Number(document.querySelector('[data-nav="admin"] .badge-count')?.textContent ?? 0);
      setBadge("admin", open, "denúncias abertas");
      const kpi = document.querySelector('a.kpi-link[href="/admin/denuncias"] strong');
      if (kpi) { kpi.textContent = String(open); kpi.parentElement.classList.toggle("is-alert", open > 0); }
      if (open > before) toast("Nova denúncia", "Uma denúncia aguarda avaliação.", "/admin/denuncias");
    });

    // Preços: junta várias atualizações num aviso só.
    let priceBatch = [];
    let priceTimer = 0;
    connection.on("price", (p) => {
      if (!p || !CARD_ID.test(p.cardId)) return;
      // Na busca de cartas, mostra o preço que acabou de chegar no próprio resultado.
      const addCard = document.querySelector(`[data-add-card="${p.cardId}"]`);
      if (addCard) {
        const parts = [["Normal", p.normal], ["Foil", p.foil], ["Reverse", p.reverse]]
          .filter(([, v]) => typeof v === "number").map(([k, v]) => `${k} ${brl.format(v)}`);
        const el = addCard.querySelector("[data-add-price]");
        el.textContent = parts.length ? parts.join(" · ") : "Sem preço na Liga";
        el.classList.remove("is-loading");
        addCard.dataset.hasPrice = "true";
      }
      priceBatch.push(p);
      clearTimeout(priceTimer);
      priceTimer = setTimeout(() => {
        const batch = priceBatch; priceBatch = [];
        if (batch.length === 1) {
          const b = batch[0];
          const value = [b.normal, b.foil, b.reverse].find((v) => typeof v === "number");
          toast("Preço atualizado", `${b.name}${value != null ? ": " + brl.format(value) : ""}`, "/cartas/" + encodeURIComponent(b.cardId));
        } else toast("Preços atualizados", `${batch.length} cartas suas ganharam preço novo.`, "/minhas-cartas");
      }, 4000);
    });

    connection.onclose(() => { /* sessão encerrada ou servidor fora: a próxima página reconecta */ });
    connection.start()
      .then(() => { if (chatId && document.visibilityState === "visible") connection.invoke("MarkRead", chatId).catch(() => {}); })
      .catch(() => {});
  }

  // ---------- Foil que segue o mouse ----------
  function trackFoil(el) {
    el.addEventListener("pointermove", (e) => {
      const r = el.getBoundingClientRect();
      const x = Math.round((e.clientX - r.left) / r.width * 100);
      const y = Math.round((e.clientY - r.top) / r.height * 100);
      el.classList.add("is-live");
      el.style.setProperty("--mx", x + "%");
      el.style.setProperty("--my", y + "%");
      el.style.animationPlayState = "paused";
      el.style.transform = `perspective(1000px) rotateX(${((y - 50) / -5).toFixed(1)}deg) rotateY(${((x - 50) / 4).toFixed(1)}deg)`;
    });
    el.addEventListener("pointerleave", () => {
      el.style.removeProperty("--mx");
      el.style.removeProperty("--my");
      el.style.removeProperty("transform");
      el.style.animationPlayState = "";
    });
  }

  // ---------- Carta ampliada (tela inteira) ----------
  const zoom = (() => {
    const make = (tag, cls, text) => {
      const el = document.createElement(tag);
      if (cls) el.className = cls;
      if (text) el.textContent = text;
      return el;
    };
    const root = make("div", "zoom");
    root.hidden = true;
    root.setAttribute("role", "dialog");
    root.setAttribute("aria-modal", "true");
    const close = make("button", "zoom-close", "×");
    close.type = "button";
    close.setAttribute("aria-label", "Fechar");
    const body = make("div", "zoom-body");
    const stage = make("div", "zoom-stage");
    const card = make("div", "zoom-card foil-live is-idle");
    const img = make("img");
    img.alt = "";
    card.append(img);
    stage.append(card);
    const info = make("div", "zoom-info");
    const logo = make("img", "zoom-logo");
    logo.alt = "";
    const where = make("p", "zoom-where");
    const name = make("h2", "zoom-name");
    name.id = "zoom-title";
    root.setAttribute("aria-labelledby", "zoom-title");
    const rarity = make("p", "zoom-rarity");
    const prices = make("dl", "zoom-prices");
    const priceCells = {};
    const steps = {};
    for (const [key, label] of [["n", "Normal"], ["f", "Foil"], ["r", "Reverse"]]) {
      const dd = make("dd");
      const price = make("span", "zoom-price");
      priceCells[key] = price;
      const step = make("span", "zoom-step");
      step.setAttribute("role", "group");
      step.setAttribute("aria-label", `Quantidade ${label}`);
      const minus = make("button", "step", "−");
      const count = make("b");
      count.setAttribute("aria-live", "polite");
      const plus = make("button", "step step-add", "+");
      minus.type = plus.type = "button";
      minus.setAttribute("aria-label", `Tirar uma ${label}`);
      plus.setAttribute("aria-label", `Pôr mais uma ${label}`);
      step.append(minus, count, plus);
      steps[key] = { step, minus, count, plus };
      dd.append(price, step);
      prices.append(make("dt", null, label), dd);
    }
    const stepError = make("p", "zoom-error");
    stepError.setAttribute("role", "alert");
    const mine = make("p", "zoom-mine");
    const qtyKeys = { n: "normal", f: "foil", r: "reverse" };
    let saving = false;
    function paintSteps(d) {
      const q = d.qty?.();
      prices.classList.toggle("has-steps", !!q);
      for (const [key, el] of Object.entries(steps)) {
        el.step.hidden = !q;
        if (!q) continue;
        el.count.textContent = String(q[qtyKeys[key]]);
        el.minus.disabled = saving || q[qtyKeys[key]] === 0;
        el.plus.disabled = saving || q[qtyKeys[key]] >= 99;
      }
      card.classList.toggle("is-missing", !!q && q.normal + q.foil + q.reverse === 0);
      if (q) {
        const total = q.normal + q.foil + q.reverse;
        mine.hidden = false;
        mine.textContent = total > 0 ? `Você tem ×${total}` : "Você ainda não tem esta carta";
        mine.classList.toggle("is-none", total === 0);
      }
    }
    for (const [key, el] of Object.entries(steps)) {
      for (const [btn, delta] of [[el.minus, -1], [el.plus, 1]]) {
        btn.addEventListener("click", async () => {
          const d = list[index]();
          const q = d.qty?.();
          if (!q || saving) return;
          const body = { ...q, [qtyKeys[key]]: Math.max(0, Math.min(99, q[qtyKeys[key]] + delta)) };
          saving = true;
          stepError.hidden = true;
          paintSteps(d);
          try { await d.save(body); }
          catch (err) { stepError.textContent = err.message; stepError.hidden = false; }
          saving = false;
          paintSteps(list[index]());
          btn.disabled ? (delta > 0 ? el.minus : el.plus).focus() : btn.focus();
        });
      }
    }
    const actions = make("div", "zoom-actions");
    const ask = make("button", "btn btn-primary", "Perguntar sobre esta carta");
    ask.type = "button";
    const open = make("a", "btn btn-ghost", "Abrir página da carta");
    const edit = make("button", "btn btn-primary");
    edit.type = "button";
    actions.append(edit, ask, open);
    const nav = make("div", "zoom-nav");
    const prev = make("button", "icon-btn", "‹");
    const next = make("button", "icon-btn", "›");
    prev.type = next.type = "button";
    prev.setAttribute("aria-label", "Carta anterior");
    next.setAttribute("aria-label", "Próxima carta");
    const pos = make("span");
    nav.append(prev, pos, next);
    info.append(logo, where, name, rarity, prices, stepError, mine, actions, nav);
    body.append(stage, info);
    root.append(close, body);
    document.body.append(root);
    trackFoil(card);

    let list = [];
    let index = 0;
    let returnFocus = null;

    function show(i) {
      index = (i + list.length) % list.length;
      const d = list[index]();
      img.src = d.img;
      img.alt = d.name;
      name.textContent = d.name;
      where.textContent = d.where || "";
      rarity.textContent = d.rarity || "";
      logo.hidden = !d.logo;
      if (d.logo) { logo.src = d.logo; logo.alt = ""; }
      const anyPrice = d.n || d.f || d.r;
      prices.hidden = !anyPrice && !d.qty;
      priceCells.n.textContent = d.n || "sem preço";
      priceCells.f.textContent = d.f || "sem preço";
      priceCells.r.textContent = d.r || "sem preço";
      mine.hidden = !d.mine;
      mine.textContent = d.mine || "";
      mine.classList.remove("is-none");
      stepError.hidden = true;
      paintSteps(d);
      open.hidden = !d.href;
      if (d.href) open.href = d.href;
      ask.hidden = !document.querySelector("#send-message");
      edit.hidden = !d.edit;
      edit.textContent = d.editLabel || "";
      nav.hidden = list.length < 2;
      pos.textContent = `${index + 1} de ${list.length}`;
      // reinicia a animação de abrir
      stage.style.animation = "none";
      void stage.offsetWidth;
      stage.style.animation = "";
    }
    function openAt(items, i, from) {
      list = items;
      returnFocus = from || document.activeElement;
      root.hidden = false;
      document.body.classList.add("zoom-open");
      show(i);
      close.focus();
    }
    function hide() {
      root.hidden = true;
      document.body.classList.remove("zoom-open");
      returnFocus?.focus?.();
      document.dispatchEvent(new CustomEvent("fichario:zoom-fechou"));
    }
    close.addEventListener("click", hide);
    root.addEventListener("click", (e) => { if (e.target === root || e.target === body) hide(); });
    prev.addEventListener("click", () => show(index - 1));
    next.addEventListener("click", () => show(index + 1));
    edit.addEventListener("click", () => {
      const d = list[index]();
      hide();
      d.edit?.();
    });
    ask.addEventListener("click", () => {
      hide();
      document.querySelector("#send-message")?.showModal?.();
    });
    document.addEventListener("keydown", (e) => {
      if (root.hidden) return;
      if (e.key === "Escape") { e.preventDefault(); hide(); }
      else if (e.key === "ArrowLeft" && list.length > 1) show(index - 1);
      else if (e.key === "ArrowRight" && list.length > 1) show(index + 1);
      else if (e.key === "Tab") {
        const focusables = [close, ...info.querySelectorAll("button:not([hidden]), a:not([hidden])")].filter((el) => !el.closest("[hidden]"));
        const first = focusables[0];
        const last = focusables[focusables.length - 1];
        if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last.focus(); }
        else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus(); }
      }
    });
    return { openAt };
  })();

  // Dados de um bolso do fichário para a carta ampliada.
  function pocketData(pocket, binder) {
    return () => {
      const ds = pocket.dataset;
      const editable = binder.dataset.editable === "quantities";
      const owner = editable ? copies(pocket) : 0;
      const viewer = Number(ds.viewerQty || 0);
      return {
        img: ds.imgLarge, name: ds.cardName, rarity: ds.rarity, logo: binder.dataset.setLogo,
        where: binder.dataset.setName ? `${binder.dataset.setName}, ${ds.number}/${binder.dataset.setTotal}` : `#${ds.number}`,
        n: ds.priceN, f: ds.priceF, r: ds.priceR,
        mine: owner > 0 ? `Você tem ×${owner}` : viewer > 0 ? `Você também tem ×${viewer}` : "",
        href: "/cartas/" + encodeURIComponent(ds.cardId),
        edit: binder.editPocket && !binder.saveQty ? () => binder.editPocket(pocket) : null, editLabel: binder.editLabel,
        qty: binder.saveQty ? () => ({ normal: Number(ds.normal), foil: Number(ds.foil), reverse: Number(ds.reverse) }) : null,
        save: binder.saveQty ? (body) => binder.saveQty(pocket, body) : null,
      };
    };
  }
  document.querySelectorAll("[data-binder]").forEach((binder) => {
    // No seu fichário de coleção, as que faltam também abrem ampliadas (para somar cópias ali).
    const sel = () => (binder.dataset.editable === "quantities" ? ".pocket" : ".pocket.owned");
    const pockets = () => Array.from(binder.querySelectorAll(sel())).filter((p) => p.dataset.imgLarge);
    binder.addEventListener("click", (e) => {
      const pocket = pocketClick(e);
      if (binder.dataset.zoom !== "true" || !pocket?.matches(sel()) || !pocket.dataset.imgLarge) return;
      e.preventDefault();
      const items = pockets();
      zoom.openAt(items.map((p) => pocketData(p, binder)), items.indexOf(pocket), pocket.querySelector("[data-pocket-open]"));
    });
  });
  // Cartas soltas (início, busca, página da carta): data-* no próprio elemento.
  document.querySelectorAll("[data-zoom-card]").forEach((el) => el.addEventListener("click", () => {
    const scope = el.closest("[data-zoom-group]") || el.parentElement;
    const group = Array.from(scope.querySelectorAll("[data-zoom-card]"));
    const items = group.map((g) => () => ({
      img: g.dataset.imgLarge, name: g.dataset.cardName, rarity: g.dataset.rarity, where: g.dataset.where,
      logo: g.dataset.setLogo, n: g.dataset.priceN, f: g.dataset.priceF, r: g.dataset.priceR, href: g.dataset.href || "", mine: g.dataset.mine || "",
    }));
    zoom.openAt(items, group.indexOf(el), el);
  }));
})();
