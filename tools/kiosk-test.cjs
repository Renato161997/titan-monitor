// Run with Node and Playwright. The kiosk uses offline, synthetic event samples only.
const { chromium } = require("playwright");
const assert = require("node:assert/strict");
const path = require("node:path");

async function check(browser, lang) {
  const page = await browser.newPage({ offline: true, hasTouch: true, reducedMotion: "reduce",
    viewport: { width: 800, height: 480 } });
  page.setDefaultTimeout(3000);
  const errors = [];
  page.on("pageerror", e => errors.push(String(e)));
  await page.route("**/*", route => {
    const file = path.basename(new URL(route.request().url()).pathname);
    if (!["kiosk.html", "kiosk.js", "i18n.js", "logo.svg"].includes(file)) return route.abort();
    return route.fulfill({ path: path.join(__dirname, "..", "src/TitanMon/ui", file) });
  });
  await page.addInitScript(() => { window.EventSource = class {}; });
  await page.clock.setFixedTime(new Date(2026, 11, 1, 13));
  await page.goto("https://test.invalid/kiosk.html?lang=" + lang);
  const emit = tick => page.evaluate(m => onMessage(m), tick);
  const sample = { type: "tick", t: 1, cpu: { temp: 43.1, load: 21 }, host: {}, hub: { board: "Raspberry Pi 5" } };
  await emit(sample);
  assert.equal(await page.locator("#drives").isVisible(), false);
  const disk = { total: 2e12, free: 7e11, used: 1.2e12, smart: "ok" };
  sample.host = { disk: { ...disk, percent: 63.2 }, volumes: { homenas: disk, homebackup: null,
    homelab: { ...disk, smart: "fail" } }, smb: "down", pulse: { services: { SMB: "down", Test: "up" },
    pc: { mode: "minute", cpu: 45, memory: 60 }, compose: { Example: "up" } } };
  await emit(sample);
  for (const width of [800, 1024, 1280]) {
    await page.setViewportSize({ width, height: 480 });
    for (const tile of await page.locator(".tile, #pulseButton").all()) {
      const box = await tile.boundingBox();
      assert.ok(box.height >= 44 && box.y + box.height <= 480 && box.x >= 0 && box.x + box.width <= width);
      assert.ok(await tile.evaluate(el => el.scrollWidth <= el.clientWidth + 1 && el.scrollHeight <= el.clientHeight + 1));
    }
  }
  await page.setViewportSize({ width: 800, height: 480 });
  assert.match(await page.locator("#homenas").innerText(), /700 GB/);
  assert.match(await page.locator("#homenas").innerText(), /SMB (fermo|stopped)/);
  assert.match(await page.locator("#homebackup").innerText(), /Non rilevato|Not detected/);
  assert.match(await page.locator("#homelab").innerText(), /SMART/);
  await page.locator("#homenas").focus();
  await page.keyboard.press("Enter");
  await page.locator("#capacity").waitFor();
  assert.match(await page.locator("#capacityKey").innerText(), /100 GB/);
  await page.locator('[data-switch="homebackup"]').tap();
  assert.equal(await page.locator("#sTitle").innerText(), "HomeBackup");
  assert.doesNotMatch(await page.locator("#sStats").innerText(), /GB|TB/);
  await page.locator('[data-switch="homelab"]').tap();
  assert.match(await page.locator("#health").innerText(), /SMART/);
  await page.keyboard.press("Escape");
  assert.equal(await page.evaluate(() => document.activeElement.id), "homenas");
  await page.locator("#pulseButton").tap();
  assert.match(await page.locator("#pc").innerText(), /45%/);
  assert.match(await page.locator("#compose").innerText(), /Example/);
  sample.host.pulse = {};
  sample.host.volumes.homenas = null;
  await emit(sample);
  assert.doesNotMatch(await page.locator("#pc").innerText(), /45%/);
  await page.locator("#sClose").tap();
  await page.locator('[data-detail="cpu"]').tap();
  assert.ok(await page.locator("#plot").isVisible());
  await page.keyboard.press("Escape");
  await page.clock.setFixedTime(new Date(2026, 11, 1, 23, 30));
  await page.evaluate(() => clock());
  await page.locator("#homelab").tap();
  assert.equal(await page.locator("#sheet").getAttribute("aria-hidden"), "true");
  await page.locator("#homelab").tap();
  assert.equal(await page.locator("#sheet").getAttribute("aria-hidden"), "false");
  assert.deepEqual(errors, []);
  console.log("Kiosk OK", lang);
  await page.close();
}

(async () => {
  const browser = await chromium.launch();
  try { for (const lang of ["it", "en"]) await check(browser, lang); }
  finally { await browser.close(); }
})().catch(err => { console.error(err); process.exitCode = 1; });
