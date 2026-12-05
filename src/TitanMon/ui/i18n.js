"use strict";

// Language: ?lang= set by the app after reading the setting, otherwise the Windows display language.
const LANG = (() => {
  const q = new URLSearchParams(location.search).get("lang");
  if (q === "en" || q === "it") return q;
  return (navigator.language || "en").toLowerCase().startsWith("it") ? "it" : "en";
})();
const LOCALE = LANG === "it" ? "it-IT" : "en-GB";

const STRINGS = {
  en: {
    "nav.overview": "Overview", "nav.charts": "Charts", "nav.sensors": "Sensors", "nav.alerts": "Alerts", "nav.settings": "Settings",
    "side.sensors": "Sensors", "side.waiting": "Waiting", "side.thisPc": "This PC", "side.update": "Update", "side.version": "Version {0}",
    "range.5": "5 min", "range.15": "15 min", "range.60": "1 hour",
    "search": "Search sensors",
    "banner.title": "Sensor driver not running",
    "banner.text": "CPU temperature, clock and power and the motherboard fans cannot be read.",
    "repair": "Repair", "repairing": "Repairing…",

    "cooler.liquid": "Liquid", "cooler.pump": "Pump", "cooler.fans": "Radiator fans",
    "cooler.na": "Not available",
    "cooler.needHub": "Needs the System Hub connected over USB.", "cooler.how": "How",
    "cooler.how1": "Connect the System Hub USB cable to a USB 2.0 header on the motherboard.",
    "cooler.how2": "Close iCUE if it is open: the hub accepts one program at a time.",
    "cooler.how3": "Restart the PC.",
    "cooler.generic": "Liquid cooler",
    "chip.waiting": "Waiting", "chip.pumpSlow": "Pump slow", "chip.liquidHot": "Liquid hot", "chip.liquidWarm": "Liquid warm",
    "chip.ok": "All good", "chip.boardPump": "Pump on the motherboard",
    "pump.none": "No reading", "pump.hub": "From the iCUE LINK hub", "pump.header": "From header {0}",
    "fans.avg": "Average of {0} fans", "fans.needHub": "Needs the hub data", "fans.na": "Not available",
    "spark.temp": "min {0} · max {1} °C in the last 15 min", "spark.pump": "pump {0}–{1} rpm in the last 15 min",

    "hub.ok": "Connected", "hub.notfound": "Hub not connected", "hub.locked": "Hub in iCUE mode", "hub.busy": "Hub busy", "hub.error": "Hub not responding",
    "drv.ok": "Sensors active", "drv.notinstalled": "Driver not installed", "drv.stopped": "Driver stopped", "drv.unavailable": "Driver not running",
    "drvChip.ok": "Running", "drvChip.notinstalled": "Not installed", "drvChip.stopped": "Stopped", "drvChip.unavailable": "Not responding",

    "comp.temp": "Temperature", "comp.load": "Load", "comp.clock": "Clock", "comp.power": "Power", "comp.voltage": "Core voltage", "comp.fan": "Fan",
    "mem.title": "Memory", "mem.of": "of {0} GB", "mem.free": "{0} GB free",
    "disks.title": "Disks", "disks.count": "{0} drives", "disks.none": "No disks read",
    "net.title": "Network", "net.down": "Download", "net.up": "Upload", "net.none": "No active network adapter",
    "net.total": "{0} received, {1} sent since start",
    "kind.ethernet": "Ethernet", "kind.wifi": "Wi-Fi", "kind.cellular": "Cellular", "kind.virtual": "Virtual", "kind.other": "Network",

    "ch.temps": "Temperatures", "ch.speeds": "Speeds", "ch.load": "Load and power", "ch.net": "Network",
    "ch.cpuLoad": "CPU load", "ch.gpuLoad": "GPU load", "ch.ram": "RAM", "ch.fans": "Fans",
    "fans.title": "Fans", "fans.none": "No fans read",
    "src.board": "Motherboard", "src.hub": "iCUE LINK",

    "grp.cooling": "Cooling", "grp.cpu": "CPU", "grp.gpu": "GPU", "grp.mem": "Memory", "grp.board": "Motherboard", "grp.hub": "iCUE LINK",
    "grp.disk": "Disk {0}", "grp.net": "Network {0}", "grp.fansBoard": "Motherboard fans", "grp.fansHub": "iCUE LINK fans", "grp.error": "Error",
    "sens.fansAvg": "Radiator fans (average)", "sens.none": "No sensors match “{0}”",

    "rules.title": "Thresholds", "rules.hint": "Alert after 5 s (pump) or 10 s", "rules.hint10": "Alert after 10 s",
    "rule.pump": "Pump slow", "rule.pumpDesc": "Below this speed", "rule.liquid": "Liquid hot", "rule.cpu": "CPU hot", "rule.gpu": "GPU hot",
    "rule.above": "Above this temperature", "rule.now": "now {0}", "rule.noReading": "no reading",
    "events.title": "History", "events.none": "No alerts since the app started.",

    "set.general": "General",
    "set.tray": "Notification area icon", "set.trayDesc": "The value shown next to the clock.",
    "set.sound": "Sound with alerts",
    "set.pump": "Liquid cooler pump", "set.pumpDesc": "The motherboard header it is connected to, if there is no Corsair hub.",
    "set.auto": "Automatic",
    "set.lang": "Language", "set.langDesc": "Automatic follows the Windows display language.",
    "set.langAuto": "Automatic",
    "set.updates": "Updates", "set.check": "Check", "set.install": "Install",
    "set.autoUpdate": "Install automatically", "set.autoUpdateDesc": "Downloads, verifies and installs; goes back to the previous version if the new one does not start.",
    "set.driver": "Sensor driver", "set.driverDesc": "Needed for the CPU and the motherboard. Repair restarts the driver and reinstalls it if that is not enough.",
    "set.info": "About", "set.board": "Motherboard", "set.fw": "Hub firmware", "set.project": "Project page",
    "set.problem": "Something wrong?", "set.problemDesc": "Opens a GitHub issue with your PC details filled in.", "set.report": "Report a problem",
    "upd.checking": "Checking…", "upd.uptodate": "Up to date", "upd.available": "Available", "upd.downloading": "Downloading…",
    "upd.ready": "Ready", "upd.installing": "Installing…", "upd.failed": "Error",
    "upd.version": "Version {0}", "upd.newVersion": "Version {0} available", "upd.latest": "This is the latest version.", "upd.installed": "Installed: {0}",

    "toast.saved": "Saved", "toast.report": "PC details copied: opening GitHub",

    "nav.health": "Health", "nav.sessions": "Sessions",
    "h.title.liquid": "Cooling health", "h.title.air": "CPU cooler health",
    "h.intro": "Compares how your cooling performs now with how it performed at the start, at the same CPU load. Dust, ageing paste or a slowing pump show up here before they become a problem.",
    "h.none": "Cooling health needs the CPU temperature and power: check the sensor driver in Settings.",
    "h.collecting": "Learning how your cooling behaves. It needs {0} minutes with a steady CPU load (games, renders, builds): {1} so far.",
    "h.waiting": "Not enough steady load in the last two weeks to compare: play or work for a while and check again.",
    "h.ok": "All good", "h.warn": "Worse than at the start", "h.learning": "Learning", "h.wait": "Waiting for data",
    "h.radiator": "Radiator and fans", "h.radiatorDesc": "How far the liquid rises above the {0} for every 100 W of CPU power.",
    "h.contact": "CPU to liquid", "h.contactDesc": "How far the CPU sits above the liquid for every 100 W: thermal paste, mounting, pump flow.",
    "h.cooler": "CPU cooler", "h.coolerDesc": "How far the CPU rises above the {0} for every 100 W of power.",
    "h.pump": "Pump", "h.pumpDesc": "Average speed under load. A drop can mean wear, unless you changed the pump profile.",
    "h.room": "room", "h.idle": "day's idle temperature",
    "h.ref": "Reference", "h.now": "Now", "h.per100": "°C/100 W",
    "h.deltaUp": "{0} °C warmer at your usual load ({1} W)", "h.deltaDown": "{0} °C cooler at your usual load ({1} W)",
    "h.deltaSame": "Same as the reference", "h.pumpDelta": "{0}% compared with the reference",
    "h.source.room": "Room temperature from the fan sensors.", "h.source.idle": "No room sensor: the reference is the day's idle temperature.",
    "h.since": "Reference from {0}, {1} minutes under load.", "h.resetHint": "Reset it after cleaning the radiator or changing the thermal paste.",
    "h.reset": "Reset reference", "h.confirm": "Confirm reset",
    "s.live": "Recording: {0}, for {1}", "s.none": "Play a game full screen: when you close it, its summary appears here.",
    "s.cpu": "CPU", "s.gpu": "GPU", "s.liquid": "Liquid", "s.power": "Power", "s.avg": "avg {0}", "s.hot": "hot spot {0}",
    "s.vsLast": "vs last time", "s.same": "Same temperatures as last time",
    "set.notify": "Notifications", "set.sessionNotify": "Gaming session summary", "set.sessionNotifyDesc": "A notification when a game closes.",
    "set.discord": "Discord", "set.discordDesc": "Webhook of a channel (Server settings → Integrations → Webhooks) and, if you want a mention, your user ID.",
    "set.discordUser": "User ID (optional)", "set.test": "Test",
    "set.discordAlerts": "Send alerts and cooling warnings", "set.discordSessions": "Send gaming session summaries",
    "toast.discordOk": "Sent: check the channel", "toast.discordBad": "Webhook address not valid",
  },
  it: {
    "nav.overview": "Panoramica", "nav.charts": "Grafici", "nav.sensors": "Sensori", "nav.alerts": "Avvisi", "nav.settings": "Impostazioni",
    "side.sensors": "Sensori", "side.waiting": "In attesa", "side.thisPc": "Questo PC", "side.update": "Aggiorna", "side.version": "Versione {0}",
    "range.5": "5 min", "range.15": "15 min", "range.60": "1 ora",
    "search": "Cerca un sensore",
    "banner.title": "Driver dei sensori non attivo",
    "banner.text": "Temperatura, frequenza e potenza della CPU e le ventole della scheda madre non sono leggibili.",
    "repair": "Ripara", "repairing": "Riparo…",

    "cooler.liquid": "Liquido", "cooler.pump": "Pompa", "cooler.fans": "Ventole radiatore",
    "cooler.na": "Non disponibile",
    "cooler.needHub": "Serve il System Hub collegato alla USB.", "cooler.how": "Come",
    "cooler.how1": "Collega il cavo USB del System Hub a un header USB 2.0 della scheda madre.",
    "cooler.how2": "Chiudi iCUE se è aperto: il hub accetta un solo programma.",
    "cooler.how3": "Riavvia il PC.",
    "cooler.generic": "Dissipatore a liquido",
    "chip.waiting": "In attesa", "chip.pumpSlow": "Pompa lenta", "chip.liquidHot": "Liquido caldo", "chip.liquidWarm": "Liquido tiepido",
    "chip.ok": "Tutto regolare", "chip.boardPump": "Pompa dalla scheda madre",
    "pump.none": "Nessuna lettura", "pump.hub": "Dal hub iCUE LINK", "pump.header": "Dal connettore {0}",
    "fans.avg": "Media di {0} ventole", "fans.needHub": "Servono i dati del hub", "fans.na": "Non disponibile",
    "spark.temp": "min {0} · max {1} °C negli ultimi 15 min", "spark.pump": "pompa {0}–{1} rpm negli ultimi 15 min",

    "hub.ok": "Collegato", "hub.notfound": "Hub non collegato", "hub.locked": "Hub in modalità iCUE", "hub.busy": "Hub occupato", "hub.error": "Hub non risponde",
    "drv.ok": "Sensori attivi", "drv.notinstalled": "Driver non installato", "drv.stopped": "Driver fermo", "drv.unavailable": "Driver non attivo",
    "drvChip.ok": "Attivo", "drvChip.notinstalled": "Non installato", "drvChip.stopped": "Fermo", "drvChip.unavailable": "Non risponde",

    "comp.temp": "Temperatura", "comp.load": "Carico", "comp.clock": "Frequenza", "comp.power": "Potenza", "comp.voltage": "Tensione core", "comp.fan": "Ventola",
    "mem.title": "Memoria", "mem.of": "di {0} GB", "mem.free": "{0} GB liberi",
    "disks.title": "Dischi", "disks.count": "{0} unità", "disks.none": "Nessun disco letto",
    "net.title": "Rete", "net.down": "Download", "net.up": "Upload", "net.none": "Nessuna scheda di rete attiva",
    "net.total": "{0} ricevuti, {1} inviati dall'avvio",
    "kind.ethernet": "Ethernet", "kind.wifi": "Wi-Fi", "kind.cellular": "Cellulare", "kind.virtual": "Virtuale", "kind.other": "Rete",

    "ch.temps": "Temperature", "ch.speeds": "Velocità", "ch.load": "Carico e potenza", "ch.net": "Rete",
    "ch.cpuLoad": "Carico CPU", "ch.gpuLoad": "Carico GPU", "ch.ram": "RAM", "ch.fans": "Ventole",
    "fans.title": "Ventole", "fans.none": "Nessuna ventola letta",
    "src.board": "Scheda madre", "src.hub": "iCUE LINK",

    "grp.cooling": "Raffreddamento", "grp.cpu": "CPU", "grp.gpu": "GPU", "grp.mem": "Memoria", "grp.board": "Scheda madre", "grp.hub": "iCUE LINK",
    "grp.disk": "Disco {0}", "grp.net": "Rete {0}", "grp.fansBoard": "Ventole scheda madre", "grp.fansHub": "Ventole iCUE LINK", "grp.error": "Errore",
    "sens.fansAvg": "Ventole radiatore (media)", "sens.none": "Nessun sensore per «{0}»",

    "rules.title": "Soglie", "rules.hint": "Avviso dopo 5 s (pompa) o 10 s", "rules.hint10": "Avviso dopo 10 s",
    "rule.pump": "Pompa lenta", "rule.pumpDesc": "Sotto questi giri", "rule.liquid": "Liquido caldo", "rule.cpu": "CPU calda", "rule.gpu": "GPU calda",
    "rule.above": "Sopra questa temperatura", "rule.now": "ora {0}", "rule.noReading": "nessuna lettura",
    "events.title": "Cronologia", "events.none": "Nessun avviso da quando l'app è aperta.",

    "set.general": "Generali",
    "set.tray": "Icona nell'area di notifica", "set.trayDesc": "Il valore mostrato accanto all'orologio.",
    "set.sound": "Suono con gli avvisi",
    "set.pump": "Pompa del dissipatore a liquido", "set.pumpDesc": "Il connettore della scheda madre a cui è collegata, se non c'è un hub Corsair.",
    "set.auto": "Automatico",
    "set.lang": "Lingua", "set.langDesc": "Automatica segue la lingua di Windows.",
    "set.langAuto": "Automatica",
    "set.updates": "Aggiornamenti", "set.check": "Controlla", "set.install": "Installa",
    "set.autoUpdate": "Installa da solo", "set.autoUpdateDesc": "Scarica, verifica e installa; se la nuova versione non parte torna alla precedente.",
    "set.driver": "Driver dei sensori", "set.driverDesc": "Serve per CPU e scheda madre. Ripara riavvia il driver e, se non basta, lo reinstalla.",
    "set.info": "Informazioni", "set.board": "Scheda madre", "set.fw": "Firmware hub", "set.project": "Pagina del progetto",
    "set.problem": "Qualcosa non va?", "set.problemDesc": "Apre una segnalazione su GitHub con i dati del PC già compilati.", "set.report": "Segnala un problema",
    "upd.checking": "Controllo…", "upd.uptodate": "Aggiornata", "upd.available": "Disponibile", "upd.downloading": "Download…",
    "upd.ready": "Pronta", "upd.installing": "Installazione…", "upd.failed": "Errore",
    "upd.version": "Versione {0}", "upd.newVersion": "Versione {0} disponibile", "upd.latest": "È l'ultima versione.", "upd.installed": "Installata: {0}",

    "toast.saved": "Salvato", "toast.report": "Dati del PC copiati: si apre GitHub",

    "nav.health": "Salute", "nav.sessions": "Sessioni",
    "h.title.liquid": "Salute del raffreddamento", "h.title.air": "Salute del dissipatore CPU",
    "h.intro": "Confronta come raffredda oggi con come raffreddava all'inizio, allo stesso carico della CPU. Polvere, pasta termica che invecchia o una pompa che rallenta si vedono qui prima che diventino un problema.",
    "h.none": "Servono temperatura e potenza della CPU: controlla il driver dei sensori nelle Impostazioni.",
    "h.collecting": "Sto imparando come si comporta il raffreddamento. Servono {0} minuti con la CPU sotto carico costante (giochi, render, compilazioni): finora {1}.",
    "h.waiting": "Nelle ultime due settimane non c'è stato abbastanza carico costante per confrontare: gioca o lavora un po' e ricontrolla.",
    "h.ok": "Tutto regolare", "h.warn": "Peggio che all'inizio", "h.learning": "In apprendimento", "h.wait": "In attesa di dati",
    "h.radiator": "Radiatore e ventole", "h.radiatorDesc": "Di quanto il liquido sale sopra la {0} per ogni 100 W della CPU.",
    "h.contact": "Dalla CPU al liquido", "h.contactDesc": "Di quanto la CPU sta sopra il liquido per ogni 100 W: pasta termica, montaggio, flusso della pompa.",
    "h.cooler": "Dissipatore CPU", "h.coolerDesc": "Di quanto la CPU sale sopra la {0} per ogni 100 W.",
    "h.pump": "Pompa", "h.pumpDesc": "Velocità media sotto carico. Un calo può indicare usura, se non hai cambiato il profilo della pompa.",
    "h.room": "temperatura della stanza", "h.idle": "temperatura a riposo del giorno",
    "h.ref": "Riferimento", "h.now": "Ora", "h.per100": "°C/100 W",
    "h.deltaUp": "{0} °C più caldo al carico abituale ({1} W)", "h.deltaDown": "{0} °C più fresco al carico abituale ({1} W)",
    "h.deltaSame": "Come il riferimento", "h.pumpDelta": "{0}% rispetto al riferimento",
    "h.source.room": "Temperatura della stanza dai sensori delle ventole.", "h.source.idle": "Nessun sensore della stanza: il riferimento è la temperatura a riposo del giorno.",
    "h.since": "Riferimento dal {0}, {1} minuti sotto carico.", "h.resetHint": "Reimpostalo dopo aver pulito il radiatore o cambiato la pasta termica.",
    "h.reset": "Reimposta riferimento", "h.confirm": "Conferma",
    "s.live": "In registrazione: {0}, da {1}", "s.none": "Gioca a qualcosa a schermo intero: quando chiudi il gioco, il riepilogo compare qui.",
    "s.cpu": "CPU", "s.gpu": "GPU", "s.liquid": "Liquido", "s.power": "Potenza", "s.avg": "media {0}", "s.hot": "hot spot {0}",
    "s.vsLast": "rispetto all'ultima volta", "s.same": "Stesse temperature dell'ultima volta",
    "set.notify": "Notifiche", "set.sessionNotify": "Riepilogo delle sessioni di gioco", "set.sessionNotifyDesc": "Una notifica quando chiudi un gioco.",
    "set.discord": "Discord", "set.discordDesc": "Webhook di un canale (Impostazioni server → Integrazioni → Webhook) e, se vuoi essere menzionato, il tuo ID utente.",
    "set.discordUser": "ID utente (facoltativo)", "set.test": "Prova",
    "set.discordAlerts": "Invia avvisi e problemi di raffreddamento", "set.discordSessions": "Invia i riepiloghi delle sessioni",
    "toast.discordOk": "Inviato: controlla il canale", "toast.discordBad": "Indirizzo del webhook non valido",
  },
};

function t(key, ...args) {
  const s = STRINGS[LANG][key] ?? STRINGS.en[key] ?? key;
  return args.length ? s.replace(/\{(\d)\}/g, (m, i) => args[+i] ?? "") : s;
}

function translatePage() {
  document.documentElement.lang = LANG;
  document.querySelectorAll("[data-t]").forEach((el) => { el.textContent = t(el.dataset.t); });
  document.querySelectorAll("[data-t-ph]").forEach((el) => { el.placeholder = t(el.dataset.tPh); });
}
