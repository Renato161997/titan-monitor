// Sample data for the browser preview (tools/preview/render.py). Not shipped.
(() => {
  const q = new URLSearchParams(location.search);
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

  const t = [], series = {};
  for (let i = 1800; i > 0; i--) {
    const at = now - i * 1000, s = sample(at);
    t.push(at);
    for (const k in s) (series[k] = series[k] || []).push(s[k] == null ? null : +s[k].toFixed(1));
  }
  onMessage({ type: "history", t, series });
  onMessage({ type: "settings", settings: { liquidMax: 45, pumpMin: 600, cpuMax: 95, gpuMax: 85, sound: true, trayMetric: "liquid", pumpHeader: "", autoUpdate: true } });
  onMessage({ type: "app", update: { current: "1.0.0", state: q.get("update") || "uptodate", latest: "1.1.0", notes: "Grafici più fluidi.\nCorrezione della lettura della pompa.", url: "", error: "", auto: true }, repairing: false });

  const fans = hub === "ok" ? [1, 2, 3].map((c) => ({ name: `RX RGB · ${c}`, source: "iCUE LINK", rpm: 1150 + c * 22 })) : [];
  const board = [
    { name: "CPU Fan", source: "Scheda madre", rpm: 712 },
    { name: "Chassis Fan #1", source: "Scheda madre", rpm: 655 },
  ].concat(generic ? [] : [{ name: "AIO Pump", source: "Scheda madre", rpm: 2861 }]);

  function tick() {
    const at = Date.now(), s = sample(at);
    onMessage({
      type: "tick", t: at, driver,
      hub: { state: hub, detail: "", firmware: hub === "ok" ? "2.6.201" : "", name: "Corsair TITAN 360 RX RGB", pumpSource: hub === "ok" ? "hub" : "AIO Pump", board: "ASUS TUF GAMING B650M-PLUS", seen: !generic },
      cooler: { liquid: s.liquid, pump: s.pump && Math.round(s.pump), fans: s.fans && Math.round(s.fans) },
      net: {
        name: "Ethernet", kind: "Ethernet", down: Math.round(s.netDown), up: Math.round(s.netUp), link: 2.5e9,
        rx: 4.82e9, tx: 6.1e8,
        adapters: [{ name: "Ethernet", kind: "Ethernet", primary: true, down: s.netDown, up: s.netUp }],
      },
      cpu: { name: "AMD Ryzen 7 7800X3D", temp: s.cpu, load: Math.round(s.cpuLoad), power: s.cpuPower, clock: driver === "ok" ? 4950 : null, voltage: driver === "ok" ? 1.138 : null },
      gpu: { name: "GeForce RTX 4070", temp: s.gpu, hot: s.gpu + 9, load: Math.round(s.gpuLoad), power: s.gpuPower, clock: 2535, fan: 0, vramUsed: 2210, vramTotal: 12282 },
      ram: { used: 19.6, total: 63.2, load: 31 },
      disks: [
        { name: "Samsung SSD 980 PRO 1TB", temp: 46, used: 78 },
        { name: "Crucial P310 1TB", temp: 37, used: 64 },
      ],
      fans: fans.concat(board),
      details: [
        { g: "CPU", l: "Temperatura", v: s.cpu, u: "°C" }, { g: "CPU", l: "CCD1 (Tdie)", v: s.cpu && s.cpu - 3, u: "°C" },
        { g: "CPU", l: "Carico", v: s.cpuLoad, u: "%" }, { g: "CPU", l: "Potenza", v: s.cpuPower, u: "W" },
        { g: "GPU", l: "Temperatura", v: s.gpu, u: "°C" }, { g: "GPU", l: "Hot spot", v: s.gpu + 9, u: "°C" },
        { g: "GPU", l: "Carico", v: s.gpuLoad, u: "%" }, { g: "GPU", l: "Potenza", v: s.gpuPower, u: "W" },
        { g: "Memoria", l: "In uso", v: 19.6, u: "GB" }, { g: "Memoria", l: "Utilizzo", v: 31, u: "%" },
        { g: "Scheda madre", l: "Motherboard", v: 36, u: "°C" }, { g: "Scheda madre", l: "VRM MOS", v: 44, u: "°C" },
        { g: "Disco Samsung SSD 980 PRO 1TB", l: "Temperatura", v: 46, u: "°C" },
        { g: "Disco Samsung SSD 980 PRO 1TB", l: "Spazio occupato", v: 78, u: "%" },
        { g: "Rete Ethernet", l: "Download", v: s.netDown / 1e6, u: "Mb/s" },
        { g: "Rete Ethernet", l: "Upload", v: s.netUp / 1e6, u: "Mb/s" },
        { g: "Rete Ethernet", l: "Velocità collegamento", v: 2500, u: "Mb/s" },
      ],
      alerts: q.get("alerts") ? [
        { t: at - 600000, sev: "warning", title: "GPU calda", msg: "86 °C, oltre la soglia di 85 °C." },
        { t: at - 3600000, sev: "critical", title: "Pompa lenta", msg: "420 rpm, sotto la soglia di 600." },
      ] : [],
    });
  }
  tick();
  setInterval(tick, 1000);
  if (q.get("page")) go(q.get("page"));
})();
