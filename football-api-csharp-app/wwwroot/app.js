const state = {
  tab: "germany",
  league: "bl1",
  season: 2025,
  matchday: 34,
  search: "",
  status: "all",
  sort: "time",
  internationalView: "upcoming",
  germany: null,
  international: null,
  loading: false,
  favorites: new Set(JSON.parse(localStorage.getItem("footballFavorites") || "[]"))
};

const el = {
  refreshButton: document.querySelector("#refreshButton"),
  tabs: [...document.querySelectorAll("[data-tab]")],
  leagueSelect: document.querySelector("#leagueSelect"),
  seasonSelect: document.querySelector("#seasonSelect"),
  matchdayRange: document.querySelector("#matchdayRange"),
  matchdayLabel: document.querySelector("#matchdayLabel"),
  statusSelect: document.querySelector("#statusSelect"),
  sortSelect: document.querySelector("#sortSelect"),
  internationalView: document.querySelector("#internationalView"),
  searchInput: document.querySelector("#searchInput"),
  statusLine: document.querySelector("#statusLine"),
  fixtureList: document.querySelector("#fixtureList"),
  fixtureMeta: document.querySelector("#fixtureMeta"),
  statMatches: document.querySelector("#statMatches"),
  statFinished: document.querySelector("#statFinished"),
  statOpen: document.querySelector("#statOpen"),
  statLeader: document.querySelector("#statLeader"),
  nextKickoff: document.querySelector("#nextKickoff"),
  goalRichMatch: document.querySelector("#goalRichMatch"),
  sourceName: document.querySelector("#sourceName"),
  averageGoals: document.querySelector("#averageGoals"),
  topScoringTeam: document.querySelector("#topScoringTeam"),
  contentSplit: document.querySelector("#contentSplit"),
  matchHeading: document.querySelector("#matchHeading"),
  visibleCount: document.querySelector("#visibleCount"),
  matchGrid: document.querySelector("#matchGrid"),
  tableBody: document.querySelector("#tableBody"),
  tableMeta: document.querySelector("#tableMeta"),
  matchTemplate: document.querySelector("#matchTemplate"),
  dialog: document.querySelector("#matchDialog"),
  dialogContent: document.querySelector("#dialogContent")
};

const dateTime = new Intl.DateTimeFormat("de-AT", {
  weekday: "short",
  day: "2-digit",
  month: "2-digit",
  hour: "2-digit",
  minute: "2-digit",
  timeZone: "Europe/Vienna"
});

function text(value) {
  return String(value ?? "").replace(/[&<>"']/g, (char) => ({
    "&": "&amp;",
    "<": "&lt;",
    ">": "&gt;",
    '"': "&quot;",
    "'": "&#039;"
  })[char]);
}

function setStatus(message, tone = "neutral") {
  el.statusLine.textContent = message;
  el.statusLine.dataset.tone = tone;
}

function setLoading(isLoading) {
  state.loading = isLoading;
  document.body.classList.toggle("is-loading", isLoading);
  el.refreshButton.disabled = isLoading;
}

function saveFavorites() {
  localStorage.setItem("footballFavorites", JSON.stringify([...state.favorites]));
}

function formatKickoff(value) {
  if (!value) return "Termin offen";
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? "Termin offen" : dateTime.format(date);
}

function kickoffTime(match) {
  const date = new Date(match.startsAt || 0);
  return Number.isNaN(date.getTime()) ? Number.MAX_SAFE_INTEGER : date.getTime();
}

function scoreTotal(match) {
  if (!match.score) return -1;
  return match.score.split(":").reduce((sum, part) => sum + (Number.parseInt(part, 10) || 0), 0);
}

function allKnownMatches() {
  return [
    ...(state.germany?.matches || []),
    ...(state.international?.matches || [])
  ];
}

function activeMatches() {
  if (state.tab === "international") return state.international?.matches || [];
  if (state.tab === "favorites") return allKnownMatches().filter((match) => state.favorites.has(match.id));
  return state.germany?.matches || [];
}

function matchesForDisplay() {
  const term = state.search.trim().toLowerCase();
  const matches = activeMatches().filter((match) => {
    if (state.tab === "table") return false;
    if (state.status === "open" && match.isFinished) return false;
    if (state.status === "finished" && !match.isFinished) return false;
    if (!term) return true;

    return [
      match.homeTeam,
      match.awayTeam,
      match.leagueName,
      match.venue,
      match.round,
      match.source
    ].join(" ").toLowerCase().includes(term);
  });

  return [...matches].sort((a, b) => {
    if (state.sort === "league") {
      return `${a.leagueName}${a.homeTeam}`.localeCompare(`${b.leagueName}${b.homeTeam}`, "de");
    }

    if (state.sort === "goals") {
      return scoreTotal(b) - scoreTotal(a) || kickoffTime(a) - kickoffTime(b);
    }

    return kickoffTime(a) - kickoffTime(b);
  });
}

function renderLeagueOptions() {
  if (!state.germany) return;

  el.leagueSelect.innerHTML = "";
  for (const league of state.germany.leagues) {
    const option = document.createElement("option");
    option.value = league.id;
    option.textContent = `${league.name} (${league.country})`;
    el.leagueSelect.append(option);
  }

  el.leagueSelect.value = state.league;
  const selected = state.germany.leagues.find((league) => league.id === state.league);
  if (selected) {
    el.matchdayRange.max = selected.defaultMatchday;
    state.matchday = Math.min(state.matchday, selected.defaultMatchday);
    el.matchdayRange.value = state.matchday;
    el.matchdayLabel.textContent = state.matchday;
  }
}

function renderControlState() {
  const internationalMode = state.tab === "international";
  const tableMode = state.tab === "table";
  el.leagueSelect.disabled = internationalMode;
  el.seasonSelect.disabled = internationalMode;
  el.matchdayRange.disabled = internationalMode;
  el.internationalView.disabled = !internationalMode;
  el.statusSelect.disabled = tableMode;
  el.sortSelect.disabled = tableMode;
}

function renderStats() {
  const matches = matchesForDisplay();
  const table = state.germany?.table || [];
  const insights = state.germany?.insights;
  const finished = state.tab === "table" ? insights?.finishedMatches || 0 : matches.filter((match) => match.isFinished).length;
  const open = state.tab === "table" ? insights?.openMatches || 0 : matches.length - finished;

  el.statMatches.textContent = state.tab === "table" ? table.length : matches.length;
  el.statFinished.textContent = finished;
  el.statOpen.textContent = open;
  el.statLeader.textContent = table[0]?.shortName || insights?.leader || "-";
  el.nextKickoff.textContent = insights?.nextKickoff || "-";
  el.goalRichMatch.textContent = insights?.mostGoalsMatch || "-";
  el.sourceName.textContent = state.tab === "international" ? "TheSportsDB" : "OpenLigaDB";
  el.averageGoals.textContent = insights ? String(insights.averageGoals).replace(".", ",") : "-";
  el.topScoringTeam.textContent = insights?.topScoringTeam || "-";
}

function setImage(image, source, alt) {
  image.alt = alt;
  image.src = source || "";
  image.hidden = !source;
  image.addEventListener("error", () => {
    image.hidden = true;
  }, { once: true });
}

function renderFixtureStrip() {
  const matches = matchesForDisplay()
    .filter((match) => state.status === "finished" || !match.isFinished)
    .slice(0, 5);

  el.fixtureMeta.textContent = state.tab === "international"
    ? state.internationalView === "recent" ? "Letzte Ergebnisse" : "Naechste Spiele"
    : `${state.matchday}. Spieltag`;
  el.fixtureList.innerHTML = "";

  if (matches.length === 0) {
    el.fixtureList.innerHTML = `<p class="muted fixture-empty">Keine Ansetzung in dieser Auswahl.</p>`;
    return;
  }

  for (const match of matches) {
    const button = document.createElement("button");
    button.className = "fixture-item";
    button.type = "button";
    button.innerHTML = `
      <span>${text(formatKickoff(match.startsAt))}</span>
      <strong>${text(match.homeShortName || match.homeTeam)} - ${text(match.awayShortName || match.awayTeam)}</strong>
      <em>${text(match.score || match.leagueName)}</em>
    `;
    button.addEventListener("click", () => showDetails(match));
    el.fixtureList.append(button);
  }
}

function renderMatches() {
  const matches = matchesForDisplay();
  el.matchGrid.innerHTML = "";
  el.visibleCount.textContent = state.tab === "table" ? "Tabelle aktiv" : `${matches.length} sichtbar`;
  el.matchHeading.textContent = {
    germany: "Spielplan",
    international: state.internationalView === "recent" ? "Internationale Ergebnisse" : "Internationale Spiele",
    favorites: "Favoriten",
    table: "Tabellenansicht"
  }[state.tab];

  if (state.loading && matches.length === 0) {
    el.matchGrid.innerHTML = Array.from({ length: 4 }, () => `<article class="match-card skeleton"></article>`).join("");
    return;
  }

  for (const match of matches) {
    const node = el.matchTemplate.content.cloneNode(true);
    const favorite = node.querySelector(".favorite");
    const pill = node.querySelector(".pill");

    node.querySelector(".home-team").textContent = match.homeTeam;
    node.querySelector(".away-team").textContent = match.awayTeam;
    node.querySelector(".score").textContent = match.score || "vs";
    node.querySelector(".kickoff").textContent = formatKickoff(match.startsAt);
    node.querySelector(".venue").textContent = `${match.round || match.leagueName} / ${match.venue || "Stadion offen"}`;
    setImage(node.querySelector(".home-badge"), match.homeBadge, match.homeTeam);
    setImage(node.querySelector(".away-badge"), match.awayBadge, match.awayTeam);

    pill.textContent = match.isFinished ? "Beendet" : "Geplant";
    pill.classList.toggle("finished", match.isFinished);
    favorite.classList.toggle("is-active", state.favorites.has(match.id));
    favorite.setAttribute("aria-pressed", state.favorites.has(match.id) ? "true" : "false");

    favorite.addEventListener("click", () => {
      if (state.favorites.has(match.id)) state.favorites.delete(match.id);
      else state.favorites.add(match.id);
      saveFavorites();
      render();
    });

    node.querySelector(".details-button").addEventListener("click", () => showDetails(match));
    el.matchGrid.append(node);
  }

  if (matches.length === 0 && !state.loading) {
    const message = state.tab === "favorites"
      ? "Noch keine Favoriten markiert."
      : "Keine Spiele fuer diese Auswahl gefunden.";
    el.matchGrid.innerHTML = `<section class="empty-state"><strong>${message}</strong><span>Suche oder Filter anpassen.</span></section>`;
  }
}

function formBadge(letter) {
  const label = { S: "Sieg", U: "Unentschieden", N: "Niederlage" }[letter] || "-";
  return `<span class="form-dot ${letter.toLowerCase()}" title="${label}">${letter}</span>`;
}

function renderTable() {
  const table = state.germany?.table || [];
  el.tableBody.innerHTML = "";
  el.tableMeta.textContent = state.germany ? `${state.germany.selectedLeague.name} ${state.germany.season}` : "Live";

  for (const row of table) {
    const tr = document.createElement("tr");
    const form = row.form ? [...row.form].map(formBadge).join("") : `<span class="muted">-</span>`;
    tr.innerHTML = `
      <td>${row.position}</td>
      <td><button class="team-cell" type="button" data-team="${text(row.shortName || row.team)}"><img class="table-logo" src="${text(row.badge)}" alt="">${text(row.shortName || row.team)}</button></td>
      <td>${row.matches}</td>
      <td>${row.won}-${row.draw}-${row.lost}</td>
      <td><strong>${row.points}</strong> <span class="ppg">${String(row.pointsPerMatch).replace(".", ",")}/Sp</span></td>
      <td class="${row.goalDiff >= 0 ? "positive" : "negative"}">${row.goalDiff > 0 ? "+" : ""}${row.goalDiff}</td>
      <td><span class="form-list">${form}</span></td>
    `;
    el.tableBody.append(tr);
  }

  el.tableBody.querySelectorAll("[data-team]").forEach((button) => {
    button.addEventListener("click", () => {
      state.search = button.dataset.team || "";
      state.tab = "germany";
      el.searchInput.value = state.search;
      render();
    });
  });
}

function showDetails(match) {
  const goals = match.goals?.length
    ? match.goals.map((goal) => `<div class="goal"><strong>${goal.minute ?? "-"}'</strong><span>${text(goal.score)}</span><span>${text(goal.player)} / ${text(goal.note)}</span></div>`).join("")
    : `<p class="muted">Keine Torereignisse fuer dieses Spiel vorhanden.</p>`;
  const poster = match.poster ? `<img class="dialog-poster" src="${text(match.poster)}" alt="">` : "";

  el.dialogContent.innerHTML = `
    ${poster}
    <p class="eyebrow">${text(match.source)} / ${text(match.leagueName)}</p>
    <h2>${text(match.homeTeam)} gegen ${text(match.awayTeam)}</h2>
    <div class="dialog-teams">
      <img src="${text(match.homeBadge)}" alt="">
      <div class="dialog-score">${text(match.score || "vs")}</div>
      <img src="${text(match.awayBadge)}" alt="">
    </div>
    <div class="dialog-facts">
      <p><strong>Anstoss</strong><span>${text(formatKickoff(match.startsAt))}</span></p>
      <p><strong>Runde</strong><span>${text(match.round || "-")}</span></p>
      <p><strong>Stadion</strong><span>${text(match.venue || "offen")}</span></p>
    </div>
    ${match.video ? `<a class="video-link" href="${text(match.video)}" target="_blank" rel="noreferrer">Video oeffnen</a>` : ""}
    <div class="goal-list">${goals}</div>
  `;

  el.dialogContent.querySelectorAll("img").forEach((image) => {
    image.addEventListener("error", () => {
      image.hidden = true;
    }, { once: true });
  });
  el.dialog.showModal();
}

function render() {
  el.tabs.forEach((tab) => tab.classList.toggle("is-active", tab.dataset.tab === state.tab));
  el.contentSplit.classList.toggle("table-mode", state.tab === "table");
  renderControlState();
  renderStats();
  renderFixtureStrip();
  renderMatches();
  renderTable();
}

async function loadGermany() {
  const params = new URLSearchParams({
    league: state.league,
    season: String(state.season),
    matchday: String(state.matchday)
  });
  const response = await fetch(`/api/openliga?${params}`);
  if (!response.ok) throw new Error(`OpenLigaDB Fehler ${response.status}`);
  state.germany = await response.json();
  renderLeagueOptions();
}

async function loadInternational() {
  const response = await fetch(`/api/international?view=${state.internationalView}`);
  if (!response.ok) throw new Error(`TheSportsDB Fehler ${response.status}`);
  state.international = await response.json();
}

async function loadAll() {
  setLoading(true);
  setStatus("Daten werden geladen...");
  render();

  try {
    await Promise.all([loadGermany(), loadInternational()]);
    setStatus(`Aktualisiert: ${new Date().toLocaleTimeString("de-AT", { hour: "2-digit", minute: "2-digit" })}`, "success");
  } catch (error) {
    setStatus(error.message, "error");
  } finally {
    setLoading(false);
    render();
  }
}

async function reloadGermany(message) {
  setLoading(true);
  try {
    await loadGermany();
    setStatus(message, "success");
  } catch (error) {
    setStatus(error.message, "error");
  } finally {
    setLoading(false);
    render();
  }
}

async function reloadInternational(message) {
  setLoading(true);
  try {
    await loadInternational();
    setStatus(message, "success");
  } catch (error) {
    setStatus(error.message, "error");
  } finally {
    setLoading(false);
    render();
  }
}

el.tabs.forEach((tab) => {
  tab.addEventListener("click", () => {
    state.tab = tab.dataset.tab;
    render();
  });
});

el.leagueSelect.addEventListener("change", () => {
  state.league = el.leagueSelect.value;
  const selected = state.germany?.leagues.find((league) => league.id === state.league);
  state.matchday = selected?.defaultMatchday || 34;
  el.matchdayRange.value = state.matchday;
  el.matchdayLabel.textContent = state.matchday;
  reloadGermany("Liga aktualisiert.");
});

el.seasonSelect.addEventListener("change", () => {
  state.season = Number(el.seasonSelect.value);
  reloadGermany("Saison aktualisiert.");
});

el.matchdayRange.addEventListener("input", () => {
  state.matchday = Number(el.matchdayRange.value);
  el.matchdayLabel.textContent = state.matchday;
});

el.matchdayRange.addEventListener("change", () => {
  reloadGermany("Spieltag aktualisiert.");
});

el.statusSelect.addEventListener("change", () => {
  state.status = el.statusSelect.value;
  render();
});

el.sortSelect.addEventListener("change", () => {
  state.sort = el.sortSelect.value;
  render();
});

el.internationalView.addEventListener("change", () => {
  state.internationalView = el.internationalView.value;
  reloadInternational("Internationale Ansicht aktualisiert.");
});

el.searchInput.addEventListener("input", () => {
  state.search = el.searchInput.value;
  render();
});

el.refreshButton.addEventListener("click", loadAll);

loadAll();
