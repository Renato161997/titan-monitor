//! Optional storage and HomePulse samples for the local kiosk. No subprocesses,
//! network requests, user files, or device access. Never attach these to a LAN listener.
use crate::sysfs::root;
use serde_json::{json, Value};
use std::fs::{self, File, OpenOptions};
use std::io::Read;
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
            let mounts = fs::read_to_string(r.join("proc/self/mountinfo")).unwrap_or_default();
            self.disks = Value::Object(
                VOLUMES
                    .iter()
                    .map(|(name, types)| {
                        let info = storage(&r, &mounts, name, types).unwrap_or(Value::Null);
                        (name.to_string(), info)
                    })
                    .collect(),
            );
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

/// A missing disk may leave a perfectly readable directory on the system partition.
/// Match exactly one mount and the open descriptor, never infer presence from a path.
fn mounted(table: &str, target: &str, id: &str, types: &[&str]) -> bool {
    let mut rows = table
        .lines()
        .filter(|line| line.split_whitespace().nth(4) == Some(target));
    let Some(row) = rows.next() else {
        return false;
    };
    let mut fields = row.split_whitespace();
    rows.next().is_none()
        && fields.next() == Some(id)
        && fields.nth(2) == Some("/")
        && row
            .split_once(" - ")
            .and_then(|(_, tail)| tail.split_whitespace().next())
            .is_some_and(|kind| types.contains(&kind))
}

fn storage(r: &Path, table: &str, name: &str, types: &[&str]) -> Option<Value> {
    let base = r.join("srv");
    let target = base.join(name);
    let file = OpenOptions::new()
        .read(true)
        .custom_flags(libc::O_PATH | libc::O_DIRECTORY | libc::O_NOFOLLOW)
        .open(&target)
        .ok()?;
    if file.metadata().ok()?.dev() == base.metadata().ok()?.dev() {
        return None;
    }
    let fd = file.as_raw_fd();
    let info = fs::read_to_string(r.join(format!("proc/self/fdinfo/{fd}"))).ok()?;
    let id = info.lines().find_map(|s| s.strip_prefix("mnt_id:"))?.trim();
    if !mounted(table, target.to_str()?, id, types) {
        return None;
    }
    stats(&file)
}

fn stats(file: &File) -> Option<Value> {
    let mut vfs = std::mem::MaybeUninit::uninit();
    // SAFETY: file owns the descriptor for the whole call. Read only on success.
    if unsafe { libc::fstatvfs(file.as_raw_fd(), vfs.as_mut_ptr()) } != 0 {
        return None;
    }
    let st = unsafe { vfs.assume_init() };
    space(st.f_blocks, st.f_bfree, st.f_bavail, st.f_frsize)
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
        let check = |s: &str| mounted(s, "/srv/homenas", "41", &["ntfs3", "fuseblk"]);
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
