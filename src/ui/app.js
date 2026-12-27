(function () {
  const state = {
    settings: {},
    categories: [],
    games: [],
    downloadedGames: [],
    pcGames: [],
    downloads: [],
    engine: {},
    emulators: [],
    components: [],
    supportInfo: [],
    nszJob: {},
    lastNszFinishedKey: "",
    diskFreeBytes: 0,
    diskFreeFormatted: "",
    libraryVersion: 0,
    activeView: "library", // "library", "launcher", "downloads"
    activeCategory: "all",
    activeDownloadedCategory: "all",
    activePlatform: "all",
    activeFormat: "all",
    viewMode: "grid",
    search: "",
    sort: "name",
    sortDir: "asc",
    player: {
      open: false,
      gameId: null
    },
    selectedGameId: null,
    selectedPcGameId: null,
    detail: {
      open: false,
      kind: "library",
      id: null,
      returnView: "library",
      tab: "overview",
      metadata: null
    },
    fetchingCovers: false,
    fetchDone: 0,
    fetchTotal: 0,
    gridKey: "",
    pcGridKey: "",
    metadataCache: {},
    trophies: {
      data: null,
      subTab: "overview",
      selectedGameKey: "",
      pageGameKey: "",
      platformFilter: "all",
      filter: ""
    },
    dataVersion: 0
  };

  const el = (id) => document.getElementById(id);

  const DICT_MAP_KEYS = new Set([
    "pcCustomNames",
    "pcLastPlayedTicks",
    "emulatorPaths",
    "retroArchCoreOverrides",
    "unlockedUtc",
    "covers",
    "games"
  ]);

  function camelizeKeys(val, parentKey) {
    if (Array.isArray(val)) return val.map((item) => camelizeKeys(item, ""));
    if (val && typeof val === "object") {
      if (parentKey && DICT_MAP_KEYS.has(parentKey)) {
        // Preserve arbitrary dictionary keys (game IDs, file paths, console keys) verbatim
        const mapOut = {};
        Object.keys(val).forEach((k) => {
          mapOut[k] = camelizeKeys(val[k], "");
        });
        return mapOut;
      }
      const out = {};
      Object.keys(val).forEach((k) => {
        const ck = k.charAt(0).toLowerCase() + k.slice(1);
        out[ck] = camelizeKeys(val[k], ck);
      });
      return out;
    }
    return val;
  }

  const _busyActions = new Set();
  function escapeHtml(str) {
    return window.TiltyShells && window.TiltyShells.escapeHtml
      ? window.TiltyShells.escapeHtml(str)
      : String(str == null ? "" : str)
          .replace(/&/g, "&amp;")
          .replace(/</g, "&lt;")
          .replace(/>/g, "&gt;")
          .replace(/"/g, "&quot;")
          .replace(/'/g, "&#39;");
  }

  function sanitizeUrl(url, allowDataImage) {
    return window.TiltyShells && window.TiltyShells.sanitizeUrl
      ? window.TiltyShells.sanitizeUrl(url, allowDataImage)
      : String(url || "");
  }

  function safeCssUrl(url) {
    return window.TiltyShells && window.TiltyShells.safeCssUrl
      ? window.TiltyShells.safeCssUrl(url)
      : "none";
  }

  async function api(url, method = "GET", body = null) {
    const opts = { method, headers: {} };
    if (body !== null) {
      opts.headers["Content-Type"] = "application/json";
      opts.body = JSON.stringify(body);
    }
    const res = await fetch(url, opts);
    const data = camelizeKeys(await res.json());
    if (!res.ok) {
      throw new Error(data.error || "Erro na requisição");
    }
    return data;
  }

  function toast(msg, kind) {
    const container = el("toast-container");
    const node = document.createElement("div");
    node.className = "toast" + (kind ? (" " + kind) : "");
    node.textContent = msg;
    container.appendChild(node);
    setTimeout(() => {
      node.style.opacity = "0";
      setTimeout(() => node.remove(), 250);
    }, 3800);
  }

  function formatBytes(bytes) {
    if (!bytes || bytes <= 0) return "0 B";
    const units = ["B", "KB", "MB", "GB", "TB"];
    let v = bytes;
    let i = 0;
    while (v >= 1024 && i < units.length - 1) {
      v /= 1024;
      i++;
    }
    return v.toFixed(v >= 100 ? 0 : 2) + " " + units[i];
  }

  function getInitials(title) {
    const words = (title || "JV").trim().split(/\s+/);
    if (words.length === 1) return words[0].slice(0, 2).toUpperCase();
    return (words[0][0] + words[1][0]).toUpperCase();
  }

  function applyTheme(theme) {
    document.documentElement.setAttribute("data-theme", theme === "light" ? "light" : "dark");
  }

  function normTitleKey(t) {
    return (t || "").toLowerCase().replace(/[^a-z0-9]/g, "");
  }

  function getDownloadedGamesList() {
    const completedIds = new Set(
      (state.downloads || [])
        .filter((d) => d.status === "complete")
        .map((d) => d.gameId)
    );
    const out = [];
    const seen = new Set();

    (state.downloadedGames || []).forEach((g) => {
      const k = (g.categoryId || "") + ":" + normTitleKey(g.title);
      if (!seen.has(k)) {
        seen.add(k);
        out.push(g);
      }
    });

    (state.games || []).forEach((g) => {
      if (g.isDownloaded || completedIds.has(g.id)) {
        const k = (g.categoryId || "") + ":" + normTitleKey(g.title);
        if (!seen.has(k)) {
          seen.add(k);
          out.push(g);
        }
      }
    });

    return out;
  }

  function renderSidebar() {
    el("count-all").textContent = state.games.length;
    const dlCountEl = el("count-downloaded");
    if (dlCountEl) dlCountEl.textContent = getDownloadedGamesList().length;
    el("count-pc").textContent = state.pcGames.length;
    const launcherIcon = el("nav-launcher-icon");
    if (launcherIcon && window.TiltyShells) {
      launcherIcon.innerHTML = TiltyShells.renderConsoleMiniIcon("pc");
    }
    const activeDlCount = state.downloads.filter((d) => d.status === "active" || d.status === "waiting" || d.status === "extracting").length;
    el("count-downloads").textContent = activeDlCount || state.downloads.length;

    const list = el("category-list");
    list.innerHTML = "";
    state.categories.forEach((cat) => {
      const btn = document.createElement("button");
      const isSelected = !state.detail.open && state.activeView === "library" && state.activeCategory === cat.id;
      btn.className = "nav-item" + (isSelected ? " active" : "");
      const cType = TiltyShells.detectConsoleType(cat.name, "", "");
      const iconHtml = TiltyShells.renderConsoleMiniIcon(cType);
      btn.innerHTML = `
        <span class="nav-icon">${iconHtml}</span>
        <span class="nav-text"></span>
        <span class="nav-badge">${cat.count}</span>
      `;
      btn.querySelector(".nav-text").textContent = cat.name;
      btn.addEventListener("click", () => {
        closeEmbeddedPlayer();
        state.detail.open = false;
        state.activeView = "library";
        state.activeCategory = cat.id;
        renderAll();
      });
      list.appendChild(btn);
    });

    el("nav-all").classList.toggle("active", !state.detail.open && !state.player.open && state.activeView === "library" && state.activeCategory === "all");
    if (el("nav-downloaded")) {
      el("nav-downloaded").classList.toggle("active", !state.detail.open && !state.player.open && state.activeView === "downloaded");
    }
    el("nav-launcher").classList.toggle("active", !state.detail.open && !state.player.open && state.activeView === "launcher");
    el("nav-downloads").classList.toggle("active", !state.detail.open && !state.player.open && state.activeView === "downloads");
    if (el("nav-trophies")) {
      el("nav-trophies").classList.toggle("active", !state.detail.open && !state.player.open && state.activeView === "trophies");
    }
    updateSidebarUserCard();

    const oeTabs = el("oe-tabs");
    if (oeTabs) {
      const currentTab = state.detail.open ? (state.detail.returnView || "library") : state.activeView;
      oeTabs.querySelectorAll(".oe-tab").forEach((tab) => {
        tab.classList.toggle("active", tab.getAttribute("data-oe-tab") === currentTab);
      });
    }

    const pill = el("engine-status-pill");
    const dot = pill.querySelector(".status-dot");
    const txt = el("engine-status-text");
    if (state.settings.downloadMode === "internal" && state.engine.hasAria2) {
      dot.classList.remove("warn");
      txt.textContent = "Motor interno ativo";
    } else if (state.engine.hasQBittorrent) {
      dot.classList.remove("warn");
      txt.textContent = "qBittorrent integrado";
    } else {
      dot.classList.add("warn");
      txt.textContent = "Modo padrão do sistema";
    }

    const diskPill = el("disk-free-pill");
    if (diskPill) {
      if (state.diskFreeFormatted) {
        diskPill.classList.remove("hidden");
        el("disk-free-text").textContent = state.diskFreeFormatted;
      } else {
        diskPill.classList.add("hidden");
      }
    }
  }

  function isRomOrIsoFormat(game) {
    const k = (game.fileKind || "").toLowerCase();
    return k === "rom";
  }

  function getFilteredGames() {
    let list = state.activeView === "downloaded" ? getDownloadedGamesList() : state.games.slice();
    if (state.activeView === "downloaded" && state.activeDownloadedCategory !== "all") {
      list = list.filter((g) => g.categoryId === state.activeDownloadedCategory);
    } else if (state.activeView !== "downloaded" && state.activeCategory !== "all") {
      list = list.filter((g) => g.categoryId === state.activeCategory);
    }
    if (state.activeFormat === "favorites") {
      list = list.filter((g) => g.isFavorite);
    } else if (state.activeFormat === "ROM") {
      list = list.filter(isRomOrIsoFormat);
    } else if (state.activeFormat !== "all") {
      list = list.filter((g) => (g.fileFormat || "").toUpperCase() === state.activeFormat);
    }
    if (state.search.trim()) {
      const q = state.search.trim().toLowerCase();
      list = list.filter(
        (g) =>
          (g.title || "").toLowerCase().includes(q) ||
          (g.category || "").toLowerCase().includes(q) ||
          (g.torrentFileName || "").toLowerCase().includes(q)
      );
    }
    if (state.sort === "name") {
      list.sort((a, b) => {
        const cmp = (a.title || "").localeCompare(b.title || "");
        return state.sortDir === "desc" ? -cmp : cmp;
      });
    } else if (state.sort === "size") {
      list.sort((a, b) => {
        const cmp = (a.totalSizeBytes || 0) - (b.totalSizeBytes || 0);
        return state.sortDir === "asc" ? cmp : -cmp;
      });
    } else if (state.sort === "recent") {
      list.sort((a, b) => {
        const ra = a.releaseDateTicks || a.lastModifiedUtc || 0;
        const rb = b.releaseDateTicks || b.lastModifiedUtc || 0;
        const cmp = ra - rb;
        return state.sortDir === "asc" ? cmp : -cmp;
      });
    }
    return list;
  }

  function renderLibrary() {
    const libraryView = el("library-view");
    const launcherView = el("launcher-view");
    const downloadsView = el("downloads-view");
    const trophiesView = el("trophies-view");
    const detailView = el("detail-view");
    const playerView = el("player-view");

    if (state.player.open) {
      libraryView.classList.add("hidden");
      launcherView.classList.add("hidden");
      downloadsView.classList.add("hidden");
      if (trophiesView) trophiesView.classList.add("hidden");
      detailView.classList.add("hidden");
      if (playerView) playerView.classList.remove("hidden");
      return;
    }
    if (playerView) playerView.classList.add("hidden");

    if (state.detail.open) {
      libraryView.classList.add("hidden");
      launcherView.classList.add("hidden");
      downloadsView.classList.add("hidden");
      if (trophiesView) trophiesView.classList.add("hidden");
      detailView.classList.remove("hidden");
      renderDetailState();
      return;
    }

    detailView.classList.add("hidden");

    if (state.activeView === "trophies") {
      libraryView.classList.add("hidden");
      launcherView.classList.add("hidden");
      downloadsView.classList.add("hidden");
      if (trophiesView) trophiesView.classList.remove("hidden");
      el("view-title").textContent = "Conquistas";
      el("view-subtitle").textContent = state.trophies.data && state.trophies.data.loggedIn
        ? state.trophies.data.username
        : "Conta local";
      loadAndRenderTrophies();
      return;
    }
    if (trophiesView) trophiesView.classList.add("hidden");

    if (state.activeView === "downloads") {
      libraryView.classList.add("hidden");
      launcherView.classList.add("hidden");
      downloadsView.classList.remove("hidden");
      el("view-title").textContent = "Downloads e Componentes";
      el("view-subtitle").textContent = state.downloads.length + " jogo(s) na fila";
      renderComponentsHub();
      renderDownloads();
      return;
    }

    if (state.activeView === "launcher") {
      libraryView.classList.add("hidden");
      downloadsView.classList.add("hidden");
      launcherView.classList.remove("hidden");
      renderLauncher();
      return;
    }

    launcherView.classList.add("hidden");
    downloadsView.classList.add("hidden");
    libraryView.classList.remove("hidden");

    const hasRoot = !!(state.settings.torrentsRootFolder && state.settings.torrentsRootFolder.trim());
    el("onboarding-card").classList.toggle("hidden", hasRoot || state.activeView === "downloaded");

    let title = state.activeView === "downloaded" ? "Jogos Baixados" : "Todos os Jogos";
    if (state.activeView !== "downloaded" && state.activeCategory !== "all") {
      const found = state.categories.find((c) => c.id === state.activeCategory);
      if (found) title = found.name;
    }

    const games = getFilteredGames();
    el("view-title").textContent = title;
    el("view-subtitle").textContent = games.length + (games.length === 1 ? " jogo" : " jogos");

    const emptyCard = el("empty-category-card");
    const grid = el("games-grid");
    const listWrap = el("games-list-wrap");
    const listBody = el("games-list-body");

    // Category filter pills & action bar specifically inside "Jogos Baixados"
    const dlActionsBar = el("downloaded-actions-bar");
    if (dlActionsBar) {
      dlActionsBar.classList.toggle("hidden", state.activeView !== "downloaded");
    }
    const dlCatBar = el("downloaded-category-pills");
    if (dlCatBar) {
      if (state.activeView === "downloaded") {
        const dlPool = getDownloadedGamesList();
        const catMap = {};
        dlPool.forEach((g) => {
          if (!catMap[g.categoryId]) catMap[g.categoryId] = { id: g.categoryId, name: g.category, count: 0 };
          catMap[g.categoryId].count++;
        });
        const dlCats = Object.values(catMap).sort((a, b) => a.name.localeCompare(b.name));
        dlCatBar.classList.toggle("hidden", dlCats.length === 0);
        dlCatBar.innerHTML = "";
        const allBtn = document.createElement("button");
        allBtn.className = "plat-pill" + (state.activeDownloadedCategory === "all" ? " active" : "");
        allBtn.textContent = `Todas as Categorias (${dlPool.length})`;
        allBtn.addEventListener("click", () => {
          state.activeDownloadedCategory = "all";
          state.gridKey = "";
          renderLibrary();
        });
        dlCatBar.appendChild(allBtn);

        dlCats.forEach((c) => {
          const b = document.createElement("button");
          b.className = "plat-pill" + (state.activeDownloadedCategory === c.id ? " active" : "");
          b.textContent = `${c.name} (${c.count})`;
          b.addEventListener("click", () => {
            state.activeDownloadedCategory = c.id;
            state.gridKey = "";
            renderLibrary();
          });
          dlCatBar.appendChild(b);
        });
      } else {
        dlCatBar.classList.add("hidden");
        dlCatBar.innerHTML = "";
      }
    }

    // Format / Favorite Filter Pills
    const filterBar = el("library-filter-pills");
    if (filterBar) {
      const catPool = state.activeView === "downloaded"
        ? getDownloadedGamesList().filter((g) => state.activeDownloadedCategory === "all" || g.categoryId === state.activeDownloadedCategory)
        : (state.activeCategory === "all"
            ? state.games
            : state.games.filter((g) => g.categoryId === state.activeCategory));
      const pillDefs = [
        { key: "all", label: "Todos", count: catPool.length },
        { key: "favorites", label: "★ Favoritos", count: catPool.filter((g) => g.isFavorite).length },
        { key: "TORRENT", label: "TORRENT", count: catPool.filter((g) => (g.fileFormat || "").toUpperCase() === "TORRENT").length },
        { key: "ZIP", label: "ZIP", count: catPool.filter((g) => (g.fileFormat || "").toUpperCase() === "ZIP").length },
        { key: "RAR", label: "RAR", count: catPool.filter((g) => (g.fileFormat || "").toUpperCase() === "RAR").length },
        { key: "7Z", label: "7Z", count: catPool.filter((g) => (g.fileFormat || "").toUpperCase() === "7Z").length },
        { key: "ROM", label: "ROM / ISO", count: catPool.filter(isRomOrIsoFormat).length }
      ];
      filterBar.innerHTML = "";
      pillDefs.forEach((pd) => {
        if (pd.key !== "all" && pd.key !== "favorites" && pd.count === 0) return;
        const b = document.createElement("button");
        b.className = "plat-pill" + (state.activeFormat === pd.key ? " active" : "");
        b.textContent = `${pd.label} (${pd.count})`;
        b.addEventListener("click", () => {
          state.activeFormat = pd.key;
          state.gridKey = "";
          renderLibrary();
        });
        filterBar.appendChild(b);
      });
    }

    if (hasRoot && games.length === 0) {
      emptyCard.classList.remove("hidden");
      grid.classList.add("hidden");
      if (listWrap) listWrap.classList.add("hidden");
      grid.innerHTML = "";
      if (listBody) listBody.innerHTML = "";
      state.gridKey = "";
      return;
    }
    emptyCard.classList.add("hidden");

    const nextKey = `${state.dataVersion}|${state.activeView}|${state.viewMode}|${state.activeCategory}|${state.activeDownloadedCategory}|${state.activeFormat}|${state.sort}|${state.search}|${games.length}`;
    if (state.gridKey === nextKey) return;
    state.gridKey = nextKey;

    if (state.viewMode === "list" && listWrap && listBody) {
      grid.classList.add("hidden");
      listWrap.classList.remove("hidden");
      const frag = document.createDocumentFragment();
      games.forEach((game) => {
        const tr = document.createElement("tr");
        const statusLabel = game.isDownloaded ? "Baixado" : (game.fileKind === "rom" ? "Pronto" : "Disponível");
        const statusCls = (game.isDownloaded || game.fileKind === "rom") ? "status-dot-tag ok" : "status-dot-tag";
        tr.innerHTML = `
          <td class="title-cell">${game.isFavorite ? "★ " : ""}${escapeHtml(game.title)}</td>
          <td>${escapeHtml(game.category)}</td>
          <td>${escapeHtml(game.fileFormat || "TORRENT")}</td>
          <td>${escapeHtml(game.sizeFormatted)}</td>
          <td><span class="${statusCls}">${statusLabel}</span></td>
          <td style="text-align:right;color:var(--text-muted);">›</td>
        `;
        tr.addEventListener("click", () => openDetailView("library", game.id));
        if (state.activeView === "downloaded") {
          tr.addEventListener("contextmenu", (e) => openDownloadedContextMenu(e, game));
        }
        frag.appendChild(tr);
      });
      listBody.innerHTML = "";
      listBody.appendChild(frag);
      return;
    }

    if (listWrap) listWrap.classList.add("hidden");
    grid.classList.remove("hidden");

    const frag = document.createDocumentFragment();
    games.forEach((game) => {
      const card = document.createElement("div");
      card.className = "game-card";
      const consoleType = TiltyShells.detectConsoleType(game.category, game.fileFormat, "");
      const shellHtml = TiltyShells.renderConsoleShell({
        consoleType,
        coverUrl: game.coverUrl,
        title: game.title,
        initials: getInitials(game.title)
      });

      const statusChips = [];
      if (game.isFavorite) statusChips.push(`<span class="mini-status-chip fav">★</span>`);
      if (game.isDownloaded) statusChips.push(`<span class="mini-status-chip done">✓</span>`);

      card.innerHTML = `
        <div class="poster-box">
          ${shellHtml}
          ${statusChips.length ? `<div class="card-status-strip">${statusChips.join("")}</div>` : ""}
          <div class="poster-badges">
            <span class="glass-pill">${escapeHtml(game.category)}</span>
            <span class="glass-pill">${escapeHtml(game.sizeFormatted)}</span>
          </div>
          <div class="poster-hover-bar">Ver detalhes e baixar</div>
        </div>
        <div class="card-meta">
          <div class="card-title">${escapeHtml(game.title)}</div>
          <div class="card-sub-row">
            <span>${escapeHtml(game.fileFormat || "TORRENT")}</span>
            <span>${escapeHtml(game.sizeFormatted)}</span>
          </div>
        </div>
      `;

      card.addEventListener("click", () => openDetailView("library", game.id));
      if (state.activeView === "downloaded") {
        card.addEventListener("contextmenu", (e) => openDownloadedContextMenu(e, game));
      }
      frag.appendChild(card);
    });
    grid.innerHTML = "";
    grid.appendChild(frag);
  }

  function getFilteredPcGames() {
    let list = state.pcGames.slice();
    if (state.activePlatform === "favorites") {
      list = list.filter((g) => g.isFavorite);
    } else if (state.activePlatform !== "all") {
      list = list.filter((g) => (g.platform || "").toLowerCase() === state.activePlatform.toLowerCase());
    }
    if (state.search.trim()) {
      const q = state.search.trim().toLowerCase();
      list = list.filter(
        (g) =>
          (g.name || "").toLowerCase().includes(q) ||
          (g.platform || "").toLowerCase().includes(q) ||
          (g.osLabel || "").toLowerCase().includes(q)
      );
    }
    if (state.sort === "recent") {
      list.sort((a, b) => (b.lastPlayedTicks || 0) - (a.lastPlayedTicks || 0));
    } else {
      list.sort((a, b) => {
        if (!!b.isFavorite !== !!a.isFavorite) return b.isFavorite ? 1 : -1;
        return (a.name || "").localeCompare(b.name || "");
      });
    }
    return list;
  }

  function renderLauncher() {
    const all = state.pcGames;
    const counts = { all: all.length, favorites: all.filter((g) => g.isFavorite).length };
    const knownPlatforms = ["Steam", "Epic", "EA", "Xbox", "GOG", "Ubisoft", "Riot", "Manual"];
    knownPlatforms.forEach((p) => {
      const c = all.filter((g) => (g.platform || "").toLowerCase() === p.toLowerCase()).length;
      if (c > 0) counts[p] = c;
    });

    const pills = el("pc-platform-pills");
    pills.innerHTML = "";
    const entries = [
      { key: "all", label: "Todos" },
      { key: "favorites", label: "★ Favoritos" }
    ];
    knownPlatforms.forEach((p) => {
      if (counts[p] > 0) entries.push({ key: p, label: p });
    });

    entries.forEach((ent) => {
      const btn = document.createElement("button");
      btn.className = "plat-pill" + (state.activePlatform === ent.key ? " active" : "");
      btn.textContent = `${ent.label} (${counts[ent.key] || 0})`;
      btn.addEventListener("click", () => {
        state.activePlatform = ent.key;
        renderLauncher();
      });
      pills.appendChild(btn);
    });

    // Custom folders bar
    const foldersBar = el("pc-folders-bar");
    const customFolders = state.settings.pcGameFolders || [];
    if (customFolders.length > 0) {
      foldersBar.classList.remove("hidden");
      foldersBar.innerHTML = "";
      customFolders.forEach((f) => {
        const chip = document.createElement("span");
        chip.className = "folder-chip";
        chip.innerHTML = `<span>📁 ${escapeHtml(f)}</span><button title="Remover pasta">×</button>`;
        chip.querySelector("button").addEventListener("click", async () => {
          try {
            const data = await api("/api/pc/remove-folder", "POST", { folder: f });
            applyStateData(data);
            toast("Pasta removida!");
          } catch (err) {
            toast(err.message);
          }
        });
        foldersBar.appendChild(chip);
      });
    } else {
      foldersBar.classList.add("hidden");
    }

    const filtered = getFilteredPcGames();
    el("view-title").textContent = "Meus Jogos (PC)";
    el("view-subtitle").textContent = filtered.length + (filtered.length === 1 ? " jogo instalado" : " jogos instalados");

    const empty = el("pc-empty");
    const grid = el("pc-games-grid");
    if (filtered.length === 0) {
      empty.classList.remove("hidden");
      grid.innerHTML = "";
      state.pcGridKey = "";
      return;
    }
    empty.classList.add("hidden");

    const nextPcKey = `${state.dataVersion}|${state.activePlatform}|${state.sort}|${state.search}|${filtered.length}`;
    if (state.pcGridKey === nextPcKey) return;
    state.pcGridKey = nextPcKey;

    const frag = document.createDocumentFragment();
    filtered.forEach((game) => {
      const card = document.createElement("div");
      card.className = "game-card";
      const platClass = "plat-" + (game.platform || "manual").toLowerCase();
      const consoleType = TiltyShells.detectConsoleType("PC", "EXE", game.platform);
      const shellHtml = TiltyShells.renderConsoleShell({
        consoleType,
        coverUrl: game.coverUrl,
        title: game.name,
        initials: getInitials(game.name)
      });

      card.innerHTML = `
        <div class="poster-box">
          ${shellHtml}
          <div class="poster-badges">
            <span class="glass-pill ${platClass}">${escapeHtml(game.platform)}</span>
            <span class="glass-pill">${game.isFavorite ? "★ " : ""}${escapeHtml(game.osLabel || "Windows")}</span>
          </div>
          <div class="poster-hover-bar">▶ Jogar ou editar</div>
        </div>
        <div class="card-meta">
          <div class="card-title">${escapeHtml(game.name)}</div>
          <div class="card-sub-row">
            <span>${escapeHtml(game.platform)}</span>
            <span>${escapeHtml(game.osLabel || "Windows")}</span>
          </div>
        </div>
      `;

      card.addEventListener("click", () => openDetailView("pc", game.id));
      frag.appendChild(card);
    });
    grid.innerHTML = "";
    grid.appendChild(frag);
  }

  function openPcModal(gameId) {
    const game = state.pcGames.find((g) => g.id === gameId);
    if (!game) return;
    if (!el("pc-modal")) {
      openDetailView("pc", gameId);
      return;
    }
    state.selectedPcGameId = gameId;

    if (el("pc-sheet-title")) el("pc-sheet-title").textContent = game.name;
    if (el("pc-sheet-platform")) el("pc-sheet-platform").textContent = game.platform || "Manual";
    if (el("pc-sheet-os")) el("pc-sheet-os").textContent = game.osLabel || "Windows";
    if (el("pc-sheet-fav-badge")) el("pc-sheet-fav-badge").classList.toggle("hidden", !game.isFavorite);
    if (el("btn-pc-fav")) el("btn-pc-fav").textContent = game.isFavorite ? "★ Favorito" : "☆ Favoritar";
    if (el("pc-sheet-paths")) el("pc-sheet-paths").textContent = game.exePath || game.launchCommand || game.installDir || "";

    const frame = el("pc-poster-frame");
    const heroBg = el("pc-hero-bg");
    const safeCover = sanitizeUrl(game.coverUrl, true);
    if (frame && heroBg) {
      if (safeCover) {
        frame.innerHTML = `<img src="${escapeHtml(safeCover)}" alt="${escapeHtml(game.name)}" />`;
        heroBg.style.backgroundImage = safeCssUrl(safeCover);
      } else {
        frame.innerHTML = `<div class="poster-placeholder"><div class="poster-monogram">${escapeHtml(getInitials(game.name))}</div><span>Sem capa</span></div>`;
        heroBg.style.backgroundImage = "none";
      }
    }

    if (el("pc-rename-row")) el("pc-rename-row").classList.add("hidden");
    if (el("pc-rename-input")) el("pc-rename-input").value = game.name;
    if (el("pc-cover-picker")) el("pc-cover-picker").classList.add("hidden");
    if (el("pc-cover-search-input")) el("pc-cover-search-input").value = game.name;
    if (el("btn-pc-hide")) el("btn-pc-hide").textContent = game.isManual ? "Remover" : "Ocultar";

    el("pc-modal").classList.remove("hidden");
  }

  function formatEta(seconds) {
    if (seconds === undefined || seconds === null || seconds < 0 || !isFinite(seconds)) return "—";
    if (seconds < 60) return Math.round(seconds) + "s";
    const m = Math.floor(seconds / 60);
    const s = Math.round(seconds % 60);
    if (m < 60) return `${m}m ${s}s`;
    const h = Math.floor(m / 60);
    return `${h}h ${m % 60}m`;
  }

  const expandedDownloads = new Set();

  function renderDownloads() {
    const empty = el("downloads-empty");
    const list = el("downloads-list");
    if (!state.downloads.length) {
      empty.classList.remove("hidden");
      list.innerHTML = "";
      return;
    }
    empty.classList.add("hidden");
    list.innerHTML = "";

    state.downloads.forEach((d) => {
      const row = document.createElement("div");
      row.className = "download-row glass-panel";
      const isExpanded = expandedDownloads.has(d.id);

      const safeCover = sanitizeUrl(d.coverUrl);
      const thumb = safeCover
        ? `<img src="${safeCover}" alt="" />`
        : `<span>${escapeHtml(getInitials(d.title))}</span>`;

      let statusLabel = "Na fila";
      if (d.status === "active") statusLabel = d.engine === "filecopy" ? "Copiando para Meus Jogos" : "Baixando";
      else if (d.status === "extracting") statusLabel = "Extraindo";
      else if (d.status === "paused") statusLabel = "Pausado";
      else if (d.status === "complete") statusLabel = "Concluído";
      else if (d.status === "error") statusLabel = "Erro: " + (d.errorMessage || "Falha");
      else if (d.status === "external") statusLabel = "Enviado para o qBittorrent";

      const isAria = d.engine === "aria2";
      const seeders = d.seeders || 0;
      const leechers = d.leechers || Math.max(0, (d.connections || 0) - seeders);
      const etaTxt = formatEta(d.etaSeconds);

      const statsStrip = isAria
        ? `<div class="dl-stats-grid">
             <span class="dl-stat-chip dl">↓ ${formatBytes(d.downloadSpeed)}/s</span>
             <span class="dl-stat-chip up">↑ ${formatBytes(d.uploadSpeed)}/s</span>
             <span class="dl-stat-chip seed">Semeando: ${seeders}</span>
             <span class="dl-stat-chip">Peers/Baixando: ${leechers}</span>
             <span class="dl-stat-chip">Conexões: ${d.connections || 0}</span>
             <span class="dl-stat-chip">Restante: ${etaTxt}</span>
           </div>`
        : `<div class="dl-stats-grid">
             <span class="dl-stat-chip dl">↓ ${formatBytes(d.downloadSpeed)}/s</span>
             <span class="dl-stat-chip">${escapeHtml(d.saveDir || "")}</span>
           </div>`;

      const speedText = (isAria || d.engine === "filecopy")
        ? `${d.progress.toFixed(1)}% · ${formatBytes(d.completedBytes)} / ${formatBytes(d.totalBytes)}`
        : `Destino: ${escapeHtml(d.saveDir || "")}`;

      const safeId = escapeHtml(d.id);
      let actionButtons = "";
      if (isAria) {
        actionButtons += `<button class="glass-btn small" data-dl-act="details" data-id="${safeId}">${isExpanded ? "Ocultar Peers" : "Ver Peers"}</button>`;
        if (d.status === "active" || d.status === "waiting") {
          actionButtons += `<button class="glass-btn small" data-dl-act="pause" data-id="${safeId}">Pausar</button>`;
        } else if (d.status === "paused") {
          actionButtons += `<button class="apple-primary-btn small" data-dl-act="resume" data-id="${safeId}">Retomar</button>`;
        }
      } else if (d.engine === "filecopy" && (d.status === "active" || d.status === "extracting")) {
        actionButtons += `<button class="glass-btn small" data-dl-act="pause" data-id="${safeId}">Cancelar</button>`;
      }
      actionButtons += `<button class="glass-btn small" data-dl-act="folder" data-id="${safeId}">Abrir Pasta</button>`;
      actionButtons += `<button class="glass-btn small" data-dl-act="remove" data-id="${safeId}">Remover</button>`;

      let peersHtml = "";
      if (isAria && isExpanded) {
        const peers = d.peers || [];
        const rowsHtml = peers.length
          ? peers.map((p) => `
              <tr>
                <td>${escapeHtml(p.ip)}:${p.port || ""}</td>
                <td class="${p.isSeeder ? "peer-role-seed" : "peer-role-leech"}">${p.isSeeder ? "Seeder (enviando)" : "Peer (compartilhando)"}</td>
                <td>↓ ${formatBytes(p.downloadSpeed)}/s</td>
                <td>↑ ${formatBytes(p.uploadSpeed)}/s</td>
              </tr>
            `).join("")
          : `<tr><td colspan="4" style="color:var(--text-muted);padding:6px;">Nenhum peer conectado no momento (buscando via DHT/Tracker)...</td></tr>`;
        peersHtml = `
          <div class="dl-peers-panel">
            <div class="dl-peers-title">Conexões ativas — ${seeders} semeando · ${leechers} baixando/compartilhando · ${d.connections || 0} total</div>
            <table class="dl-peers-table">
              <thead><tr><th>Endereço</th><th>Status</th><th>Download</th><th>Upload</th></tr></thead>
              <tbody>${rowsHtml}</tbody>
            </table>
          </div>
        `;
      }

      row.innerHTML = `
        <div class="dl-thumb">${thumb}</div>
        <div class="dl-info">
          <h4>${escapeHtml(d.title)} <span class="pill-tag">${escapeHtml(d.category)}</span></h4>
          <div class="dl-sub">${escapeHtml(statusLabel)} — ${escapeHtml(speedText)}</div>
          ${statsStrip}
          <div class="liquid-progress"><div class="liquid-progress-fill" style="width:${d.status === "external" ? 100 : Math.max(2, d.progress)}%"></div></div>
        </div>
        <div class="dl-actions">${actionButtons}</div>
        ${peersHtml}
      `;

      row.querySelectorAll("[data-dl-act]").forEach((btn) => {
        btn.addEventListener("click", async () => {
          const act = btn.getAttribute("data-dl-act");
          const id = btn.getAttribute("data-id");
          if (act === "details") {
            if (expandedDownloads.has(id)) expandedDownloads.delete(id);
            else expandedDownloads.add(id);
            renderDownloads();
            return;
          }
          try {
            if (act === "folder") {
              await api("/api/open-folder", "POST", { downloadId: id });
            } else {
              const res = await api("/api/download/" + act, "POST", { id });
              state.downloads = res.downloads || [];
              renderAll();
            }
          } catch (err) {
            toast(err.message);
          }
        });
      });

      list.appendChild(row);
    });
  }

  async function openDetailView(kind, id, forceRefresh = false) {
    if (!state.detail.open) {
      state.detail.returnView = state.activeView;
      state.detail.tab = "overview";
      const cs = el("content-scroll");
      state.detail.savedScrollTop = cs ? cs.scrollTop : 0;
    }
    state.detail.open = true;
    state.detail.kind = kind;
    state.detail.id = id;
    const cacheKey = kind + ":" + id;
    state.detail.metadata = (!forceRefresh && state.metadataCache[cacheKey]) ? state.metadataCache[cacheKey] : null;

    if (kind === "library") state.selectedGameId = id;
    else state.selectedPcGameId = id;

    setDetailTab(state.detail.tab);
    renderAll();
    el("content-scroll").scrollTop = 0;

    if (forceRefresh || !state.detail.metadata) {
      await loadDetailMetadata(kind, id, forceRefresh);
    }
  }

  function closeDetailView() {
    const savedTop = state.detail.savedScrollTop || 0;
    state.detail.open = false;
    state.detail.metadata = null;
    state.activeView = state.detail.returnView || "library";
    renderAll();
    requestAnimationFrame(() => {
      const cs = el("content-scroll");
      if (cs) cs.scrollTop = savedTop;
    });
  }

  function setDetailTab(tab) {
    state.detail.tab = tab;
    el("detail-subtabs").querySelectorAll(".seg-btn").forEach((b) => {
      b.classList.toggle("active", b.getAttribute("data-tab") === tab);
    });
    el("detail-tab-overview").classList.toggle("hidden", tab !== "overview");
    el("detail-tab-files").classList.toggle("hidden", tab !== "files");
    el("detail-tab-media").classList.toggle("hidden", tab !== "media");
  }

  async function loadDetailMetadata(kind, id, forceRefresh) {
    const label = el("detail-refresh-label");
    label.textContent = "Atualizando...";
    if (!state.detail.metadata) {
      el("detail-short-desc").textContent = "Buscando sinopse, logo e papel de parede...";
      el("detail-full-desc").textContent = "Buscando informações do jogo...";
    }

    try {
      const res = await api(
        `/api/metadata?kind=${encodeURIComponent(kind)}&id=${encodeURIComponent(id)}&refresh=${forceRefresh ? "1" : "0"}`
      );
      if (state.detail.id !== id || state.detail.kind !== kind) return;

      if (res.game) {
        const idx = state.games.findIndex((g) => g.id === res.game.id);
        if (idx >= 0) {
          if (state.games[idx].coverUrl !== res.game.coverUrl) state.dataVersion++;
          state.games[idx] = res.game;
        }
        const dIdx = (state.downloadedGames || []).findIndex((g) => g.id === res.game.id);
        if (dIdx >= 0) {
          if (state.downloadedGames[dIdx].coverUrl !== res.game.coverUrl) state.dataVersion++;
          state.downloadedGames[dIdx] = res.game;
        }
      }
      if (res.pcGame) {
        const idx = state.pcGames.findIndex((g) => g.id === res.pcGame.id);
        if (idx >= 0) {
          if (state.pcGames[idx].coverUrl !== res.pcGame.coverUrl) state.dataVersion++;
          state.pcGames[idx] = res.pcGame;
        }
      }

      state.detail.metadata = res.metadata || {};
      state.metadataCache[kind + ":" + id] = state.detail.metadata;
      renderDetailState();
      if (forceRefresh) toast("Informações atualizadas!");
    } catch (err) {
      if (!state.detail.metadata) {
        el("detail-short-desc").textContent = "Não foi possível buscar sinopse online.";
        el("detail-full-desc").textContent = "Sem descrição online no momento. Você pode usar 'Atualizar Informações' ou configurar sua API Key do SteamGridDB.";
      }
    } finally {
      label.textContent = "Atualizar Informações";
    }
  }

  function getCurrentDetailItem() {
    if (state.detail.kind === "pc") {
      return state.pcGames.find((g) => g.id === state.detail.id);
    }
    return getAllLibraryItems().find((g) => g.id === state.detail.id);
  }

  function renderDetailState() {
    const item = getCurrentDetailItem();
    if (!item) return;

    const isPc = state.detail.kind === "pc";
    const meta = state.detail.metadata || {};
    const title = isPc ? item.name : item.title;
    const cat = isPc ? (item.platform || "Manual") : (item.category || "Geral");
    const fmt = isPc ? (item.osLabel || "Windows") : (item.fileFormat || "TORRENT");
    const dl = !isPc ? state.downloads.find((d) => d.gameId === item.id) : null;

    el("view-title").textContent = title;
    el("view-subtitle").textContent = cat + " · " + fmt;

    // Cover & Hero Wallpaper & Logo
    const coverCard = el("detail-cover-card");
    const detailConsoleType = isPc
      ? TiltyShells.detectConsoleType("PC", "EXE", item.platform)
      : TiltyShells.detectConsoleType(item.category, item.fileFormat, "");
    coverCard.innerHTML = TiltyShells.renderConsoleShell({
      consoleType: detailConsoleType,
      coverUrl: item.coverUrl,
      title,
      initials: getInitials(title)
    });

    const heroBg = el("detail-hero-bg");
    if (meta.heroUrl && sanitizeUrl(meta.heroUrl, true)) {
      heroBg.style.backgroundImage = safeCssUrl(meta.heroUrl);
      heroBg.style.filter = "none";
    } else if (item.coverUrl && sanitizeUrl(item.coverUrl, true)) {
      heroBg.style.backgroundImage = safeCssUrl(item.coverUrl);
      heroBg.style.filter = "blur(18px) saturate(135%)";
    } else {
      heroBg.style.backgroundImage = "none";
      heroBg.style.filter = "none";
    }

    const logoImg = el("detail-logo-img");
    const titleEl = el("detail-title");
    const safeLogoUrl = sanitizeUrl(meta.logoUrl);
    if (safeLogoUrl) {
      logoImg.src = safeLogoUrl;
      logoImg.classList.remove("hidden");
      titleEl.style.fontSize = "22px";
      titleEl.style.opacity = "0.88";
    } else {
      logoImg.classList.add("hidden");
      titleEl.style.fontSize = "32px";
      titleEl.style.opacity = "1";
    }
    titleEl.textContent = title;

    el("detail-cat-badge").textContent = cat;
    el("detail-format-badge").textContent = fmt;
    el("detail-os-badge").classList.toggle("hidden", !isPc);
    el("detail-os-badge").textContent = item.osLabel || "Windows";

    const devParts = [];
    if (meta.developer) devParts.push("Por " + meta.developer);
    if (meta.publisher && meta.publisher !== meta.developer) devParts.push(meta.publisher);
    if (meta.releaseDate) devParts.push(meta.releaseDate);
    el("detail-dev-line").textContent = devParts.join(" · ");

    const summaryText = meta.summary || (isPc ? "Jogo instalado no computador, pronto para iniciar." : "Arquivo pronto na sua biblioteca.");
    el("detail-short-desc").textContent = summaryText;
    el("detail-full-desc").textContent = meta.summary || "Nenhuma descrição detalhada foi encontrada ainda. Clique em 'Atualizar Informações' ou verifique sua conexão / API Key do SteamGridDB.";

    // Genres & Features
    const genres = meta.genres || [];
    el("detail-genres-wrap").classList.toggle("hidden", genres.length === 0);
    el("detail-genres-row").innerHTML = genres.map((g) => `<span class="feature-chip">${escapeHtml(g)}</span>`).join("");

    const features = meta.features || [];
    el("detail-features-wrap").classList.toggle("hidden", features.length === 0);
    el("detail-features-row").innerHTML = features.map((f) => `<span class="feature-chip">${escapeHtml(f)}</span>`).join("");

    // In-game screenshots gallery (from Steam Store API)
    const shots = meta.screenshots || [];
    const shotsCard = el("detail-screenshots-card");
    const shotsGrid = el("detail-screenshots-grid");
    if (shots.length > 0) {
      shotsCard.classList.remove("hidden");
      el("detail-screenshots-count").textContent = shots.length + (shots.length === 1 ? " imagem" : " imagens");
      shotsGrid.innerHTML = "";
      shots.forEach((sh, idx) => {
        const thumb = document.createElement("div");
        thumb.className = "shot-thumb";
        thumb.innerHTML = `<img src="${escapeHtml(sh.thumbUrl)}" alt="Captura ${idx + 1}" loading="lazy" decoding="async" />`;
        thumb.addEventListener("click", () => openLightbox(shots, idx));
        shotsGrid.appendChild(thumb);
      });
    } else {
      shotsCard.classList.add("hidden");
      shotsGrid.innerHTML = "";
    }

    // Status & Primary Action
    let statusText = "Não baixado";
    let playableText = isPc ? "Instalado no PC" : (item.fileKind === "torrent" ? "Via Torrent" : "Arquivo Direto");
    const primaryBtnText = el("btn-detail-primary-text");

    if (isPc) {
      statusText = item.isFavorite ? "★ Favorito · Instalado" : "Instalado";
      primaryBtnText.textContent = "JOGAR AGORA";
    } else if (!dl) {
      statusText = "Não baixado";
      if (item.fileKind !== "torrent") {
        primaryBtnText.textContent = "BAIXAR PARA MEUS JOGOS";
      } else {
        primaryBtnText.textContent = (state.settings.downloadMode === "internal" && state.engine.hasAria2)
          ? "BAIXAR / INSTALAR"
          : "BAIXAR NO QBITTORRENT";
      }
    } else if (dl.engine === "aria2" || dl.engine === "filecopy") {
      if (dl.status === "complete") {
        statusText = "Baixado e pronto";
        primaryBtnText.textContent = "BAIXAR NOVAMENTE";
      } else if (dl.status === "extracting") {
        statusText = `Extraindo (${dl.progress.toFixed(0)}%)`;
        primaryBtnText.textContent = "VER DOWNLOADS";
      } else {
        statusText = `Baixando (${dl.progress.toFixed(0)}%)`;
        primaryBtnText.textContent = "VER DOWNLOADS";
      }
    } else {
      statusText = "Enviado ao qBittorrent";
      primaryBtnText.textContent = "ABRIR NO QBITTORRENT";
    }

    el("detail-status-chip").textContent = statusText;
    el("detail-playable-chip").textContent = playableText;

    // Action buttons visibility
    const fmtUpper = (item.fileFormat || "").toUpperCase();
    const canExtract = !isPc && (fmtUpper === "ZIP" || ((fmtUpper === "RAR" || fmtUpper === "7Z") && state.engine.has7Zip));
    const extBtn = el("btn-detail-extract-zip");
    extBtn.classList.toggle("hidden", !canExtract);
    if (canExtract) extBtn.textContent = `Baixar e Extrair (.${fmtUpper})`;

    const emuBtn = el("btn-detail-play-emu");
    const extEmuBtn = el("btn-detail-play-external");
    const isCompletedDl = !!(dl && dl.status === "complete");
    const canPlayEmu = !isPc && (item.fileKind === "rom" || item.isDownloaded || isCompletedDl);
    emuBtn.classList.toggle("hidden", !canPlayEmu);
    if (extEmuBtn) extEmuBtn.classList.toggle("hidden", !canPlayEmu);

    const canRemoveDl = !isPc && (item.isDownloaded || isCompletedDl || state.detail.returnView === "downloaded");
    if (el("btn-detail-dl-remove")) el("btn-detail-dl-remove").classList.toggle("hidden", !canRemoveDl);
    if (el("btn-detail-dl-delete")) el("btn-detail-dl-delete").classList.toggle("hidden", !canRemoveDl);

    const canConvertNsz = !isPc && (fmtUpper === "NSZ" || fmtUpper === "XCZ" || !!item.hasNszInFolder);
    if (el("btn-detail-convert-nsz")) {
      el("btn-detail-convert-nsz").classList.toggle("hidden", !canConvertNsz);
      const cnt = item.nszCount || 0;
      if (fmtUpper === "XCZ") el("btn-detail-convert-nsz").textContent = cnt > 1 ? `Converter ${cnt} XCZ → XCI` : "Converter XCZ → XCI";
      else el("btn-detail-convert-nsz").textContent = cnt > 1 ? `Converter ${cnt} NSZ → NSP` : "Converter NSZ → NSP";
    }

    const diskWarn = el("detail-disk-warn");
    if (diskWarn) {
      if (!isPc && state.diskFreeBytes > 0 && item.totalSizeBytes > state.diskFreeBytes) {
        diskWarn.classList.remove("hidden");
        diskWarn.textContent = `Atenção: este jogo requer ${item.sizeFormatted}, mas o disco de destino tem apenas ${state.diskFreeFormatted} livres.`;
      } else {
        diskWarn.classList.add("hidden");
      }
    }

    const saveDirect = el("btn-detail-save-direct");
    saveDirect.classList.toggle("hidden", isPc);
    if (!isPc) {
      saveDirect.href = "/api/download-file?id=" + encodeURIComponent(item.id);
      saveDirect.setAttribute("download", item.torrentFileName || (title + ".bin"));
    }

    el("btn-detail-fav").classList.remove("hidden");
    el("btn-detail-fav").textContent = item.isFavorite ? "★ Favorito" : "☆ Favoritar";

    // Download progress box
    const dlBox = el("detail-download-box");
    if (dl) {
      dlBox.classList.remove("hidden");
      if (dl.engine === "aria2" || dl.engine === "filecopy") {
        el("detail-dl-status").textContent = dl.status === "complete" ? "Download concluído!" : (dl.status === "extracting" ? "Extraindo .ZIP..." : "Baixando...");
        el("detail-dl-percent").textContent = dl.progress.toFixed(1) + "%";
        el("detail-dl-bar").style.width = dl.progress + "%";
        el("detail-dl-meta").textContent = dl.engine === "aria2"
          ? `${formatBytes(dl.completedBytes)} / ${formatBytes(dl.totalBytes)} · ↓ ${formatBytes(dl.downloadSpeed)}/s · ↑ ${formatBytes(dl.uploadSpeed)}/s · Semeando: ${dl.seeders || 0} · Peers: ${dl.leechers || 0} · ETA: ${formatEta(dl.etaSeconds)}`
          : `${formatBytes(dl.completedBytes)} / ${formatBytes(dl.totalBytes)} · ↓ ${formatBytes(dl.downloadSpeed)}/s · ${dl.saveDir}`;
      } else {
        el("detail-dl-status").textContent = "Enviado para o qBittorrent";
        el("detail-dl-percent").textContent = "Externo";
        el("detail-dl-bar").style.width = "100%";
        el("detail-dl-meta").textContent = "Destino: " + dl.saveDir;
      }
    } else {
      dlBox.classList.add("hidden");
    }

    // Live NSZ conversion progress box
    const nszBox = el("detail-nsz-box");
    const nsz = state.nszJob || {};
    if (nszBox) {
      const showNsz = !isPc && (nsz.running || nsz.finishedOk || !!nsz.error) && (!nsz.gameId || nsz.gameId === item.id);
      nszBox.classList.toggle("hidden", !showNsz);
      if (showNsz) {
        el("detail-nsz-status").textContent = nsz.statusText || "Convertendo...";
        el("detail-nsz-percent").textContent = nsz.finishedOk ? "✓ 100%" : (nsz.error ? "Erro" : (Math.round(nsz.progress || 0) + "%"));
        el("detail-nsz-bar").style.width = (nsz.finishedOk ? 100 : (nsz.progress || 0)) + "%";
        el("detail-nsz-meta").textContent = nsz.error ? nsz.error : (nsz.currentFile ? `Arquivo: ${nsz.currentFile}` : "Aguarde...");
      }
    }

    // 4-Column Stats Strip
    el("stat-status").textContent = statusText;
    el("stat-format-label").textContent = isPc ? "Plataforma" : "Formato";
    el("stat-format").textContent = isPc ? cat : `${cat} · ${fmt}`;
    el("stat-size").textContent = isPc ? (meta.diskSizeFormatted || "Instalado") : (item.sizeFormatted || "—");
    el("stat-system").textContent = meta.releaseDate ? meta.releaseDate : (isPc ? "Windows PC" : cat);

    // 3-Step Guide
    const stepsHtml = isPc
      ? `
        <div class="guide-step active"><div class="guide-step-head"><span class="guide-num">1</span> Pronto no seu PC</div><p>Detectado automaticamente em ${escapeHtml(cat)}.</p></div>
        <div class="guide-step"><div class="guide-step-head"><span class="guide-num">2</span> Clique em Jogar</div><p>Inicia direto pela plataforma ou executável.</p></div>
        <div class="guide-step"><div class="guide-step-head"><span class="guide-num">3</span> Personalize</div><p>Troque capa, fundo ou renomeie quando quiser.</p></div>
      `
      : `
        <div class="guide-step active"><div class="guide-step-head"><span class="guide-num">1</span> Baixar o jogo</div><p>Clique em Instalar/Baixar para iniciar (${escapeHtml(fmt)}).</p></div>
        <div class="guide-step"><div class="guide-step-head"><span class="guide-num">2</span> Pasta organizada</div><p>Salvo automaticamente na subpasta ${escapeHtml(cat)}.</p></div>
        <div class="guide-step"><div class="guide-step-head"><span class="guide-num">3</span> Abrir ou Extrair</div><p>Use Abrir Pasta para jogar ou enviar ao emulador.</p></div>
      `;
    el("detail-guide-steps").innerHTML = stepsHtml;

    // Side Info List
    const sideRows = [
      { k: isPc ? "Plataforma / SO" : "Categoria / Console", v: `${cat} (${isPc ? "Windows" : fmt})` },
      { k: "Tamanho", v: isPc ? (meta.diskSizeFormatted || "Calculado na pasta") : (item.sizeFormatted || "—") },
      { k: "Desenvolvedor", v: meta.developer || "—" },
      { k: "Publicadora", v: meta.publisher || "—" },
      { k: "Fonte dos dados", v: meta.source || "Arquivo local" },
      { k: isPc ? "Executável / Comando" : "Arquivo de origem", v: isPc ? (item.exePath || item.launchCommand) : item.torrentFileName }
    ];
    el("detail-side-info").innerHTML = sideRows
      .map((r) => `<div class="side-info-row"><span>${escapeHtml(r.k)}</span><strong>${escapeHtml(r.v)}</strong></div>`)
      .join("");

    el("detail-pc-manage-card").classList.toggle("hidden", !isPc);
    if (isPc) {
      el("detail-pc-rename-input").value = item.name;
      el("btn-detail-pc-hide").textContent = item.isManual ? "Remover do Launcher" : "Ocultar do Launcher";
    }

    // Files tab
    const filesList = el("detail-files-list");
    if (isPc) {
      el("detail-files-heading").textContent = "Caminhos instalados no PC";
      el("detail-files-count").textContent = "Windows";
      filesList.innerHTML = `
        <div class="file-row"><span>Executável: ${escapeHtml(item.exePath || "—")}</span><span>EXE</span></div>
        <div class="file-row"><span>Pasta de instalação: ${escapeHtml(item.installDir || "—")}</span><span>Pasta</span></div>
        <div class="file-row"><span>Comando: ${escapeHtml(item.launchCommand || "—")}</span><span>Launch</span></div>
      `;
    } else {
      const files = item.files || [];
      const totalFiles = item.totalFilesCount || files.length;
      el("detail-files-heading").textContent = "Arquivos incluídos";
      el("detail-files-count").textContent = totalFiles + (totalFiles === 1 ? " arquivo" : " arquivos");
      filesList.innerHTML = "";
      files.forEach((f) => {
        const div = document.createElement("div");
        div.className = "file-row";
        div.innerHTML = `<span title="${escapeHtml(f.path)}">${escapeHtml(f.path)}</span><span>${formatBytes(f.sizeBytes)}</span>`;
        filesList.appendChild(div);
      });
      if (totalFiles > files.length) {
        const more = document.createElement("div");
        more.className = "file-row";
        more.textContent = `... e mais ${totalFiles - files.length} arquivos`;
        filesList.appendChild(more);
      }
    }

    // Media search defaults
    const cleanQ = isPc ? item.name : (item.cleanQuery || item.title);
    if (!el("detail-cover-query").dataset.boundId || el("detail-cover-query").dataset.boundId !== item.id) {
      el("detail-cover-query").value = cleanQ;
      el("detail-hero-query").value = cleanQ;
      el("detail-cover-query").dataset.boundId = item.id;
      el("detail-cover-results").innerHTML = "";
      el("detail-hero-results").innerHTML = "";
    }
  }

  function openSettingsModal() {
    el("set-torrents-folder").value = state.settings.torrentsRootFolder || "";
    el("set-downloads-folder").value = state.settings.downloadsFolder || "";
    el("set-api-key").value = state.settings.steamGridDbApiKey || "";
    const mode = state.settings.downloadMode || "internal";
    el("mode-internal").checked = mode === "internal";
    el("mode-qbit").checked = mode !== "internal";

    el("internal-engine-badge").textContent = state.engine.hasAria2
      ? "aria2c.exe pronto — baixa direto dentro do app"
      : "aria2c.exe não encontrado na pasta do app (usará qBittorrent se precisar)";
    el("qbit-engine-badge").textContent = state.engine.hasQBittorrent
      ? "qBittorrent detectado no computador"
      : "Usará o leitor padrão de .torrent do Windows";

    const szHint = el("set-7zip-status");
    if (szHint) {
      szHint.textContent = state.engine.has7Zip
        ? "7-Zip detectado: extração automática de .RAR e .7Z habilitada."
        : "7-Zip não encontrado (use 2_Instalar_Extras.bat para habilitar extração automática de .RAR e .7Z).";
    }

    renderSettingsEmulators();
    el("settings-modal").classList.remove("hidden");
  }

  function renderSettingsEmulators() {
    const listEl = el("settings-emu-list");
    if (!listEl) return;
    listEl.innerHTML = "";
    (state.emulators || []).forEach((emu) => {
      const row = document.createElement("div");
      row.className = "emu-row";
      const pathText = emu.isConfigured
        ? (emu.autoDetected ? `Auto: ${emu.exePath}` : emu.exePath)
        : "Não encontrado";
      const cores = emu.availableCores || [];
      const coreSelectHtml = cores.length > 0
        ? `<select class="emu-core-select" data-core="${escapeHtml(emu.consoleKey)}" title="Núcleo/motor do RetroArch (pré-selecionado automaticamente)">
            ${cores.map((c) => `<option value="${escapeHtml(c)}" ${c === emu.selectedCore ? "selected" : ""}>${escapeHtml(c.replace("_libretro.dll", ""))}</option>`).join("")}
           </select>`
        : "";

      row.innerHTML = `
        <span class="emu-name" title="${escapeHtml(emu.displayName)}">${escapeHtml(emu.displayName)}</span>
        <span class="emu-path ${emu.isConfigured ? "ok" : ""}" title="${escapeHtml(pathText)}">${escapeHtml(pathText)}</span>
        <div class="emu-actions">
          ${coreSelectHtml}
          <button class="glass-btn small" data-pick="${escapeHtml(emu.consoleKey)}" type="button">Escolher</button>
          ${emu.isConfigured && !emu.autoDetected ? `<button class="glass-btn small" data-clear="${escapeHtml(emu.consoleKey)}" type="button" title="Voltar para auto-detecção">×</button>` : ""}
        </div>
      `;
      const coreSel = row.querySelector("[data-core]");
      if (coreSel) {
        coreSel.addEventListener("change", async (e) => {
          try {
            const data = await api("/api/emulators/core", "POST", {
              consoleKey: emu.consoleKey,
              coreDll: e.target.value
            });
            applyStateData(data);
            toast(`Núcleo de ${emu.displayName} alterado para ${e.target.value.replace("_libretro.dll", "")}!`);
          } catch (err) {
            toast(err.message);
          }
        });
      }
      row.querySelector("[data-pick]").addEventListener("click", async () => {
        try {
          const data = await api("/api/emulators/pick", "POST", { consoleKey: emu.consoleKey });
          if (!data.cancelled) {
            applyStateData(data);
            renderSettingsEmulators();
            toast(`Emulador configurado para ${emu.displayName}!`);
          }
        } catch (err) {
          toast(err.message);
        }
      });
      const clearBtn = row.querySelector("[data-clear]");
      if (clearBtn) {
        clearBtn.addEventListener("click", async () => {
          try {
            const data = await api("/api/emulators/clear", "POST", { consoleKey: emu.consoleKey });
            applyStateData(data);
            renderSettingsEmulators();
          } catch (err) {
            toast(err.message);
          }
        });
      }
      listEl.appendChild(row);
    });
  }

  function renderAll() {
    applyTheme(state.settings.theme);
    renderSidebar();
    renderLibrary();

    const fetchLbl = el("fetch-covers-label");
    if (state.fetchingCovers) {
      fetchLbl.textContent = `Capas (${state.fetchDone}/${state.fetchTotal})`;
    } else {
      fetchLbl.textContent = "Buscar Capas";
    }
  }

  function applyStateData(data) {
    state.settings = data.settings || {};
    state.categories = data.categories || [];
    state.games = data.games || [];
    state.downloadedGames = data.downloadedGames || [];
    state.pcGames = data.pcGames || [];
    state.downloads = data.downloads || [];
    state.engine = data.engine || {};
    state.emulators = data.emulators || [];
    state.components = data.components || [];
    state.retroArchCores = data.retroArchCores || state.retroArchCores || [];
    state.supportInfo = data.supportInfo || [];
    state.diskFreeBytes = data.diskFreeBytes || 0;
    state.diskFreeFormatted = data.diskFreeFormatted || "";
    state.libraryVersion = data.libraryVersion || 0;
    state.initialScanDone = data.initialScanDone !== false;
    state.fetchingCovers = !!data.fetchingCovers;
    state.fetchDone = data.fetchDone || 0;
    state.fetchTotal = data.fetchTotal || 0;
    state.nszJob = data.nszJob || {};
    state.dataVersion++;
    renderAll();

    if (state.nszJob && !state.nszJob.running) {
      const key = `${state.nszJob.finishedOk}|${state.nszJob.done}|${state.nszJob.error}|${state.nszJob.currentFile}`;
      if (key !== state.lastNszFinishedKey && (state.nszJob.finishedOk || state.nszJob.error)) {
        state.lastNszFinishedKey = key;
        if (state.nszJob.finishedOk) {
          toast("✓ " + (state.nszJob.statusText || "Conversão NSZ → NSP concluída!"), "ok");
        } else if (state.nszJob.error) {
          toast("Erro na conversão: " + state.nszJob.error, "err");
        }
      }
    }
  }

  async function refreshState() {
    const data = await api("/api/state");
    applyStateData(data);
  }

  function escapeHtmlLegacyUnused(str) { return escapeHtml(str); }

  // Event bindings
  el("nav-all").addEventListener("click", () => {
    closeEmbeddedPlayer();
    state.detail.open = false;
    state.activeView = "library";
    state.activeCategory = "all";
    renderAll();
  });

  if (el("nav-downloaded")) {
    el("nav-downloaded").addEventListener("click", () => {
      closeEmbeddedPlayer();
      state.detail.open = false;
      state.activeView = "downloaded";
      state.activeFormat = "all";
      state.gridKey = "";
      renderAll();
    });
  }

  el("nav-launcher").addEventListener("click", () => {
    closeEmbeddedPlayer();
    state.detail.open = false;
    state.activeView = "launcher";
    renderAll();
  });

  el("nav-downloads").addEventListener("click", () => {
    closeEmbeddedPlayer();
    state.detail.open = false;
    state.activeView = "downloads";
    renderAll();
  });

  if (el("nav-trophies")) {
    el("nav-trophies").addEventListener("click", () => {
      closeEmbeddedPlayer();
      state.detail.open = false;
      state.activeView = "trophies";
      renderAll();
    });
  }
  if (el("sidebar-user-card")) {
    el("sidebar-user-card").addEventListener("click", () => {
      closeEmbeddedPlayer();
      state.detail.open = false;
      state.activeView = "trophies";
      renderAll();
    });
  }

  const oeTabsEl = el("oe-tabs");
  if (oeTabsEl) {
    oeTabsEl.querySelectorAll(".oe-tab").forEach((tab) => {
      tab.addEventListener("click", () => {
        const target = tab.getAttribute("data-oe-tab");
        state.detail.open = false;
        state.activeView = target;
        if (target === "library" && !state.activeCategory) {
          state.activeCategory = "all";
        }
        renderAll();
      });
    });
  }

  const cardSizeSlider = el("oe-card-size");
  if (cardSizeSlider) {
    try {
      const savedSize = localStorage.getItem("tilty_card_min");
      if (savedSize) {
        cardSizeSlider.value = savedSize;
        document.documentElement.style.setProperty("--card-min", savedSize + "px");
      }
    } catch {}
    let sizeRaf = null;
    cardSizeSlider.addEventListener("input", (e) => {
      const val = e.target.value;
      if (sizeRaf) cancelAnimationFrame(sizeRaf);
      sizeRaf = requestAnimationFrame(() => {
        document.documentElement.style.setProperty("--card-min", val + "px");
      });
      try { localStorage.setItem("tilty_card_min", val); } catch {}
    });
  }

  let searchTimer = null;
  el("search-input").addEventListener("input", (e) => {
    const val = e.target.value;
    if (searchTimer) clearTimeout(searchTimer);
    searchTimer = setTimeout(() => {
      state.search = val;
      if (state.detail.open) state.detail.open = false;
      renderLibrary();
    }, 80);
  });

  document.addEventListener("keydown", (e) => {
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "k") {
      e.preventDefault();
      el("search-input").focus();
    }
    if (e.key === "Escape") {
      if (!el("screenshot-lightbox").classList.contains("hidden")) {
        el("screenshot-lightbox").classList.add("hidden");
        return;
      }
      el("settings-modal").classList.add("hidden");
      if (state.detail.open) closeDetailView();
    }
    if (!el("screenshot-lightbox").classList.contains("hidden")) {
      if (e.key === "ArrowLeft") stepLightbox(-1);
      if (e.key === "ArrowRight") stepLightbox(1);
    }
  });

  const viewModeToggle = el("view-mode-toggle");
  if (viewModeToggle) {
    viewModeToggle.querySelectorAll(".seg-btn").forEach((btn) => {
      btn.addEventListener("click", () => {
        viewModeToggle.querySelectorAll(".seg-btn").forEach((b) => b.classList.remove("active"));
        btn.classList.add("active");
        state.viewMode = btn.getAttribute("data-mode") || "grid";
        state.gridKey = "";
        renderLibrary();
      });
    });
  }

  function updateSortLabels() {
    el("sort-control").querySelectorAll(".seg-btn").forEach((b) => {
      const s = b.getAttribute("data-sort");
      const active = s === state.sort;
      if (s === "name") b.textContent = active && state.sortDir === "desc" ? "Z–A" : "A–Z";
      else if (s === "size") b.textContent = active ? (state.sortDir === "asc" ? "Menor ↑" : "Maior ↓") : "Tamanho";
      else if (s === "recent") b.textContent = active ? (state.sortDir === "asc" ? "Antigo ↑" : "Recente ↓") : "Recentes";
    });
  }

  el("sort-control").querySelectorAll(".seg-btn").forEach((btn) => {
    btn.addEventListener("click", () => {
      const nextSort = btn.getAttribute("data-sort");
      if (state.sort === nextSort) {
        state.sortDir = state.sortDir === "asc" ? "desc" : "asc";
      } else {
        state.sort = nextSort;
        state.sortDir = nextSort === "name" ? "asc" : "desc";
      }
      el("sort-control").querySelectorAll(".seg-btn").forEach((b) => b.classList.remove("active"));
      btn.classList.add("active");
      updateSortLabels();
      state.gridKey = "";
      renderLibrary();
    });
  });

  el("btn-rescan").addEventListener("click", async () => {
    try {
      const endpoint = state.activeView === "launcher" ? "/api/pc/scan" : "/api/scan";
      const data = await api(endpoint, "POST", {});
      applyStateData(data);
      toast(state.activeView === "launcher" ? "Jogos do PC atualizados!" : "Biblioteca atualizada!");
    } catch (err) {
      toast(err.message);
    }
  });

  el("btn-theme").addEventListener("click", async () => {
    const next = state.settings.theme === "light" ? "dark" : "light";
    state.settings.theme = next;
    applyTheme(next);
    try {
      await api("/api/settings", "POST", { theme: next });
    } catch {}
  });

  el("btn-fetch-covers").addEventListener("click", async () => {
    try {
      const endpoint = state.activeView === "launcher" ? "/api/pc/fetch-missing-covers" : "/api/cover/fetch-missing";
      const res = await api(endpoint, "POST", {});
      if (res.started) {
        toast(`Buscando capas para ${res.total} jogos...`);
        await refreshState();
      } else if (res.alreadyRunning) {
        toast("Busca de capas já está em andamento...");
      } else {
        toast("Todos os jogos já possuem capa!");
      }
    } catch (err) {
      toast(err.message);
      openSettingsModal();
    }
  });

  el("btn-open-settings").addEventListener("click", openSettingsModal);
  el("btn-onboard-settings").addEventListener("click", openSettingsModal);
  el("btn-close-settings").addEventListener("click", () => el("settings-modal").classList.add("hidden"));
  el("btn-cancel-settings").addEventListener("click", () => el("settings-modal").classList.add("hidden"));

  async function openSteamGridDbApiPage(e) {
    if (e) e.preventDefault();
    const url = "https://www.steamgriddb.com/profile/preferences/api";
    try {
      await api("/api/open-url", "POST", { url });
      toast("Abrindo SteamGridDB no navegador...");
    } catch {
      window.open(url, "_blank");
    }
  }
  el("btn-open-sgdb-site").addEventListener("click", openSteamGridDbApiPage);
  el("link-steamgriddb-api").addEventListener("click", openSteamGridDbApiPage);

  el("btn-onboard-folder").addEventListener("click", pickAndApplyLibraryFolder);
  el("btn-sidebar-add-folder").addEventListener("click", pickAndApplyLibraryFolder);

  async function pickAndApplyLibraryFolder() {
    try {
      const pick = await api("/api/pick-folder", "POST", { title: "Selecione a pasta raiz com seus jogos e torrents" });
      if (!pick.cancelled && pick.path) {
        const data = await api("/api/settings", "POST", { torrentsRootFolder: pick.path });
        applyStateData(data);
        toast("Pasta adicionada! " + state.games.length + " jogos encontrados.");
      }
    } catch (err) {
      toast("Erro ao abrir seletor: " + err.message);
    }
  }

  el("btn-onboard-apply-path").addEventListener("click", async () => {
    const manualPath = el("onboard-manual-path").value.trim();
    if (!manualPath) {
      toast("Digite ou cole o caminho da pasta.");
      return;
    }
    try {
      const data = await api("/api/settings", "POST", { torrentsRootFolder: manualPath });
      state.settings = data.settings;
      state.categories = data.categories;
      state.games = data.games;
      renderAll();
      toast("Pasta aplicada! " + state.games.length + " jogos encontrados.");
    } catch (err) {
      toast(err.message);
    }
  });

  el("btn-empty-open-folder").addEventListener("click", async () => {
    try {
      await api("/api/open-folder", "POST", { path: state.settings.torrentsRootFolder });
    } catch (err) {
      toast(err.message);
    }
  });

  el("btn-pick-torrents-folder").addEventListener("click", async () => {
    try {
      const res = await api("/api/pick-folder", "POST", {
        title: "Pasta raiz dos seus jogos e torrents",
        initialPath: el("set-torrents-folder").value
      });
      if (!res.cancelled && res.path) el("set-torrents-folder").value = res.path;
    } catch (err) {
      toast("Erro ao abrir seletor: " + err.message);
    }
  });

  el("btn-pick-downloads-folder").addEventListener("click", async () => {
    try {
      const res = await api("/api/pick-folder", "POST", {
        title: "Pasta para salvar os jogos baixados",
        initialPath: el("set-downloads-folder").value
      });
      if (!res.cancelled && res.path) el("set-downloads-folder").value = res.path;
    } catch (err) {
      toast("Erro ao abrir seletor: " + err.message);
    }
  });

  el("btn-save-settings").addEventListener("click", async () => {
    try {
      const payload = {
        torrentsRootFolder: el("set-torrents-folder").value.trim(),
        downloadsFolder: el("set-downloads-folder").value.trim(),
        steamGridDbApiKey: el("set-api-key").value.trim(),
        downloadMode: el("mode-internal").checked ? "internal" : "qbittorrent"
      };
      const data = await api("/api/settings", "POST", payload);
      state.settings = data.settings;
      state.categories = data.categories;
      state.games = data.games;
      state.engine = data.engine;
      el("settings-modal").classList.add("hidden");
      renderAll();
      toast("Configurações salvas!");
    } catch (err) {
      toast(err.message);
    }
  });

  // Also close detail view & player when clicking a sidebar category
  const origCatList = el("category-list");
  origCatList.addEventListener("click", () => {
    closeEmbeddedPlayer();
    state.detail.open = false;
  }, true);

  // Full-Page Detail View Actions
  el("btn-detail-back").addEventListener("click", closeDetailView);

  el("btn-detail-refresh").addEventListener("click", async () => {
    if (!state.detail.open) return;
    await openDetailView(state.detail.kind, state.detail.id, true);
  });

  el("detail-subtabs").querySelectorAll(".seg-btn").forEach((btn) => {
    btn.addEventListener("click", () => {
      setDetailTab(btn.getAttribute("data-tab"));
    });
  });

  el("btn-detail-customize-jump").addEventListener("click", () => {
    setDetailTab("media");
    el("detail-tab-media").scrollIntoView({ behavior: "smooth", block: "start" });
  });

  el("btn-detail-primary").addEventListener("click", async () => {
    if (state.detail.kind === "pc") {
      try {
        const res = await api("/api/pc/launch", "POST", { id: state.detail.id });
        if (res.pcGame) {
          const idx = state.pcGames.findIndex((g) => g.id === state.detail.id);
          if (idx >= 0) state.pcGames[idx] = res.pcGame;
          renderAll();
        }
        toast("Abrindo jogo...");
      } catch (err) {
        toast(err.message);
      }
      return;
    }
    await startGameDownload(false);
  });

  el("btn-detail-extract-zip").addEventListener("click", async () => {
    await startGameDownload(true);
  });

  async function startGameDownload(extractZip) {
    const game = state.games.find((g) => g.id === state.detail.id);
    if (!game) return;

    const existing = state.downloads.find((d) =>
      d.gameId === game.id &&
      (d.engine === "aria2" || d.engine === "filecopy") &&
      (d.status === "active" || d.status === "waiting" || d.status === "extracting" || d.status === "paused")
    );
    if (existing) {
      state.detail.open = false;
      state.activeView = "downloads";
      renderAll();
      return;
    }

    try {
      const res = await api("/api/download/start", "POST", { gameId: game.id, extractZip: !!extractZip });
      const dl = res.download;
      const idx = state.downloads.findIndex((d) => d.id === dl.id);
      if (idx >= 0) state.downloads[idx] = dl;
      else state.downloads.unshift(dl);
      renderAll();
      if (dl.engine === "filecopy") {
        toast(extractZip ? "Baixando e extraindo .ZIP para sua pasta!" : "Copiando arquivo para sua pasta de jogos!");
      } else {
        toast(dl.engine === "aria2" ? "Download iniciado dentro do app!" : "Torrent enviado para o qBittorrent!");
      }
    } catch (err) {
      toast(err.message);
    }
  }

  el("btn-detail-fav").addEventListener("click", async () => {
    try {
      if (state.detail.kind === "pc") {
        const res = await api("/api/pc/favorite", "POST", { id: state.detail.id });
        if (res.pcGame) {
          const idx = state.pcGames.findIndex((g) => g.id === state.detail.id);
          if (idx >= 0) state.pcGames[idx] = res.pcGame;
          state.dataVersion++;
          renderAll();
        }
      } else {
        const res = await api("/api/library/favorite", "POST", { id: state.detail.id });
        if (res.game) {
          const idx = state.games.findIndex((g) => g.id === state.detail.id);
          if (idx >= 0) state.games[idx] = res.game;
          state.dataVersion++;
          renderAll();
        }
      }
    } catch (err) {
      toast(err.message);
    }
  });

  function detectEmbeddedCore(game) {
    if (!game) return "";
    const raw = (game.category || "").toLowerCase();
    const fmt = (game.fileFormat || "").toLowerCase();
    if (raw.includes("snes") || raw.includes("super nintendo") || raw.includes("famicom") || fmt === "sfc" || fmt === "smc") return "snes";
    if (raw.includes("nintendinho") || raw === "nes" || fmt === "nes") return "nes";
    if (raw.includes("gba") || raw.includes("game boy advance") || raw.includes("gameboy advance") || fmt === "gba") return "gba";
    if (raw.includes("gbc") || raw.includes("game boy") || raw.includes("gameboy") || fmt === "gb" || fmt === "gbc") return "gb";
    if (raw.includes("n64") || raw.includes("nintendo 64") || fmt === "z64" || fmt === "v64") return "n64";
    if (raw.includes("nds") || raw.includes("nintendo ds") || fmt === "nds") return "nds";
    if (raw.includes("mega drive") || raw.includes("genesis") || raw.includes("sega") || fmt === "gen" || fmt === "md") return "segaMD";
    if (raw.includes("ps1") || raw.includes("psx") || raw.includes("playstation 1") || raw === "playstation") return "psx";
    // PSP (>500MB ISOs) exceeds browser WebAssembly limits & triggers "Erro para proprietário do site",
    // so PSP, PS2, PS3, Xbox 360, Switch, Wii run natively in PPSSPP/RetroArch/PCSX2/RPCS3/Xenia.
    return "";
  }

  function openEmbeddedPlayer(game) {
    const core = detectEmbeddedCore(game);
    if (!core) {
      launchExternalEmulator(game.id);
      return;
    }
    state.player.open = true;
    state.player.gameId = game.id;
    state.detail.open = false;
    el("player-title").textContent = game.title;
    el("player-console").textContent = (game.category || core.toUpperCase()) + " · Carregando...";
    el("view-title").textContent = game.title;
    el("view-subtitle").textContent = "Jogando na mesma janela · " + (game.category || "");

    const iframe = el("player-iframe");
    if (iframe) {
      let loaded = false;
      const loadTimer = setTimeout(() => {
        if (!loaded && state.player.open && state.player.gameId === game.id) {
          el("player-console").textContent = (game.category || core.toUpperCase()) + " · Demorando? Use Abrir Externo";
          toast("Player embutido demorando para iniciar. Você pode usar 'Abrir no Emulador Externo'.", "err");
        }
      }, 12000);
      iframe.onload = () => {
        loaded = true;
        clearTimeout(loadTimer);
        if (el("player-console")) el("player-console").textContent = game.category || core.toUpperCase();
      };
      iframe.onerror = () => {
        loaded = true;
        clearTimeout(loadTimer);
        toast("Falha ao carregar player embutido. Abrindo no emulador externo...", "err");
        launchExternalEmulator(game.id);
      };
      iframe.src = `/player?id=${encodeURIComponent(game.id)}&core=${encodeURIComponent(core)}`;
    }
    renderAll();
  }

  function closeEmbeddedPlayer() {
    if (!state.player.open) return;
    state.player.open = false;
    const iframe = el("player-iframe");
    if (iframe) iframe.src = "about:blank";
  }

  async function launchExternalEmulator(gameId) {
    try {
      const res = await api("/api/game/play", "POST", { id: gameId });
      if (res.ok) toast("Iniciando jogo no emulador externo...");
    } catch (err) {
      toast(err.message);
    }
  }

  function getAllLibraryItems() {
    return (state.games || []).concat(state.downloadedGames || []);
  }

  el("btn-detail-play-emu").addEventListener("click", () => {
    const game = getAllLibraryItems().find((g) => g.id === state.detail.id);
    if (!game) return;
    openEmbeddedPlayer(game);
  });

  if (el("btn-dl-scan-pc")) {
    el("btn-dl-scan-pc").addEventListener("click", async () => {
      try {
        toast("Escaneando pastas de jogos no computador...");
        const data = await api("/api/downloaded/scan-pc", "POST", {});
        applyStateData(data);
        toast("Varredura concluída! " + getDownloadedGamesList().length + " jogo(s) em Jogos Baixados.");
      } catch (err) {
        toast(err.message);
      }
    });
  }

  if (el("btn-dl-scan-folder")) {
    el("btn-dl-scan-folder").addEventListener("click", async () => {
      try {
        const data = await api("/api/downloaded/scan-folder", "POST", {});
        applyStateData(data);
        toast("Pasta escaneada! " + getDownloadedGamesList().length + " jogo(s) em Jogos Baixados.");
      } catch (err) {
        toast(err.message);
      }
    });
  }

  if (el("btn-dl-add-manual")) {
    el("btn-dl-add-manual").addEventListener("click", async () => {
      try {
        const data = await api("/api/downloaded/add-manual", "POST", {});
        if (!data.cancelled) {
          applyStateData(data);
          toast("Jogo adicionado em Jogos Baixados!");
        }
      } catch (err) {
        toast(err.message);
      }
    });
  }

  let _pendingDeleteItem = null;
  let _ctxMenuGame = null;

  function hideDownloadedContextMenu() {
    const menu = el("dl-context-menu");
    if (menu) menu.classList.add("hidden");
  }

  function openDownloadedContextMenu(e, game) {
    e.preventDefault();
    e.stopPropagation();
    const menu = el("dl-context-menu");
    if (!menu || !game) return;
    _ctxMenuGame = game;
    menu.classList.remove("hidden");
    const mw = 195;
    const mh = 125;
    const x = Math.min(e.clientX, (window.innerWidth || 1200) - mw);
    const y = Math.min(e.clientY, (window.innerHeight || 800) - mh);
    menu.style.left = Math.max(8, x) + "px";
    menu.style.top = Math.max(8, y) + "px";
  }

  document.addEventListener("click", () => hideDownloadedContextMenu());

  if (el("ctx-dl-play")) {
    el("ctx-dl-play").addEventListener("click", () => {
      const g = _ctxMenuGame;
      hideDownloadedContextMenu();
      if (g) launchExternalEmulator(g.id);
    });
  }
  if (el("ctx-dl-folder")) {
    el("ctx-dl-folder").addEventListener("click", async () => {
      const g = _ctxMenuGame;
      hideDownloadedContextMenu();
      if (!g) return;
      try { await api("/api/open-folder", "POST", { id: g.id }); } catch (err) { toast(err.message, "err"); }
    });
  }
  if (el("ctx-dl-delete")) {
    el("ctx-dl-delete").addEventListener("click", () => {
      const g = _ctxMenuGame;
      hideDownloadedContextMenu();
      if (g) openConfirmDeleteModal(g);
    });
  }

  function openConfirmDeleteModal(item) {
    if (!item) return;
    _pendingDeleteItem = item;
    const modal = el("confirm-delete-modal");
    if (!modal) return;
    const target = item.downloadedPath || item.torrentPath || item.title;
    el("confirm-delete-msg").textContent = `Você tem certeza que deseja apagar "${item.title}" permanentemente do seu computador?`;
    el("confirm-delete-path").textContent = target;
    el("confirm-delete-status").classList.add("hidden");
    el("btn-confirm-delete-ok").disabled = false;
    el("btn-confirm-delete-cancel").disabled = false;
    el("btn-confirm-delete-ok").textContent = "OK, Apagar";
    modal.classList.remove("hidden");
  }

  if (el("btn-confirm-delete-cancel")) {
    el("btn-confirm-delete-cancel").addEventListener("click", () => {
      _pendingDeleteItem = null;
      const modal = el("confirm-delete-modal");
      if (modal) modal.classList.add("hidden");
    });
  }

  if (el("btn-confirm-delete-ok")) {
    el("btn-confirm-delete-ok").addEventListener("click", async () => {
      const item = _pendingDeleteItem;
      if (!item) return;
      const actionKey = "remove:" + item.id;
      if (_busyActions.has(actionKey)) return;
      _busyActions.add(actionKey);
      el("confirm-delete-status").classList.remove("hidden");
      el("btn-confirm-delete-ok").disabled = true;
      el("btn-confirm-delete-cancel").disabled = true;
      el("btn-confirm-delete-ok").textContent = "Excluindo...";
      try {
        const data = await api("/api/downloaded/remove", "POST", { id: item.id, deleteFiles: true });
        _pendingDeleteItem = null;
        el("confirm-delete-modal").classList.add("hidden");
        state.detail.open = false;
        applyStateData(data);
        toast("Jogo apagado do computador!");
      } catch (err) {
        el("confirm-delete-status").classList.add("hidden");
        el("btn-confirm-delete-ok").disabled = false;
        el("btn-confirm-delete-cancel").disabled = false;
        el("btn-confirm-delete-ok").textContent = "OK, Apagar";
        toast(err.message || "Não foi possível apagar o arquivo.", "err");
      } finally {
        _busyActions.delete(actionKey);
      }
    });
  }

  async function handleRemoveDownloadedGame(deleteFiles, targetItem) {
    const item = targetItem || getCurrentDetailItem();
    if (!item) return;
    if (deleteFiles) {
      openConfirmDeleteModal(item);
      return;
    }
    const actionKey = "remove:" + item.id;
    if (_busyActions.has(actionKey)) return;
    _busyActions.add(actionKey);
    try {
      const data = await api("/api/downloaded/remove", "POST", {
        id: item.id,
        deleteFiles: false
      });
      state.detail.open = false;
      applyStateData(data);
      toast("Jogo removido da lista.");
    } catch (err) {
      toast(err.message, "err");
    } finally {
      _busyActions.delete(actionKey);
    }
  }

  async function runNszConversion(gameId) {
    const actionKey = "nsz:" + (gameId || "all");
    if (_busyActions.has(actionKey)) return;
    _busyActions.add(actionKey);
    try {
      const res = await api("/api/nsz/convert", "POST", gameId ? { gameId } : {});
      if (!res.cancelled) {
        state.nszJob = res.nszJob || { running: true };
        state.lastNszFinishedKey = "";
        renderAll();
        toast("Conversão iniciada em segundo plano...");
      }
    } catch (err) {
      toast(err.message, "err");
    } finally {
      _busyActions.delete(actionKey);
    }
  }

  if (el("btn-detail-convert-nsz")) {
    el("btn-detail-convert-nsz").addEventListener("click", () => {
      if (state.detail.id) runNszConversion(state.detail.id);
    });
  }

  if (el("btn-dl-convert-nsz")) {
    el("btn-dl-convert-nsz").addEventListener("click", () => runNszConversion(""));
  }

  if (el("btn-detail-dl-remove")) {
    el("btn-detail-dl-remove").addEventListener("click", () => handleRemoveDownloadedGame(false));
  }
  if (el("btn-detail-dl-delete")) {
    el("btn-detail-dl-delete").addEventListener("click", () => handleRemoveDownloadedGame(true));
  }

  if (el("btn-detail-play-external")) {
    el("btn-detail-play-external").addEventListener("click", () => {
      if (state.detail.id) launchExternalEmulator(state.detail.id);
    });
  }

  if (el("btn-player-back")) {
    el("btn-player-back").addEventListener("click", () => {
      const gid = state.player.gameId;
      closeEmbeddedPlayer();
      if (gid) openDetailView("library", gid);
      else renderAll();
    });
  }

  if (el("btn-player-external")) {
    el("btn-player-external").addEventListener("click", () => {
      const gid = state.player.gameId;
      closeEmbeddedPlayer();
      if (gid) launchExternalEmulator(gid);
      renderAll();
    });
  }

  if (el("btn-player-fullscreen")) {
    el("btn-player-fullscreen").addEventListener("click", () => {
      const wrap = el("player-iframe");
      if (wrap && wrap.requestFullscreen) wrap.requestFullscreen();
    });
  }

  // Controller / Gamepad Configuration Modal
  const GP_DEFAULT_MAP = {
    "A": "Z / Botão 0",
    "B": "X / Botão 1",
    "X": "A / Botão 2",
    "Y": "S / Botão 3",
    "L": "Q / Botão 4",
    "R": "E / Botão 5",
    "Start": "Enter / Botão 9",
    "Select": "Shift / Botão 8",
    "Cima": "↑ / D-Pad 12",
    "Baixo": "↓ / D-Pad 13",
    "Esquerda": "← / D-Pad 14",
    "Direita": "→ / D-Pad 15"
  };
  let gpListeningKey = null;
  let gpPollTimer = null;

  function loadGpMap() {
    try {
      const raw = localStorage.getItem("tilty_gamepad_map");
      if (raw) return Object.assign({}, GP_DEFAULT_MAP, JSON.parse(raw));
    } catch {}
    return Object.assign({}, GP_DEFAULT_MAP);
  }

  function saveGpMap(map) {
    try { localStorage.setItem("tilty_gamepad_map", JSON.stringify(map)); } catch {}
  }

  function renderGamepadModal() {
    const grid = el("gp-map-grid");
    if (!grid) return;
    const map = loadGpMap();
    grid.innerHTML = "";
    Object.keys(GP_DEFAULT_MAP).forEach((btnName) => {
      const node = document.createElement("button");
      node.type = "button";
      node.className = "gp-map-item" + (gpListeningKey === btnName ? " listening" : "");
      node.innerHTML = `<span>${escapeHtml(btnName)}</span><span class="gp-map-val">${gpListeningKey === btnName ? "Pressione..." : escapeHtml(map[btnName] || "—")}</span>`;
      node.addEventListener("click", () => {
        gpListeningKey = gpListeningKey === btnName ? null : btnName;
        renderGamepadModal();
      });
      grid.appendChild(node);
    });
  }

  function startGpPolling() {
    if (gpPollTimer) clearInterval(gpPollTimer);
    gpPollTimer = setInterval(() => {
      const pads = navigator.getGamepads ? navigator.getGamepads() : [];
      let activePad = null;
      for (let i = 0; i < pads.length; i++) {
        if (pads[i]) { activePad = pads[i]; break; }
      }
      const badge = el("gp-detected-name");
      if (badge) {
        if (activePad) {
          badge.className = "gp-badge connected";
          badge.textContent = "Conectado: " + (activePad.id || "Gamepad").slice(0, 42);
        } else {
          badge.className = "gp-badge";
          badge.textContent = "Nenhum controle detectado — pressione um botão";
        }
      }
      if (gpListeningKey && activePad) {
        for (let b = 0; b < activePad.buttons.length; b++) {
          if (activePad.buttons[b] && activePad.buttons[b].pressed) {
            const map = loadGpMap();
            map[gpListeningKey] = "Botão " + b;
            saveGpMap(map);
            toast(`Botão "${gpListeningKey}" mapeado para Botão ${b}!`);
            gpListeningKey = null;
            renderGamepadModal();
            break;
          }
        }
      }
    }, 100);
  }

  function openGamepadModal() {
    gpListeningKey = null;
    renderGamepadModal();
    el("gamepad-modal").classList.remove("hidden");
    startGpPolling();
  }

  function closeGamepadModal() {
    gpListeningKey = null;
    el("gamepad-modal").classList.add("hidden");
    if (gpPollTimer) { clearInterval(gpPollTimer); gpPollTimer = null; }
  }

  if (el("btn-player-gamepad")) el("btn-player-gamepad").addEventListener("click", openGamepadModal);
  if (el("btn-close-gamepad")) el("btn-close-gamepad").addEventListener("click", closeGamepadModal);
  if (el("btn-done-gamepad")) el("btn-done-gamepad").addEventListener("click", closeGamepadModal);
  if (el("btn-gp-reset")) {
    el("btn-gp-reset").addEventListener("click", () => {
      saveGpMap(GP_DEFAULT_MAP);
      gpListeningKey = null;
      renderGamepadModal();
      toast("Mapeamento restaurado para o padrão.");
    });
  }
  document.addEventListener("keydown", (e) => {
    if (!gpListeningKey || el("gamepad-modal").classList.contains("hidden")) return;
    e.preventDefault();
    const map = loadGpMap();
    map[gpListeningKey] = "Tecla " + (e.key.length === 1 ? e.key.toUpperCase() : e.key);
    saveGpMap(map);
    toast(`Botão "${gpListeningKey}" mapeado para ${map[gpListeningKey]}!`);
    gpListeningKey = null;
    renderGamepadModal();
  });

  const btnBackupExport = el("btn-backup-export");
  if (btnBackupExport) {
    btnBackupExport.addEventListener("click", async () => {
      try {
        const res = await api("/api/backup/export", "POST", {});
        if (!res.cancelled) toast("Backup exportado com sucesso!");
      } catch (err) {
        toast(err.message);
      }
    });
  }

  const btnBackupImport = el("btn-backup-import");
  if (btnBackupImport) {
    btnBackupImport.addEventListener("click", async () => {
      try {
        const data = await api("/api/backup/import", "POST", {});
        if (!data.cancelled) {
          applyStateData(data);
          renderSettingsEmulators();
          toast("Backup importado e biblioteca atualizada!");
        }
      } catch (err) {
        toast(err.message);
      }
    });
  }

  el("btn-detail-open-save").addEventListener("click", async () => {
    const item = getCurrentDetailItem();
    if (!item) return;
    try {
      if (state.detail.kind === "pc") {
        await api("/api/open-folder", "POST", { path: item.installDir || item.exePath });
      } else {
        const dl = state.downloads.find((d) => d.gameId === item.id);
        await api("/api/open-folder", "POST", { path: dl ? dl.saveDir : state.settings.downloadsFolder });
      }
    } catch (err) {
      toast(err.message);
    }
  });

  el("btn-detail-open-source-folder").addEventListener("click", async () => {
    const item = getCurrentDetailItem();
    if (!item) return;
    try {
      if (state.detail.kind === "pc") {
        await api("/api/open-folder", "POST", { path: item.installDir || item.exePath });
      } else {
        await api("/api/open-folder", "POST", { gameId: item.id });
      }
    } catch (err) {
      toast(err.message);
    }
  });

  el("btn-detail-pc-rename").addEventListener("click", async () => {
    try {
      const res = await api("/api/pc/rename", "POST", {
        id: state.detail.id,
        name: el("detail-pc-rename-input").value.trim()
      });
      if (res.pcGame) {
        const idx = state.pcGames.findIndex((g) => g.id === state.detail.id);
        if (idx >= 0) state.pcGames[idx] = res.pcGame;
        state.dataVersion++;
        renderAll();
        toast("Nome atualizado!");
      }
    } catch (err) {
      toast(err.message);
    }
  });

  el("btn-detail-pc-hide").addEventListener("click", async () => {
    try {
      const data = await api("/api/pc/hide", "POST", { id: state.detail.id });
      state.detail.open = false;
      applyStateData(data);
      toast("Jogo removido/ocultado do Launcher.");
    } catch (err) {
      toast(err.message);
    }
  });

  // Cover & Hero Wallpaper Search/Pick
  el("btn-detail-search-cover").addEventListener("click", async () => {
    const q = el("detail-cover-query").value.trim();
    const grid = el("detail-cover-results");
    grid.innerHTML = "<div style='font-size:12px;color:var(--text-muted)'>Buscando capas no SteamGridDB...</div>";
    try {
      const res = await api("/api/cover/search?q=" + encodeURIComponent(q));
      const list = res.results || [];
      if (!list.length) {
        grid.innerHTML = "<div style='font-size:12px;color:var(--text-muted)'>Nenhuma capa encontrada.</div>";
        return;
      }
      grid.innerHTML = "";
      list.forEach((cand) => {
        const node = document.createElement("div");
        node.className = "cover-cand";
        node.title = cand.gameName || "";
        const safeThumb = sanitizeUrl(cand.thumbUrl, true);
        node.innerHTML = safeThumb ? `<img src="${escapeHtml(safeThumb)}" alt="${escapeHtml(cand.gameName)}" />` : `<span>${escapeHtml(cand.gameName)}</span>`;
        node.addEventListener("click", async () => {
          try {
            const applied = await api("/api/cover/apply", "POST", {
              gameId: state.detail.id,
              imageUrl: cand.fullUrl,
              kind: state.detail.kind
            });
            if (applied.game) {
              const idx = state.games.findIndex((g) => g.id === state.detail.id);
              if (idx >= 0) state.games[idx] = applied.game;
            }
            if (applied.pcGame) {
              const idx = state.pcGames.findIndex((g) => g.id === state.detail.id);
              if (idx >= 0) state.pcGames[idx] = applied.pcGame;
            }
            state.dataVersion++;
            renderAll();
            toast("Capa atualizada!");
          } catch (err) {
            toast(err.message);
          }
        });
        grid.appendChild(node);
      });
    } catch (err) {
      grid.innerHTML = `<div style='font-size:12px;color:var(--orange)'>${escapeHtml(err.message)}</div>`;
    }
  });

  el("btn-detail-pick-local-cover").addEventListener("click", async () => {
    try {
      const res = await api("/api/pick-image", "POST", { gameId: state.detail.id, kind: state.detail.kind });
      if (!res.cancelled) {
        if (res.game) {
          const idx = state.games.findIndex((g) => g.id === state.detail.id);
          if (idx >= 0) state.games[idx] = res.game;
        }
        if (res.pcGame) {
          const idx = state.pcGames.findIndex((g) => g.id === state.detail.id);
          if (idx >= 0) state.pcGames[idx] = res.pcGame;
        }
        state.dataVersion++;
        renderAll();
        toast("Capa local aplicada!");
      }
    } catch (err) {
      toast(err.message);
    }
  });

  function getCurrentMediaKey() {
    const item = getCurrentDetailItem();
    if (!item) return "";
    return state.detail.kind === "pc" ? item.safeId : item.id;
  }

  el("btn-detail-search-hero").addEventListener("click", async () => {
    const q = el("detail-hero-query").value.trim();
    const grid = el("detail-hero-results");
    grid.innerHTML = "<div style='font-size:12px;color:var(--text-muted)'>Buscando papéis de parede no SteamGridDB...</div>";
    try {
      const res = await api("/api/hero/search?q=" + encodeURIComponent(q));
      const list = res.results || [];
      if (!list.length) {
        grid.innerHTML = "<div style='font-size:12px;color:var(--text-muted)'>Nenhum papel de parede encontrado.</div>";
        return;
      }
      grid.innerHTML = "";
      list.forEach((cand) => {
        const node = document.createElement("div");
        node.className = "hero-cand";
        node.title = cand.gameName || "";
        const safeThumb = sanitizeUrl(cand.thumbUrl, true);
        node.innerHTML = safeThumb ? `<img src="${escapeHtml(safeThumb)}" alt="${escapeHtml(cand.gameName)}" />` : `<span>${escapeHtml(cand.gameName)}</span>`;
        node.addEventListener("click", async () => {
          try {
            const key = getCurrentMediaKey();
            const applied = await api("/api/media/apply", "POST", {
              key,
              type: "hero",
              imageUrl: cand.fullUrl
            });
            if (state.detail.metadata) state.detail.metadata.heroUrl = applied.url;
            else state.detail.metadata = { heroUrl: applied.url };
            renderDetailState();
            toast("Papel de parede atualizado!");
          } catch (err) {
            toast(err.message);
          }
        });
        grid.appendChild(node);
      });
    } catch (err) {
      grid.innerHTML = `<div style='font-size:12px;color:var(--orange)'>${escapeHtml(err.message)}</div>`;
    }
  });

  el("btn-detail-pick-local-hero").addEventListener("click", async () => {
    try {
      const key = getCurrentMediaKey();
      const res = await api("/api/media/pick-local", "POST", { key, type: "hero" });
      if (!res.cancelled && res.url) {
        if (state.detail.metadata) state.detail.metadata.heroUrl = res.url;
        else state.detail.metadata = { heroUrl: res.url };
        renderDetailState();
        toast("Papel de parede local aplicado!");
      }
    } catch (err) {
      toast(err.message);
    }
  });

  // PC Launcher Actions
  async function handleAddPcGame() {
    try {
      const data = await api("/api/pc/add-manual", "POST", {});
      if (!data.cancelled) {
        applyStateData(data);
        toast("Jogo adicionado ao Launcher!");
      }
    } catch (err) {
      toast(err.message);
    }
  }

  async function handleAddPcFolder() {
    try {
      const data = await api("/api/pc/add-folder", "POST", {});
      if (!data.cancelled) {
        applyStateData(data);
        toast("Pasta adicionada e escaneada!");
      }
    } catch (err) {
      toast(err.message);
    }
  }

  el("btn-pc-add-game").addEventListener("click", handleAddPcGame);
  el("btn-pc-empty-add").addEventListener("click", handleAddPcGame);
  el("btn-pc-add-folder").addEventListener("click", handleAddPcFolder);
  el("btn-pc-empty-folder").addEventListener("click", handleAddPcFolder);
  el("btn-pc-rescan").addEventListener("click", async () => {
    try {
      const data = await api("/api/pc/scan", "POST", {});
      applyStateData(data);
      toast("PC reescaneado! " + state.pcGames.length + " jogos encontrados.");
    } catch (err) {
      toast(err.message);
    }
  });

  // Screenshot Lightbox controls
  let lbShots = [];
  let lbIndex = 0;

  function openLightbox(shots, idx) {
    lbShots = shots || [];
    lbIndex = idx || 0;
    if (!lbShots.length) return;
    renderLightbox();
    el("screenshot-lightbox").classList.remove("hidden");
  }

  function stepLightbox(delta) {
    if (!lbShots.length) return;
    lbIndex = (lbIndex + delta + lbShots.length) % lbShots.length;
    renderLightbox();
  }

  function renderLightbox() {
    const shot = lbShots[lbIndex];
    el("lb-img").src = shot.fullUrl || shot.thumbUrl;
    el("lb-counter").textContent = (lbIndex + 1) + " / " + lbShots.length;
    el("btn-lb-prev").style.display = lbShots.length > 1 ? "" : "none";
    el("btn-lb-next").style.display = lbShots.length > 1 ? "" : "none";
  }

  el("btn-lb-close").addEventListener("click", () => el("screenshot-lightbox").classList.add("hidden"));
  el("btn-lb-prev").addEventListener("click", () => stepLightbox(-1));
  el("btn-lb-next").addEventListener("click", () => stepLightbox(1));
  el("screenshot-lightbox").addEventListener("click", (e) => {
    if (e.target === el("screenshot-lightbox")) {
      el("screenshot-lightbox").classList.add("hidden");
    }
  });

  function renderComponentsHub() {
    const grid = el("components-grid");
    if (!grid) return;
    const comps = state.components || [];
    grid.innerHTML = "";
    let missingCount = 0;

    comps.forEach((c) => {
      if (!c.isInstalled) missingCount++;
      const busy = c.status === "downloading" || c.status === "extracting";
      const card = document.createElement("div");
      card.className = "comp-card" + (c.isInstalled ? " installed" : "");

      let statusLabel = "Não instalado";
      if (c.status === "installed") statusLabel = "✓ Instalado e pronto";
      else if (c.status === "downloading") statusLabel = `Baixando... ${Math.round(c.progress || 0)}%`;
      else if (c.status === "extracting") statusLabel = `Extraindo... ${Math.round(c.progress || 0)}%`;
      else if (c.status === "error") statusLabel = "Erro ao instalar";

      const btnLabel = c.isInstalled
        ? "✓ Instalado"
        : (busy ? "Instalando..." : (c.status === "error" ? "Tentar Novamente" : "Baixar e Instalar"));

      card.innerHTML = `
        <div class="comp-top-row">
          <span class="comp-badge">${escapeHtml(c.category || "Extra")}</span>
          <span class="comp-size">${escapeHtml(c.sizeHint || "")}</span>
        </div>
        <h3>${escapeHtml(c.name)}</h3>
        <p class="comp-desc">${escapeHtml(c.description)}</p>
        <p class="comp-benefit">Para que serve: ${escapeHtml(c.benefit)}</p>
        ${busy ? `<div class="liquid-progress"><div class="liquid-progress-fill" style="width:${Math.max(4, Math.min(100, c.progress || 0))}%"></div></div>` : ""}
        ${c.status === "error" && c.errorMessage ? `<div class="comp-error">${escapeHtml(c.errorMessage)}</div>` : ""}
        <div class="comp-footer">
          <span class="comp-status-text ${c.isInstalled ? "ok" : ""}">${escapeHtml(statusLabel)}</span>
          <button class="glass-btn small" type="button" ${(c.isInstalled || busy) ? "disabled" : ""}>${escapeHtml(btnLabel)}</button>
        </div>
      `;

      const actionBtn = card.querySelector("button");
      if (actionBtn && !c.isInstalled && !busy) {
        actionBtn.addEventListener("click", async () => {
          try {
            const res = await api("/api/components/install", "POST", { id: c.id });
            state.components = res.components || state.components;
            renderComponentsHub();
            toast(`Baixando ${c.name}...`);
          } catch (err) {
            toast(err.message);
          }
        });
      }

      grid.appendChild(card);
    });

    const installAllBtn = el("btn-install-all-components");
    if (installAllBtn) {
      installAllBtn.disabled = missingCount === 0;
      installAllBtn.textContent = missingCount === 0 ? "✓ Tudo Instalado" : `Instalar Tudo (${missingCount} pendente${missingCount > 1 ? "s" : ""})`;
    }
    const compBadge = el("acc-badge-components");
    if (compBadge) {
      const done = comps.length - missingCount;
      compBadge.textContent = `${done}/${comps.length} prontos`;
      compBadge.className = "dl-acc-badge" + (missingCount === 0 && comps.length > 0 ? " ok" : "");
    }

    // RetroArch 1-click cores list
    let coresBox = el("retroarch-cores-box");
    if (!coresBox && grid.parentElement) {
      coresBox = document.createElement("div");
      coresBox.id = "retroarch-cores-box";
      coresBox.style.marginTop = "16px";
      grid.parentElement.appendChild(coresBox);
    }
    const cores = state.retroArchCores || [];
    if (coresBox && cores.length > 0) {
      coresBox.innerHTML = `
        <div style="margin:6px 0 10px;display:flex;align-items:center;justify-content:space-between;flex-wrap:wrap;gap:8px;">
          <div>
            <strong style="font-size:14px;">Núcleos do RetroArch (Prontos para Jogar)</strong>
            <div style="font-size:12px;color:var(--text-secondary);">Baixe ou verifique os núcleos de GameCube, Wii, PSP, 3DS, NDS, PS2, PS1, Mega Drive e GBA com 1 clique.</div>
          </div>
        </div>
        <div style="display:grid;grid-template-columns:repeat(auto-fill,minmax(230px,1fr));gap:8px;">
          ${cores.map((c) => `
            <div class="comp-card ${c.installed ? "installed" : ""}" style="padding:10px 12px;">
              <div style="font-size:12.5px;font-weight:700;margin-bottom:2px;">${escapeHtml(c.label)}</div>
              <div style="font-size:11px;color:var(--text-secondary);margin-bottom:8px;"><code>${escapeHtml(c.coreDll)}</code></div>
              <div class="comp-footer">
                <span class="comp-status-text ${c.installed ? "ok" : ""}">${c.installed ? "✓ Instalado" : "Pendente"}</span>
                <button class="glass-btn small" data-ra-core="${escapeHtml(c.coreDll)}" ${c.installed ? "disabled" : ""}>${c.installed ? "✓ Pronto" : "Baixar Núcleo"}</button>
              </div>
            </div>
          `).join("")}
        </div>
      `;
      coresBox.querySelectorAll("[data-ra-core]").forEach((btn) => {
        btn.addEventListener("click", async () => {
          const dll = btn.getAttribute("data-ra-core");
          btn.disabled = true;
          btn.textContent = "Baixando...";
          try {
            const res = await api("/api/retroarch/install-core", "POST", { coreDll: dll });
            state.retroArchCores = res.retroArchCores || state.retroArchCores;
            renderComponentsHub();
            toast("Núcleo " + dll + " instalado!");
          } catch (err) {
            toast(err.message, "err");
            btn.disabled = false;
            btn.textContent = "Baixar Núcleo";
          }
        });
      });
    }

    const keyInput = el("hub-api-key-input");
    const keyStatus = el("hub-api-key-status");
    const hasKey = !!(state.settings.steamGridDbApiKey && state.settings.steamGridDbApiKey.trim());
    if (keyInput && document.activeElement !== keyInput) {
      keyInput.value = state.settings.steamGridDbApiKey || "";
    }
    if (keyStatus) {
      keyStatus.className = "sgdb-hub-status" + (hasKey ? " ok" : "");
      keyStatus.textContent = hasKey
        ? "✓ API Key configurada! Clique em 'Buscar Capas' na biblioteca para baixar suas capas automaticamente."
        : "Nenhuma chave configurada ainda. Clique em 'Abrir SteamGridDB', faça login e cole sua chave acima.";
    }
    const sgdbBadge = el("acc-badge-sgdb");
    if (sgdbBadge) {
      sgdbBadge.textContent = hasKey ? "✓ Configurada" : "Não configurada";
      sgdbBadge.className = "dl-acc-badge" + (hasKey ? " ok" : "");
    }
    const sup = state.supportInfo || [];
    const supBadge = el("acc-badge-support");
    if (supBadge) {
      const withFiles = sup.filter((x) => (x.fileCount || 0) > 0).length;
      supBadge.textContent = withFiles > 0 ? `${withFiles} com arquivos` : "Configurar";
      supBadge.className = "dl-acc-badge" + (withFiles > 0 ? " ok" : "");
    }
    renderSupportFilesGrid();
    renderHubEmulators();
  }

  function renderHubEmulators() {
    const listEl = el("hub-emu-list");
    if (!listEl) return;
    listEl.innerHTML = "";
    const emus = state.emulators || [];
    const emuBadge = el("acc-badge-emulators");
    if (emuBadge) {
      const okCount = emus.filter((e) => e.isConfigured).length;
      emuBadge.textContent = `${okCount}/${emus.length} detectados`;
      emuBadge.className = "dl-acc-badge" + (okCount > 0 ? " ok" : "");
    }
    emus.forEach((emu) => {
      const row = document.createElement("div");
      row.className = "emu-row";
      const pathText = emu.isConfigured
        ? (emu.autoDetected ? `✓ Detectado: ${emu.exePath}` : `✓ Manual: ${emu.exePath}`)
        : "Não encontrado — clique em Selecionar .exe";
      row.innerHTML = `
        <span class="emu-name" title="${escapeHtml(emu.displayName)}">${escapeHtml(emu.displayName)}</span>
        <span class="emu-path ${emu.isConfigured ? "ok" : ""}" title="${escapeHtml(pathText)}">${escapeHtml(pathText)}</span>
        <div class="emu-actions">
          <button class="glass-btn small" data-pick="${escapeHtml(emu.consoleKey)}" type="button">Selecionar .exe</button>
          ${emu.isConfigured && !emu.autoDetected ? `<button class="glass-btn small" data-clear="${escapeHtml(emu.consoleKey)}" type="button" title="Voltar para auto-detecção">×</button>` : ""}
        </div>
      `;
      row.querySelector("[data-pick]").addEventListener("click", async () => {
        try {
          const data = await api("/api/emulators/pick", "POST", { consoleKey: emu.consoleKey });
          if (!data.cancelled) {
            applyStateData(data);
            renderHubEmulators();
            toast(`Emulador de ${emu.displayName} salvo!`);
          }
        } catch (err) {
          toast(err.message);
        }
      });
      const clr = row.querySelector("[data-clear]");
      if (clr) {
        clr.addEventListener("click", async () => {
          try {
            const data = await api("/api/emulators/clear", "POST", { consoleKey: emu.consoleKey });
            applyStateData(data);
            renderHubEmulators();
          } catch (err) {
            toast(err.message);
          }
        });
      }
      listEl.appendChild(row);
    });
  }

  // Collapsible Accordion Sections on Downloads View
  (function initDownloadsAccordions() {
    let savedOpen = {};
    try {
      const raw = localStorage.getItem("tilty_dl_acc");
      if (raw) savedOpen = JSON.parse(raw) || {};
    } catch {}

    document.querySelectorAll(".dl-acc-section").forEach((sec) => {
      const key = sec.getAttribute("data-acc");
      const header = sec.querySelector(".dl-acc-header");
      const body = sec.querySelector(".dl-acc-body");
      const isOpen = !!savedOpen[key];
      sec.classList.toggle("open", isOpen);
      if (body) body.classList.toggle("hidden", !isOpen);

      if (header && body) {
        header.addEventListener("click", () => {
          const next = !sec.classList.contains("open");
          sec.classList.toggle("open", next);
          body.classList.toggle("hidden", !next);
          savedOpen[key] = next;
          try { localStorage.setItem("tilty_dl_acc", JSON.stringify(savedOpen)); } catch {}
        });
      }
    });
  })();

  const btnRescanEmus = el("btn-hub-rescan-emus");
  if (btnRescanEmus) {
    btnRescanEmus.addEventListener("click", async () => {
      try {
        await refreshState();
        renderHubEmulators();
        const count = (state.emulators || []).filter((e) => e.isConfigured).length;
        toast(`Verificação concluída: ${count} emulador(es) encontrado(s)!`);
      } catch (err) {
        toast(err.message);
      }
    });
  }

  function renderSupportFilesGrid() {
    const sGrid = el("support-files-grid");
    if (!sGrid) return;
    sGrid.innerHTML = "";
    (state.supportInfo || []).forEach((s) => {
      const isNone = s.mode === "none";
      const hasFiles = (s.fileCount || 0) > 0;
      const card = document.createElement("div");
      card.className = "support-card" + ((hasFiles || isNone) ? " has-files" : "");
      const statusText = isNone
        ? "✓ Não precisa"
        : (hasFiles ? `✓ ${s.fileCount} arq.` : (s.mode === "optional" ? "Opcional" : "0 arq."));
      const statusCls = (hasFiles || isNone) ? "support-count ok" : "support-count";

      card.innerHTML = `
        <div class="support-card-console-row">
          <span class="comp-badge">${escapeHtml(s.consoleName || "CONSOLE")}</span>
          <span class="${statusCls}">${escapeHtml(statusText)}</span>
        </div>
        <div class="support-card-title">
          <span>${escapeHtml(s.label)}</span>
        </div>
        <div class="support-card-hint">${escapeHtml(s.hint)}</div>
        ${isNone ? "" : `
        <div class="support-card-actions">
          <button class="glass-btn small" data-import="${escapeHtml(s.key)}" type="button">${escapeHtml(s.buttonLabel || "Subir Arquivo")}</button>
          ${(s.key === "ps2" || s.key === "ps1" || s.key === "retroarch") ? `<button class="glass-btn small" data-import-folder="${escapeHtml(s.key)}" type="button">Subir Pasta</button>` : ""}
          <button class="glass-btn small" data-open="${escapeHtml(s.key)}" type="button">Abrir Pasta</button>
        </div>`}
      `;
      const impBtn = card.querySelector("[data-import]");
      if (impBtn) {
        impBtn.addEventListener("click", async () => {
          try {
            const res = await api("/api/emulator/import-support", "POST", { key: s.key, mode: "file" });
            if (!res.cancelled) {
              state.supportInfo = res.supportInfo || state.supportInfo;
              renderSupportFilesGrid();
              toast("Arquivo salvo em: " + s.consoleName + " — " + s.label);
            }
          } catch (err) {
            toast(err.message);
          }
        });
      }
      const impFolderBtn = card.querySelector("[data-import-folder]");
      if (impFolderBtn) {
        impFolderBtn.addEventListener("click", async () => {
          try {
            const res = await api("/api/emulator/import-support", "POST", { key: s.key, mode: "folder" });
            if (!res.cancelled) {
              state.supportInfo = res.supportInfo || state.supportInfo;
              renderSupportFilesGrid();
              toast((res.copiedCount || 0) + " arquivo(s) de BIOS copiado(s) para " + s.consoleName + "!");
            }
          } catch (err) {
            toast(err.message);
          }
        });
      }
      const openBtn = card.querySelector("[data-open]");
      if (openBtn) {
        openBtn.addEventListener("click", async () => {
          try {
            await api("/api/emulator/open-support", "POST", { key: s.key });
          } catch (err) {
            toast(err.message);
          }
        });
      }
      sGrid.appendChild(card);
    });
  }

  const btnInstallAll = el("btn-install-all-components");
  if (btnInstallAll) {
    btnInstallAll.addEventListener("click", async () => {
      try {
        const res = await api("/api/components/install", "POST", { id: "all" });
        state.components = res.components || state.components;
        renderComponentsHub();
        toast("Iniciando download automático de todos os componentes...");
      } catch (err) {
        toast(err.message);
      }
    });
  }

  const btnHubOpenSgdb = el("btn-hub-open-sgdb");
  if (btnHubOpenSgdb) {
    btnHubOpenSgdb.addEventListener("click", openSteamGridDbApiPage);
  }

  const btnHubSaveKey = el("btn-hub-save-api-key");
  if (btnHubSaveKey) {
    btnHubSaveKey.addEventListener("click", async () => {
      try {
        const k = (el("hub-api-key-input").value || "").trim();
        const data = await api("/api/settings", "POST", { steamGridDbApiKey: k });
        applyStateData(data);
        renderComponentsHub();
        toast(k ? "API Key do SteamGridDB salva!" : "API Key removida.");
      } catch (err) {
        toast(err.message);
      }
    });
  }

  // Poll live downloads, background cover fetching, component installs, and FileSystemWatcher updates
  setInterval(async () => {
    try {
      const hasActive = state.downloads.some((d) =>
        (d.engine === "aria2" || d.engine === "filecopy") &&
        (d.status === "active" || d.status === "waiting" || d.status === "extracting")
      );
      const hasCompActive = (state.components || []).some((c) =>
        c.status === "downloading" || c.status === "extracting"
      );
      if (!state.initialScanDone || state.fetchingCovers || hasCompActive || (state.nszJob && state.nszJob.running)) {
        await refreshState();
      } else if (hasActive) {
        const res = await api("/api/downloads");
        const nextDls = res.downloads || [];
        const stillActive = nextDls.some((d) =>
          (d.engine === "aria2" || d.engine === "filecopy") &&
          (d.status === "active" || d.status === "waiting" || d.status === "extracting")
        );
        state.downloads = nextDls;
        if (!stillActive) {
          await api("/api/scan", "POST", {});
          await refreshState();
        } else {
          renderAll();
        }
      } else {
        const res = await api("/api/state");
        if (res.libraryVersion && res.libraryVersion !== state.libraryVersion) {
          applyStateData(res);
          toast("Pasta atualizada automaticamente!");
        }
      }
    } catch {}
  }, 1500);

  setInterval(() => {
    fetch("/api/heartbeat", { method: "POST" }).catch(() => {});
  }, 3000);

  window.addEventListener("beforeunload", () => {
    if (navigator.sendBeacon) {
      navigator.sendBeacon("/api/exit", "{}");
    }
  });

  // ==================== TROPHYNX ACHIEVEMENTS SYSTEM ====================
  function getTrophySvg(iconType, rarity) {
    const colorMap = {
      bronze: "#e2954e",
      silver: "#e2e8f0",
      gold: "#f7c95c",
      platinum: "#60a5fa"
    };
    const c = colorMap[rarity] || "#f7c95c";
    if (iconType === "controller" || iconType === "gamepad") {
      return `<svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="${c}" stroke-width="1.9"><rect x="2" y="6" width="20" height="12" rx="5"/><path d="M6 12h4M8 10v4"/><circle cx="15.5" cy="11" r="1" fill="${c}"/><circle cx="17.5" cy="13" r="1" fill="${c}"/></svg>`;
    }
    if (iconType === "clock") {
      return `<svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="${c}" stroke-width="1.9"><circle cx="12" cy="12" r="9"/><polyline points="12 7 12 12 15.5 14"/></svg>`;
    }
    if (iconType === "star") {
      return `<svg width="24" height="24" viewBox="0 0 24 24" fill="${c}" fill-opacity="0.2" stroke="${c}" stroke-width="1.9"><polygon points="12 2 15 8.5 22 9.3 17 14 18.2 21 12 17.5 5.8 21 7 14 2 9.3 9 8.5 12 2"/></svg>`;
    }
    if (iconType === "crown" || iconType === "platinum") {
      return `<svg width="24" height="24" viewBox="0 0 24 24" fill="${c}" fill-opacity="0.22" stroke="${c}" stroke-width="1.9"><path d="M3 18h18l-2-10-4.5 4L12 5l-2.5 7L5 8l-2 10z"/></svg>`;
    }
    if (iconType === "flame") {
      return `<svg width="24" height="24" viewBox="0 0 24 24" fill="${c}" fill-opacity="0.2" stroke="${c}" stroke-width="1.9"><path d="M12 2c1 4-2 6-2 10a4 4 0 008 0c0-3-2-5-2-8 2.5 2 4 5 4 8a8 8 0 11-16 0c0-4 3-7 8-10z"/></svg>`;
    }
    if (iconType === "medal") {
      return `<svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="${c}" stroke-width="1.9"><circle cx="12" cy="14" r="6"/><path d="M9 3h6l-1.5 5h-3L9 3z"/></svg>`;
    }
    return `<svg width="24" height="24" viewBox="0 0 24 24" fill="${c}" fill-opacity="0.2" stroke="${c}" stroke-width="1.9"><path d="M8 21h8m-4-4v4m-5-17h10v6a5 5 0 01-10 0V4z"/><path d="M7 6H4v3a3 3 0 003 3"/><path d="M17 6h3v3a3 3 0 01-3 3"/></svg>`;
  }

  function formatPlaytime(sec) {
    sec = Number(sec || 0);
    if (sec < 60) return sec + "s";
    const mins = Math.floor(sec / 60);
    if (mins < 60) return mins + " min";
    const hrs = (sec / 3600).toFixed(1);
    return hrs + " h";
  }

  function formatTicksDate(ticks) {
    if (!ticks) return "";
    try {
      const ms = (Number(ticks) - 621355968000000000) / 10000;
      const d = new Date(ms);
      if (isNaN(d.getTime())) return "";
      return d.toLocaleDateString("pt-BR");
    } catch {
      return "";
    }
  }

  function updateSidebarUserCard() {
    const nameEl = el("suc-name");
    const ptsEl = el("suc-pts");
    const d = state.trophies && state.trophies.data;
    if (nameEl) {
      nameEl.textContent = (d && d.loggedIn && d.username) ? d.username : "Visitante";
    }
    if (ptsEl) {
      const pts = d ? Number(d.totalPoints || 0) : 0;
      ptsEl.textContent = pts.toLocaleString("pt-BR") + " pts";
    }
  }

  async function loadAndRenderTrophies() {
    try {
      const res = await fetch("/api/trophies/state");
      const data = await res.json();
      state.trophies.data = data;
      updateSidebarUserCard();
      renderTrophiesHub();
    } catch (e) {
      const host = el("trophies-view");
      if (host) host.innerHTML = `<div class="tnx-panel">Erro ao carregar conquistas: ${escapeHtml(String(e))}</div>`;
    }
  }

  function renderTrophyShellThumb(g) {
    if (window.TiltyShells) {
      const isPc = (g.gameKey || "").startsWith("pc_");
      const cType = isPc
        ? TiltyShells.detectConsoleType("PC", "EXE", g.platform || "PC")
        : TiltyShells.detectConsoleType(g.platform || "", "", "");
      return `<div class="tnx-shell-thumb">${TiltyShells.renderConsoleShell({
        consoleType: cType,
        coverUrl: g.coverUrl || "",
        title: g.title || "",
        initials: getInitials(g.title || "?")
      })}</div>`;
    }
    return `<div class="tnx-tile-art">${g.coverUrl ? `<img src="${escapeHtml(g.coverUrl)}" onerror="this.style.display='none'" alt="" />` : escapeHtml((g.title || "?").charAt(0).toUpperCase())}</div>`;
  }

  function normalizeTrophyPlatform(p) {
    const low = (p || "").toLowerCase();
    if (low.includes("switch")) return "Nintendo Switch";
    if (low.includes("xbox")) return "Xbox 360";
    if (low.includes("ps3") || low.includes("playstation 3")) return "PlayStation 3";
    if (low.includes("ps2") || low.includes("playstation 2")) return "PlayStation 2";
    if (low.includes("ps1") || low.includes("playstation 1") || low.includes("psx")) return "PlayStation 1";
    if (low.includes("psp")) return "PSP";
    if (low.includes("gba") || low.includes("game boy advance")) return "GBA";
    if (low.includes("snes") || low.includes("super nintendo")) return "SNES";
    if (low.includes("n64")) return "N64";
    if (low.includes("nds")) return "NDS";
    if (low === "steam" || low === "epic" || low === "ea" || low === "gog" || low === "manual" || low === "pc" || low === "ubisoft" || low === "riot") return "PC";
    return p || "Outros";
  }

  function renderTrophyBadgeHtml(ach) {
    if (ach.badgeUrl) {
      return `<div class="tnx-ach-badge ${ach.rarity || "bronze"}"><img src="${escapeHtml(ach.badgeUrl)}" alt="" /></div>`;
    }
    return `<div class="tnx-ach-badge ${ach.rarity || "bronze"}">${getTrophySvg(ach.iconType, ach.rarity)}</div>`;
  }

  function renderTrophiesHub() {
    const host = el("trophies-view");
    const d = state.trophies.data;
    if (!host || !d) return;

    const games = d.games || [];
    const rar = d.rarities || { bronze: 0, silver: 0, gold: 0, platinum: 0 };
    const pctTotal = d.totalPossible > 0 ? Math.round((d.totalUnlocked * 100) / d.totalPossible) : 0;

    if (!d.loggedIn && state.trophies.subTab !== "accounts") {
      state.trophies.subTab = "accounts";
    }

    const subTab = state.trophies.subTab || "overview";

    let sidebarHtml = `
      <aside class="tnx-sidebar">
        <div class="tnx-brand">
          <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><path d="M8 21h8m-4-4v4m-5-17h10v6a5 5 0 01-10 0V4z"/><path d="M7 6H4v3a3 3 0 003 3"/><path d="M17 6h3v3a3 3 0 01-3 3"/></svg>
          <span>Tilty Troféus</span>
        </div>
        <div class="tnx-player-card">
          <div class="tnx-player-name">
            <span>${d.loggedIn ? escapeHtml(d.username) : "Sem conta ativa"}</span>
            ${d.loggedIn ? `<button class="glass-btn small" id="tnx-btn-logout" title="Trocar ou sair da conta">Sair</button>` : ""}
          </div>
          <div class="tnx-player-points">${(d.totalPoints || 0).toLocaleString("pt-BR")}<span>pontos</span></div>
          <div class="tnx-player-sub">${d.totalUnlocked || 0} / ${d.totalPossible || 0} conquistas • ${pctTotal}%</div>
          <div class="tnx-rarity-row">
            <span class="tnx-r-dot bronze"><i></i>${rar.bronze || 0}</span>
            <span class="tnx-r-dot silver"><i></i>${rar.silver || 0}</span>
            <span class="tnx-r-dot gold"><i></i>${rar.gold || 0}</span>
            <span class="tnx-r-dot platinum"><i></i>${rar.platinum || 0}</span>
          </div>
        </div>
        <nav class="tnx-nav">
          <button class="tnx-nav-btn ${subTab === "overview" ? "active" : ""}" data-tnx-tab="overview">Visão Geral</button>
          <button class="tnx-nav-btn ${subTab === "library" || subTab === "game" ? "active" : ""}" data-tnx-tab="library">Biblioteca (${games.length})</button>
          <button class="tnx-nav-btn ${subTab === "recent" ? "active" : ""}" data-tnx-tab="recent">Recentes</button>
          <button class="tnx-nav-btn ${subTab === "accounts" ? "active" : ""}" data-tnx-tab="accounts">Contas & Backup</button>
        </nav>
        <div style="margin-top:auto;font-size:11px;color:#7388ad;line-height:1.4;">
          Salvo localmente em:<br><span style="color:#a7bddf;word-break:break-all;">${escapeHtml(d.storageDir || "")}</span>
        </div>
      </aside>
    `;

    let mainHtml = "";
    if (subTab === "overview") {
      const topGames = games.slice(0, 5);
      const recentUnlocks = (d.recentUnlocks || []).slice(0, 5);
      const almostDone = games.filter((g) => g.percent > 0 && g.percent < 100).sort((a, b) => b.percent - a.percent).slice(0, 5);

      mainHtml = `
        <div class="tnx-header-row">
          <div>
            <h2 class="tnx-title">Visão Geral</h2>
            <div class="tnx-subtitle">${games.filter((g) => g.launches > 0).length} jogos iniciados • ${formatPlaytime(d.totalSeconds)} jogadas • ${d.completedGames || 0} platinados</div>
          </div>
          <div style="display:flex;gap:8px;flex-wrap:wrap;">
            <button class="tnx-gold-btn" id="tnx-scan-pc">Escanear Jogos & Saves do PC</button>
            <button class="glass-btn small" id="tnx-test-toast">Testar Notificação Azul</button>
          </div>
        </div>

        <div class="tnx-recent-strip">
          ${topGames.length ? topGames.map((g) => `
            <div class="tnx-game-tile" data-tnx-open-game="${escapeHtml(g.gameKey)}">
              ${renderTrophyShellThumb(g)}
              <div class="tnx-tile-meta">
                <div class="tnx-tile-name">${escapeHtml(g.title)}</div>
                <div class="tnx-tile-prog">${g.unlockedCount} / ${g.totalCount} • ${g.percent}%</div>
              </div>
            </div>
          `).join("") : `<div class="tnx-panel" style="grid-column:1/-1;">Nenhum jogo encontrado ainda. Adicione ou baixe jogos na biblioteca!</div>`}
        </div>

        <div class="tnx-kpi-grid">
          <div class="tnx-kpi-card"><div class="tnx-kpi-val">${(d.totalPoints || 0).toLocaleString("pt-BR")} pts</div><div class="tnx-kpi-lbl">Pontuação Total</div></div>
          <div class="tnx-kpi-card"><div class="tnx-kpi-val">${d.totalUnlocked || 0} / ${d.totalPossible || 0}</div><div class="tnx-kpi-lbl">Conquistas Desbloqueadas</div></div>
          <div class="tnx-kpi-card"><div class="tnx-kpi-val">${formatPlaytime(d.totalSeconds)}</div><div class="tnx-kpi-lbl">Tempo Total Jogado</div></div>
        </div>

        <div class="tnx-two-col">
          <div class="tnx-panel">
            <h3>Últimas Conquistas</h3>
            <div class="tnx-ach-list">
              ${recentUnlocks.length ? recentUnlocks.map((u) => `
                <div class="tnx-ach-row unlocked">
                  ${renderTrophyBadgeHtml(u)}
                  <div class="tnx-ach-info">
                    <div class="tnx-ach-title">${escapeHtml(u.title)}</div>
                    <div class="tnx-ach-desc">${escapeHtml(u.gameTitle)}</div>
                  </div>
                  <div class="tnx-ach-right">
                    <div class="tnx-ach-pts">+${u.points} pts</div>
                    <div class="tnx-ach-date">${formatTicksDate(u.unlockedTicks)}</div>
                  </div>
                </div>
              `).join("") : `<div style="color:#8ea3c7;font-size:13px;">Inicie qualquer jogo para desbloquear sua primeira conquista!</div>`}
            </div>
          </div>

          <div class="tnx-panel">
            <h3>Quase Lá</h3>
            <div class="tnx-ach-list">
              ${almostDone.length ? almostDone.map((g) => `
                <div class="tnx-ach-row" style="cursor:pointer;" data-tnx-open-game="${escapeHtml(g.gameKey)}">
                  <div class="tnx-ach-info">
                    <div class="tnx-ach-title">${escapeHtml(g.title)}</div>
                    <div class="tnx-ach-desc">${g.unlockedCount} / ${g.totalCount} conquistas • ${formatPlaytime(g.playtimeSeconds)}</div>
                    <div class="tnx-ach-bar"><div style="width:${g.percent}%"></div></div>
                  </div>
                  <div class="tnx-ach-right"><div class="tnx-ach-pts">${g.percent}%</div></div>
                </div>
              `).join("") : `<div style="color:#8ea3c7;font-size:13px;">Nenhum jogo em andamento ainda.</div>`}
            </div>
          </div>
        </div>
      `;
    } else if (subTab === "library") {
      const q = (state.trophies.filter || "").trim().toLowerCase();
      const platCounts = {};
      games.forEach((g) => {
        const np = normalizeTrophyPlatform(g.platform);
        platCounts[np] = (platCounts[np] || 0) + 1;
      });
      const platList = Object.keys(platCounts).sort();
      const activePlat = state.trophies.platformFilter || "all";

      const filtered = games.filter((g) => {
        if (activePlat !== "all" && normalizeTrophyPlatform(g.platform) !== activePlat) return false;
        if (q && !(g.title || "").toLowerCase().includes(q) && !(g.platform || "").toLowerCase().includes(q)) return false;
        return true;
      });
      const sel = filtered.find((g) => g.gameKey === state.trophies.selectedGameKey) || filtered[0] || null;

      mainHtml = `
        <div class="tnx-header-row">
          <div>
            <h2 class="tnx-title">Biblioteca de Conquistas</h2>
            <div class="tnx-subtitle">${filtered.length} jogos • Filtre por plataforma ou clique no jogo para ver seus troféus</div>
          </div>
          <div style="display:flex;gap:8px;align-items:center;flex-wrap:wrap;">
            <button class="glass-btn small" id="tnx-fetch-covers">Atualizar Capas</button>
            <input class="tnx-input" id="tnx-search" style="width:220px;margin:0;" placeholder="Filtrar jogo ou console..." value="${escapeHtml(state.trophies.filter || "")}" />
          </div>
        </div>

        <div class="tnx-platform-bar">
          <button class="tnx-plat-pill ${activePlat === "all" ? "active" : ""}" data-tnx-plat="all">Todos (${games.length})</button>
          ${platList.map((p) => {
            const cType = window.TiltyShells ? TiltyShells.detectConsoleType(p, "", p) : "generic";
            const mini = window.TiltyShells ? TiltyShells.renderConsoleMiniIcon(cType) : "";
            return `<button class="tnx-plat-pill ${activePlat === p ? "active" : ""}" data-tnx-plat="${escapeHtml(p)}">${mini}<span>${escapeHtml(p)} (${platCounts[p]})</span></button>`;
          }).join("")}
        </div>

        ${sel ? `
          <div class="tnx-spotlight">
            <div class="tnx-spotlight-art" style="width:110px;height:130px;background:transparent;">
              ${renderTrophyShellThumb(sel)}
            </div>
            <div style="flex:1;min-width:0;">
              <div style="font-size:11px;color:#8ab4f8;font-weight:700;text-transform:uppercase;">Jogo Selecionado • ${escapeHtml(normalizeTrophyPlatform(sel.platform))}</div>
              <div style="font-size:20px;font-weight:800;color:#fff;margin:2px 0 4px;">${escapeHtml(sel.title)}</div>
              <div style="font-size:13px;color:#9eb3d6;margin-bottom:10px;">${sel.unlockedCount} / ${sel.totalCount} conquistas (${sel.percent}%) • ${formatPlaytime(sel.playtimeSeconds)} jogadas</div>
              <button class="tnx-gold-btn" data-tnx-open-game="${escapeHtml(sel.gameKey)}">Ver Conquistas</button>
            </div>
          </div>
        ` : ""}

        <div class="tnx-recent-strip">
          ${filtered.map((g) => `
            <div class="tnx-game-tile ${sel && sel.gameKey === g.gameKey ? "selected" : ""}" data-tnx-select-game="${escapeHtml(g.gameKey)}" data-tnx-open-game-dbl="${escapeHtml(g.gameKey)}">
              ${renderTrophyShellThumb(g)}
              <div class="tnx-tile-meta">
                <div class="tnx-tile-name">${escapeHtml(g.title)}</div>
                <div class="tnx-tile-prog">${g.unlockedCount} / ${g.totalCount} • ${formatPlaytime(g.playtimeSeconds)}</div>
                <div class="tnx-ach-bar"><div style="width:${g.percent}%"></div></div>
              </div>
            </div>
          `).join("")}
        </div>
      `;
    } else if (subTab === "game") {
      const g = games.find((x) => x.gameKey === state.trophies.pageGameKey) || games[0];
      if (!g) {
        mainHtml = `<div class="tnx-panel">Jogo não encontrado.</div>`;
      } else {
        const achs = g.achievements || [];
        const heroFallback = g.heroUrl || g.coverUrl || "";
        mainHtml = `
          <div style="margin-bottom:10px;">
            <button class="glass-btn small" id="tnx-back-lib">← Voltar para Biblioteca</button>
          </div>

          <div class="tnx-game-hero" id="tnx-game-hero">
            <div class="tnx-game-hero-bg" id="tnx-hero-bg" style="${heroFallback ? `background-image:url('${escapeHtml(heroFallback)}');` : ""}"></div>
            <div class="tnx-game-hero-grad"></div>
            <div class="tnx-game-hero-content">
              <div style="width:124px;flex-shrink:0;">
                ${renderTrophyShellThumb(g)}
              </div>
              <div style="flex:1;min-width:220px;">
                <div style="font-size:11.5px;color:#7cb3ff;font-weight:700;text-transform:uppercase;letter-spacing:0.5px;">${escapeHtml(normalizeTrophyPlatform(g.platform))}</div>
                <h2 class="tnx-title" style="font-size:26px;margin:4px 0;">${escapeHtml(g.title)}</h2>
                <div class="tnx-subtitle" style="font-size:13px;color:#cad6ea;">
                  ${formatPlaytime(g.playtimeSeconds)} jogadas • ${g.launches} abertura(s) ${g.lastPlayedTicks ? "• Última vez: " + formatTicksDate(g.lastPlayedTicks) : ""}
                </div>
                <div style="margin:10px 0 12px;max-width:420px;">
                  <div style="display:flex;justify-content:space-between;font-size:12px;color:#dce6f7;margin-bottom:4px;">
                    <span>${g.unlockedCount} / ${g.totalCount} conquistas (${g.points} pts)</span>
                    <strong style="color:#f7c95c;">${g.percent}%</strong>
                  </div>
                  <div class="tnx-ach-bar" style="height:7px;"><div style="width:${g.percent}%"></div></div>
                </div>
                <div style="display:flex;gap:10px;flex-wrap:wrap;">
                  <button class="glass-btn small" id="tnx-sync-ra">Sincronizar RetroAchievements</button>
                  <button class="glass-btn small" id="tnx-sync-steam">Sincronizar Steam</button>
                </div>
              </div>
            </div>
          </div>

          <div class="tnx-ach-list">
            ${achs.map((a) => `
              <div class="tnx-ach-row ${a.unlocked ? "unlocked" : "locked"}">
                ${renderTrophyBadgeHtml(a)}
                <div class="tnx-ach-info">
                  <div class="tnx-ach-title">${escapeHtml(a.title)}</div>
                  <div class="tnx-ach-desc">${escapeHtml(a.description || "")}</div>
                  ${!a.unlocked && a.progressPct > 0 ? `<div class="tnx-ach-bar"><div style="width:${a.progressPct}%"></div></div>` : ""}
                </div>
                <div class="tnx-ach-right">
                  <div class="tnx-ach-pts">+${a.points} pts</div>
                  <div class="tnx-ach-date">${a.unlocked ? ("Desbloqueado " + formatTicksDate(a.unlockedTicks)) : (a.progressPct > 0 ? a.progressPct + "%" : "Bloqueado")}</div>
                </div>
              </div>
            `).join("")}
          </div>
        `;
      }
    } else if (subTab === "recent") {
      const recent = d.recentUnlocks || [];
      mainHtml = `
        <div class="tnx-header-row">
          <div>
            <h2 class="tnx-title">Conquistas Recentes</h2>
            <div class="tnx-subtitle">Histórico das últimas conquistas desbloqueadas nesta conta</div>
          </div>
        </div>
        <div class="tnx-ach-list">
          ${recent.length ? recent.map((u) => `
            <div class="tnx-ach-row unlocked">
              ${renderTrophyBadgeHtml(u)}
              <div class="tnx-ach-info">
                <div class="tnx-ach-title">${escapeHtml(u.title)}</div>
                <div class="tnx-ach-desc">${escapeHtml(u.gameTitle)} — ${escapeHtml(u.description || "")}</div>
              </div>
              <div class="tnx-ach-right">
                <div class="tnx-ach-pts">+${u.points} pts</div>
                <div class="tnx-ach-date">${formatTicksDate(u.unlockedTicks)}</div>
              </div>
            </div>
          `).join("") : `<div class="tnx-panel">Nenhuma conquista desbloqueada ainda.</div>`}
        </div>
      `;
    } else if (subTab === "accounts") {
      const accs = d.accounts || [];
      mainHtml = `
        <div class="tnx-header-row">
          <div>
            <h2 class="tnx-title">Contas Locais, Backup & APIs</h2>
            <div class="tnx-subtitle">Tudo é salvo localmente na pasta do Biblioteca Tilt Games — sem precisar de servidor externo.</div>
          </div>
          <div style="display:flex;gap:8px;flex-wrap:wrap;">
            <button class="tnx-gold-btn" id="tnx-btn-save-sync-all">Salvar e Sincronizar Todos os Jogos</button>
            <button class="glass-btn small" id="tnx-test-toast">Testar Notificação Azul</button>
          </div>
        </div>
        ${d.syncAllRunning || d.syncAllText ? `
          <div class="tnx-panel" style="margin-bottom:14px;padding:10px 14px;border-color:rgba(96,165,250,0.4);">
            <div style="font-size:12.5px;color:#dbeafe;font-weight:600;">${escapeHtml(d.syncAllText || "Sincronizando jogos...")}</div>
            ${d.syncAllRunning && d.syncAllTotal > 0 ? `<div class="tnx-ach-bar" style="margin-top:6px;"><div style="width:${Math.round((d.syncAllDone * 100) / d.syncAllTotal)}%"></div></div>` : ""}
          </div>
        ` : ""}

        <div class="tnx-auth-grid">
          <div class="tnx-panel">
            <h3>Criar Nova Conta Local</h3>
            <input class="tnx-input" id="tnx-reg-user" placeholder="Nome do jogador (ex: Ed)" />
            <input class="tnx-input" id="tnx-reg-pass" type="password" placeholder="Senha simples (opcional ou curta)" />
            <button class="tnx-gold-btn" id="tnx-btn-register">Criar Conta e Entrar</button>
          </div>

          <div class="tnx-panel">
            <h3>Entrar / Trocar de Conta</h3>
            <input class="tnx-input" id="tnx-login-user" placeholder="Nome da conta" />
            <input class="tnx-input" id="tnx-login-pass" type="password" placeholder="Senha da conta" />
            <button class="apple-primary-btn" id="tnx-btn-login" style="padding:8px 16px;">Entrar na Conta</button>
            ${accs.length ? `
              <div style="margin-top:12px;">
                <div style="font-size:12px;color:#9eb3d6;margin-bottom:6px;">Contas salvas neste PC:</div>
                ${accs.map((a) => `
                  <div class="tnx-account-pill">
                    <span>${escapeHtml(a.username)} ${d.username === a.username ? "<strong style='color:#60a5fa;'>(Ativa)</strong>" : ""}</span>
                    <button class="glass-btn small" data-tnx-pick-user="${escapeHtml(a.username)}">Selecionar</button>
                  </div>
                `).join("")}
              </div>
            ` : ""}
          </div>

          <div class="tnx-panel">
            <h3>Backup dos Troféus (Offline)</h3>
            <p style="font-size:12.5px;color:#9eb3d6;margin:0 0 12px;">Exporte um arquivo <code>.json</code> com todos os seus troféus, pontos e horas jogadas para guardar ou levar para outro computador.</p>
            <div style="display:flex;gap:8px;flex-wrap:wrap;">
              <button class="apple-primary-btn" id="tnx-btn-export" style="padding:8px 14px;">Exportar Backup (.json)</button>
              <button class="glass-btn small" id="tnx-btn-import">Importar Backup (.json)</button>
            </div>
          </div>

          <div class="tnx-panel">
            <h3>RetroAchievements (Opcional)</h3>
            <p style="font-size:12.5px;color:#9eb3d6;margin:0 0 10px;">Conecte sua conta do <a href="#" id="tnx-link-ra-site" style="color:#60a5fa;text-decoration:underline;">RetroAchievements.org</a> para puxar conquistas oficiais de SNES, PS1, PS2, GBA, PSP e outros.</p>
            <input class="tnx-input" id="tnx-ra-user" placeholder="Usuário RetroAchievements" value="${escapeHtml(d.raUsername || "")}" />
            <input class="tnx-input" id="tnx-ra-key" placeholder="Web API Key do RetroAchievements" value="${escapeHtml(d.raApiKey || "")}" />
            <div style="display:flex;gap:8px;flex-wrap:wrap;">
              <button class="tnx-gold-btn" id="tnx-btn-save-ra">Salvar Chave RA</button>
              <button class="glass-btn small" id="tnx-btn-create-ra">Criar Conta RA ↗</button>
              <button class="glass-btn small" id="tnx-btn-open-ra">Pegar API Key ↗</button>
            </div>
          </div>

          <div class="tnx-panel">
            <h3>Steam Web API — Jogos Atuais de PC (Opcional)</h3>
            <p style="font-size:12.5px;color:#9eb3d6;margin:0 0 8px;">Conecte sua <a href="#" id="tnx-link-steam-dev" style="color:#60a5fa;text-decoration:underline;">Steam Web API</a> para puxar listas e ícones oficiais de conquistas de jogos atuais de PC.</p>
            <div style="font-size:11.5px;color:#9eb3d6;background:rgba(24,28,36,0.75);border:1px solid rgba(110,130,165,0.2);border-radius:6px;padding:8px 10px;margin-bottom:10px;line-height:1.45;">
              <strong>Como pegar:</strong><br>
              1. Clique em <strong>Pegar Steam API Key ↗</strong>, faça login, digite <code>Biblioteca Tilt Games</code> em Domínio, aceite e copie a chave.<br>
              2. Clique em <strong>Ver SteamID64 ↗</strong> e copie o número de 17 dígitos (<code>76561198...</code>) logo abaixo do seu nome <em>(opcional, para marcar conquistas já ganhas na Steam)</em>.
            </div>
            <input class="tnx-input" id="tnx-steam-key" placeholder="Steam Web API Key (32 caracteres)" value="${escapeHtml(d.steamApiKey || "")}" />
            <input class="tnx-input" id="tnx-steam-id" placeholder="SteamID64 (opcional, ex: 76561198...)" value="${escapeHtml(d.steamId64 || "")}" />
            <div style="display:flex;gap:8px;flex-wrap:wrap;">
              <button class="tnx-gold-btn" id="tnx-btn-save-steam">Salvar Chave Steam</button>
              <button class="glass-btn small" id="tnx-btn-get-steam-key">Pegar Steam API Key ↗</button>
              <button class="glass-btn small" id="tnx-btn-get-steam-id">Ver SteamID64 ↗</button>
              <button class="glass-btn small" id="tnx-btn-create-steam">Criar Conta Steam ↗</button>
            </div>
          </div>
        </div>
      `;
    }

    host.innerHTML = `<div class="tnx-shell">${sidebarHtml}<div class="tnx-main">${mainHtml}</div></div>`;

    // Bind events
    host.querySelectorAll("[data-tnx-tab]").forEach((btn) => {
      btn.addEventListener("click", () => {
        state.trophies.subTab = btn.getAttribute("data-tnx-tab");
        renderTrophiesHub();
      });
    });

    host.querySelectorAll("[data-tnx-open-game]").forEach((node) => {
      node.addEventListener("click", () => {
        state.trophies.pageGameKey = node.getAttribute("data-tnx-open-game");
        state.trophies.subTab = "game";
        renderTrophiesHub();
      });
    });

    host.querySelectorAll("[data-tnx-select-game]").forEach((node) => {
      node.addEventListener("click", () => {
        state.trophies.selectedGameKey = node.getAttribute("data-tnx-select-game");
        renderTrophiesHub();
      });
      node.addEventListener("dblclick", () => {
        state.trophies.pageGameKey = node.getAttribute("data-tnx-open-game-dbl");
        state.trophies.subTab = "game";
        renderTrophiesHub();
      });
    });

    const searchInp = el("tnx-search");
    if (searchInp) {
      searchInp.addEventListener("input", () => {
        state.trophies.filter = searchInp.value;
        renderTrophiesHub();
        const again = el("tnx-search");
        if (again) { again.focus(); again.setSelectionRange(again.value.length, again.value.length); }
      });
    }

    const backLib = el("tnx-back-lib");
    if (backLib) {
      backLib.addEventListener("click", () => {
        state.trophies.subTab = "library";
        renderTrophiesHub();
      });
    }

    const testToastBtn = el("tnx-test-toast");
    if (testToastBtn) {
      testToastBtn.addEventListener("click", async () => {
        await fetch("/api/trophies/test-toast", { method: "POST" });
      });
    }

    const scanPcBtn = el("tnx-scan-pc");
    if (scanPcBtn) {
      scanPcBtn.addEventListener("click", async () => {
        scanPcBtn.disabled = true;
        scanPcBtn.textContent = "Escaneando PC...";
        const res = await fetch("/api/trophies/scan-pc", { method: "POST" });
        const out = await res.json();
        state.trophies.data = out;
        toast(out.scanMessage || "Varredura concluída!");
        renderAll();
      });
    }

    const logoutBtn = el("tnx-btn-logout");
    if (logoutBtn) {
      logoutBtn.addEventListener("click", async () => {
        const res = await fetch("/api/trophies/logout", { method: "POST" });
        state.trophies.data = await res.json();
        state.trophies.subTab = "accounts";
        renderTrophiesHub();
      });
    }

    const regBtn = el("tnx-btn-register");
    if (regBtn) {
      regBtn.addEventListener("click", async () => {
        const username = (el("tnx-reg-user").value || "").trim();
        const password = el("tnx-reg-pass").value || "";
        const res = await fetch("/api/trophies/register", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ username, password })
        });
        const out = await res.json();
        if (!res.ok) { toast(out.error || "Erro ao criar conta", "err"); return; }
        state.trophies.data = out;
        state.trophies.subTab = "overview";
        toast("Conta local criada: " + username);
        renderAll();
      });
    }

    const loginBtn = el("tnx-btn-login");
    if (loginBtn) {
      loginBtn.addEventListener("click", async () => {
        const username = (el("tnx-login-user").value || "").trim();
        const password = el("tnx-login-pass").value || "";
        const res = await fetch("/api/trophies/login", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ username, password })
        });
        const out = await res.json();
        if (!res.ok) { toast(out.error || "Erro ao entrar", "err"); return; }
        state.trophies.data = out;
        state.trophies.subTab = "overview";
        toast("Bem-vindo, " + username + "!");
        renderAll();
      });
    }

    host.querySelectorAll("[data-tnx-pick-user]").forEach((b) => {
      b.addEventListener("click", () => {
        const u = b.getAttribute("data-tnx-pick-user");
        if (el("tnx-login-user")) el("tnx-login-user").value = u;
        if (el("tnx-login-pass")) el("tnx-login-pass").focus();
      });
    });

    const expBtn = el("tnx-btn-export");
    if (expBtn) {
      expBtn.addEventListener("click", async () => {
        const res = await fetch("/api/trophies/backup/export", { method: "POST" });
        const out = await res.json();
        if (!res.ok) { toast(out.error || "Erro ao exportar backup", "err"); return; }
        if (out.ok) toast("Backup salvo em: " + out.path);
      });
    }

    const impBtn = el("tnx-btn-import");
    if (impBtn) {
      impBtn.addEventListener("click", async () => {
        const res = await fetch("/api/trophies/backup/import", { method: "POST" });
        const out = await res.json();
        if (!res.ok) { toast(out.error || "Erro ao importar backup", "err"); return; }
        if (!out.cancelled) {
          state.trophies.data = out;
          updateSidebarUserCard();
          toast("Backup importado com sucesso!");
          renderAll();
        }
      });
    }

    const saveRaBtn = el("tnx-btn-save-ra");
    if (saveRaBtn) {
      saveRaBtn.addEventListener("click", async () => {
        const raUsername = (el("tnx-ra-user").value || "").trim();
        const raApiKey = (el("tnx-ra-key").value || "").trim();
        const res = await fetch("/api/trophies/ra-config", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ raUsername, raApiKey })
        });
        state.trophies.data = await res.json();
        toast("RetroAchievements salvo!");
        renderTrophiesHub();
      });
    }

    const openRaBtn = el("tnx-btn-open-ra");
    if (openRaBtn) {
      openRaBtn.addEventListener("click", () => {
        fetch("/api/open-url", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ url: "https://retroachievements.org/controlpanel.php" })
        });
      });
    }

    const createRaBtn = el("tnx-btn-create-ra");
    if (createRaBtn) {
      createRaBtn.addEventListener("click", () => {
        fetch("/api/open-url", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ url: "https://retroachievements.org/createaccount.php" })
        });
      });
    }

    const raSiteLink = el("tnx-link-ra-site");
    if (raSiteLink) {
      raSiteLink.addEventListener("click", (e) => {
        e.preventDefault();
        fetch("/api/open-url", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ url: "https://retroachievements.org" })
        });
      });
    }

    const saveSteamBtn = el("tnx-btn-save-steam");
    if (saveSteamBtn) {
      saveSteamBtn.addEventListener("click", async () => {
        const steamApiKey = (el("tnx-steam-key").value || "").trim();
        const steamId64 = (el("tnx-steam-id").value || "").trim();
        const res = await fetch("/api/trophies/steam-config", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ steamApiKey, steamId64 })
        });
        state.trophies.data = await res.json();
        toast("Configuração da Steam salva!");
        renderTrophiesHub();
      });
    }

    const steamDevLink = el("tnx-link-steam-dev");
    if (steamDevLink) {
      steamDevLink.addEventListener("click", (e) => {
        e.preventDefault();
        fetch("/api/open-url", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ url: "https://steamcommunity.com/dev/apikey" }) });
      });
    }
    const steamKeyBtn = el("tnx-btn-get-steam-key");
    if (steamKeyBtn) {
      steamKeyBtn.addEventListener("click", () => {
        fetch("/api/open-url", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ url: "https://steamcommunity.com/dev/apikey" }) });
      });
    }
    const steamIdBtn = el("tnx-btn-get-steam-id");
    if (steamIdBtn) {
      steamIdBtn.addEventListener("click", () => {
        fetch("/api/open-url", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ url: "https://store.steampowered.com/account/" }) });
      });
    }
    const steamCreateBtn = el("tnx-btn-create-steam");
    if (steamCreateBtn) {
      steamCreateBtn.addEventListener("click", () => {
        fetch("/api/open-url", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ url: "https://store.steampowered.com/join/" }) });
      });
    }

    const syncSteamBtn = el("tnx-sync-steam");
    if (syncSteamBtn) {
      syncSteamBtn.addEventListener("click", async () => {
        const g = (state.trophies.data.games || []).find((x) => x.gameKey === state.trophies.pageGameKey);
        if (!g) return;
        syncSteamBtn.disabled = true;
        syncSteamBtn.textContent = "Sincronizando Steam...";
        const res = await fetch("/api/trophies/steam-sync", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ gameKey: g.gameKey, title: g.title, platform: g.platform, coverUrl: g.coverUrl })
        });
        const out = await res.json();
        if (res.ok) {
          state.trophies.data = out;
          toast(out.syncMessage || "Steam sincronizada!");
          renderTrophiesHub();
        } else {
          toast(out.syncMessage || out.error || "Não foi possível sincronizar", "err");
          syncSteamBtn.disabled = false;
          syncSteamBtn.textContent = "Sincronizar Steam";
        }
      });
    }

    host.querySelectorAll("[data-tnx-plat]").forEach((btn) => {
      btn.addEventListener("click", () => {
        state.trophies.platformFilter = btn.getAttribute("data-tnx-plat") || "all";
        renderTrophiesHub();
      });
    });

    const fetchCovBtn = el("tnx-fetch-covers");
    if (fetchCovBtn) {
      fetchCovBtn.addEventListener("click", async () => {
        fetchCovBtn.disabled = true;
        fetchCovBtn.textContent = "Buscando capas...";
        await fetch("/api/pc/fetch-missing-covers", { method: "POST" }).catch(() => {});
        await fetch("/api/cover/fetch-missing", { method: "POST" }).catch(() => {});
        toast("Busca de capas iniciada! Aguarde alguns segundos e clique em Conquistas novamente.");
        setTimeout(() => { loadAndRenderTrophies(); }, 2500);
      });
    }

    if (subTab === "game") {
      const g = games.find((x) => x.gameKey === state.trophies.pageGameKey) || games[0];
      if (g) {
        fetch(`/api/metadata?title=${encodeURIComponent(g.title)}&platform=${encodeURIComponent(g.platform || "")}`)
          .then((r) => r.json())
          .then((meta) => {
            const bg = el("tnx-hero-bg");
            const hero = meta && (meta.heroUrl || (meta.screenshots && meta.screenshots[0]));
            if (bg && hero) {
              g.heroUrl = hero;
              bg.style.backgroundImage = `url('${hero}')`;
            }
          })
          .catch(() => {});
      }
    }

    const saveSyncAllBtn = el("tnx-btn-save-sync-all");
    if (saveSyncAllBtn) {
      saveSyncAllBtn.addEventListener("click", async () => {
        const raUsername = (el("tnx-ra-user") ? el("tnx-ra-user").value : "").trim();
        const raApiKey = (el("tnx-ra-key") ? el("tnx-ra-key").value : "").trim();
        const steamApiKey = (el("tnx-steam-key") ? el("tnx-steam-key").value : "").trim();
        const steamId64 = (el("tnx-steam-id") ? el("tnx-steam-id").value : "").trim();
        saveSyncAllBtn.disabled = true;
        saveSyncAllBtn.textContent = "Iniciando sincronização...";
        const res = await fetch("/api/trophies/sync-all", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ raUsername, raApiKey, steamApiKey, steamId64 })
        });
        state.trophies.data = await res.json();
        renderTrophiesHub();
        pollSyncAllProgress();
      });
    }

    if (d.syncAllRunning) {
      setTimeout(() => { pollSyncAllProgress(); }, 1200);
    }

    const syncRaBtn = el("tnx-sync-ra");
    if (syncRaBtn) {
      syncRaBtn.addEventListener("click", async () => {
        const g = (state.trophies.data.games || []).find((x) => x.gameKey === state.trophies.pageGameKey);
        if (!g) return;
        syncRaBtn.disabled = true;
        syncRaBtn.textContent = "Sincronizando...";
        const res = await fetch("/api/trophies/ra-sync", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ gameKey: g.gameKey, title: g.title, platform: g.platform, coverUrl: g.coverUrl })
        });
        const out = await res.json();
        if (res.ok) {
          state.trophies.data = out;
          toast(out.syncMessage || "Sincronizado!");
          renderTrophiesHub();
        } else {
          toast(out.syncMessage || out.error || "Não foi possível sincronizar", "err");
          syncRaBtn.disabled = false;
          syncRaBtn.textContent = "Sincronizar RetroAchievements";
        }
      });
    }
  }

  async function pollSyncAllProgress() {
    if (state._syncPollTimer) return;
    state._syncPollTimer = setTimeout(async () => {
      state._syncPollTimer = null;
      try {
        const res = await fetch("/api/trophies/state");
        const data = await res.json();
        state.trophies.data = data;
        if (el("count-trophies")) el("count-trophies").textContent = (data.totalPoints || 0) + " pts";
        if (state.activeView === "trophies") renderTrophiesHub();
        if (data.syncAllRunning) pollSyncAllProgress();
      } catch { }
    }, 1200);
  }

  function startSplashParticles() {
    const canvas = el("startup-canvas");
    if (!canvas) return () => {};
    const ctx = canvas.getContext("2d");
    if (!ctx) return () => {};
    let alive = true;
    let rafId = 0;

    function resize() {
      canvas.width = window.innerWidth || 1280;
      canvas.height = window.innerHeight || 720;
    }
    resize();
    window.addEventListener("resize", resize);

    const stars = Array.from({ length: 85 }, () => ({
      x: Math.random(),
      y: Math.random() * 0.78,
      r: 0.7 + Math.random() * 1.7,
      speed: 0.00018 + Math.random() * 0.00045,
      alpha: 0.35 + Math.random() * 0.65,
      phase: Math.random() * Math.PI * 2,
      cyan: Math.random() > 0.55
    }));

    function draw(now) {
      if (!alive) return;
      const w = canvas.width;
      const h = canvas.height;
      ctx.clearRect(0, 0, w, h);
      for (let i = 0; i < stars.length; i++) {
        const s = stars[i];
        s.y -= s.speed;
        if (s.y < 0) {
          s.y = 0.78;
          s.x = Math.random();
        }
        const twinkle = 0.55 + 0.45 * Math.sin(now * 0.003 + s.phase);
        ctx.fillStyle = s.cyan
          ? `rgba(103, 232, 249, ${(s.alpha * twinkle).toFixed(2)})`
          : `rgba(226, 232, 240, ${(s.alpha * twinkle).toFixed(2)})`;
        ctx.beginPath();
        ctx.arc(s.x * w, s.y * h, s.r, 0, Math.PI * 2);
        ctx.fill();
      }
      rafId = requestAnimationFrame(draw);
    }
    rafId = requestAnimationFrame(draw);

    return () => {
      alive = false;
      if (rafId) cancelAnimationFrame(rafId);
      window.removeEventListener("resize", resize);
    };
  }

  function setBootProgress(pct, statusText, subText) {
    const clamped = Math.max(0, Math.min(100, Math.round(pct)));
    const fill = el("startup-bar-fill");
    const stEl = el("startup-status");
    const pctEl = el("startup-pct");
    const subEl = el("startup-substatus");
    if (fill) fill.style.width = clamped + "%";
    if (stEl && statusText) stEl.textContent = statusText;
    if (pctEl) pctEl.textContent = clamped + "% • v2.0.0";
    if (subEl && subText) subEl.textContent = subText;
  }

  async function initialBoot() {
    const stopSplashFx = startSplashParticles();
    try {
      setBootProgress(18, "Escaneando pastas, consoles e jogos...", "Inicializando motor interno...");
      let tries = 0;
      while (tries < 60) {
        tries++;
        const scanPct = Math.min(55, 18 + tries * 3);
        setBootProgress(scanPct, "Escaneando pastas, consoles e jogos...", "Verificando catálogo de consoles...");
        try {
          const bootRes = await fetch("/api/boot-status");
          if (bootRes.ok) {
            const bootData = await bootRes.json();
            if (bootData && bootData.initialScanDone) break;
          }
        } catch { }
        await new Promise((r) => setTimeout(r, 350));
      }
      setBootProgress(72, "Carregando biblioteca de jogos, núcleos e emuladores...", "Sincronizando emuladores...");
      await refreshState();
      if (state.settings && state.settings.torrentsRootFolder && (!state.games || state.games.length === 0)) {
        setBootProgress(80, "Escaneando pastas e consoles...", "Atualizando lista...");
        try {
          const scanData = await api("/api/scan", { method: "POST" });
          applyStateData(scanData);
        } catch { }
      }
      setBootProgress(90, "Carregando perfil e conquistas...", "Carregando troféus...");
      try {
        const res = await fetch("/api/trophies/state");
        const d = await res.json();
        state.trophies.data = d;
        updateSidebarUserCard();
      } catch { }
      renderAll();
      setBootProgress(100, "Biblioteca pronta!", "Concluído");
      await new Promise((resolve) => requestAnimationFrame(() => requestAnimationFrame(resolve)));
      await new Promise((r) => setTimeout(r, 180));
    } catch (err) {
      if (typeof console !== "undefined" && console.error) console.error("initialBoot error:", err);
      setBootProgress(100, "Erro ao carregar biblioteca: " + (err && err.message ? err.message : "falha"), "Erro");
    }
    const splash = el("startup-splash");
    if (splash) {
      splash.classList.add("fade-out");
      setTimeout(() => {
        stopSplashFx();
        splash.classList.add("hidden");
      }, 340);
    } else {
      stopSplashFx();
    }
  }

  function postWindowAction(action) {
    try {
      if (window.chrome && window.chrome.webview) {
        window.chrome.webview.postMessage(action);
      }
    } catch { }
  }

  function bindMacosWindowChrome() {
    const btnClose = el("btn-win-close");
    const btnMin = el("btn-win-min");
    const btnMax = el("btn-win-max");
    if (btnClose) btnClose.addEventListener("click", () => postWindowAction("win:close"));
    if (btnMin) btnMin.addEventListener("click", () => postWindowAction("win:min"));
    if (btnMax) btnMax.addEventListener("click", () => postWindowAction("win:max"));

    const dragTargets = [el("macos-header"), document.querySelector(".toolbar")];
    dragTargets.forEach((bar) => {
      if (!bar) return;
      bar.addEventListener("mousedown", (e) => {
        if (e.button !== 0) return;
        if (e.target && e.target.closest("button, input, select, a, kbd, .oe-size-slider, .spotlight-search")) return;
        postWindowAction("win:drag");
      });
      bar.addEventListener("dblclick", (e) => {
        if (e.target && e.target.closest("button, input, select, a, kbd, .oe-size-slider, .spotlight-search")) return;
        postWindowAction("win:max");
      });
    });
  }

  bindMacosWindowChrome();

  initialBoot();
})();
