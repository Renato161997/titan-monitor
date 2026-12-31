//! Host context for the kiosk view: per-core load, load average, uptime, root disk use,
//! hostname and the address used for outbound traffic.

use crate::sysfs::{read, root};
use serde_json::{json, Value};
use std::ffi::CString;
use std::net::UdpSocket;

#[derive(Default)]
pub struct Host {
    cores: Vec<(u64, u64)>,
}

impl Host {
    pub fn read(&mut self) -> Value {
        let r = root();
        let stat = read(r.join("proc/stat")).unwrap_or_default();
        let mut now: Vec<(u64, u64)> = Vec::new();
        for line in stat
            .lines()
            .filter(|l| l.starts_with("cpu") && l.as_bytes().get(3).is_some_and(u8::is_ascii_digit))
        {
            let v: Vec<u64> = line
                .split_whitespace()
                .skip(1)
                .filter_map(|x| x.parse().ok())
                .collect();
            if v.len() >= 4 {
                let idle = v[3] + v.get(4).copied().unwrap_or(0);
                now.push((idle, v.iter().take(8).sum()));
            }
        }
        let cores: Vec<Value> = if now.len() == self.cores.len() {
            now.iter()
                .zip(&self.cores)
                .map(|((idle, total), (pi, pt))| {
                    let dt = total.saturating_sub(*pt);
                    if dt == 0 {
                        Value::Null
                    } else {
                        json!(
                            (1000.0 * (1.0 - idle.saturating_sub(*pi) as f64 / dt as f64)).round()
                                / 10.0
                        )
                    }
                })
                .collect()
        } else {
            Vec::new()
        };
        self.cores = now;

        let load: Vec<f64> = read(r.join("proc/loadavg"))
            .map(|s| {
                s.split_whitespace()
                    .take(3)
                    .filter_map(|x| x.parse().ok())
                    .collect()
            })
            .unwrap_or_default();
        let uptime = read(r.join("proc/uptime")).and_then(|s| {
            s.split_whitespace()
                .next()
                .and_then(|x| x.parse::<f64>().ok())
        });
        let hostname = read(r.join("proc/sys/kernel/hostname")).unwrap_or_default();
        json!({
            "cores": cores,
            "load": load,
            "uptime": uptime,
            "disk": root_disk(),
            "hostname": hostname,
            "address": address(),
        })
    }
}

/// Use of the root file system, as `df /` reports it.
fn root_disk() -> Value {
    let path = CString::new(root().to_string_lossy().as_bytes()).unwrap_or_default();
    let mut st: libc::statvfs = unsafe { std::mem::zeroed() };
    if unsafe { libc::statvfs(path.as_ptr(), &mut st) } != 0 || st.f_blocks == 0 {
        return Value::Null;
    }
    let size = st.f_frsize as f64;
    let total = st.f_blocks as f64 * size;
    let used = (st.f_blocks - st.f_bfree) as f64 * size;
    let avail = st.f_bavail as f64 * size;
    // Same percentage as df: blocks reserved for root do not count as free.
    json!({ "used": used, "free": avail, "total": total, "percent": (used / (used + avail) * 1000.0).round() / 10.0 })
}

/// The local address the kernel would use to reach the Internet. connect() on UDP sends nothing.
fn address() -> Option<String> {
    let s = UdpSocket::bind("0.0.0.0:0").ok()?;
    s.connect("192.0.2.1:9").ok()?;
    let ip = s.local_addr().ok()?.ip();
    (!ip.is_unspecified()).then(|| ip.to_string())
}
