"use strict";
// Kiosk view for small touch displays (800×480 and up): one screen, no scrolling, tap a tile for
// its history, dimmed 23:00–07:00 (a touch wakes it for two minutes). Read-only, like the remote view.

const K = {
  en: {
    temp: "Temperature", fan: "Fan", clock: "Clock", memory: "Memory", network: "Network", disk: "Disk",
    close: "Close", offline: "Connection lost, reconnecting…", now: "Now", min: "Min", avg: "Average", max: "Max",
    lastHour: "last hour", cool: "Cool", warm: "Warm", hot: "Hot", uptime: "up {0}",
    used: "Used", free: "Free", total: "Total", sensor: "Sensor", core: "Core", load: "Load average",
    down: "Download", upload: "Upload", noTemp: "no sensor",
  },
  it: {
    temp: "Temperatura", fan: "Ventola", clock: "Frequenza", memory: "Memoria", network: "Rete", disk: "Disco",
    close: "Chiudi", offline: "Connessione persa, riconnessione…", now: "Adesso", min: "Min", avg: "Media", max: "Max",
    lastHour: "ultima ora", cool: "Fresco", warm: "Caldo", hot: "Molto caldo", uptime: "acceso da {0}",
    used: "Usato", free: "Libero", total: "Totale", sensor: "Sensore", core: "Core", load: "Carico medio",
    down: "Download", upload: "Upload", noTemp: "nessun sensore",
  },
};
const k = (key, ...a) => (K[LANG][key] ?? K.en[key] ?? key).replace(/\{(\d)\}/g, (m, i) => a[+i] ?? "");
const $ = (id) => document.getElementById(id);
const css = (name) => getComputedStyle(document.documentElement).getPropertyValue(name).trim();
const num = (v, d = 0) => (v == null || Number.isNaN(v) ? "—" : v.toLocaleString(LOCALE, { minimumFractionDigits: d, maximumFractionDigits: d }));

document.querySelectorAll("[data-k]").forEach((el) => { el.textContent = k(el.dataset.k); });
document.documentElement.lang = LANG;

const HOUR = 3600;
const hist = { t: [], cpu: [], cpuLoad: [], ram: [], netDown: [], netUp: [] };
let last = null, lastAt = 0, tempMax = 85, detail = null, closeTimer = 0, wakeUntil = 0;

function rate(bits) {
  if (bits == null) return "—";
  const u = ["b/s", "kb/s", "Mb/s", "Gb/s"];
  let i = 0, v = bits;
  while (v >= 1000 && i < u.length - 1) { v /= 1000; i++; }
  return `${num(v, v < 10 && i ? 1 : 0)} ${u[i]}`;
}
function bytes(b) {
  if (b == null) return "—";
  const u = ["B", "KB", "MB", "GB", "TB"];
  let i = 0, v = b;
  while (v >= 1024 && i < u.length - 1) { v /= 1024; i++; }
  return `${num(v, v < 10 && i ? 1 : 0)} ${u[i]}`;
}
function duration(s) {
  if (s == null) return "";
  const d = Math.floor(s / 86400), h = Math.floor((s % 86400) / 3600), m = Math.floor((s % 3600) / 60);
  return d ? `${d}d ${h}h` : h ? `${h}h ${m}m` : `${m}m`;
}
function tempColor(v) {
  if (v == null) return css("--muted");
  return v >= tempMax - 5 ? css("--crit") : v >= tempMax - 15 ? css("--warn") : css("--ok");
}
function levelColor(p) { return p >= 90 ? css("--crit") : p >= 75 ? css("--warn") : null; }

// Gauge: 240° arc from 20 °C to the limit + 5, with a mark at the limit.
function gauge(v) {
  const lo = 20, hi = tempMax + 5, cx = 130, cy = 120, r = 96, a0 = 150, sweep = 240;
  const pt = (deg) => { const a = (deg * Math.PI) / 180; return [cx + r * Math.cos(a), cy + r * Math.sin(a)]; };
  const arc = (from, to) => { const [x0, y0] = pt(from), [x1, y1] = pt(to); return `M${x0} ${y0}A${r} ${r} 0 ${to - from > 180 ? 1 : 0} 1 ${x1} ${y1}`; };
  const frac = v == null ? 0 : Math.min(1, Math.max(0, (v - lo) / (hi - lo)));
  const mark = a0 + sweep * ((tempMax - lo) / (hi - lo));
  const [mx0, my0] = [cx + (r - 13) * Math.cos((mark * Math.PI) / 180), cy + (r - 13) * Math.sin((mark * Math.PI) / 180)];
  const [mx1, my1] = [cx + (r + 13) * Math.cos((mark * Math.PI) / 180), cy + (r + 13) * Math.sin((mark * Math.PI) / 180)];
  $("gauge").innerHTML =
    `<path d="${arc(a0, a0 + sweep)}" stroke="${css("--line-2")}" stroke-width="14" fill="none" stroke-linecap="round"/>` +
    (frac > 0.005 ? `<path d="${arc(a0, a0 + sweep * frac)}" stroke="${tempColor(v)}" stroke-width="14" fill="none" stroke-linecap="round"/>` : "") +
    `<line x1="${mx0}" y1="${my0}" x2="${mx1}" y2="${my1}" stroke="${css("--crit")}" stroke-width="2.5"/>` +
    `<text x="${mx1 + 4}" y="${my1 + 4}" fill="${css("--muted")}" font-size="11">${tempMax}°</text>`;
}

// Line chart on a canvas sized to its box; series = [{values, color}], equal length.
function chart(canvas, series, opts = {}) {
  const dpr = window.devicePixelRatio || 1, w = canvas.clientWidth, h = canvas.clientHeight;
  if (!w || !h) return;
  canvas.width = w * dpr; canvas.height = h * dpr;
  const g = canvas.getContext("2d");
  g.scale(dpr, dpr);
  const all = series.flatMap((s) => s.values).filter((v) => v != null);
  if (all.length < 2) return;
  let lo = opts.min ?? Math.min(...all), hi = opts.max ?? Math.max(...all);
  if (opts.max == null) hi = Math.max(hi, lo + (opts.span ?? 1));
  const pad = opts.axis ? 26 : 0, top = 4, bottom = opts.axis ? 16 : 2;
  const x = (i, n) => pad + ((w - pad - 2) * i) / Math.max(1, n - 1);
  const y = (v) => top + (h - top - bottom) * (1 - (v - lo) / (hi - lo || 1));
  if (opts.axis) {
    g.font = `10px ${css("--font")}`; g.fillStyle = css("--muted"); g.strokeStyle = css("--line"); g.lineWidth = 1;
    for (let i = 0; i <= 3; i++) {
      const v = lo + ((hi - lo) * i) / 3, yy = y(v);
      g.beginPath(); g.moveTo(pad, yy); g.lineTo(w, yy); g.stroke();
      g.fillText(opts.fmt ? opts.fmt(v) : num(v), 0, yy + 3);
    }
  }
  for (const s of series) {
    const n = s.values.length;
    g.beginPath();
    let pen = false;
    s.values.forEach((v, i) => {
      if (v == null) { pen = false; return; }
      pen ? g.lineTo(x(i, n), y(v)) : g.moveTo(x(i, n), y(v));
      pen = true;
    });
    g.strokeStyle = s.color; g.lineWidth = 1.6; g.lineJoin = "round"; g.stroke();
    if (s.fill) {
      g.lineTo(x(n - 1, n), h - bottom); g.lineTo(x(0, n), h - bottom); g.closePath();
      g.globalAlpha = 0.12; g.fillStyle = s.color; g.fill(); g.globalAlpha = 1;
    }
  }
}
const tail = (a, n = 300) => a.slice(-n);

function render(m) {
  const host = m.host || {}, cpu = m.cpu || {}, ram = m.ram || {}, net = m.net || {};
  $("meta").textContent = [host.hostname, host.address, host.uptime != null ? k("uptime", duration(host.uptime)) : ""].filter(Boolean).join("  ·  ");
  $("cpuName").textContent = (m.hub?.board || cpu.name || "").replace(/\s+Rev\s+[\d.]+$/, "");
  $("temp").textContent = num(cpu.temp, 1);
  $("temp").style.color = tempColor(cpu.temp);
  $("tempState").textContent = cpu.temp == null ? k("noTemp") : cpu.temp >= tempMax - 5 ? k("hot") : cpu.temp >= tempMax - 15 ? k("warm") : k("cool");
  gauge(cpu.temp);
  const fan = (m.fans || [])[0];
  $("fan").textContent = fan?.rpm != null ? `${num(fan.rpm)} rpm` : "—";
  $("freq").textContent = cpu.clock != null ? `${num(cpu.clock)} MHz` : "—";

  $("cpu").textContent = num(cpu.load);
  $("loadAvg").textContent = (host.load || []).map((v) => num(v, 2)).join(" ");
  const cores = host.cores || [];
  const box = $("cores");
  if (box.children.length !== cores.length) box.innerHTML = cores.map(() => "<i></i>").join("");
  cores.forEach((v, i) => { box.children[i].style.height = `${Math.max(4, v ?? 0)}%`; });
  box.style.display = cores.length > 1 && cores.length <= 32 ? "" : "none";

  $("ram").textContent = num(ram.load);
  $("ramOf").textContent = ram.total != null ? `${num(ram.used, 1)} / ${num(ram.total, 1)} GB` : "";
  $("ramBar").style.width = `${ram.load ?? 0}%`;
  $("ramBar").style.background = levelColor(ram.load ?? 0) || css("--ram");

  $("netName").textContent = net.name || "";
  $("down").textContent = `↓ ${rate(net.down)}`;
  $("up").textContent = `↑ ${rate(net.up)}`;

  const d = host.disk;
  $("disk").textContent = num(d?.percent);
  $("diskOf").textContent = d ? `${bytes(d.used)} / ${bytes(d.total)}` : "";
  $("diskBar").style.width = `${d?.percent ?? 0}%`;
  $("diskBar").style.background = levelColor(d?.percent ?? 0) || css("--disk");
  const dt = (m.disks || []).find((x) => x.temp != null);
  $("diskTemp").textContent = dt ? `${dt.name} · ${num(dt.temp)} °C` : "";

  chart($("sparkCpu"), [{ values: tail(hist.cpuLoad), color: css("--cpu"), fill: true }], { min: 0, max: 100 });
  chart($("sparkRam"), [{ values: tail(hist.ram), color: css("--ram"), fill: true }], { min: 0, max: 100 });
  chart($("sparkNet"), [{ values: tail(hist.netDown), color: css("--down"), fill: true }, { values: tail(hist.netUp), color: css("--up") }], { min: 0, span: 8000 });
  if (detail) drawDetail();
}

const DETAIL = {
  temp: () => ({ title: k("temp"), sub: last?.cpu?.name, unit: "°C", d: 1, series: [{ values: hist.cpu, color: tempColor(last?.cpu?.temp), fill: true }], opts: { span: 5 } }),
  cpu: () => ({ title: "CPU", sub: `${k("load")}: ${(last?.host?.load || []).map((v) => num(v, 2)).join(" · ")}`, unit: "%", d: 0, series: [{ values: hist.cpuLoad, color: css("--cpu"), fill: true }], opts: { min: 0, max: 100 },
    extra: (last?.host?.cores || []).length <= 8 ? (last?.host?.cores || []).map((v, i) => [`${k("core")} ${i}`, `${num(v)}%`]) : [] }),
  ram: () => ({ title: k("memory"), sub: last?.ram?.total != null ? `${num(last.ram.used, 1)} / ${num(last.ram.total, 1)} GB` : "", unit: "%", d: 0, series: [{ values: hist.ram, color: css("--ram"), fill: true }], opts: { min: 0, max: 100 } }),
  net: () => ({ title: k("network"), sub: last?.net?.name || "", unit: "", fmt: rate, d: 0, series: [{ values: hist.netDown, color: css("--down"), fill: true }, { values: hist.netUp, color: css("--up") }], opts: { min: 0, span: 8000, fmt: rate }, legend: `↓ ${k("down")}  ↑ ${k("upload")}` }),
  disk: () => {
    const d = last?.host?.disk;
    return { title: k("disk"), sub: "/", static: d ? [[k("used"), bytes(d.used)], [k("free"), bytes(d.free ?? d.total - d.used)], [k("total"), bytes(d.total)], ["%", `${num(d.percent, 1)} %`]] : [] };
  },
};

function drawDetail() {
  const D = DETAIL[detail]();
  $("sTitle").textContent = D.title;
  $("sSub").textContent = [D.sub, ...(D.extra || []).map(([l, v]) => `${l}: ${v}`)].filter(Boolean).join("  ·  ");
  $("sLegend").textContent = D.legend || (D.series ? k("lastHour") : "");
  let cells = D.static;
  if (!cells) {
    const v = D.series[0].values.filter((x) => x != null);
    const f = (x) => (x == null ? "—" : D.fmt ? D.fmt(x) : `${num(x, D.d)}${D.unit ? " " + D.unit : ""}`);
    const avg = v.length ? v.reduce((a, b) => a + b, 0) / v.length : null;
    cells = [[k("now"), f(v[v.length - 1])], [k("min"), f(v.length ? Math.min(...v) : null)], [k("avg"), f(avg)], [k("max"), f(v.length ? Math.max(...v) : null)]];
  }
  $("sStats").innerHTML = "";
  for (const [l, val] of cells) {
    const div = document.createElement("div");
    const s = document.createElement("span"), b = document.createElement("b");
    s.textContent = l; b.textContent = val; b.className = "num";
    div.append(s, b); $("sStats").append(div);
  }
  const canvas = $("sChart");
  canvas.getContext("2d").clearRect(0, 0, canvas.width, canvas.height);
  canvas.parentElement.style.visibility = D.series ? "" : "hidden";
  if (D.series) chart(canvas, D.series, { ...D.opts, axis: true, fmt: D.opts.fmt || ((x) => num(x)) });
}
function openDetail(key) {
  detail = key;
  $("sheet").classList.add("on"); $("sheet").setAttribute("aria-hidden", "false");
  requestAnimationFrame(drawDetail);
  clearTimeout(closeTimer); closeTimer = setTimeout(closeDetail, 45000);
}
function closeDetail() {
  detail = null;
  $("sheet").classList.remove("on"); $("sheet").setAttribute("aria-hidden", "true");
}

// Night: dim 23:00–07:00; a touch wakes the panel for two minutes and is not also taken as a tap.
function night() {
  const h = new Date().getHours();
  document.body.classList.toggle("night", (h >= 23 || h < 7) && Date.now() > wakeUntil);
}
document.addEventListener("pointerdown", (e) => {
  if (e.pointerType === "mouse") document.body.classList.add("pointer");
  const wasNight = document.body.classList.contains("night");
  wakeUntil = Date.now() + 120000;
  night();
  if (wasNight) { e.preventDefault(); return; }
  const tile = e.target.closest("[data-detail]");
  if (tile) openDetail(tile.dataset.detail);
  else if (e.target.closest("#sheet")) closeDetail();
});

function push(m) {
  hist.t.push(m.t);
  hist.cpu.push(m.cpu?.temp ?? null);
  hist.cpuLoad.push(m.cpu?.load ?? null);
  hist.ram.push(m.ram?.load ?? null);
  hist.netDown.push(m.net?.down ?? null);
  hist.netUp.push(m.net?.up ?? null);
  if (hist.t.length > HOUR) for (const key of Object.keys(hist)) hist[key].shift();
}

function onMessage(m) {
  if (m.type === "settings") {
    tempMax = m.settings?.cpuMax ?? 95;
  } else if (m.type === "history") {
    hist.t = m.t || [];
    hist.cpu = m.series?.cpu || []; hist.cpuLoad = m.series?.cpuLoad || []; hist.ram = m.series?.ram || [];
    hist.netDown = m.series?.netDown || []; hist.netUp = m.series?.netUp || [];
  } else if (m.type === "tick") {
    // SBCs throttle at 85 °C; a desktop CPU keeps the limit from the settings.
    if (/Raspberry|Cortex/.test(`${m.hub?.board} ${m.cpu?.name}`)) tempMax = 85;
    last = m; lastAt = Date.now();
    push(m);
    document.body.classList.remove("offline");
    render(m);
  }
}

function connect() {
  const es = new EventSource("api/events");
  es.onmessage = (e) => { try { onMessage(JSON.parse(e.data)); } catch (err) { console.error(err); } };
  es.onerror = () => document.body.classList.add("offline");
}

function clock() {
  $("clock").textContent = new Date().toLocaleTimeString(LOCALE, { hour: "2-digit", minute: "2-digit" });
  night();
  if (lastAt && Date.now() - lastAt > 5000) document.body.classList.add("offline");
}
setInterval(clock, 1000);
clock();
addEventListener("resize", () => { if (last) render(last); });
connect();
