"use strict";

const $ = (id) => document.getElementById(id);
// Inside the app the page talks to WebView2. Opened from a browser (phone dashboard, Linux) it
// receives the same messages as server-sent events and is read-only.
const host = window.chrome && window.chrome.webview;
const DEMO = location.search.includes("demo");
const REMOTE = !host && !DEMO;
const send = (msg) => host && host.postMessage(JSON.stringify(msg));
if (REMOTE) document.documentElement.classList.add("remote");
const REPO = "https://github.com/Renato161997/titan-monitor";

const C = {
  liquid: "#22c3e6", pump: "#a58bff", fans: "#2ee6c5",
  cpu: "#6d8cff", gpu: "#4fd88a", ram: "#f07ab8", down: "#38bdf8", up: "#c084fc",
  ok: "#3ccf8e", warn: "#f0a43a", crit: "#f0524f",
};

const nf = (d) => new Intl.NumberFormat(LOCALE, { minimumFractionDigits: d, maximumFractionDigits: d });
const NF = [0, 1, 2, 3].map(nf);
const ok = (v) => v !== null && v !== undefined && !Number.isNaN(v);
const fmt = (v, d = 0) => (ok(v) ? NF[d].format(v) : "–");
const val = (v, unit, d = 0) => (ok(v) ? `${fmt(v, d)}<span class="unit">${unit}</span>` : "–");
const esc = (s) => String(s ?? "").replace(/[&<>"]/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" }[c]));
const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
// Network rates arrive in bit/s; totals in bytes.
function bits(v) {
  if (!ok(v)) return ["–", ""];
  const units = ["b/s", "kb/s", "Mb/s", "Gb/s"];
  let i = 0;
  while (v >= 1000 && i < units.length - 1) { v /= 1000; i++; }
  return [fmt(v, i === 0 || v >= 10 ? 0 : 1), units[i]];
}
const bitsHtml = (v) => { const [n, u] = bits(v); return u ? `${n}<span class="unit">${u}</span>` : n; };
const bitsText = (v) => bits(v).join(" ").trim();
function bytes(v) {
  if (!ok(v)) return "–";
  const units = ["B", "kB", "MB", "GB", "TB"];
  let i = 0;
  while (v >= 1000 && i < units.length - 1) { v /= 1000; i++; }
  return `${fmt(v, i < 2 || v >= 100 ? 0 : 1)} ${units[i]}`;
}
const time = (t) => new Date(t).toLocaleTimeString(LOCALE, { hour: "2-digit", minute: "2-digit", second: "2-digit" });

const state = {
  page: "panoramica",
  range: 900,
  tick: null,
  settings: null,
  update: null,
  repairing: false,
  hist: { t: [], cpu: [], gpu: [], liquid: [], pump: [], fans: [], cpuLoad: [], gpuLoad: [], cpuPower: [], gpuPower: [], ram: [], netDown: [], netUp: [] },
  seenAlerts: 0,
};
const HIST_KEYS = Object.keys(state.hist).filter((k) => k !== "t");
const MAX_POINTS = 3600;

/* ── Navigation ─────────────────────────────────── */
const TITLES = { panoramica: t("nav.overview"), grafici: t("nav.charts"), sensori: t("nav.sensors"), salute: t("nav.health"), sessioni: t("nav.sessions"), avvisi: t("nav.alerts"), impostazioni: t("nav.settings") };

function go(page) {
  if (!TITLES[page]) return;
  state.page = page;
  document.querySelectorAll("#nav button").forEach((b) => b.classList.toggle("on", b.dataset.page === page));
  document.querySelectorAll(".page").forEach((p) => p.classList.toggle("on", p.id === page));
  $("title").textContent = TITLES[page];
  $("range").hidden = page !== "grafici";
  $("searchBox").hidden = page !== "sensori";
  if (page === "avvisi") { state.seenAlerts = (state.tick?.alerts || []).length; renderAlertCount(); }
  if (page === "salute") renderHealth();
  if (page === "sessioni") renderSessions();
  render();
  requestAnimationFrame(() => charts.resize());
}

$("nav").addEventListener("click", (e) => {
  const b = e.target.closest("button");
  if (b) go(b.dataset.page);
});
$("range").addEventListener("click", (e) => {
  const b = e.target.closest("button");
  if (!b) return;
  state.range = +b.dataset.s;
  $("range").querySelectorAll("button").forEach((x) => x.classList.toggle("on", x === b));
  charts.update(true);
});
$("search").addEventListener("input", () => renderSensors());
$("howBtn").addEventListener("click", () => { $("howto").hidden = !$("howto").hidden; });
$("repoLink").addEventListener("click", (e) => { e.preventDefault(); send({ type: "open", url: REPO }); });
$("reportBtn").addEventListener("click", () => {
  send({ type: "report" });
  toast(t("toast.report"));
});

let toastTimer;
function toast(text) {
  const t = $("toast");
  t.textContent = text;
  t.classList.add("on");
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => t.classList.remove("on"), 1800);
}

/* ── Messages from the app ──────────────────────── */
function onMessage(msg) {
  switch (msg.type) {
    case "tick": onTick(msg); break;
    case "history": loadHistory(msg); break;
    case "settings":
      // The app resolves "auto" with the Windows language; reload when it differs from this page.
      // The Linux service has no health, sessions, alert engine or settings yet.
      if (msg.features) {
        const pages = { health: "salute", sessions: "sessioni", alerts: "avvisi", settings: "impostazioni" };
        for (const [f, page] of Object.entries(pages))
          document.querySelector(`nav button[data-page="${page}"]`).hidden = msg.features[f] === false;
      }
      if (!REMOTE && msg.lang && msg.lang !== LANG) { location.replace(`index.html?lang=${msg.lang}${location.search.includes("demo") ? "&demo" : ""}`); return; }
      state.settings = msg.settings;
      renderSettings();
      if (msg.saved) toast(t("toast.saved"));
      break;
    case "app":
      state.update = msg.update;
      state.repairing = !!msg.repairing;
      renderApp();
      break;
    case "nav": go(msg.page); break;
    case "health": state.health = msg; if (state.page === "salute") renderHealth(); break;
    case "sessions": state.sessions = msg; if (state.page === "sessioni") renderSessions(); break;
    case "discord": toast(msg.error || t("toast.discordOk")); break;
  }
}
if (host) host.addEventListener("message", (e) => onMessage(typeof e.data === "string" ? JSON.parse(e.data) : e.data));
if (REMOTE) {
  // EventSource reconnects by itself; the server sends the full state again on each connection.
  const events = new EventSource("api/events");
  events.onmessage = (e) => onMessage(JSON.parse(e.data));
  events.onerror = () => { $("hubState").textContent = t("remote.offline"); $("hubDot").className = "dot crit"; };
}

function loadHistory(h) {
  state.hist.t = h.t.slice();
  for (const k of HIST_KEYS) state.hist[k] = (h.series[k] || []).slice();
  charts.update(true);
  sparks.update();
}

function pushHistory(s) {
  const h = state.hist;
  if (h.t.length && s.t <= h.t[h.t.length - 1]) return;
  const add = {
    cpu: s.cpu.temp, gpu: s.gpu.temp, liquid: s.cooler.liquid, pump: s.cooler.pump, fans: s.cooler.fans,
    cpuLoad: s.cpu.load, gpuLoad: s.gpu.load, cpuPower: s.cpu.power, gpuPower: s.gpu.power, ram: s.ram.load,
    netDown: s.net?.down, netUp: s.net?.up,
  };
  h.t.push(s.t);
  for (const k of HIST_KEYS) h[k].push(ok(add[k]) ? add[k] : null);
  if (h.t.length > MAX_POINTS) for (const k in h) h[k].shift();
}

function onTick(s) {
  state.tick = s;
  pushHistory(s);
  render();
}

// A pump on a motherboard header with no Corsair hub ever seen: some other liquid cooler.
const corsair = (s) => s.hub.state !== "notfound" || !!s.hub.seen;
const coolerName = (s) => (corsair(s) ? s.hub.name : t("cooler.generic"));

// The cooler section is for PCs with a Corsair hub (now or in the past) or a pump on the board.
const hasCooler = (s) => s.hub.state !== "notfound" || ok(s.cooler.pump) || !!s.hub.seen;

function applyCooler(s) {
  const on = hasCooler(s);
  if (state.cooler === on) return;
  state.cooler = on;
  for (const id of ["coolerCard", "rpmCard", "trayRow", "fwRow"]) $(id).hidden = !on;
  for (const key of ["pumpMin", "liquidMax"]) {
    const row = $("rules").querySelector(`[data-key="${key}"]`);
    if (row) row.hidden = !on;
  }
  $("rulesHint").textContent = on ? t("rules.hint") : t("rules.hint10");
  charts.showSeries("liquid", on);
  requestAnimationFrame(() => charts.resize());
}

function render() {
  const s = state.tick;
  if (!s) return;
  applyCooler(s);
  renderChrome(s);
  if (state.page === "panoramica") renderOverview(s);
  if (state.page === "grafici") { charts.update(); renderFans(s); }
  if (state.page === "sensori") renderSensors();
  if (state.page === "avvisi") renderAlerts(s);
  if (state.page === "salute" && !state.healthDrawn) renderHealth();
  if (state.page === "sessioni") renderSessionsLive();
  if (state.page === "impostazioni") renderInfo(s);
  renderAlertCount();
}

/* ── Sidebar, header, banner ────────────────────── */
const HUB = {
  ok: [t("hub.ok"), "ok"],
  notfound: [t("hub.notfound"), "warn"],
  locked: [t("hub.locked"), "warn"],
  busy: [t("hub.busy"), "warn"],
  error: [t("hub.error"), "crit"],
};

const DRIVER = { ok: [t("drv.ok"), "ok"], notinstalled: [t("drv.notinstalled"), "warn"], stopped: [t("drv.stopped"), "warn"], unavailable: [t("drv.unavailable"), "warn"] };

function renderChrome(s) {
  const [label, cls] = state.cooler && corsair(s) ? HUB[s.hub.state] || HUB.notfound : DRIVER[s.driver] || DRIVER.ok;
  $("hubName").textContent = state.cooler ? coolerName(s) : s.hub.board || t("side.thisPc");
  $("hubState").textContent = label;
  $("hubDot").className = "dot " + cls;
  const ram = ok(s.ram.total) ? `${fmt(Math.round(s.ram.total))} GB RAM` : "";
  $("machine").textContent = [s.cpu.name, s.gpu.name, ram].filter(Boolean).join("  ·  ");
  $("driverBanner").hidden = s.driver === "ok" || state.page === "impostazioni";
  const busy = state.repairing;
  for (const id of ["repair", "repair2"]) {
    $(id).disabled = busy;
    $(id).innerHTML = busy ? `<span class="spin"></span>&nbsp; ${t("repairing")}` : t("repair");
  }
}

function renderAlertCount() {
  const n = Math.max(0, (state.tick?.alerts || []).length - state.seenAlerts);
  $("alertCount").hidden = n === 0 || state.page === "avvisi";
  $("alertCount").textContent = n;
}

/* ── Overview ───────────────────────────────────── */
function level(v, warn, crit) {
  if (!ok(v)) return "";
  return v >= crit ? "crit" : v >= warn ? "warn" : "ok";
}

function renderOverview(s) {
  const cfg = state.settings || { liquidMax: 45, pumpMin: 600, cpuMax: 95, gpuMax: 85 };
  const hubOk = s.hub.state === "ok";

  $("coolerName").textContent = coolerName(s);
  const lq = level(s.cooler.liquid, cfg.liquidMax - 5, cfg.liquidMax);
  const pumpLow = ok(s.cooler.pump) && s.cooler.pump < cfg.pumpMin;
  const chip = $("coolerChip");
  if (pumpLow) { chip.className = "chip crit"; chip.textContent = t("chip.pumpSlow"); }
  else if (hubOk) {
    chip.className = "chip " + (lq === "crit" ? "crit" : lq === "warn" ? "warn" : "ok");
    chip.textContent = lq === "crit" ? t("chip.liquidHot") : lq === "warn" ? t("chip.liquidWarm") : t("chip.ok");
  } else if (corsair(s)) { chip.className = "chip warn"; chip.textContent = (HUB[s.hub.state] || HUB.notfound)[0]; }
  else { chip.className = "chip ok"; chip.textContent = t("chip.boardPump"); }

  $("liquid").innerHTML = ok(s.cooler.liquid) ? val(s.cooler.liquid, "°C", 1) : `<span class="na">${t("cooler.na")}</span>`;
  $("liquid").style.color = lq === "crit" ? C.crit : lq === "warn" ? C.warn : "";
  $("liquidNote").hidden = hubOk || !corsair(s);

  $("pump").innerHTML = val(s.cooler.pump, "rpm");
  $("pump").style.color = pumpLow ? C.crit : "";
  $("pumpSrc").textContent = !ok(s.cooler.pump) ? t("pump.none")
    : s.hub.pumpSource === "hub" ? t("pump.hub") : t("pump.header", s.hub.pumpSource);
  $("fansAvg").innerHTML = val(s.cooler.fans, "rpm");
  const hubFans = s.fans.filter((f) => f.source === "hub").length;
  $("fansSrc").textContent = hubFans ? t("fans.avg", hubFans) : corsair(s) ? t("fans.needHub") : t("fans.na");

  renderComponent($("cpuCard"), "CPU", s.cpu.name, s.cpu.temp, cfg.cpuMax, C.cpu, [
    [t("comp.load"), s.cpu.load, "%", 0, 100],
    [t("comp.clock"), ok(s.cpu.clock) ? s.cpu.clock / 1000 : null, "GHz", 2, 5.5],
    [t("comp.power"), s.cpu.power, "W", 1, 160],
    [t("comp.voltage"), s.cpu.voltage, "V", 3, null],
  ]);
  renderComponent($("gpuCard"), "GPU", s.gpu.name, s.gpu.temp, cfg.gpuMax, C.gpu, [
    [t("comp.load"), s.gpu.load, "%", 0, 100],
    [t("comp.clock"), s.gpu.clock, "MHz", 0, 3000],
    [t("comp.power"), s.gpu.power, "W", 0, 250],
    [t("comp.fan"), s.gpu.fan, "rpm", 0, 3500],
  ]);

  const r = s.ram;
  $("ramUsed").innerHTML = ok(r.used) ? `${fmt(r.used, 1)}<span class="unit">GB</span>` : "–";
  $("ramHint").textContent = ok(r.total) ? t("mem.of", fmt(r.total, 0)) : "";
  $("ramBar").style.width = ok(r.load) ? r.load + "%" : "0";
  $("ramFree").textContent = ok(r.total) && ok(r.used) ? t("mem.free", fmt(r.total - r.used, 1)) : "";
  $("ramLoad").textContent = ok(r.load) ? `${fmt(r.load)}%` : "";

  renderNet(s);

  $("diskHint").textContent = s.disks.length ? t("disks.count", s.disks.length) : "";
  $("disks").innerHTML = s.disks.length ? s.disks.map((d) => `
    <div class="disk">
      <div class="n">${esc(d.name)}</div>
      <div class="t" style="color:${ok(d.temp) && d.temp >= 60 ? C.warn : ""}">${val(d.temp, "°C")}</div>
      <div class="u"><div class="bar"><i style="width:${ok(d.used) ? d.used : 0}%;background:var(--cpu)"></i></div>${ok(d.used) ? fmt(d.used) + "%" : "–"}</div>
    </div>`).join("") : `<div class="empty">${t("disks.none")}</div>`;

  sparks.update();
  netSpark.update();
}

function renderNet(s) {
  const n = s.net || {};
  $("netDown").innerHTML = bitsHtml(n.down);
  $("netUp").innerHTML = bitsHtml(n.up);
  $("netHint").textContent = n.name ? [n.name, n.kind && t("kind." + n.kind), ok(n.link) ? bitsText(n.link) : ""].filter((x, i, a) => x && a.indexOf(x) === i).join(" · ") : t("net.none");
  $("netTotal").textContent = n.name ? t("net.total", bytes(n.rx), bytes(n.tx)) : "";
}

const GAUGE_SWEEP = 240;
function arc(cx, cy, r, from, to) {
  const p = (a) => [cx + r * Math.cos((a - 90) * Math.PI / 180), cy + r * Math.sin((a - 90) * Math.PI / 180)];
  const [x1, y1] = p(from), [x2, y2] = p(to);
  return `M${x1.toFixed(2)} ${y1.toFixed(2)}A${r} ${r} 0 ${to - from > 180 ? 1 : 0} 1 ${x2.toFixed(2)} ${y2.toFixed(2)}`;
}

function renderComponent(el, kind, name, temp, max, color, rows) {
  if (!el.dataset.built) {
    el.dataset.built = "1";
    el.innerHTML = `
      <div class="card-head"><h2>${kind}</h2><span class="hint" data-k="name"></span></div>
      <div class="comp">
        <div class="gauge">
          <svg viewBox="0 0 168 150">
            <path d="${arc(84, 84, 66, -GAUGE_SWEEP / 2, GAUGE_SWEEP / 2)}" stroke="#1f252d" stroke-width="12" fill="none" stroke-linecap="round"/>
            <path data-k="arc" stroke-width="12" fill="none" stroke-linecap="round"/>
          </svg>
          <div class="read"><div class="v" data-k="temp"></div><div class="l">${t("comp.temp")}</div></div>
        </div>
        <div class="rows">${rows.map((_, i) => `
          <div class="row">
            <div class="top-line"><span class="k" data-k="k${i}"></span><span class="val" data-k="v${i}"></span></div>
            <div class="bar" data-k="b${i}"><i style="background:${color}"></i></div>
          </div>`).join("")}
        </div>
      </div>`;
  }
  const q = (k) => el.querySelector(`[data-k="${k}"]`);
  q("name").textContent = name || "";
  const lv = level(temp, max - 10, max);
  const tone = lv === "crit" ? C.crit : lv === "warn" ? C.warn : color;
  q("temp").innerHTML = val(temp, "°C", 0);
  const path = q("arc");
  if (ok(temp)) {
    const frac = clamp(temp / 100, 0.001, 1);
    path.setAttribute("d", arc(84, 84, 66, -GAUGE_SWEEP / 2, -GAUGE_SWEEP / 2 + GAUGE_SWEEP * frac));
    path.setAttribute("stroke", tone);
  } else path.removeAttribute("d");
  rows.forEach(([k, v, unit, d, scale], i) => {
    q("k" + i).textContent = k;
    q("v" + i).innerHTML = val(v, unit, d);
    const bar = q("b" + i);
    bar.style.visibility = scale ? "" : "hidden";
    if (scale) bar.firstElementChild.style.width = ok(v) ? clamp(v / scale * 100, 0, 100) + "%" : "0";
  });
}

/* ── Charts (uPlot) ─────────────────────────────── */
const axis = (unit) => ({
  stroke: "#6f7886", grid: { stroke: "#1b2027", width: 1 }, ticks: { show: false },
  font: "11px Segoe UI", size: typeof unit === "function" ? 64 : 46,
  values: (u, vals) => vals.map((v) => (typeof unit === "function" ? unit(v) : fmt(v) + unit)),
});
const show = (s, v) => (s.format ? s.format(v) : `${fmt(v, s.d)} ${s.unit}`);
const hhmm = (sec) => new Date(sec * 1000).toLocaleTimeString(LOCALE, { hour: "2-digit", minute: "2-digit" });
const timeAxis = {
  stroke: "#6f7886", grid: { show: false }, ticks: { show: false }, font: "11px Segoe UI", space: 90, size: 28,
  values: (u, vals) => vals.map(hhmm),
};

function tooltip(u, el, series) {
  let tip = el.querySelector(".tip");
  if (!tip) { tip = document.createElement("div"); tip.className = "tip"; el.appendChild(tip); }
  const i = u.cursor.idx;
  if (i == null) { tip.hidden = true; return; }
  const rows = series.filter((s, k) => u.series[k + 1].show && ok(u.data[k + 1][i]))
    .map((s) => `<div><i style="background:${s.color}"></i>${s.label} <b>${show(s, u.data[series.indexOf(s) + 1][i])}</b></div>`);
  if (!rows.length) { tip.hidden = true; return; }
  tip.hidden = false;
  tip.innerHTML = `<div class="when">${time(u.data[0][i] * 1000)}</div>${rows.join("")}`;
  const left = u.cursor.left + 60, w = tip.offsetWidth;
  tip.style.left = (left + w + 20 > el.clientWidth ? left - w - 24 : left + 14) + "px";
  tip.style.top = Math.max(0, u.cursor.top - 10) + "px";
}

function makeChart(id, legendId, series, unitAxis, yRange) {
  const el = $(id);
  const plot = new uPlot({
    width: el.clientWidth || 600, height: el.clientHeight || 260,
    padding: [10, 8, 0, 0],
    cursor: { y: false, points: { size: 7 }, drag: { x: false, y: false } },
    legend: { show: false },
    scales: { x: { time: true }, y: { range: yRange } },
    axes: [timeAxis, axis(unitAxis)],
    series: [{}, ...series.map((s) => ({
      label: s.label, stroke: s.color, width: 2, spanGaps: false,
      fill: s.fill ? s.color + "14" : undefined, points: { show: false },
    }))],
    hooks: { setCursor: [(u) => tooltip(u, el, series)] },
  }, [[], ...series.map(() => [])], el);
  const lg = $(legendId);
  lg.innerHTML = series.map((s, i) => `<button data-i="${i}"><i style="background:${s.color}"></i>${s.label} <b data-cur></b></button>`).join("");
  lg.addEventListener("click", (e) => {
    const b = e.target.closest("button");
    if (!b) return;
    const k = +b.dataset.i + 1;
    plot.setSeries(k, { show: !plot.series[k].show });
    b.classList.toggle("off", !plot.series[k].show);
  });
  return { el, plot, series, lg };
}

const charts = {
  list: null,
  init() {
    this.list = [
      makeChart("chTemp", "lgTemp", [
        { key: "liquid", label: t("cooler.liquid"), color: C.liquid, unit: "°C", d: 1, fill: true },
        { key: "cpu", label: "CPU", color: C.cpu, unit: "°C", d: 0 },
        { key: "gpu", label: "GPU", color: C.gpu, unit: "°C", d: 0 },
      ], "°", (u, lo, hi) => [Math.max(0, Math.floor((lo ?? 20) / 5) * 5 - 5), Math.ceil((hi ?? 60) / 5) * 5 + 5]),
      makeChart("chRpm", "lgRpm", [
        { key: "pump", label: t("cooler.pump"), color: C.pump, unit: "rpm", d: 0 },
        { key: "fans", label: t("ch.fans"), color: C.fans, unit: "rpm", d: 0 },
      ], "", (u, lo, hi) => [0, Math.ceil(((hi ?? 1000) * 1.15) / 500) * 500]),
      makeChart("chLoad", "lgLoad", [
        { key: "cpuLoad", label: t("ch.cpuLoad"), color: C.cpu, unit: "%", d: 0 },
        { key: "gpuLoad", label: t("ch.gpuLoad"), color: C.gpu, unit: "%", d: 0 },
        { key: "ram", label: "RAM", color: C.ram, unit: "%", d: 0 },
      ], "%", () => [0, 100]),
      makeChart("chNet", "lgNet", [
        { key: "netDown", label: t("net.down"), color: C.down, format: bitsText, fill: true },
        { key: "netUp", label: t("net.up"), color: C.up, format: bitsText },
      ], bitsText, (u, lo, hi) => [0, Math.max(1e6, (hi ?? 0) * 1.15)]),
    ];
    new ResizeObserver(() => this.resize()).observe(document.querySelector(".scroll"));
  },
  window() {
    const h = state.hist;
    const from = h.t.length ? h.t[h.t.length - 1] - state.range * 1000 : 0;
    let i = 0;
    while (i < h.t.length && h.t[i] < from) i++;
    return i;
  },
  update(force) {
    if (!this.list || (state.page !== "grafici" && !force)) return;
    const h = state.hist, start = this.window();
    const xs = h.t.slice(start).map((t) => t / 1000);
    for (const c of this.list) {
      c.plot.setData([xs, ...c.series.map((s) => h[s.key].slice(start))]);
      c.series.forEach((s, i) => {
        const last = h[s.key][h[s.key].length - 1];
        c.lg.children[i].querySelector("[data-cur]").textContent = ok(last) ? show(s, last) : "–";
      });
    }
  },
  showSeries(key, on) {
    for (const c of this.list || []) {
      const i = c.series.findIndex((s) => s.key === key);
      if (i < 0) continue;
      c.plot.setSeries(i + 1, { show: on });
      c.lg.children[i].hidden = !on;
    }
  },
  resize() {
    if (!this.list) return;
    for (const c of this.list) if (c.el.clientWidth) c.plot.setSize({ width: c.el.clientWidth, height: c.el.clientHeight });
    sparks.resize();
    netSpark.resize();
  },
};

const netSpark = {
  plot: null,
  init() {
    const el = $("netSpark");
    this.el = el;
    this.plot = new uPlot({
      width: el.clientWidth || 400, height: el.clientHeight || 120,
      padding: [6, 0, 0, 0],
      cursor: { show: false }, legend: { show: false },
      scales: { x: { time: true }, y: { range: (u, lo, hi) => [0, Math.max(1e5, (hi ?? 0) * 1.15)] } },
      axes: [{ show: false }, { show: false }],
      series: [{},
        { stroke: C.down, width: 2, fill: C.down + "1f", points: { show: false }, paths: uPlot.paths.spline() },
        { stroke: C.up, width: 1.5, points: { show: false }, paths: uPlot.paths.spline() },
      ],
    }, [[], [], []], el);
  },
  update() {
    if (!this.plot || state.page !== "panoramica") return;
    const h = state.hist;
    const from = h.t.length ? h.t[h.t.length - 1] - 300000 : 0;
    let i = 0;
    while (i < h.t.length && h.t[i] < from) i++;
    this.plot.setData([h.t.slice(i).map((t) => t / 1000), h.netDown.slice(i), h.netUp.slice(i)]);
  },
  resize() {
    if (this.plot && this.el.clientWidth) this.plot.setSize({ width: this.el.clientWidth, height: this.el.clientHeight });
  },
};

const sparks = {
  plot: null,
  init() {
    const el = $("coolerSpark");
    this.el = el;
    this.plot = new uPlot({
      width: el.clientWidth || 400, height: el.clientHeight || 150,
      padding: [6, 0, 0, 0],
      cursor: { show: false }, legend: { show: false },
      scales: {
        x: { time: true },
        y: { range: (u, lo, hi) => [Math.floor((lo ?? 0) - 2), Math.ceil((hi ?? 1) + 2)] },
        r: { range: (u, lo, hi) => [(lo ?? 0) * 0.85, (hi ?? 1) * 1.15] },
      },
      axes: [{ show: false }, { show: false }, { show: false, scale: "r" }],
      series: [{},
        { stroke: C.liquid, width: 2, fill: C.liquid + "1f", points: { show: false }, paths: uPlot.paths.spline() },
        { stroke: C.pump + "aa", width: 1.5, scale: "r", points: { show: false }, paths: uPlot.paths.spline() },
      ],
    }, [[], [], []], el);
  },
  update() {
    if (!this.plot || state.page !== "panoramica") return;
    const h = state.hist;
    const from = h.t.length ? h.t[h.t.length - 1] - 900000 : 0;
    let i = 0;
    while (i < h.t.length && h.t[i] < from) i++;
    // About one point every 3 px: smoother line, less work.
    const step = Math.max(1, Math.ceil((h.t.length - i) / Math.max(60, this.el.clientWidth / 3)));
    const pick = (arr) => {
      const out = [];
      for (let j = i; j < arr.length; j += step) {
        const part = arr.slice(j, j + step).filter(ok);
        out.push(part.length ? part.reduce((a, b) => a + b, 0) / part.length : null);
      }
      return out;
    };
    const xs = []; for (let j = i; j < h.t.length; j += step) xs.push(h.t[j] / 1000);
    const liquid = pick(h.liquid), cpu = pick(h.cpu), pump = pick(h.pump);
    const kind = liquid.some(ok) ? "liquid" : cpu.some(ok) ? "cpu" : "";
    if (this.kind !== kind) {
      this.kind = kind;
      const color = kind === "cpu" ? C.cpu : C.liquid;
      this.plot.series[1].stroke = () => color;
      this.plot.series[1].fill = () => color + "1f";
      $("sparkMain").hidden = !kind;
      $("sparkMain").innerHTML = `<i style="background:${color}"></i>${kind === "cpu" ? "CPU" : t("cooler.liquid")}`;
    }
    const main = kind === "liquid" ? liquid : kind === "cpu" ? cpu : liquid;
    this.plot.setData([xs, main, pump]);
    const vals = main.filter(ok), pv = pump.filter(ok);
    $("sparkRange").textContent = vals.length
      ? t("spark.temp", fmt(Math.min(...vals), 1), fmt(Math.max(...vals), 1))
      : pv.length ? t("spark.pump", fmt(Math.min(...pv)), fmt(Math.max(...pv))) : "";
  },
  resize() {
    if (this.plot && this.el.clientWidth) this.plot.setSize({ width: this.el.clientWidth, height: this.el.clientHeight });
  },
};

function renderFans(s) {
  const fans = s.fans.slice().sort((a, b) => (a.source === b.source ? 0 : a.source === "hub" ? -1 : 1));
  $("fanList").innerHTML = `<div class="card-head"><h2>${t("fans.title")}</h2><span class="hint">${fans.length}</span></div>` +
    (fans.length ? fans.map((f) => `
      <div class="fan"><div><div>${esc(f.name)}</div><div class="src">${t("src." + f.source)}</div></div>
      <div class="r">${val(f.rpm, "rpm")}</div></div>`).join("") : `<div class="empty">${t("fans.none")}</div>`);
}

/* ── Sensors ────────────────────────────────────── */
function renderSensors() {
  const s = state.tick;
  if (!s) return;
  const q = $("search").value.trim().toLowerCase();
  // Group keys from the app: cpu, gpu, mem, board, hub, error, disk:<name>, net:<name>.
  const groups = new Map();
  const add = (key, l, v, u) => {
    const [kind, name] = key.split(/:(.*)/s);
    const title = name !== undefined ? t("grp." + kind, name) : t("grp." + kind);
    if (q && !(`${title} ${l}`.toLowerCase().includes(q))) return;
    if (!groups.has(key)) groups.set(key, { kind, title, rows: [] });
    groups.get(key).rows.push([l, v, u]);
  };
  if (state.cooler) {
    add("cooling", t("cooler.liquid"), s.cooler.liquid, "°C");
    add("cooling", t("cooler.pump"), s.cooler.pump, "rpm");
    add("cooling", t("sens.fansAvg"), s.cooler.fans, "rpm");
  }
  for (const f of s.fans) add(f.source === "hub" ? "fansHub" : "fansBoard", f.name, f.rpm, "rpm");
  for (const d of s.details) add(d.g, d.l, d.v, d.u);
  const ORDER = ["cooling", "cpu", "gpu", "mem", "board", "fansBoard", "hub", "fansHub", "net", "disk", "error"];
  const order = (g) => { const i = ORDER.indexOf(g.kind); return i < 0 ? ORDER.length : i; };
  const html = [...groups.values()].sort((a, b) => order(a) - order(b)).map(({ title: g, rows }) => `
    <article class="card"><h2>${esc(g)}</h2>${rows.map(([l, v, u]) => {
      const d = u === "°C" || u === "W" || u === "GB" ? 1 : u === "V" ? 3 : 0;
      const text = u === "Mb/s" ? bitsText(ok(v) ? v * 1e6 : null) : ok(v) ? fmt(v, d) + " " + esc(u) : "–";
      return `<div class="kv"><span>${esc(l)}</span><b>${text}</b></div>`;
    }).join("")}</article>`).join("");
  $("sensorCols").innerHTML = html || `<div class="empty">${esc(t("sens.none", q))}</div>`;
}

/* ── Cooling health ─────────────────────────────── */
const DATE = (ms) => new Date(ms).toLocaleDateString(LOCALE, { day: "numeric", month: "short", year: "numeric" });
const signed = (v, d = 1) => (v > 0 ? "+" : v < 0 ? "−" : "") + fmt(Math.abs(v), d);

function trendSvg(values, color) {
  const pts = values.map((v, i) => [i, v]).filter(([, v]) => ok(v));
  if (pts.length < 2) return "";
  const ys = pts.map(([, v]) => v), lo = Math.min(...ys), hi = Math.max(...ys), span = hi - lo || 1;
  const x = (i) => (i / (values.length - 1)) * 100, y = (v) => 46 - ((v - lo) / span) * 40;
  const d = pts.map(([i, v], k) => `${k ? "L" : "M"}${x(i).toFixed(1)} ${y(v).toFixed(1)}`).join("");
  const dots = pts.map(([i, v]) => `<circle cx="${x(i).toFixed(1)}" cy="${y(v).toFixed(1)}" r="1.6" fill="${color}"/>`).join("");
  return `<svg viewBox="0 0 100 50" preserveAspectRatio="none"><path d="${d}" fill="none" stroke="${color}" stroke-width="1.6" vector-effect="non-scaling-stroke"/>${dots}</svg>`;
}

function renderHealth() {
  const h = state.health, grid = $("healthGrid");
  if (!h) { grid.innerHTML = ""; return; }
  state.healthDrawn = true;
  const title = t(h.kind === "air" ? "h.title.air" : "h.title.liquid");
  const chip = { ok: ["ok", t("h.ok")], warn: ["warn", t("h.warn")], collecting: ["", t("h.learning")], waiting: ["", t("h.wait")] }[h.status] || ["", ""];
  let body = "";
  if (h.kind === "none") body = `<p>${t("h.none")}</p>`;
  else if (h.status === "collecting") {
    body = `<p>${t("h.collecting", h.needed, h.baselineMinutes)}</p>
      <div class="progress"><i style="width:${clamp(h.baselineMinutes / h.needed * 100, 2, 100)}%"></i></div>`;
  }
  const head = `<article class="card s12"><div class="health-head"><div><h2>${title}</h2><p>${t("h.intro")}</p>${body}</div>
    <span class="chip ${chip[0]}">${chip[1]}</span></div></article>`;

  const ref = t(h.ambient ? "h.room" : "h.idle");
  const metrics = (h.metrics || []).map((m) => {
    const pump = m.key === "pump";
    const name = t("h." + m.key), desc = t("h." + m.key + "Desc", ref);
    const v = (x) => (pump ? val(x, "rpm") : val(x, t("h.per100"), 1));
    let delta = "";
    if (ok(m.delta)) {
      delta = pump ? t("h.pumpDelta", signed(m.delta, 0))
        : Math.abs(m.delta) < 0.5 ? t("h.deltaSame")
        : t(m.delta > 0 ? "h.deltaUp" : "h.deltaDown", fmt(Math.abs(m.delta), 1), fmt(h.power));
    } else if (m.status === "waiting") delta = t("h.waiting");
    const color = m.status === "warn" ? C.warn : pump ? C.pump : C.liquid;
    const st = m.status === "warn" ? ["warn", t("h.warn")] : m.status === "ok" ? ["ok", t("h.ok")] : ["", t("h.wait")];
    return `<article class="card s${(h.metrics.length === 3 ? 4 : 6)} metric">
      <div class="card-head"><h2>${name}</h2><span class="chip ${st[0]}">${st[1]}</span></div>
      <div class="d">${desc}</div>
      <div class="vals"><div><div class="label">${t("h.ref")}</div><b>${v(m.base)}</b></div><div><div class="label">${t("h.now")}</div><b>${v(m.now)}</b></div></div>
      <div class="delta ${m.status === "warn" ? "warn" : ""}">${delta}</div>
      <div class="trend">${trendSvg(m.weekly || [], color)}</div>
    </article>`;
  }).join("");

  const foot = h.kind !== "none" ? `<article class="card s12"><div class="health-foot">
      <div>${t(h.ambient ? "h.source.room" : "h.source.idle")} ${h.baselineMinutes >= h.needed ? t("h.since", DATE(h.baselineStart), h.baselineMinutes) : ""} ${t("h.resetHint")}</div>
      <button class="btn" id="healthReset">${t("h.reset")}</button></div></article>` : "";
  grid.innerHTML = head + (h.status === "collecting" ? "" : metrics) + foot;
  const btn = $("healthReset");
  if (btn) btn.addEventListener("click", () => {
    if (btn.dataset.armed) { send({ type: "health", action: "reset" }); btn.disabled = true; return; }
    btn.dataset.armed = "1"; btn.textContent = t("h.confirm"); btn.classList.add("primary");
    setTimeout(() => { if (btn.isConnected) { delete btn.dataset.armed; btn.textContent = t("h.reset"); btn.classList.remove("primary"); } }, 4000);
  });
}

/* ── Gaming sessions ────────────────────────────── */
const DUR = (min) => (min >= 60 ? `${Math.floor(min / 60)} h ${String(min % 60).padStart(2, "0")} min` : `${min} min`);
const WHEN = (ms) => new Date(ms).toLocaleString(LOCALE, { weekday: "short", day: "numeric", month: "short", hour: "2-digit", minute: "2-digit" });

function cmpChip(label, now, prev, d = 0) {
  if (!ok(now) || !ok(prev)) return "";
  const diff = now - prev;
  if (Math.abs(diff) < (d ? 1 : 2)) return "";
  return `<span class="chip ${diff >= 3 ? "warn" : diff <= -3 ? "ok" : ""}">${label} ${signed(diff, d)} °C</span>`;
}

function renderSessions() {
  const s = state.sessions;
  if (!s) return;
  renderSessionsLive();
  const list = s.list || [];
  const cards = list.map((g) => {
    const p = g.prev;
    const cmp = p ? [cmpChip(t("s.cpu"), g.cpuMax, p.cpuMax), cmpChip(t("s.gpu"), g.gpuMax, p.gpuMax), cmpChip(t("s.liquid"), g.liquidMax, p.liquidMax, 1)].join("") : "";
    const power = [ok(g.cpuPower) ? `CPU ${fmt(g.cpuPower)} W` : "", ok(g.gpuPower) ? `GPU ${fmt(g.gpuPower)} W` : ""].filter(Boolean).join(" · ");
    return `<article class="card session">
      <div class="card-head"><div><h2>${esc(g.name)}</h2><div class="when">${WHEN(g.start)}</div></div><div class="dur">${DUR(g.minutes)}</div></div>
      <div class="nums">
        <div class="num"><div class="label">${t("s.cpu")}</div><b>${val(g.cpuMax, "°C")}</b><small>${ok(g.cpuAvg) ? t("s.avg", fmt(g.cpuAvg) + " °C") : ""}</small></div>
        <div class="num"><div class="label">${t("s.gpu")}</div><b>${val(g.gpuMax, "°C")}</b><small>${ok(g.hotMax) ? t("s.hot", fmt(g.hotMax) + " °C") : ok(g.gpuAvg) ? t("s.avg", fmt(g.gpuAvg) + " °C") : ""}</small></div>
        <div class="num"><div class="label">${t("s.liquid")}</div><b>${val(g.liquidMax, "°C", 1)}</b><small>${ok(g.liquidAvg) ? t("s.avg", fmt(g.liquidAvg, 1) + " °C") : ""}</small></div>
        <div class="num"><div class="label">${t("s.power")}</div><b>${val(ok(g.cpuPower) || ok(g.gpuPower) ? (g.cpuPower || 0) + (g.gpuPower || 0) : null, "W")}</b><small>${power}</small></div>
      </div>
      ${p ? `<div class="cmp">${cmp || `<span class="chip">${t("s.same")}</span>`}<span class="chip">${t("s.vsLast")}</span></div>` : ""}
    </article>`;
  }).join("");
  $("sessionList").innerHTML = `<div id="sessionLive"></div>` +
    (cards ? `<div class="sessions">${cards}</div>` : `<div class="card"><div class="empty">${t("s.none")}</div></div>`);
  renderSessionsLive();
}

function renderSessionsLive() {
  const el = $("sessionLive"), a = state.sessions?.active;
  if (!el) return;
  el.innerHTML = a ? `<div class="live"><i class="dot"></i>${esc(t("s.live", a.name, DUR(Math.max(1, Math.round((Date.now() - a.start) / 60000)))))}</div>` : "";
}

/* ── Alerts ─────────────────────────────────────── */
const RULES = [
  { key: "pumpMin", title: t("rule.pump"), desc: t("rule.pumpDesc"), unit: "rpm", step: 50, min: 0, max: 5000, now: (s) => s.cooler.pump, d: 0 },
  { key: "liquidMax", title: t("rule.liquid"), desc: t("rule.above"), unit: "°C", step: 1, min: 25, max: 70, now: (s) => s.cooler.liquid, d: 1 },
  { key: "cpuMax", title: t("rule.cpu"), desc: t("rule.above"), unit: "°C", step: 1, min: 50, max: 110, now: (s) => s.cpu.temp, d: 0 },
  { key: "gpuMax", title: t("rule.gpu"), desc: t("rule.above"), unit: "°C", step: 1, min: 50, max: 100, now: (s) => s.gpu.temp, d: 0 },
];

function buildRules() {
  $("rules").innerHTML = RULES.map((r) => `
    <div class="rule" data-key="${r.key}">
      <div><div class="t">${r.title}</div><div class="d">${r.desc}</div></div>
      <div class="now" data-now>–</div>
      <div class="step"><button data-d="-1">−</button><input inputmode="numeric" data-in><span class="u">${r.unit}</span><button data-d="1">+</button></div>
    </div>`).join("");
  $("rules").addEventListener("click", (e) => {
    const b = e.target.closest("button[data-d]");
    if (!b || !state.settings) return;
    const row = b.closest(".rule"), r = RULES.find((x) => x.key === row.dataset.key);
    saveSetting(r.key, clamp((state.settings[r.key] || 0) + r.step * +b.dataset.d, r.min, r.max));
  });
  $("rules").addEventListener("change", (e) => {
    if (!e.target.matches("[data-in]")) return;
    const row = e.target.closest(".rule"), r = RULES.find((x) => x.key === row.dataset.key);
    const v = parseFloat(e.target.value.replace(",", "."));
    if (ok(v)) saveSetting(r.key, clamp(v, r.min, r.max));
  });
}

let saveTimer;
function saveSetting(key, value) {
  state.settings = { ...state.settings, [key]: value };
  renderSettings();
  clearTimeout(saveTimer);
  saveTimer = setTimeout(() => send({ type: "settings", ...state.settings }), 350);
}

function renderAlerts(s) {
  for (const r of RULES) {
    const row = $("rules").querySelector(`[data-key="${r.key}"]`);
    row.querySelector("[data-now]").textContent = ok(r.now(s)) ? t("rule.now", `${fmt(r.now(s), r.d)} ${r.unit}`) : t("rule.noReading");
  }
  const ev = s.alerts || [];
  $("eventsHint").textContent = ev.length ? `${ev.length}` : "";
  $("events").innerHTML = ev.length ? ev.map((a) => `
    <div class="event"><time>${time(a.t)}</time>
      <div><div class="t"><i class="dot ${a.sev === "critical" ? "crit" : "warn"}"></i>${esc(a.title)}</div>
      <div class="m">${esc(a.msg)}</div></div></div>`).join("") : `<div class="empty">${t("events.none")}</div>`;
}

/* ── Settings ───────────────────────────────────── */
function renderSettings() {
  const c = state.settings;
  if (!c) return;
  for (const r of RULES) {
    const input = $("rules").querySelector(`[data-key="${r.key}"] [data-in]`);
    if (document.activeElement !== input) input.value = fmt(c[r.key], 0);
  }
  $("sound").checked = !!c.sound;
  $("language").value = c.language || "auto";
  $("sessionNotify").checked = c.sessionNotify !== false;
  $("discordAlerts").checked = !!c.discordAlerts;
  $("discordSessions").checked = !!c.discordSessions;
  for (const id of ["discordUrl", "discordUser"]) if (document.activeElement !== $(id)) $(id).value = c[id] || "";

  $("webEnabled").checked = !!c.webEnabled;
  $("webDetails").hidden = !c.webEnabled;
  $("webCode").textContent = c.webCode || "–";
  $("webUrls").innerHTML = (c.webUrls || []).map((u) => esc(u)).join("<br>") || "–";
  if (document.activeElement !== $("webPort")) $("webPort").value = c.webPort || 8765;
  const webChip = $("webChip");
  webChip.className = "chip " + (c.webError ? "crit" : c.webEnabled ? "ok" : "");
  webChip.textContent = c.webError ? t("set.webError", c.webError) : t(c.webEnabled ? "set.on" : "set.mqttState.off");

  $("mqttEnabled").checked = !!c.mqttEnabled;
  $("mqttFields").hidden = !c.mqttEnabled;
  for (const id of ["mqttHost", "mqttUser"]) if (document.activeElement !== $(id)) $(id).value = c[id] || "";
  if (document.activeElement !== $("mqttPort")) $("mqttPort").value = c.mqttPort || 1883;
  $("mqttPass").placeholder = c.mqttHasPass ? "••••••••" : t("set.mqttPass");
  $("mqttTls").checked = !!c.mqttTls;
  const ms = c.mqttEnabled ? c.mqttState || "connecting" : "off";
  $("mqttChip").className = "chip " + ({ connected: "ok", error: "crit" }[ms] || "");
  $("mqttChip").textContent = ms === "error" ? t("set.mqttState.error", c.mqttError || "") : t("set.mqttState." + ms);
  $("autoUpdate").checked = !!c.autoUpdate;
  $("trayMetric").querySelectorAll("button").forEach((b) => b.classList.toggle("on", b.dataset.v === c.trayMetric));
  renderPumpHeaders();
}

function renderPumpHeaders() {
  const sel = $("pumpHeader"), c = state.settings, s = state.tick;
  if (!c || document.activeElement === sel) return;
  const board = (s?.fans || []).filter((f) => f.source !== "iCUE LINK");
  const names = new Set(board.map((f) => f.name));
  if (c.pumpHeader) names.add(c.pumpHeader);
  const opts = [["", t("set.auto")], ...[...names].map((n) => {
    const f = board.find((x) => x.name === n);
    return [n, f && ok(f.rpm) ? `${n} · ${fmt(f.rpm)} rpm` : n];
  })];
  const html = opts.map(([v, l]) => `<option value="${esc(v)}">${esc(l)}</option>`).join("");
  if (sel.dataset.html !== html) { sel.innerHTML = html; sel.dataset.html = html; }
  sel.value = c.pumpHeader || "";
}

$("sound").addEventListener("change", (e) => saveSetting("sound", e.target.checked));
$("language").addEventListener("change", (e) => saveSetting("language", e.target.value));
$("sessionNotify").addEventListener("change", (e) => saveSetting("sessionNotify", e.target.checked));
$("discordAlerts").addEventListener("change", (e) => saveSetting("discordAlerts", e.target.checked));
$("discordSessions").addEventListener("change", (e) => saveSetting("discordSessions", e.target.checked));
const WEBHOOK = /^https:\/\/(discord|discordapp|ptb\.discord|canary\.discord)\.com\/api\/webhooks\/\d+\/[\w-]+$/;
const validUrl = (v) => v === "" || WEBHOOK.test(v);
const validUser = (v) => v === "" || /^\d{5,25}$/.test(v);
$("discordUrl").addEventListener("change", (e) => {
  const v = e.target.value.trim();
  e.target.classList.toggle("bad", !validUrl(v));
  if (validUrl(v)) saveSetting("discordUrl", v);
});
$("discordUser").addEventListener("change", (e) => {
  const v = e.target.value.trim();
  e.target.classList.toggle("bad", !validUser(v));
  if (validUser(v)) saveSetting("discordUser", v);
});
$("webEnabled").addEventListener("change", (e) => saveSetting("webEnabled", e.target.checked));
$("webNew").addEventListener("click", () => send({ type: "web", action: "newcode" }));
$("webPort").addEventListener("change", (e) => {
  const v = +e.target.value;
  e.target.classList.toggle("bad", !(v >= 1024 && v <= 65535));
  if (v >= 1024 && v <= 65535) saveSetting("webPort", v);
});
$("mqttEnabled").addEventListener("change", (e) => saveSetting("mqttEnabled", e.target.checked));
$("mqttTls").addEventListener("change", (e) => saveSetting("mqttTls", e.target.checked));
for (const id of ["mqttHost", "mqttUser"]) $(id).addEventListener("change", (e) => saveSetting(id, e.target.value.trim()));
$("mqttPort").addEventListener("change", (e) => {
  const v = +e.target.value;
  e.target.classList.toggle("bad", !(v >= 1 && v <= 65535));
  if (v >= 1 && v <= 65535) saveSetting("mqttPort", v);
});
// The password is sent once and never shown again; empty keeps the saved one.
$("mqttPass").addEventListener("change", (e) => {
  if (!e.target.value) return;
  send({ type: "settings", ...state.settings, mqttPass: e.target.value });
  e.target.value = "";
});

$("discordTest").addEventListener("click", () => {
  const url = $("discordUrl").value.trim(), user = $("discordUser").value.trim();
  if (!url || !validUrl(url)) { $("discordUrl").classList.add("bad"); toast(t("toast.discordBad")); return; }
  // Save right away so the app tests what is in the fields.
  state.settings = { ...state.settings, discordUrl: url, discordUser: validUser(user) ? user : state.settings.discordUser };
  clearTimeout(saveTimer);
  send({ type: "settings", ...state.settings });
  setTimeout(() => send({ type: "discord", action: "test" }), 150);
});
$("autoUpdate").addEventListener("change", (e) => saveSetting("autoUpdate", e.target.checked));
$("pumpHeader").addEventListener("change", (e) => saveSetting("pumpHeader", e.target.value));
$("trayMetric").addEventListener("click", (e) => {
  const b = e.target.closest("button");
  if (b) saveSetting("trayMetric", b.dataset.v);
});
for (const id of ["repair", "repair2"]) $(id).addEventListener("click", () => send({ type: "driver", action: "repair" }));

/* ── Updates and app info ───────────────────────── */
const UPD = {
  idle: ["", ""], checking: [t("upd.checking"), ""], uptodate: [t("upd.uptodate"), "ok"], available: [t("upd.available"), "warn"],
  downloading: [t("upd.downloading"), ""], ready: [t("upd.ready"), "ok"], installing: [t("upd.installing"), ""], failed: [t("upd.failed"), "crit"],
};

function renderApp() {
  const u = state.update;
  if (!u) return;
  $("version").textContent = t("side.version", u.current);
  const [label, cls] = UPD[u.state] || UPD.idle;
  $("updChip").textContent = label;
  $("updChip").className = "chip " + cls;
  $("updChip").hidden = !label;
  $("updatePill").hidden = u.state !== "available";
  const available = u.state === "available";
  $("updTitle").textContent = available ? t("upd.newVersion", u.latest) : t("upd.version", u.current);
  $("updDesc").textContent = u.state === "failed" ? u.error
    : u.state === "uptodate" ? t("upd.latest")
    : available ? t("upd.installed", u.current) : "";
  const busy = ["checking", "downloading", "installing"].includes(u.state);
  const btn = $("updAction");
  btn.disabled = busy;
  btn.className = available ? "btn primary" : "btn";
  btn.innerHTML = busy ? '<span class="spin"></span>' : available ? t("set.install") : t("set.check");
  $("updNotes").hidden = !(available && u.notes);
  $("updNotes").textContent = u.notes || "";
  $("autoUpdate").checked = !!u.auto;
}

$("updAction").addEventListener("click", () => {
  const available = state.update && state.update.state === "available";
  send({ type: "update", action: available ? "install" : "check" });
});
$("updatePill").addEventListener("click", () => go("impostazioni"));

function renderInfo(s) {
  $("infoBoard").textContent = s.hub.board || "–";
  const me = s.self;
  $("footprint").textContent = me ? t("set.footprintVal", fmt(me.cpu, 1), fmt(me.mem)) + (ok(me.web) ? " · " + t("set.footprintWeb", fmt(me.web)) : "") : "–";
  $("infoFw").textContent = s.hub.firmware || "–";
  const drv = { ok: [t("drvChip.ok"), "ok"], notinstalled: [t("drvChip.notinstalled"), "crit"], stopped: [t("drvChip.stopped"), "warn"], unavailable: [t("drvChip.unavailable"), "crit"] }[s.driver] || ["–", ""];
  $("drvChip").textContent = drv[0];
  $("drvChip").className = "chip " + drv[1];
  renderPumpHeaders();
}

/* ── Start ──────────────────────────────────────── */
translatePage();
$("title").textContent = TITLES[state.page];
buildRules();
charts.init();
sparks.init();
netSpark.init();
window.addEventListener("resize", () => charts.resize());
send({ type: "ready" });
if (DEMO) {
  const s = document.createElement("script");
  s.src = "demo.js";
  document.body.appendChild(s);
}
