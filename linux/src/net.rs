//! Throughput per network interface from /sys/class/net/*/statistics.

use crate::sysfs::{num, read, root};
use std::collections::HashMap;
use std::fs;
use std::time::Instant;

#[derive(Clone, Default)]
pub struct Adapter {
    pub name: String,
    pub kind: &'static str,
    pub primary: bool,
    pub down: Option<f64>, // bit/s
    pub up: Option<f64>,
    pub link: Option<f64>, // bit/s
}

#[derive(Default)]
pub struct Network {
    last: HashMap<String, (u64, u64, Instant)>,
    pub session_rx: u64,
    pub session_tx: u64,
}

impl Network {
    pub fn poll(&mut self) -> Vec<Adapter> {
        let r = root();
        let primary = default_route_interface();
        let mut list = Vec::new();
        let Ok(entries) = fs::read_dir(r.join("sys/class/net")) else {
            return list;
        };
        for e in entries.flatten() {
            let name = e.file_name().to_string_lossy().to_string();
            let dir = e.path();
            if name == "lo" || read(dir.join("operstate")).as_deref() == Some("down") {
                continue;
            }
            let (Some(rx), Some(tx)) = (
                num(dir.join("statistics/rx_bytes")),
                num(dir.join("statistics/tx_bytes")),
            ) else {
                continue;
            };
            let (rx, tx) = (rx as u64, tx as u64);
            let now = Instant::now();
            let is_primary = primary.as_deref() == Some(name.as_str());
            let mut a = Adapter {
                kind: kind(&name),
                primary: is_primary,
                link: num(dir.join("speed"))
                    .filter(|s| *s > 0.0)
                    .map(|mbit| mbit * 1e6),
                ..Default::default()
            };
            if let Some((prx, ptx, at)) = self.last.get(&name) {
                let secs = now.duration_since(*at).as_secs_f64();
                if secs > 0.2 && rx >= *prx && tx >= *ptx {
                    a.down = Some((rx - prx) as f64 * 8.0 / secs);
                    a.up = Some((tx - ptx) as f64 * 8.0 / secs);
                    if is_primary {
                        self.session_rx += rx - prx;
                        self.session_tx += tx - ptx;
                    }
                }
            }
            self.last.insert(name.clone(), (rx, tx, now));
            a.name = name;
            list.push(a);
        }
        list.sort_by(|a, b| b.primary.cmp(&a.primary).then(a.name.cmp(&b.name)));
        list
    }
}

/// The interface of the IPv4 default route, from /proc/net/route.
fn default_route_interface() -> Option<String> {
    let text = read(root().join("proc/net/route"))?;
    text.lines()
        .skip(1)
        .filter_map(|l| {
            let f: Vec<&str> = l.split_whitespace().collect();
            (f.len() > 7 && f[1] == "00000000" && f[7] == "00000000").then(|| {
                (
                    f[0].to_string(),
                    f.get(6).and_then(|m| m.parse::<u32>().ok()).unwrap_or(0),
                )
            })
        })
        .min_by_key(|(_, metric)| *metric)
        .map(|(name, _)| name)
}

fn kind(name: &str) -> &'static str {
    let dir = root().join("sys/class/net").join(name);
    if dir.join("wireless").exists() || dir.join("phy80211").exists() {
        return "wifi";
    }
    let virtual_dev = fs::read_link(&dir)
        .map(|p| p.to_string_lossy().contains("/virtual/"))
        .unwrap_or(false);
    if virtual_dev
        || [
            "docker",
            "veth",
            "br-",
            "virbr",
            "tun",
            "tap",
            "wg",
            "tailscale",
            "zt",
        ]
        .iter()
        .any(|p| name.starts_with(p))
    {
        return "virtual";
    }
    if name.starts_with("ww") {
        return "cellular";
    }
    "ethernet"
}
