// Sample data for the browser preview (tools/preview/render.py). Not shipped.
(() => {
  const q = new URLSearchParams(location.search);
  if (q.get("ro")) document.documentElement.classList.add("remote");
  const generic = q.get("cooler") === "none";
  const hub = generic ? "notfound" : q.get("hub") || "ok";
  const driver = q.get("driver") || "ok";
  const now = Date.now();
  const wave = (t, base, amp, period) => base + amp * Math.sin(t / period) + amp * 0.3 * Math.sin(t / (period / 7.3)) + (Math.random() - 0.5) * amp * 0.06;

  function sample(t) {
    const liquid = hub === "ok" ? wave(t, 31.5, 1.6, 90000) : null;
    return {
      liquid, cpu: driver === "ok" ? wave(t, 58, 9, 40000) : null, gpu: wave(t, 47, 6, 60000),
      pump: generic ? null : wave(t, 2860, 40, 50000), fans: hub === "ok" ? wave(t, 1180, 90, 70000) : null,
      cpuLoad: Math.max(2, wave(t, 22, 16, 30000)), gpuLoad: Math.max(1, wave(t, 18, 14, 45000)),
      cpuPower: driver === "ok" ? wave(t, 48, 14, 30000) : null, gpuPower: wave(t, 62, 30, 45000), ram: 31,
      netDown: Math.max(0, wave(t, 38e6, 30e6, 20000)), netUp: Math.max(0, wave(t, 4e6, 3e6, 26000)),
    };
  }

  const ts = [], series = {};
  for (let i = 1800; i > 0; i--) {
    const at = now - i * 1000, s = sample(at);
    ts.push(at);
    for (const k in s) (series[k] = series[k] || []).push(s[k] == null ? null : +s[k].toFixed(1));
  }
  onMessage({ type: "history", t: ts, series });
  onMessage({ type: "settings", settings: { liquidMax: 45, pumpMin: 600, cpuMax: 95, gpuMax: 85, sound: true, trayMetric: "liquid", pumpHeader: "", autoUpdate: true, language: "auto", sessionNotify: true, discordUrl: "https://discord.com/api/webhooks/0000/example", discordUser: "", discordAlerts: true, discordSessions: false, webEnabled: true, webPort: 8765, webCode: "k7m2q9xh4p", webUrls: ["http://192.168.1.42:8765/?code=k7m2q9xh4p"], mqttEnabled: true, mqttHost: "192.168.1.10", mqttPort: 1883, mqttUser: "titan", mqttHasPass: true, mqttState: "connected" } });
  onMessage({ type: "app", update: { current: "1.0.0", state: q.get("update") || "uptodate", latest: "1.1.0", notes: "- Smoother charts.\n- Pump reading fix.", url: "", error: "", auto: true }, repairing: false });

  const weeks = [...Array(12)].map((_, i) => now - (11 - i) * 7 * 86400000);
  const drift = (base, step) => [null, null, ...[...Array(10)].map((_, i) => +(base + i * step + (Math.random() - 0.5) * step).toFixed(2))];
  const learning = q.get("health") === "learning";
  onMessage({
    type: "health", kind: generic ? "air" : "liquid", status: learning ? "collecting" : "warn", ambient: !generic,
    baselineStart: now - 70 * 86400000, baselineEnd: now - 60 * 86400000, baselineMinutes: learning ? 23 : 300, needed: 60, power: 86, weeks,
    metrics: generic ? [
      { key: "cooler", status: "ok", base: 38.2, now: 39.0, delta: 0.7, weekly: drift(38.2, 0.08) },
    ] : [
      { key: "radiator", status: "warn", base: 9.1, now: 13.0, delta: 3.4, weekly: drift(9.1, 0.42) },
      { key: "contact", status: "ok", base: 31.5, now: 32.1, delta: 0.5, weekly: drift(31.5, 0.06) },
      { key: "pump", status: "ok", base: 2862, now: 2840, delta: -0.8, weekly: drift(2862, -2) },
    ],
  });
  const ses = (name, exe, ago, min, cpu, gpu, liq, prev) => ({
    exe, name, start: now - ago, end: now - ago + min * 60000, minutes: min,
    cpuMax: cpu, cpuAvg: cpu - 9, gpuMax: gpu, gpuAvg: gpu - 6, hotMax: gpu + 11, liquidMax: generic ? null : liq, liquidAvg: generic ? null : liq - 1.2,
    cpuPower: 74, gpuPower: 182, gpuPowerMax: 201, cpuLoad: 38, gpuLoad: 94, pump: 2850, fans: 1240, prev,
  });
  onMessage({
    type: "sessions", active: q.get("live") ? { name: "Baldur's Gate 3", start: now - 34 * 60000 } : null,
    list: [
      ses("Cyberpunk 2077", "Cyberpunk2077", 3600000 * 3, 102, 78, 71, 36.4, ses("Cyberpunk 2077", "Cyberpunk2077", 86400000 * 3, 64, 75, 67, 35.1)),
      ses("Counter-Strike 2", "cs2", 86400000, 48, 71, 63, 33.8, null),
      ses("Baldur's Gate 3", "bg3", 86400000 * 2, 187, 74, 69, 35.6, ses("Baldur's Gate 3", "bg3", 86400000 * 6, 133, 74, 69, 35.4)),
    ],
  });

  const fans = hub === "ok" ? [1, 2, 3].map((c) => ({ name: `RX RGB · ${c}`, source: "hub", rpm: 1150 + c * 22 })) : [];
  const board = [
    { name: "CPU Fan", source: "board", rpm: 712 },
    { name: "Chassis Fan #1", source: "board", rpm: 655 },
  ].concat(generic ? [] : [{ name: "AIO Pump", source: "board", rpm: 2861 }]);

  function tick() {
    const at = Date.now(), s = sample(at);
    onMessage({
      type: "tick", t: at, driver,
      hub: { state: hub, detail: "", firmware: hub === "ok" ? "2.6.201" : "", name: "Corsair TITAN 360 RX RGB", pumpSource: hub === "ok" ? "hub" : "AIO Pump", board: "ASUS TUF GAMING B650M-PLUS", seen: !generic },
      cooler: { liquid: s.liquid, pump: s.pump && Math.round(s.pump), fans: s.fans && Math.round(s.fans) },
      net: {
        name: "Ethernet", kind: "ethernet", down: Math.round(s.netDown), up: Math.round(s.netUp), link: 2.5e9,
        rx: 4.82e9, tx: 6.1e8,
        adapters: [{ name: "Ethernet", kind: "ethernet", primary: true, down: s.netDown, up: s.netUp }],
      },
      self: { cpu: 0.21, mem: 41, web: 118 },
      cpu: { name: "AMD Ryzen 7 7800X3D", temp: s.cpu, load: Math.round(s.cpuLoad), power: s.cpuPower, clock: driver === "ok" ? 4950 : null, voltage: driver === "ok" ? 1.138 : null },
      gpu: { name: "GeForce RTX 4070", temp: s.gpu, hot: s.gpu + 9, load: Math.round(s.gpuLoad), power: s.gpuPower, clock: 2535, fan: 0, vramUsed: 2210, vramTotal: 12282 },
      ram: { used: 19.6, total: 63.2, load: 31 },
      disks: [
        { name: "Samsung SSD 980 PRO 1TB", temp: 46, used: 78 },
        { name: "Crucial P310 1TB", temp: 37, used: 64 },
      ],
      fans: fans.concat(board),
      details: [
        { g: "cpu", l: t("comp.temp"), v: s.cpu, u: "°C" }, { g: "cpu", l: "CCD1 (Tdie)", v: s.cpu && s.cpu - 3, u: "°C" },
        { g: "cpu", l: t("comp.load"), v: s.cpuLoad, u: "%" }, { g: "cpu", l: t("comp.power"), v: s.cpuPower, u: "W" },
        { g: "gpu", l: t("comp.temp"), v: s.gpu, u: "°C" }, { g: "gpu", l: "Hot spot", v: s.gpu + 9, u: "°C" },
        { g: "gpu", l: t("comp.load"), v: s.gpuLoad, u: "%" }, { g: "gpu", l: t("comp.power"), v: s.gpuPower, u: "W" },
        { g: "mem", l: "In use", v: 19.6, u: "GB" }, { g: "mem", l: "Usage", v: 31, u: "%" },
        { g: "board", l: "Motherboard", v: 36, u: "°C" }, { g: "board", l: "VRM MOS", v: 44, u: "°C" },
        { g: "disk:Samsung SSD 980 PRO 1TB", l: t("comp.temp"), v: 46, u: "°C" },
        { g: "disk:Samsung SSD 980 PRO 1TB", l: "Space used", v: 78, u: "%" },
        { g: "net:Ethernet", l: "Download", v: s.netDown / 1e6, u: "Mb/s" },
        { g: "net:Ethernet", l: "Upload", v: s.netUp / 1e6, u: "Mb/s" },
        { g: "net:Ethernet", l: "Link speed", v: 2500, u: "Mb/s" },
      ],
      alerts: q.get("alerts") ? [
        { t: at - 600000, sev: "warning", title: t("rule.gpu"), msg: "86 °C > 85 °C" },
        { t: at - 3600000, sev: "critical", title: t("rule.pump"), msg: "420 rpm < 600" },
      ] : [],
    });
  }
  tick();
  setInterval(tick, 1000);
  if (q.get("page")) go(q.get("page"));
})();
