//! Readings from the kernel: hwmon, RAPL, /proc and DMI. Every path is under `root()`, which tests
//! point at a fake tree with `TITANMON_ROOT`.

use std::collections::HashMap;
use std::fs;
use std::path::{Path, PathBuf};
use std::process::Command;
use std::time::{Duration, Instant};

pub fn root() -> PathBuf {
    PathBuf::from(std::env::var("TITANMON_ROOT").unwrap_or_else(|_| "/".into()))
}

pub fn read(path: impl AsRef<Path>) -> Option<String> {
    fs::read_to_string(path).ok().map(|s| s.trim().to_string())
}

pub fn num(path: impl AsRef<Path>) -> Option<f64> {
    read(path)?.parse::<f64>().ok()
}

#[derive(Default, Clone)]
pub struct Reading {
    pub group: String,
    pub label: String,
    pub value: Option<f64>,
    pub unit: &'static str,
}

#[derive(Default, Clone)]
pub struct Fan {
    pub name: String,
    pub source: &'static str,
    pub rpm: Option<f64>,
}

#[derive(Default, Clone)]
pub struct Disk {
    pub name: String,
    pub temp: Option<f64>,
}

#[derive(Default, Clone)]
pub struct Cpu {
    pub name: String,
    pub temp: Option<f64>,
    pub load: Option<f64>,
    pub power: Option<f64>,
    pub clock: Option<f64>,
}

#[derive(Default, Clone)]
pub struct Gpu {
    pub name: String,
    pub temp: Option<f64>,
    pub hot: Option<f64>,
    pub load: Option<f64>,
    pub power: Option<f64>,
    pub clock: Option<f64>,
    pub fan: Option<f64>,
    pub vram_used: Option<f64>,
    pub vram_total: Option<f64>,
}

#[derive(Default, Clone)]
pub struct Ram {
    pub used: Option<f64>,
    pub total: Option<f64>,
    pub load: Option<f64>,
}

#[derive(Default)]
pub struct System {
    pub cpu: Cpu,
    pub gpu: Gpu,
    pub ram: Ram,
    pub disks: Vec<Disk>,
    pub fans: Vec<Fan>,
    pub details: Vec<Reading>,
    pub board: Option<String>,
}

struct Chip {
    name: String,
    dir: PathBuf,
}

/// Keeps the counters needed for rates (CPU time, RAPL energy) and the NVIDIA query cache.
pub struct Sensors {
    stat: Option<(u64, u64)>,
    energy: Option<(f64, Instant)>,
    nvidia: Option<(Gpu, Instant)>,
    nvidia_missing: bool,
    cpu_name: String,
    board: Option<String>,
}

impl Sensors {
    pub fn new() -> Self {
        let r = root();
        let cpuinfo = read(r.join("proc/cpuinfo")).unwrap_or_default();
        let cpu_name = cpuinfo
            .lines()
            .find(|l| l.starts_with("model name"))
            .and_then(|l| l.split_once(':'))
            .map(|x| x.1.trim().to_string())
            .or_else(|| arm_cpu(&cpuinfo))
            .unwrap_or_else(|| "CPU".into());
        let vendor = read(r.join("sys/class/dmi/id/board_vendor")).unwrap_or_default();
        let name = read(r.join("sys/class/dmi/id/board_name")).unwrap_or_default();
        // Single-board computers have no DMI; the device tree names the board.
        let board = Some(format!("{} {}", vendor, name).trim().to_string())
            .filter(|b| !b.is_empty())
            .or_else(|| {
                read(r.join("proc/device-tree/model"))
                    .map(|m| m.trim_end_matches('\0').trim().to_string())
                    .filter(|m| !m.is_empty())
            });
        Sensors {
            stat: None,
            energy: None,
            nvidia: None,
            nvidia_missing: false,
            cpu_name,
            board,
        }
    }

    pub fn read(&mut self) -> System {
        let r = root();
        let mut s = System {
            board: self.board.clone(),
            ..Default::default()
        };
        s.cpu.name = self.cpu_name.clone();
        s.cpu.load = self.cpu_load(&r);
        s.cpu.power = self.cpu_power(&r);
        s.cpu.clock = cpu_clock(&r);
        s.ram = ram(&r);

        for chip in chips(&r) {
            match chip.name.as_str() {
                "k10temp" | "zenpower" | "coretemp" | "cpu_thermal" => cpu_temps(&chip, &mut s),
                "pwmfan" | "rpi_fan" => {
                    // Single fan on the board (Raspberry Pi, SBCs): one clear name.
                    if let Some((_, rpm)) = inputs(&chip, "fan", 1.0).first() {
                        s.fans.push(Fan {
                            name: "Fan".into(),
                            source: "board",
                            rpm: Some(*rpm),
                        });
                    }
                }
                "amdgpu" => amd_gpu(&chip, &mut s),
                "nvme" | "drivetemp" => disk(&chip, &r, &mut s),
                "acpitz" | "iwlwifi_1" | "nouveau" | "radeon" => {}
                n if n.starts_with("nvme") => disk(&chip, &r, &mut s),
                _ => board_chip(&chip, &mut s),
            }
        }
        if s.cpu.temp.is_none() {
            // SoCs without a CPU hwmon chip still have the thermal zone.
            s.cpu.temp = num(r.join("sys/class/thermal/thermal_zone0/temp"))
                .map(|m| m / 1000.0)
                .filter(|t| (-20.0..=125.0).contains(t));
        }
        if s.gpu.name.is_empty() {
            if let Some(g) = self.nvidia() {
                s.gpu = g;
            }
        }

        let cpu = s.cpu.clone();
        let mut details = vec![
            det("cpu", "Temperature", cpu.temp, "°C"),
            det("cpu", "Load", cpu.load, "%"),
            det("cpu", "Power", cpu.power, "W"),
            det("cpu", "Max clock", cpu.clock, "MHz"),
            det("mem", "In use", s.ram.used, "GB"),
            det("mem", "Usage", s.ram.load, "%"),
        ];
        if !s.gpu.name.is_empty() {
            let g = s.gpu.clone();
            details.extend([
                det("gpu", "Temperature", g.temp, "°C"),
                det("gpu", "Hot spot", g.hot, "°C"),
                det("gpu", "Load", g.load, "%"),
                det("gpu", "Power", g.power, "W"),
                det("gpu", "Clock", g.clock, "MHz"),
            ]);
        }
        details.retain(|d| d.value.is_some());
        details.append(&mut s.details);
        s.details = details;
        s
    }

    fn cpu_load(&mut self, r: &Path) -> Option<f64> {
        let line = read(r.join("proc/stat"))?.lines().next()?.to_string();
        let v: Vec<u64> = line
            .split_whitespace()
            .skip(1)
            .filter_map(|x| x.parse().ok())
            .collect();
        if v.len() < 4 {
            return None;
        }
        let idle = v[3] + v.get(4).copied().unwrap_or(0);
        let total: u64 = v.iter().take(8).sum();
        let prev = self.stat.replace((idle, total));
        let (pi, pt) = prev?;
        let dt = total.saturating_sub(pt);
        if dt == 0 {
            return None;
        }
        Some(100.0 * (1.0 - (idle.saturating_sub(pi)) as f64 / dt as f64))
    }

    /// Package power from the RAPL energy counter (Intel and AMD Zen).
    fn cpu_power(&mut self, r: &Path) -> Option<f64> {
        let dir = r.join("sys/class/powercap/intel-rapl:0");
        let energy = num(dir.join("energy_uj"))?;
        let now = Instant::now();
        let prev = self.energy.replace((energy, now));
        let (pe, pt) = prev?;
        let secs = now.duration_since(pt).as_secs_f64();
        if secs < 0.2 {
            return None;
        }
        let mut delta = energy - pe;
        if delta < 0.0 {
            delta += num(dir.join("max_energy_range_uj"))?;
        }
        Some(delta / 1e6 / secs)
    }

    /// NVIDIA has no hwmon driver for temperature and power: ask nvidia-smi every 2 s.
    fn nvidia(&mut self) -> Option<Gpu> {
        if self.nvidia_missing {
            return None;
        }
        if let Some((g, at)) = &self.nvidia {
            if at.elapsed() < Duration::from_secs(2) {
                return Some(g.clone());
            }
        }
        let out = Command::new("nvidia-smi")
            .args(["--query-gpu=name,temperature.gpu,utilization.gpu,power.draw,clocks.gr,memory.used,memory.total", "--format=csv,noheader,nounits"])
            .output();
        let out = match out {
            Ok(o) if o.status.success() => o,
            Ok(_) => return None,
            Err(_) => {
                self.nvidia_missing = true;
                return None;
            }
        };
        let text = String::from_utf8_lossy(&out.stdout);
        let f: Vec<&str> = text.lines().next()?.split(',').map(|x| x.trim()).collect();
        let n = |i: usize| f.get(i).and_then(|x| x.parse::<f64>().ok());
        let g = Gpu {
            name: f.first()?.replace("NVIDIA ", ""),
            temp: n(1),
            load: n(2),
            power: n(3),
            clock: n(4),
            vram_used: n(5),
            vram_total: n(6),
            ..Default::default()
        };
        self.nvidia = Some((g.clone(), Instant::now()));
        Some(g)
    }
}

/// Arm cores report a part number instead of a model name.
fn arm_cpu(cpuinfo: &str) -> Option<String> {
    let parts: Vec<&str> = cpuinfo
        .lines()
        .filter(|l| l.starts_with("CPU part"))
        .filter_map(|l| l.split_once(':').map(|x| x.1.trim()))
        .collect();
    let core = match *parts.first()? {
        "0xd03" => "Cortex-A53",
        "0xd04" => "Cortex-A35",
        "0xd05" => "Cortex-A55",
        "0xd07" => "Cortex-A57",
        "0xd08" => "Cortex-A72",
        "0xd0b" => "Cortex-A76",
        "0xd0d" => "Cortex-A77",
        "0xd41" => "Cortex-A78",
        _ => "Arm",
    };
    Some(format!("{}× {core}", parts.len()))
}

fn det(group: &str, label: &str, value: Option<f64>, unit: &'static str) -> Reading {
    Reading {
        group: group.into(),
        label: label.into(),
        value,
        unit,
    }
}

fn chips(r: &Path) -> Vec<Chip> {
    let mut list = Vec::new();
    if let Ok(entries) = fs::read_dir(r.join("sys/class/hwmon")) {
        for e in entries.flatten() {
            let dir = e.path();
            if let Some(name) = read(dir.join("name")) {
                list.push(Chip { name, dir });
            }
        }
    }
    list.sort_by(|a, b| a.dir.cmp(&b.dir));
    list
}

/// (label, value) of every `<kind>N_input` of a chip, scaled.
fn inputs(chip: &Chip, kind: &str, scale: f64) -> Vec<(String, f64)> {
    let mut out = Vec::new();
    for i in 0..32 {
        let input = chip.dir.join(format!("{kind}{i}_input"));
        if let Some(v) = num(&input) {
            let label = read(chip.dir.join(format!("{kind}{i}_label")))
                .unwrap_or_else(|| format!("{kind}{i}"));
            out.push((label, v / scale));
        }
    }
    out
}

fn cpu_temps(chip: &Chip, s: &mut System) {
    let temps = inputs(chip, "temp", 1000.0);
    let main = ["Tctl", "Tdie", "Package id 0", "temp1"];
    for want in main {
        if let Some((_, v)) = temps.iter().find(|(l, _)| l == want) {
            if s.cpu.temp.is_none() {
                s.cpu.temp = Some(*v);
            }
            break;
        }
    }
    for (label, v) in temps {
        if label.starts_with("Tccd") || label.starts_with("Core ") {
            s.details.push(det("cpu", &label, Some(v), "°C"));
        }
    }
}

fn amd_gpu(chip: &Chip, s: &mut System) {
    let dev = chip.dir.join("device");
    let temps = inputs(chip, "temp", 1000.0);
    let g = &mut s.gpu;
    g.name = read(dev.join("product_name"))
        .filter(|n| !n.is_empty())
        .unwrap_or_else(|| "AMD Radeon".into());
    g.temp = temps
        .iter()
        .find(|(l, _)| l == "edge")
        .or(temps.first())
        .map(|t| t.1);
    g.hot = temps.iter().find(|(l, _)| l == "junction").map(|t| t.1);
    g.power = num(chip.dir.join("power1_average"))
        .or_else(|| num(chip.dir.join("power1_input")))
        .map(|w| w / 1e6);
    g.fan = num(chip.dir.join("fan1_input"));
    g.load = num(dev.join("gpu_busy_percent"));
    g.vram_used = num(dev.join("mem_info_vram_used")).map(|b| b / 1048576.0);
    g.vram_total = num(dev.join("mem_info_vram_total")).map(|b| b / 1048576.0);
    g.clock = read(dev.join("pp_dpm_sclk")).and_then(|t| {
        t.lines()
            .find(|l| l.contains('*'))
            .and_then(|l| l.split_whitespace().nth(1))
            .and_then(|m| {
                m.trim_end_matches("Mhz")
                    .trim_end_matches("MHz")
                    .parse()
                    .ok()
            })
    });
}

fn disk(chip: &Chip, r: &Path, s: &mut System) {
    let temp = inputs(chip, "temp", 1000.0).first().map(|t| t.1);
    let dev = chip.dir.join("device");
    let model = read(dev.join("model"))
        .or_else(|| {
            // nvme: hwmonN/device -> nvmeX, whose model sits in /sys/class/nvme/nvmeX/model.
            let link = fs::read_link(&dev).ok()?;
            let name = link.file_name()?.to_string_lossy().to_string();
            read(r.join("sys/class/nvme").join(name).join("model"))
        })
        .unwrap_or_else(|| chip.name.clone());
    s.details
        .push(det(&format!("disk:{model}"), "Temperature", temp, "°C"));
    s.disks.push(Disk { name: model, temp });
}

/// Super I/O and embedded-controller chips: motherboard fans and temperatures.
fn board_chip(chip: &Chip, s: &mut System) {
    for (label, rpm) in inputs(chip, "fan", 1.0) {
        s.fans.push(Fan {
            name: label,
            source: "board",
            rpm: Some(rpm),
        });
    }
    for (label, v) in inputs(chip, "temp", 1000.0) {
        // Unused Super I/O inputs read nonsense such as -128 or 127.
        if v > 0.0 && v < 120.0 {
            s.details.push(det("board", &label, Some(v), "°C"));
        }
    }
}

fn cpu_clock(r: &Path) -> Option<f64> {
    let mut max: Option<f64> = None;
    for i in 0..512 {
        match num(r.join(format!(
            "sys/devices/system/cpu/cpu{i}/cpufreq/scaling_cur_freq"
        ))) {
            Some(khz) => max = Some(max.map_or(khz, |m: f64| m.max(khz))),
            None if i > 0 => break,
            None => {}
        }
    }
    max.map(|k| k / 1000.0)
}

fn ram(r: &Path) -> Ram {
    let text = read(r.join("proc/meminfo")).unwrap_or_default();
    let map: HashMap<&str, f64> = text
        .lines()
        .filter_map(|l| {
            let mut p = l.split_whitespace();
            Some((
                p.next()?.trim_end_matches(':'),
                p.next()?.parse::<f64>().ok()?,
            ))
        })
        .collect();
    let total = map.get("MemTotal").map(|k| k / 1048576.0);
    let avail = map.get("MemAvailable").map(|k| k / 1048576.0);
    match (total, avail) {
        (Some(t), Some(a)) => Ram {
            used: Some(t - a),
            total: Some(t),
            load: Some((t - a) / t * 100.0),
        },
        _ => Ram::default(),
    }
}
