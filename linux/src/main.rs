//! Titan Monitor for Linux: reads the sensors once a second and serves the same interface as the
//! Windows app to a browser. Read-only.

mod homepulse;
mod host;
mod icue;
mod net;
mod server;
mod sysfs;
mod update;

use serde_json::{json, Value};
use std::collections::VecDeque;
use std::net::SocketAddr;
use std::sync::{Arc, Mutex};
use std::thread;
use std::time::{Duration, Instant, SystemTime, UNIX_EPOCH};

// Release builds set TITANMON_VERSION to the app version; plain builds use the crate version.
const VERSION: &str = match option_env!("TITANMON_VERSION") {
    Some(v) => v,
    None => env!("CARGO_PKG_VERSION"),
};
const HISTORY: usize = 3600;
const KEYS: [&str; 12] = [
    "cpu", "gpu", "liquid", "pump", "fans", "cpuLoad", "gpuLoad", "cpuPower", "gpuPower", "ram",
    "netDown", "netUp",
];

struct Config {
    listen: SocketAddr,
    code: Option<String>,
}

/// /etc/titan-monitor.conf (or the path in TITANMON_CONFIG): `listen = host:port`, `code = ...`.
fn config() -> Config {
    let path =
        std::env::var("TITANMON_CONFIG").unwrap_or_else(|_| "/etc/titan-monitor.conf".into());
    let text = std::fs::read_to_string(&path).unwrap_or_default();
    let get = |key: &str| {
        text.lines()
            .filter(|l| !l.trim_start().starts_with('#'))
            .filter_map(|l| l.split_once('='))
            .find(|(k, _)| k.trim() == key)
            .map(|(_, v)| v.trim().to_string())
    };
    let listen: SocketAddr = get("listen")
        .and_then(|v| v.parse().ok())
        .unwrap_or_else(|| "127.0.0.1:8765".parse().unwrap());
    // On the local network a code is mandatory; on loopback it is not needed.
    let code = if listen.ip().is_loopback() {
        None
    } else {
        Some(get("code").filter(|c| c.len() >= 8).unwrap_or_else(|| {
            let c = server::new_code();
            eprintln!(
                "titan-monitor: no access code in {path} (8+ characters); using {c} until restart"
            );
            c
        }))
    };
    Config { listen, code }
}

#[derive(Default)]
struct Shared {
    last: Option<Snapshot>,
    times: VecDeque<i64>,
    series: Vec<VecDeque<Option<f64>>>,
}

#[derive(Clone, Default)]
struct Snapshot {
    t: i64,
    sys: Arc<sysfs::System>,
    hub: icue::Reading,
    liquid: Option<f64>,
    pump: Option<f64>,
    fans_avg: Option<f64>,
    ambient: Option<f64>,
    cooler_name: String,
    hub_fans: Vec<sysfs::Fan>,
    hub_details: Vec<sysfs::Reading>,
    adapters: Vec<net::Adapter>,
    session_rx: u64,
    session_tx: u64,
    host: Value,
}

fn now_ms() -> i64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_millis() as i64)
        .unwrap_or(0)
}

fn r(v: Option<f64>, digits: i32) -> Value {
    match v {
        Some(x) if x.is_finite() => {
            let p = 10f64.powi(digits);
            json!((x * p).round() / p)
        }
        _ => Value::Null,
    }
}

impl Snapshot {
    fn primary(&self) -> Option<&net::Adapter> {
        self.adapters.iter().find(|a| a.primary)
    }

    fn values(&self) -> [Option<f64>; 12] {
        let s = &self.sys;
        let n = self.primary();
        [
            s.cpu.temp,
            s.gpu.temp,
            self.liquid,
            self.pump,
            self.fans_avg,
            s.cpu.load,
            s.gpu.load,
            s.cpu.power,
            s.gpu.power,
            s.ram.load,
            n.and_then(|a| a.down),
            n.and_then(|a| a.up),
        ]
    }

    fn tick(&self) -> Value {
        let s = &self.sys;
        let n = self.primary();
        let mut fans: Vec<Value> = self
            .hub_fans
            .iter()
            .chain(s.fans.iter())
            .map(|f| json!({"name": f.name, "source": f.source, "rpm": r(f.rpm, 0)}))
            .collect();
        fans.truncate(64);
        let mut details: Vec<Value> = s
            .details
            .iter()
            .chain(self.hub_details.iter())
            .map(|d| json!({"g": d.group, "l": d.label, "v": r(d.value, 2), "u": d.unit}))
            .collect();
        for a in &self.adapters {
            let g = format!("net:{}", a.name);
            details.push(
                json!({"g": g, "l": "Download", "v": r(a.down.map(|v| v / 1e6), 2), "u": "Mb/s"}),
            );
            details.push(
                json!({"g": g, "l": "Upload", "v": r(a.up.map(|v| v / 1e6), 2), "u": "Mb/s"}),
            );
            if a.link.is_some() {
                details.push(json!({"g": g, "l": "Link speed", "v": r(a.link.map(|v| v / 1e6), 0), "u": "Mb/s"}));
            }
        }
        let hub_state = self.hub.state.unwrap_or(icue::HubState::NotFound);
        json!({
            "type": "tick",
            "t": self.t,
            // No kernel driver to check on Linux: "ok" keeps the Windows driver banner hidden.
            "driver": "ok",
            "hub": {
                "state": hub_state.key(), "detail": self.hub.detail, "firmware": self.hub.firmware,
                "name": self.cooler_name, "pumpSource": if self.pump.is_some() { "hub" } else { "" },
                "board": s.board, "seen": hub_state != icue::HubState::NotFound,
            },
            "cooler": {"liquid": r(self.liquid, 1), "pump": r(self.pump, 0), "fans": r(self.fans_avg, 0)},
            "cpu": {"name": s.cpu.name, "temp": r(s.cpu.temp, 1), "load": r(s.cpu.load, 0), "power": r(s.cpu.power, 1), "clock": r(s.cpu.clock, 0), "voltage": null},
            "gpu": {
                "name": s.gpu.name, "temp": r(s.gpu.temp, 1), "hot": r(s.gpu.hot, 1), "load": r(s.gpu.load, 0), "power": r(s.gpu.power, 1),
                "clock": r(s.gpu.clock, 0), "fan": r(s.gpu.fan, 0), "vramUsed": r(s.gpu.vram_used, 0), "vramTotal": r(s.gpu.vram_total, 0),
            },
            "ram": {"used": r(s.ram.used, 1), "total": r(s.ram.total, 1), "load": r(s.ram.load, 0)},
            "net": {
                "name": n.map(|a| a.name.clone()), "kind": n.map(|a| a.kind), "down": r(n.and_then(|a| a.down), 0), "up": r(n.and_then(|a| a.up), 0),
                "link": n.and_then(|a| a.link), "rx": self.session_rx, "tx": self.session_tx,
                "adapters": self.adapters.iter().map(|a| json!({"name": a.name, "kind": a.kind, "primary": a.primary, "down": r(a.down, 0), "up": r(a.up, 0)})).collect::<Vec<_>>(),
            },
            "disks": s.disks.iter().map(|d| json!({"name": d.name, "temp": r(d.temp, 0), "used": null})).collect::<Vec<_>>(),
            "fans": fans,
            "details": details,
            "alerts": [],
            "host": self.host,
        })
    }

    fn metrics(&self) -> String {
        let s = &self.sys;
        let mut out = String::new();
        let mut metric = |name: &str, help: &str, rows: Vec<(String, Option<f64>)>| {
            let rows: Vec<_> = rows
                .into_iter()
                .filter_map(|(l, v)| v.map(|v| (l, v)))
                .collect();
            if rows.is_empty() {
                return;
            }
            out.push_str(&format!(
                "# HELP titanmon_{name} {help}\n# TYPE titanmon_{name} gauge\n"
            ));
            for (labels, v) in rows {
                out.push_str(&format!(
                    "titanmon_{name}{labels} {}\n",
                    (v * 1000.0).round() / 1000.0
                ));
            }
        };
        let l = |k: &str, v: &str| {
            format!(
                "{{{k}=\"{}\"}}",
                v.replace('\\', "\\\\").replace('"', "\\\"")
            )
        };
        metric(
            "temperature_celsius",
            "Component temperature.",
            vec![
                (l("sensor", "cpu"), s.cpu.temp),
                (l("sensor", "gpu"), s.gpu.temp),
                (l("sensor", "gpu_hotspot"), s.gpu.hot),
                (l("sensor", "liquid"), self.liquid),
                (l("sensor", "room"), self.ambient),
            ],
        );
        metric(
            "load_percent",
            "Load.",
            vec![
                (l("sensor", "cpu"), s.cpu.load),
                (l("sensor", "gpu"), s.gpu.load),
                (l("sensor", "memory"), s.ram.load),
            ],
        );
        metric(
            "power_watts",
            "Power draw.",
            vec![
                (l("sensor", "cpu"), s.cpu.power),
                (l("sensor", "gpu"), s.gpu.power),
            ],
        );
        metric("pump_rpm", "Pump speed.", vec![(String::new(), self.pump)]);
        metric(
            "fan_rpm",
            "Fan speed.",
            self.hub_fans
                .iter()
                .chain(s.fans.iter())
                .map(|f| {
                    (
                        format!(
                            "{{fan=\"{}\",source=\"{}\"}}",
                            f.name.replace('"', "'"),
                            f.source
                        ),
                        f.rpm,
                    )
                })
                .collect(),
        );
        let n = self.primary();
        metric(
            "network_bits_per_second",
            "Throughput of the active adapter.",
            vec![
                (l("direction", "down"), n.and_then(|a| a.down)),
                (l("direction", "up"), n.and_then(|a| a.up)),
            ],
        );
        metric(
            "disk_temperature_celsius",
            "Disk temperature.",
            s.disks
                .iter()
                .map(|d| (l("disk", &d.name), d.temp))
                .collect(),
        );
        out
    }
}

struct App {
    shared: Mutex<Shared>,
}

impl server::Source for App {
    fn initial(&self) -> Vec<String> {
        let sh = self.shared.lock().unwrap();
        let series: serde_json::Map<String, Value> = KEYS
            .iter()
            .enumerate()
            .map(|(i, k)| {
                (
                    k.to_string(),
                    Value::Array(
                        sh.series
                            .get(i)
                            .map(|s| {
                                s.iter()
                                    .map(|v| {
                                        r(
                                            *v,
                                            if v.is_some_and(|x| x.abs() >= 1000.0) {
                                                0
                                            } else {
                                                1
                                            },
                                        )
                                    })
                                    .collect()
                            })
                            .unwrap_or_default(),
                    ),
                )
            })
            .collect();
        let mut out = vec![
            json!({
                "type": "settings",
                "settings": {"liquidMax": 45, "pumpMin": 600, "cpuMax": 95, "gpuMax": 85, "trayMetric": "liquid", "pumpHeader": ""},
                "features": {"health": false, "sessions": false, "alerts": false, "settings": false},
                "platform": format!("Linux · {VERSION}"),
            })
            .to_string(),
            json!({"type": "history", "t": sh.times, "series": series}).to_string(),
        ];
        if let Some(s) = &sh.last {
            out.push(s.tick().to_string());
        }
        out
    }

    fn metrics(&self) -> String {
        self.shared
            .lock()
            .unwrap()
            .last
            .as_ref()
            .map(|s| s.metrics())
            .unwrap_or_default()
    }
}

fn main() {
    if std::env::args().any(|a| a == "--version") {
        println!("titan-monitor {VERSION}");
        return;
    }
    let once = std::env::args().any(|a| a == "--once");
    let cfg = config();
    if std::env::args().any(|a| a == "--update") {
        let force = std::env::args().any(|a| a == "--force");
        let ip = cfg.listen.ip();
        let ip = if ip.is_unspecified() {
            "127.0.0.1".parse().unwrap()
        } else {
            ip
        };
        let health = format!("http://{}/healthz", SocketAddr::new(ip, cfg.listen.port()));
        match update::update(VERSION, &health, force) {
            Ok(m) => println!("titan-monitor: {m}"),
            Err(e) => {
                eprintln!("titan-monitor: update failed: {e}");
                std::process::exit(1);
            }
        }
        return;
    }
    let app = Arc::new(App {
        shared: Mutex::new(Shared {
            series: vec![VecDeque::new(); KEYS.len()],
            ..Default::default()
        }),
    });
    let events = server::Broadcaster::new();
    if !once {
        if let Err(e) = server::serve(cfg.listen, cfg.code.clone(), app.clone(), events.clone()) {
            eprintln!("titan-monitor: cannot listen on {}: {e}", cfg.listen);
            std::process::exit(1);
        }
        let url = match &cfg.code {
            Some(c) => format!("http://{}/?code={c}", cfg.listen),
            None => format!("http://{}/", cfg.listen),
        };
        eprintln!("titan-monitor {VERSION}: {url}");
    }

    let mut sensors = sysfs::Sensors::new();
    let mut network = net::Network::default();
    let mut host = host::Host::default();
    let mut panel = homepulse::Panel::new(cfg.listen.ip().is_loopback());
    let mut hub = icue::Hub::new();
    let mut hub_at = Instant::now() - Duration::from_secs(10);
    let mut hub_last = icue::Reading::default();
    let mut rounds = 0;
    loop {
        let started = Instant::now();
        let sys = sensors.read();
        // The hub is read every 2 s; reading it takes a few USB round trips.
        if hub_at.elapsed() >= Duration::from_secs(2) {
            hub_last = hub.poll();
            hub_at = Instant::now();
        }
        let mut snap = Snapshot {
            t: now_ms(),
            sys: Arc::new(sys),
            adapters: network.poll(),
            host: host.read(),
            ..Default::default()
        };
        panel.attach(&mut snap.host);
        snap.session_rx = network.session_rx;
        snap.session_tx = network.session_tx;
        apply_hub(&mut snap, &hub_last);

        if once {
            rounds += 1;
            if rounds == 2 {
                println!("{}", snap.tick());
                return;
            }
        } else {
            let tick = snap.tick().to_string();
            {
                let mut sh = app.shared.lock().unwrap();
                sh.times.push_back(snap.t);
                for (i, v) in snap.values().iter().enumerate() {
                    sh.series[i].push_back(*v);
                }
                if sh.times.len() > HISTORY {
                    sh.times.pop_front();
                    for s in sh.series.iter_mut() {
                        s.pop_front();
                    }
                }
                sh.last = Some(snap);
            }
            if events.count() > 0 {
                events.send(tick);
            }
        }
        let spent = started.elapsed();
        if spent < Duration::from_secs(1) {
            thread::sleep(Duration::from_secs(1) - spent);
        }
    }
}

fn apply_hub(s: &mut Snapshot, r: &icue::Reading) {
    s.hub = r.clone();
    s.cooler_name = "Corsair iCUE LINK".into();
    if r.state != Some(icue::HubState::Ok) {
        return;
    }
    let (mut fan_rpm, mut fan_temp) = (Vec::new(), Vec::new());
    for d in &r.devices {
        let rpm = r.rpm.iter().find(|(c, _)| *c == d.channel).map(|x| x.1);
        let temp = r.temp.iter().find(|(c, _)| *c == d.channel).map(|x| x.1);
        if d.is_cooler() {
            s.cooler_name = format!("Corsair {}", d.name);
            s.pump = rpm.or(s.pump);
            s.liquid = temp.or(s.liquid);
            continue;
        }
        if let Some(v) = rpm {
            s.hub_fans.push(sysfs::Fan {
                name: format!("{} · {}", d.name, d.channel),
                source: "hub",
                rpm: Some(v),
            });
            if d.is_fan() {
                fan_rpm.push(v);
            }
        }
        if let Some(t) = temp {
            s.hub_details.push(sysfs::Reading {
                group: "hub".into(),
                label: format!("{} temperature", d.name),
                value: Some(t),
                unit: "°C",
            });
            if d.is_fan() && t > 5.0 && t < 50.0 {
                fan_temp.push(t);
            }
        }
    }
    if !fan_rpm.is_empty() {
        s.fans_avg = Some(fan_rpm.iter().sum::<f64>() / fan_rpm.len() as f64);
    }
    s.ambient = fan_temp.iter().cloned().reduce(f64::min);
}
