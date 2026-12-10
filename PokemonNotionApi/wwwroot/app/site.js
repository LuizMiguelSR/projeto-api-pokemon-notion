"use strict";
// Regras de segurança deste arquivo: nada de innerHTML com dados; só textContent, atributos e nós
// já renderizados (e codificados) pelo Razor. Toda chamada que altera dados manda o token antiforgery.

(() => {
  const csrf = document.querySelector('meta[name="csrf-token"]')?.content ?? "";
  const narrow = window.matchMedia("(max-width: 900px)");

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
    const all = Array.from(left.children);
    let filter = "all";
    let term = "";
    let spread = 0;

    binder.classList.add("is-paged");

    const visible = () => all.filter((el) =>
      (filter === "all" || el.dataset.state === filter || el.dataset.viewer === filter) &&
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
      label.textContent = first === last ? `Página ${first} de ${totalPages}` : `Páginas ${first}–${last} de ${totalPages}`;
      prev.disabled = spread === 0;
      next.disabled = spread >= maxSpread;
    };
    binder.render = render;

    prev.addEventListener("click", () => { spread--; render(); });
    next.addEventListener("click", () => { spread++; render(); });
    binder.querySelectorAll("[data-filter]").forEach((btn) => btn.addEventListener("click", () => {
      binder.querySelectorAll("[data-filter]").forEach((b) => b.classList.toggle("is-on", b === btn));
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
      if (e.target instanceof HTMLInputElement || document.querySelector("dialog[open]")) return;
      if (e.key === "ArrowLeft" && !prev.disabled) prev.click();
      if (e.key === "ArrowRight" && !next.disabled) next.click();
    });
    narrow.addEventListener("change", render);
    render();

    if (binder.dataset.editable === "quantities") setupQuantityEditor(binder, all);
    if (binder.dataset.editable === "custom") setupSlotDialog(binder);
  });

  // Fichário personalizado: clicar na carta abre "ver carta" / "tirar do fichário".
  function setupSlotDialog(binder) {
    const dialog = document.querySelector("[data-slot-dialog]");
    if (!dialog) return;
    binder.addEventListener("click", (e) => {
      const pocket = e.target.closest(".pocket");
      if (!pocket) return;
      dialog.querySelector("[data-slot-title]").textContent = pocket.dataset.cardName;
      dialog.querySelector("[data-slot-card]").value = pocket.dataset.cardId;
      dialog.querySelector("[data-slot-detail]").href = "/cartas/" + encodeURIComponent(pocket.dataset.cardId);
      dialog.showModal();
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
    const bar = document.querySelector("[data-owned-bar]");
    let current = null;

    binder.addEventListener("click", (e) => {
      const pocket = e.target.closest(".pocket");
      if (!pocket) return;
      current = pocket;
      title.textContent = pocket.dataset.cardName;
      detail.href = "/cartas/" + encodeURIComponent(pocket.dataset.cardId);
      form.elements.normal.value = pocket.dataset.normal;
      form.elements.foil.value = pocket.dataset.foil;
      form.elements.reverse.value = pocket.dataset.reverse;
      error.hidden = true;
      dialog.showModal();
      form.elements.normal.focus();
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
        const result = await postJson("/api/me/cards/" + encodeURIComponent(current.dataset.cardId), body);
        current.dataset.normal = String(result.normal);
        current.dataset.foil = String(result.foil);
        current.dataset.reverse = String(result.reverse);
        const owned = result.quantity > 0;
        current.dataset.state = owned ? "owned" : "missing";
        current.classList.toggle("owned", owned);
        current.classList.toggle("missing", !owned);
        const qty = current.querySelector(".pocket-qty");
        qty.textContent = "×" + result.quantity;
        qty.hidden = !owned;
        if (count && bar) {
          const total = pockets.filter((p) => p.dataset.state === "owned").length;
          count.textContent = `${total}/${pockets.length}`;
          bar.value = total;
        }
        dialog.close();
        binder.render();
      } catch (err) {
        error.textContent = err.message;
        error.hidden = false;
      }
    });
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
      window.prompt("Copie o link:", text);
    }
  }

  // ---------- Adicionar cartas (busca) ----------
  document.querySelectorAll("[data-add-card]").forEach((card) => {
    const total = card.querySelector("[data-total]");
    const error = card.querySelector("[data-add-error]");
    card.querySelectorAll("[data-variant]").forEach((btn) => btn.addEventListener("click", async () => {
      const buttons = card.querySelectorAll("[data-variant]");
      buttons.forEach((b) => { b.disabled = true; });
      card.classList.add("is-busy");
      error.hidden = true;
      try {
        const result = await postJson(`/api/me/cards/${encodeURIComponent(card.dataset.addCard)}/adjust`,
          { variant: btn.dataset.variant, delta: 1 });
        card.querySelector('[data-count="Normal"]').textContent = String(result.normal);
        card.querySelector('[data-count="Foil"]').textContent = String(result.foil);
        card.querySelector('[data-count="Reverse"]').textContent = String(result.reverse);
        total.textContent = "×" + result.quantity;
        total.hidden = result.quantity === 0;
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
    document.querySelectorAll("[data-report-message]").forEach((btn) => btn.addEventListener("click", () => {
      const id = btn.dataset.reportMessage;
      if (!/^[0-9]{1,18}$/.test(id)) return;
      form.action = "/mensagens/denunciar/" + id;
      reportDialog.showModal();
    }));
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
      submit.textContent = n > 1 ? `Adicionar ${n}` : "Adicionar";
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
})();
