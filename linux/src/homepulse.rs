//! Local kiosk readings. No subprocesses, external requests or user files.
//! Never attach these to a LAN listener.
use crate::sysfs::root;
use serde_json::{json, Value};
use std::fs::{self, File, OpenOptions};
use std::io::{Read, Write};
use std::net::{Ipv4Addr, TcpStream};
use std::os::fd::AsRawFd;
use std::os::unix::fs::{MetadataExt, OpenOptionsExt};
use std::path::Path;
use std::time::{Duration, Instant, SystemTime, UNIX_EPOCH};

const VOLUMES: [(&str, &[&str]); 3] = [
    ("homenas", &["fuseblk", "ntfs3"]),
    ("homebackup", &["fuseblk", "ntfs3"]),
    ("homelab", &["ext4"]),
];
const LIMIT: u64 = 65536;
const MAX_AGE: u64 = 90;

pub struct Panel {
    enabled: bool,
    updated: Option<Instant>,
    disks: Value,
}

impl Panel {
    pub fn new(local: bool) -> Self {
        Self {
            enabled: local,
            updated: None,
            disks: Value::Null,
        }
    }

    pub fn attach(&mut self, host: &mut Value) {
        if !self.enabled {
            return;
        }
        let r = root();
        if self
            .updated
            .is_none_or(|t| t.elapsed() >= Duration::from_secs(10))
        {
            // Mount units or a sample producer can appear after Titan starts.
            self.updated = Some(Instant::now());
            if self.disks.is_null()
                && !r.join("run/homepulse").is_dir()
                && !VOLUMES
                    .iter()
                    .any(|(name, _)| r.join("srv").join(name).is_dir())
            {
                return;
            }
            self.disks = read_disks(&r);
        }
        if self.disks.is_null() {
            return;
        }
        let status = recent(&r.join("run/homepulse/status.json"))
            .and_then(|s| serde_json::from_str::<Value>(&s).ok())
            .unwrap_or_default();
        let mut volumes = self.disks.clone();
        for (name, _) in VOLUMES {
            let key = if name == "homenas" { "foto" } else { name };
            if volumes[name].is_object() {
                volumes[name]["smart"] = match status["smart"][key].as_str() {
                    Some(v @ ("ok" | "fail")) => json!(v),
                    _ => json!("unknown"),
                };
            }
        }
        host["volumes"] = volumes;
        host["smb"] = json!(state(&status["services"]["SMB"]));
        host["pulse"] = json!({
            "services": group(&status["services"]), "compose": group(&status["compose"]),
            "lab": state(&status["lab"]), "pc": pc(&r)
        });
    }
}

/// Require a single mount of a filesystem root. Bind mounts of subtrees,
/// stacked mounts and leftover directories are not storage devices.
fn mount<'a>(table: &'a str, target: &str, types: &[&str]) -> Option<(&'a str, &'a str, &'a str)> {
    let mut rows = table
        .lines()
        .filter(|line| line.split_whitespace().nth(4) == Some(target));
    let row = rows.next()?;
    let mut fields = row.split_whitespace();
    let id = fields.next()?;
    let device = fields.nth(1)?;
    let kind = row.split_once(" - ")?.1.split_whitespace().next()?;
    (rows.next().is_none() && fields.next() == Some("/") && types.contains(&kind))
        .then_some((id, device, kind))
}

fn read_disks(r: &Path) -> Value {
    read_disks_with(r, || {
        if r == Path::new("/") && r.join("run/homepulse").is_dir() {
            local_sample()
        } else {
            None
        }
    })
}

fn read_disks_with(r: &Path, sample: impl FnOnce() -> Option<Value>) -> Value {
    let table = || fs::read_to_string(r.join("proc/self/mountinfo")).unwrap_or_default();
    let before = table();
    let base = r.join("srv");
    let parent = base.metadata().ok().map(|m| {
        let dev = m.dev();
        format!("{}:{}", libc::major(dev), libc::minor(dev))
    });
    let mut disks = json!({});
    let mut fallback = Vec::new();
    for (name, types) in VOLUMES {
        disks[name] = Value::Null;
        let target = base.join(name);
        let Some(identity) = mount(&before, &target.to_string_lossy(), types) else {
            continue;
        };
        let (id, dev, kind) = identity;
        if parent.as_deref().is_none_or(|p| p == dev) {
            continue;
        }
        if let Some(data) = storage(r, &target, id) {
            disks[name] = data;
        } else if kind == "fuseblk" {
            fallback.push((name, types, target, identity));
        }
    }
    // HomePulse also verifies the mount against its open descriptor. Use
    // its parallel reading only for an existing FUSE mount that stayed put.
    if !fallback.is_empty() {
        if let Some(sample) = sample() {
            let after = table();
            for (name, types, target, identity) in fallback {
                if mount(&after, &target.to_string_lossy(), types) == Some(identity) {
                    if let Some(data) = projected_disk(&sample["volumes"][name]) {
                        disks[name] = data;
                    }
                }
            }
        }
    }
    disks
}

fn storage(r: &Path, target: &Path, mount_id: &str) -> Option<Value> {
    let file = OpenOptions::new()
        .read(true)
        .custom_flags(libc::O_PATH | libc::O_DIRECTORY | libc::O_NOFOLLOW)
        .open(target)
        .ok()?;
    let fd = file.as_raw_fd();
    let info = fs::read_to_string(r.join(format!("proc/self/fdinfo/{fd}"))).ok()?;
    let id = info.lines().find_map(|s| s.strip_prefix("mnt_id:"))?.trim();
    if id != mount_id {
        return None;
    }
    stats(&file)
}

fn stats(file: &File) -> Option<Value> {
    let mut vfs = std::mem::MaybeUninit::uninit();
    // SAFETY: file owns the descriptor for the whole call. Read only on success.
    if unsafe { libc::fstatfs(file.as_raw_fd(), vfs.as_mut_ptr()) } != 0 {
        return None;
    }
    let st = unsafe { vfs.assume_init() };
    let unit = if st.f_frsize > 0 {
        st.f_frsize
    } else {
        st.f_bsize
    };
    space(st.f_blocks, st.f_bfree, st.f_bavail, unit as u64)
}

fn space(blocks: u64, free: u64, available: u64, size: u64) -> Option<Value> {
    if available > free || free > blocks || blocks == 0 || size == 0 {
        return None;
    }
    let used = (blocks - free).checked_mul(size)?;
    let free = available.checked_mul(size)?;
    let total = blocks.checked_mul(size)?;
    Some(json!({"used":used, "free":free, "total":total}))
}

fn projected_disk(v: &Value) -> Option<Value> {
    let total = v["total"].as_u64()?;
    let used = v["used"].as_u64()?;
    let free = v["free"].as_u64()?;
    (total > 0 && total < 1 << 53 && used.checked_add(free)? <= total)
        .then(|| json!({"used":used,"free":free,"total":total,"source":"homepulse"}))
}

// Fixed local endpoint. No proxy, redirects, credentials or retries.
fn local_sample() -> Option<Value> {
    let deadline = Instant::now() + Duration::from_millis(350);
    let remaining = || deadline.checked_duration_since(Instant::now());
    let addr = (Ipv4Addr::LOCALHOST, 8796).into();
    let mut socket = TcpStream::connect_timeout(&addr, remaining()?).ok()?;
    socket.set_write_timeout(Some(remaining()?)).ok()?;
    socket
        .write_all(
            b"GET /status.json HTTP/1.0\r\nHost: 127.0.0.1:8796\r\nConnection: close\r\n\r\n",
        )
        .ok()?;
    let mut bytes = Vec::new();
    let mut buf = [0; 4096];
    while bytes.len() <= LIMIT as usize {
        socket.set_read_timeout(Some(remaining()?)).ok()?;
        let n = socket.read(&mut buf).ok()?;
        if n == 0 {
            return decode_sample(&bytes);
        }
        bytes.extend_from_slice(&buf[..n]);
    }
    None
}

fn decode_sample(bytes: &[u8]) -> Option<Value> {
    let (header, body) = std::str::from_utf8(bytes).ok()?.split_once("\r\n\r\n")?;
    let mut lines = header.lines();
    let mut status = lines.next()?.split_ascii_whitespace();
    if !matches!(status.next()?, "HTTP/1.0" | "HTTP/1.1") || status.next()? != "200" {
        return None;
    }
    let mut len = None;
    for line in lines {
        let (key, value) = line.split_once(':')?;
        if key.eq_ignore_ascii_case("transfer-encoding") {
            return None;
        }
        if key.eq_ignore_ascii_case("content-length") {
            if len.is_some() {
                return None;
            }
            len = Some(value.trim().parse::<usize>().ok()?);
        }
    }
    if len? != body.len() {
        return None;
    }
    serde_json::from_str(body).ok()
}

fn recent(path: &Path) -> Option<String> {
    let file = OpenOptions::new()
        .read(true)
        .custom_flags(libc::O_NONBLOCK | libc::O_NOFOLLOW)
        .open(path)
        .ok()?;
    let meta = file.metadata().ok()?;
    if !meta.is_file()
        || meta.len() > LIMIT
        || meta.modified().ok()?.elapsed().ok()? > Duration::from_secs(MAX_AGE)
    {
        return None;
    }
    let mut text = String::new();
    file.take(LIMIT + 1).read_to_string(&mut text).ok()?;
    (text.len() <= LIMIT as usize).then_some(text)
}

fn state(value: &Value) -> &str {
    match value.as_str() {
        Some(s @ ("up" | "down" | "degraded")) => s,
        _ => "unknown",
    }
}

fn group(map: &Value) -> Value {
    let Some(obj) = map.as_object() else {
        return json!({});
    };
    Value::Object(
        obj.iter()
            .filter(|(k, _)| {
                (1..=32).contains(&k.len())
                    && k.bytes()
                        .all(|c| c.is_ascii_alphanumeric() || b"._-".contains(&c))
            })
            .take(16)
            .map(|(k, v)| (k.clone(), json!(state(v))))
            .collect(),
    )
}

fn sensor(key: &str, v: f64) -> bool {
    if key.ends_with("_temp") {
        (-50.0..=150.0).contains(&v)
    } else {
        (0.0..=100.0).contains(&v)
    }
}

fn metrics(input: &str) -> Option<Value> {
    let mut pc = json!({});
    for line in input.lines() {
        let Some((raw, value)) = line.split_once(' ') else {
            continue;
        };
        let key = match raw {
            "titanmon_load_percent{sensor=\"cpu\"}" => "cpu",
            "titanmon_load_percent{sensor=\"gpu\"}" => "gpu",
            "titanmon_load_percent{sensor=\"memory\"}" => "memory",
            "titanmon_temperature_celsius{sensor=\"cpu\"}" => "cpu_temp",
            "titanmon_temperature_celsius{sensor=\"gpu\"}" => "gpu_temp",
            _ => continue,
        };
        if let Some(v) = value.parse::<f64>().ok().filter(|v| sensor(key, *v)) {
            pc[key] = json!(v);
        }
    }
    if pc == json!({}) {
        return None;
    }
    pc["mode"] = json!("instant");
    Some(pc)
}

fn projected(sample: &Value, now: u64) -> Option<Value> {
    let fresh = |v: &Value| {
        v.as_u64()
            .and_then(|t| now.checked_sub(t))
            .is_some_and(|age| age <= MAX_AGE)
    };
    if !fresh(&sample["at"]) {
        return None;
    }
    let minute = fresh(&sample["minute_end"]);
    let mut out = json!({"mode":if minute {"minute"} else {"ram"}});
    for key in ["memory", "cpu", "gpu", "cpu_temp", "gpu_temp"] {
        if key != "memory" && (!minute || sample[key].is_null()) {
            continue;
        }
        let v = sample[key].as_f64()?;
        if !sensor(key, v) {
            return None;
        }
        out[key] = json!(v);
    }
    Some(out)
}

fn pc(r: &Path) -> Option<Value> {
    if let Some(live) = recent(&r.join("run/homepulse/titan.prom")).and_then(|s| metrics(&s)) {
        return Some(live);
    }
    let sample = recent(&r.join("run/homepulse-pc/sample.json"))?;
    let now = SystemTime::now().duration_since(UNIX_EPOCH).ok()?.as_secs();
    projected(&serde_json::from_str(&sample).ok()?, now)
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::os::unix::fs::symlink;
    #[test]
    fn exact_mount_only() {
        let row = "41 25 8:1 / /srv/homenas rw shared:123 - ntfs3 /dev/test rw";
        let check = |s: &str| {
            mount(s, "/srv/homenas", &["ntfs3", "fuseblk"])
                .is_some_and(|(id, dev, _)| id == "41" && dev == "8:1")
        };
        assert!(check(row));
        assert!(check(&row.replace("ntfs3", "fuseblk")));
        assert!(!check(&row.replace("41 ", "42 ")));
        assert!(!check(&row.replace(" / ", " /subdir ")));
        assert!(!check(&row.replace("ntfs3", "ext4")));
        assert!(!check(&format!("{row}\n{row}")));
        assert!(!check(&row.replace("homenas", "homebackup")));
        assert!(!check(""));
    }

    #[test]
    fn fuse_capacity_requires_the_same_mount_across_the_read() {
        let r = std::env::temp_dir().join(format!("titan-fuse-{}", std::process::id()));
        fs::create_dir(&r).unwrap();
        fs::create_dir_all(r.join("proc/self")).unwrap();
        for (name, _) in VOLUMES {
            fs::create_dir_all(r.join("srv").join(name)).unwrap();
        }
        let table = r.join("proc/self/mountinfo");
        let p = r.display();
        // A CI runner can itself be mounted on 8:1. Keep test devices
        // distinct from the host, then exercise the parent guard explicitly.
        let dev = r.join("srv").metadata().unwrap().dev();
        let major = libc::major(dev) + 1;
        let parent = format!("{}:{}", libc::major(dev), libc::minor(dev));
        let rows = format!(
            "41 25 {major}:1 / {p}/srv/homenas rw - fuseblk /dev/test rw\n\
             42 25 {major}:2 / {p}/srv/homebackup rw - fuseblk /dev/other rw\n\
             43 25 {major}:3 / {p}/srv/homelab rw - ext4 /dev/lab rw\n"
        );
        fs::write(&table, &rows).unwrap();
        let nas = json!({"total":2_000_000_000_000_u64, "used":800_000_000_000_u64,
                         "free":1_200_000_000_000_u64,"extra":"private"});
        let backup = json!({"total":5_000_000_000_000_u64,"used":200_000_000_000_u64,
                            "free":4_800_000_000_000_u64});
        let sample = json!({"volumes":{"homenas":nas,"homebackup":backup,"homelab":nas}});
        let disks = read_disks_with(&r, || Some(sample.clone()));
        assert_eq!(disks["homenas"]["free"], nas["free"]);
        assert_eq!(disks["homebackup"]["total"], backup["total"]);
        assert!(disks["homelab"].is_null());
        assert!(!disks.to_string().contains("private"));
        assert!(read_disks_with(&r, || None)["homebackup"].is_null());
        let changed = read_disks_with(&r, || {
            fs::write(
                &table,
                rows.replace("41 25", "61 25")
                    .replace("homebackup", "elsewhere"),
            )
            .unwrap();
            Some(sample)
        });
        assert!(changed["homenas"].is_null() && changed["homebackup"].is_null());
        fs::write(
            &table,
            rows.replace(&format!("{major}:1"), &parent)
                .replace(&format!("{major}:2"), &parent),
        )
        .unwrap();
        assert!(read_disks_with(&r, || panic!("parent filesystem"))["homenas"].is_null());
        fs::write(&table, "").unwrap();
        assert!(read_disks_with(&r, || panic!("missing mount"))["homenas"].is_null());
        fs::remove_dir_all(r).unwrap();
    }

    #[test]
    fn local_json_rejects_redirects_partial_responses_and_invalid_sizes() {
        let response =
            "HTTP/1.0 200 OK\r\nContent-Type: application/json\r\nContent-Length: 2\r\n\r\n{}";
        assert_eq!(decode_sample(response.as_bytes()), Some(json!({})));
        assert!(decode_sample(response.replace("200", "302").as_bytes()).is_none());
        assert!(decode_sample(response.replace(": 2", ": 3").as_bytes()).is_none());
        assert!(projected_disk(&json!({"total":10,"used":3,"free":9})).is_none());
        assert!(projected_disk(&json!({"total":10,"used":-1,"free":2})).is_none());
        assert!(projected_disk(&json!({"total":10,"free":2})).is_none());
    }

    #[test]
    fn capacity_excludes_reserved_blocks_and_rejects_bad_readings() {
        assert_eq!(
            space(100, 25, 20, 2),
            Some(json!({"used":150, "free":40, "total":200}))
        );
        assert!(space(0, 0, 0, 4).is_none());
        assert!(space(100, 101, 0, 4).is_none());
        assert!(space(100, 10, 20, 4).is_none());
        assert!(space(u64::MAX, 0, 0, 2).is_none());
        let file = OpenOptions::new()
            .read(true)
            .custom_flags(libc::O_PATH | libc::O_DIRECTORY)
            .open("/")
            .unwrap();
        assert!(stats(&file).is_some());
    }

    #[test]
    fn no_lan_data_or_unfiltered_fields() {
        let mut host = json!({});
        Panel::new(false).attach(&mut host);
        assert_eq!(host, json!({}));
        assert_eq!(
            group(&json!({"../bad":"up", "SMB":"down", "user":"private", "Example":"up"})),
            json!({"SMB":"down","user":"unknown","Example":"up"})
        );
        let input = "titanmon_load_percent{sensor=\"cpu\"} 44\ntitanmon_load_percent{sensor=\"gpu\"} 110\nother 42";
        assert_eq!(metrics(input), Some(json!({"cpu":44.0, "mode":"instant"})));
        let sample = json!({"at":100, "minute_end":60, "memory":40, "cpu":30, "private":"unused"});
        assert_eq!(
            projected(&sample, 180),
            Some(json!({"mode":"ram","memory":40.0}))
        );
        assert_eq!(
            projected(&sample, 110),
            Some(json!({"mode":"minute","memory":40.0,"cpu":30.0}))
        );
        assert!(projected(&sample, 191).is_none());
        assert!(projected(&sample, 99).is_none());
    }

    #[test]
    fn stale_oversized_and_linked_samples_are_ignored() {
        let dir = std::env::temp_dir().join(format!("titan-sample-{}", std::process::id()));
        fs::create_dir(&dir).unwrap();
        let data = dir.join("sample.json");
        fs::write(&data, "{}").unwrap();
        assert_eq!(recent(&data).as_deref(), Some("{}"));
        let link = dir.join("link");
        symlink(&data, &link).unwrap();
        assert!(recent(&link).is_none());
        File::options()
            .write(true)
            .open(&data)
            .unwrap()
            .set_modified(UNIX_EPOCH)
            .unwrap();
        assert!(recent(&data).is_none());
        fs::write(&data, vec![b'x'; LIMIT as usize + 1]).unwrap();
        assert!(recent(&data).is_none());
        fs::remove_dir_all(dir).unwrap();
    }
}
