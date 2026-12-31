//! `titan-monitor --update`: installs the latest GitHub release for this architecture.
//! Run as root by titan-monitor-update.timer (daily). The download must match the SHA-256 file of the
//! same release; the new binary must answer --version; the service must answer /healthz within
//! 30 s, or the previous binary is put back.

use std::fs;
use std::path::{Path, PathBuf};
use std::process::Command;
use std::time::{Duration, Instant};

const REPO: &str = "Renato161997/titan-monitor";
const BIN: &str = "/usr/local/bin/titan-monitor";
const WORK: &str = "/var/lib/titan-monitor/update";

fn run(cmd: &str, args: &[&str]) -> Result<String, String> {
    let out = Command::new(cmd)
        .args(args)
        .output()
        .map_err(|e| format!("{cmd}: {e}"))?;
    if !out.status.success() {
        return Err(format!(
            "{cmd} failed: {}",
            String::from_utf8_lossy(&out.stderr).trim()
        ));
    }
    Ok(String::from_utf8_lossy(&out.stdout).to_string())
}

fn fetch(url: &str, to: &Path) -> Result<(), String> {
    run(
        "curl",
        &[
            "-fsSL",
            "--proto",
            "=https",
            "--max-time",
            "300",
            "-o",
            &to.to_string_lossy(),
            url,
        ],
    )
    .map(|_| ())
}

/// Numeric comparison of x.y.z versions.
pub fn newer(candidate: &str, current: &str) -> bool {
    let parse = |v: &str| {
        v.trim_start_matches('v')
            .split('.')
            .map(|p| p.parse::<u64>().unwrap_or(0))
            .collect::<Vec<_>>()
    };
    parse(candidate) > parse(current)
}

pub fn arch() -> &'static str {
    match std::env::consts::ARCH {
        "aarch64" => "aarch64",
        _ => "x86_64",
    }
}

pub fn update(current: &str, health_url: &str, force: bool) -> Result<String, String> {
    let api = format!("https://api.github.com/repos/{REPO}/releases/latest");
    let json = run(
        "curl",
        &[
            "-fsSL",
            "--proto",
            "=https",
            "--max-time",
            "30",
            "-H",
            "Accept: application/vnd.github+json",
            &api,
        ],
    )?;
    let release: serde_json::Value =
        serde_json::from_str(&json).map_err(|e| format!("release: {e}"))?;
    let tag = release["tag_name"]
        .as_str()
        .ok_or("release without a tag")?;
    let version = tag.trim_start_matches('v');
    if !force && !newer(version, current) {
        return Ok(format!("up to date ({current})"));
    }
    let name = format!("titan-monitor-{version}-linux-{}.tar.gz", arch());
    let prefix = format!("https://github.com/{REPO}/releases/download/");
    let url_of = |asset: &str| -> Result<String, String> {
        let url = release["assets"]
            .as_array()
            .and_then(|a| a.iter().find(|x| x["name"] == asset))
            .and_then(|x| x["browser_download_url"].as_str())
            .ok_or_else(|| format!("{asset} is not in release {tag}"))?;
        // Only this repository's release downloads, never an address taken elsewhere.
        if !url.starts_with(&prefix) {
            return Err(format!("unexpected download address {url}"));
        }
        Ok(url.to_string())
    };
    let (tar_url, sum_url) = (url_of(&name)?, url_of(&format!("{name}.sha256"))?);

    let work = PathBuf::from(WORK);
    let _ = fs::remove_dir_all(&work);
    fs::create_dir_all(&work).map_err(|e| format!("{WORK}: {e}"))?;
    let (tarball, sumfile) = (work.join(&name), work.join(format!("{name}.sha256")));
    fetch(&tar_url, &tarball)?;
    fetch(&sum_url, &sumfile)?;
    let expected = fs::read_to_string(&sumfile).map_err(|e| e.to_string())?;
    let expected = expected
        .split_whitespace()
        .next()
        .unwrap_or("")
        .to_lowercase();
    let actual = run("sha256sum", &[&tarball.to_string_lossy()])?;
    let actual = actual.split_whitespace().next().unwrap_or("");
    if expected.len() != 64 || expected != actual {
        return Err(format!("SHA-256 mismatch for {name}"));
    }
    run(
        "tar",
        &[
            "-xzf",
            &tarball.to_string_lossy(),
            "-C",
            WORK,
            "--no-same-owner",
        ],
    )?;
    let dir = work.join(name.trim_end_matches(".tar.gz"));
    let new_bin = dir.join("titan-monitor");
    let reported = run(&new_bin.to_string_lossy(), &["--version"])?;
    if !reported.contains(version) {
        return Err(format!("the new binary reports {}", reported.trim()));
    }

    // Keep the running binary for a rollback, then let the new package's installer refresh the
    // binary, units and rules (it leaves the configuration and the timer setting alone).
    let previous = format!("{BIN}.previous");
    fs::copy(BIN, &previous).map_err(|e| format!("backup: {e}"))?;
    let installer = dir.join("install.sh");
    if !installer.is_file() {
        return Err("the release has no install.sh".into());
    }
    if let Err(e) = run("sh", &[&installer.to_string_lossy(), "--update"]) {
        restore(&previous);
        return Err(format!("install: {e}"));
    }
    if healthy(health_url) {
        let _ = fs::remove_dir_all(&work);
        return Ok(format!("updated {current} -> {version}"));
    }
    restore(&previous);
    Err(format!("{version} did not start; back to {current}"))
}

fn restore(previous: &str) {
    if fs::rename(previous, BIN).is_ok() {
        let _ = run("systemctl", &["restart", "titan-monitor.service"]);
    }
}

fn healthy(url: &str) -> bool {
    let deadline = Instant::now() + Duration::from_secs(30);
    while Instant::now() < deadline {
        std::thread::sleep(Duration::from_secs(2));
        if run("curl", &["-fsS", "--max-time", "3", url]).is_ok_and(|b| b.trim() == "ok") {
            return true;
        }
    }
    false
}

#[cfg(test)]
mod tests {
    #[test]
    fn version_order() {
        assert!(super::newer("1.3.0", "1.2.90"));
        assert!(super::newer("v1.10.0", "1.9.9"));
        assert!(!super::newer("1.2.90", "1.3.0"));
        assert!(!super::newer("1.3.0", "1.3.0"));
    }
}
