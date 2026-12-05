"""Screenshots of the interface with sample data: python3 tools/preview/render.py [outdir]"""
import pathlib, shutil, sys, tempfile
from playwright.sync_api import sync_playwright

root = pathlib.Path(__file__).resolve().parents[2]
out = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else "preview-out")
out.mkdir(parents=True, exist_ok=True)
site = pathlib.Path(tempfile.mkdtemp())
shutil.copytree(root / "src/TitanMon/ui", site, dirs_exist_ok=True)
shutil.copy(root / "tools/preview/demo.js", site / "demo.js")
# The CSP pins the WebView2 origin; file:// pages need it relaxed.
index = site / "index.html"
index.write_text("\n".join(l for l in index.read_text().splitlines() if "Content-Security-Policy" not in l))

shots = {
    "panoramica": "page=panoramica",
    "panoramica-senza-hub": "page=panoramica&hub=notfound&driver=unavailable",
    "panoramica-generico": "page=panoramica&cooler=none",
    "grafici": "page=grafici",
    "grafici-generico": "page=grafici&cooler=none",
    "sensori": "page=sensori",
    "avvisi": "page=avvisi&alerts=1",
    "salute": "page=salute",
    "salute-in-apprendimento": "page=salute&health=learning",
    "salute-generico": "page=salute&cooler=none",
    "sessioni": "page=sessioni&live=1",
    "impostazioni": "page=impostazioni&update=available",
    "overview-it": "page=panoramica&lang=it",
    "settings-it": "page=impostazioni&lang=it",
}
with sync_playwright() as p:
    browser = p.chromium.launch(channel="chrome")
    page = browser.new_page(viewport={"width": 1360, "height": 860}, device_scale_factor=1)
    for name, query in shots.items():
        page.goto(f"{(site / 'index.html').as_uri()}?demo&{query}")
        page.wait_for_timeout(1400)
        page.screenshot(path=str(out / f"{name}.png"))
    browser.close()
print(out)
