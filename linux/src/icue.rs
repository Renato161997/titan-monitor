//! Read-only client for the Corsair iCUE LINK System Hub (1B1C:0C3F) over hidraw. Same protocol
//! and the same rule as the Windows reader: only the firmware, open/close endpoint and read
//! commands can be sent, so the hub keeps running its own pump and fan profile.

use crate::sysfs::{read, root};
use std::fs::{self, File, OpenOptions};
use std::io::{Read, Write};
use std::os::fd::AsRawFd;
use std::path::PathBuf;
use std::time::{Duration, Instant};

const HID_ID: &str = "0003:00001B1C:00000C3F";
const LIGHTING_NODE_CORE: &str = "0003:00001B1C:00000C1A";
const ALLOWED: [u8; 4] = [0x02, 0x05, 0x0d, 0x08];
const CMD_FIRMWARE: &[u8] = &[0x02, 0x13];
const CMD_OPEN: &[u8] = &[0x0d, 0x01];
const CMD_CLOSE: &[u8] = &[0x05, 0x01, 0x01];
const CMD_READ: &[u8] = &[0x08, 0x01];
const EP_SPEEDS: &[u8] = &[0x17];
const EP_TEMPS: &[u8] = &[0x21];
const EP_DEVICES: &[u8] = &[0x36];
const DT_SPEEDS: [u8; 2] = [0x25, 0x00];
const DT_TEMPS: [u8; 2] = [0x10, 0x00];
const DT_DEVICES: [u8; 2] = [0x21, 0x00];
const ERR_INCORRECT_MODE: u8 = 0x03;

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum HubState {
    NotFound,
    Ok,
    Locked,
    Busy,
    Error,
}

impl HubState {
    pub fn key(self) -> &'static str {
        match self {
            HubState::NotFound => "notfound",
            HubState::Ok => "ok",
            HubState::Locked => "locked",
            HubState::Busy => "busy",
            HubState::Error => "error",
        }
    }
}

#[derive(Clone, Debug)]
pub struct Device {
    pub channel: usize,
    pub model: u8,
    pub name: String,
}

impl Device {
    pub fn is_cooler(&self) -> bool {
        self.model == 0x11 || self.model == 0x07
    }
    pub fn is_fan(&self) -> bool {
        matches!(self.model, 0x01 | 0x02 | 0x03 | 0x04 | 0x0f | 0x13)
    }
}

pub fn describe(model: u8, variant: u8) -> String {
    match model {
        0x01 => "QX".into(),
        0x02 => "LX".into(),
        0x03 => "RX MAX RGB".into(),
        0x04 => "RX MAX".into(),
        0x07 => "AIO H-Series".into(),
        0x09 => "XC7".into(),
        0x0a => "XG3".into(),
        0x0b => "HXi SHIFT".into(),
        0x0c => "XD5".into(),
        0x0f => "RX RGB".into(),
        0x10 => "VRM fan".into(),
        0x11 if variant == 5 => "TITAN 360 RX RGB".into(),
        0x11 => "TITAN".into(),
        0x13 => "RX".into(),
        0x19 => "XD6".into(),
        0x1b => "Commander DUO".into(),
        m => format!("Device 0x{m:02x}"),
    }
}

#[derive(Default, Clone)]
pub struct Reading {
    pub state: Option<HubState>,
    pub detail: String,
    pub firmware: String,
    pub devices: Vec<Device>,
    pub rpm: Vec<(usize, f64)>,
    pub temp: Vec<(usize, f64)>,
}

enum Fail {
    Hub(u8),
    Io(String),
}

impl From<std::io::Error> for Fail {
    fn from(e: std::io::Error) -> Self {
        Fail::Io(e.to_string())
    }
}

pub struct Hub {
    file: Option<File>,
    out_len: usize,
    in_len: usize,
    firmware: String,
    two_part: bool,
    devices: Vec<Device>,
    devices_at: Option<Instant>,
    retry_at: Option<Instant>,
    state: HubState,
    detail: String,
}

impl Hub {
    pub fn new() -> Self {
        Hub {
            file: None,
            out_len: 513,
            in_len: 512,
            firmware: String::new(),
            two_part: false,
            devices: Vec::new(),
            devices_at: None,
            retry_at: None,
            state: HubState::NotFound,
            detail: String::new(),
        }
    }

    pub fn poll(&mut self) -> Reading {
        let mut r = Reading::default();
        if self.retry_at.is_none_or(|t| Instant::now() >= t) {
            match self.try_poll(&mut r) {
                Ok(true) => self.set(HubState::Ok, "", 0),
                Ok(false) => {
                    let detail = if hidraw_nodes(LIGHTING_NODE_CORE).is_empty() {
                        "The System Hub is not connected over USB."
                    } else {
                        "Linux sees only the Lighting Node CORE, not the System Hub."
                    };
                    self.set(HubState::NotFound, detail, 15);
                }
                Err(Fail::Hub(ERR_INCORRECT_MODE)) => {
                    self.set(
                        HubState::Locked,
                        "The hub only answers in software mode.",
                        120,
                    );
                    self.file = None;
                }
                Err(Fail::Hub(code)) => {
                    self.set(
                        HubState::Error,
                        &format!("The hub answered with error 0x{code:02x}."),
                        20,
                    );
                    self.file = None;
                }
                Err(Fail::Io(e)) if e.contains("ermission") => {
                    self.set(HubState::Busy, "No permission on the hub: install the udev rule or run the service as root.", 30);
                    self.file = None;
                }
                Err(Fail::Io(_)) => {
                    self.set(HubState::Error, "The hub does not respond.", 10);
                    self.file = None;
                }
            }
        }
        r.state = Some(self.state);
        r.detail = self.detail.clone();
        r.firmware = self.firmware.clone();
        r.devices = self.devices.clone();
        r
    }

    fn set(&mut self, state: HubState, detail: &str, retry: u64) {
        self.state = state;
        self.detail = detail.into();
        self.retry_at = (retry > 0).then(|| Instant::now() + Duration::from_secs(retry));
    }

    fn try_poll(&mut self, r: &mut Reading) -> Result<bool, Fail> {
        if !self.ensure_open()? {
            return Ok(false);
        }
        if self.devices.is_empty()
            || self
                .devices_at
                .is_none_or(|t| t.elapsed() > Duration::from_secs(60))
        {
            self.devices = self.read_devices()?;
            self.devices_at = Some(Instant::now());
        }
        r.rpm = parse_sensors(&self.read_endpoint(EP_SPEEDS, DT_SPEEDS)?, false);
        r.temp = parse_sensors(&self.read_endpoint(EP_TEMPS, DT_TEMPS)?, true);
        Ok(true)
    }

    fn ensure_open(&mut self) -> Result<bool, Fail> {
        if self.file.is_some() {
            return Ok(true);
        }
        // Several interfaces carry the hub's ID; the one to talk to has the largest output report.
        let best = hidraw_nodes(HID_ID)
            .into_iter()
            .map(|(node, sys)| {
                let desc = fs::read(sys.join("device/report_descriptor")).unwrap_or_default();
                let (out_bytes, in_bytes) = report_sizes(&desc);
                (node, out_bytes, in_bytes)
            })
            .filter(|(_, out, _)| *out > 0)
            .max_by_key(|(_, out, _)| *out);
        let Some((node, out_bytes, in_bytes)) = best else {
            return Ok(false);
        };
        self.out_len = out_bytes + 1; // report ID byte, 0 for this hub
        self.in_len = in_bytes.max(64);
        self.file = Some(OpenOptions::new().read(true).write(true).open(node)?);

        let fw = self.send(CMD_FIRMWARE, &[], None)?;
        let (major, minor) = (fw[4], fw[5]);
        let build = fw[6] as u16 | ((fw[7] as u16) << 8);
        self.firmware = format!("{major}.{minor}.{build}");
        self.two_part = (major == 2 && minor >= 5) || major >= 3;
        Ok(true)
    }

    fn read_devices(&mut self) -> Result<Vec<Device>, Fail> {
        self.send(CMD_CLOSE, EP_DEVICES, None)?;
        self.send(CMD_OPEN, EP_DEVICES, None)?;
        let result = (|| {
            let first = self.send(CMD_READ, &[], Some(DT_DEVICES))?;
            let second = if self.two_part {
                self.send(CMD_READ, &[], None)?
            } else {
                Vec::new()
            };
            Ok::<_, Fail>((first, second))
        })();
        self.send(CMD_CLOSE, EP_DEVICES, None)?;
        let (first, second) = result?;
        let mut payload: Vec<u8> = first.into_iter().skip(6).collect();
        if second.len() > 4 {
            payload.extend(second.into_iter().skip(4));
        }
        Ok(parse_devices(&payload))
    }

    fn read_endpoint(&mut self, ep: &[u8], dt: [u8; 2]) -> Result<Vec<u8>, Fail> {
        self.send(CMD_CLOSE, ep, None)?;
        self.send(CMD_OPEN, ep, None)?;
        let r = self.send(CMD_READ, &[], Some(dt));
        self.send(CMD_CLOSE, ep, None)?;
        r
    }

    /// Writes one report and returns the reply without its report ID byte, as on Windows.
    fn send(
        &mut self,
        command: &[u8],
        data: &[u8],
        wait_for: Option<[u8; 2]>,
    ) -> Result<Vec<u8>, Fail> {
        assert!(
            ALLOWED.contains(&command[0]),
            "only read commands are allowed"
        );
        let mut report = vec![0u8; self.out_len];
        report[2] = 0x01;
        report[3..3 + command.len()].copy_from_slice(command);
        report[3 + command.len()..3 + command.len() + data.len()].copy_from_slice(data);

        self.drain();
        let in_len = self.in_len;
        let file = self
            .file
            .as_mut()
            .ok_or_else(|| Fail::Io("closed".into()))?;
        file.write_all(&report)?;
        let mut reply = read_report(file, in_len, 1000)?;
        if reply[4] != 0 {
            return Err(Fail::Hub(reply[4]));
        }
        if let Some(w) = wait_for {
            let deadline = Instant::now() + Duration::from_millis(500);
            while reply[5] != w[0] || reply[6] != w[1] {
                if Instant::now() > deadline {
                    return Err(Fail::Io("timeout".into()));
                }
                reply = read_report(file, in_len, 500)?;
            }
        }
        Ok(reply[1..].to_vec())
    }

    fn drain(&mut self) {
        let in_len = self.in_len;
        if let Some(f) = self.file.as_mut() {
            for _ in 0..32 {
                if read_report(f, in_len, 1).is_err() {
                    break;
                }
            }
        }
    }
}

/// hidraw returns reports without the (zero) report ID: put it back in front so the offsets
/// match the Windows reader.
fn read_report(file: &mut File, len: usize, timeout_ms: i32) -> Result<Vec<u8>, Fail> {
    let mut pfd = libc::pollfd {
        fd: file.as_raw_fd(),
        events: libc::POLLIN,
        revents: 0,
    };
    let ready = unsafe { libc::poll(&mut pfd, 1, timeout_ms) };
    if ready <= 0 {
        return Err(Fail::Io("timeout".into()));
    }
    let mut buf = vec![0u8; len];
    let n = file.read(&mut buf)?;
    let mut out = Vec::with_capacity(len + 1);
    out.push(0);
    out.extend_from_slice(&buf[..n]);
    out.resize(len + 1, 0);
    Ok(out)
}

/// /dev/hidrawN paths (and their sysfs directories) whose HID_ID matches.
fn hidraw_nodes(id: &str) -> Vec<(PathBuf, PathBuf)> {
    let r = root();
    let mut list = Vec::new();
    if let Ok(entries) = fs::read_dir(r.join("sys/class/hidraw")) {
        for e in entries.flatten() {
            let sys = e.path();
            let uevent = read(sys.join("device/uevent")).unwrap_or_default();
            if uevent
                .lines()
                .any(|l| l.eq_ignore_ascii_case(&format!("HID_ID={id}")))
            {
                list.push((r.join("dev").join(e.file_name()), sys));
            }
        }
    }
    list.sort();
    list
}

/// Largest output and input report sizes, in bytes, from a HID report descriptor.
pub fn report_sizes(desc: &[u8]) -> (usize, usize) {
    use std::collections::HashMap;
    let (mut size, mut count, mut id) = (0u32, 0u32, 0u32);
    let mut out: HashMap<u32, u32> = HashMap::new();
    let mut inp: HashMap<u32, u32> = HashMap::new();
    let mut i = 0;
    while i < desc.len() {
        let prefix = desc[i];
        if prefix == 0xfe {
            // Long item: skip it.
            let len = *desc.get(i + 1).unwrap_or(&0) as usize;
            i += 3 + len;
            continue;
        }
        let len = match prefix & 0x03 {
            3 => 4,
            n => n as usize,
        };
        let mut value = 0u32;
        for k in 0..len {
            value |= (*desc.get(i + 1 + k).unwrap_or(&0) as u32) << (8 * k);
        }
        match prefix & 0xfc {
            0x74 => size = value,
            0x94 => count = value,
            0x84 => id = value,
            0x90 => *out.entry(id).or_default() += size * count,
            0x80 => *inp.entry(id).or_default() += size * count,
            _ => {}
        }
        i += 1 + len;
    }
    let bytes = |m: &HashMap<u32, u32>| {
        m.values()
            .max()
            .map_or(0, |bits| (*bits as usize).div_ceil(8))
    };
    (bytes(&out), bytes(&inp))
}

fn parse_devices(p: &[u8]) -> Vec<Device> {
    let mut list = Vec::new();
    if p.is_empty() {
        return list;
    }
    let count = p[0] as usize;
    let mut at = 1;
    let mut channel = 1;
    while channel <= count && at + 8 <= p.len() {
        let id_len = p[at + 7] as usize;
        if id_len == 0 {
            at += 8;
            channel += 1;
            continue;
        }
        let (model, variant) = (p[at + 2], p[at + 3]);
        let start = at + 8;
        let id: Vec<u8> = p[start.min(p.len())..(start + id_len).min(p.len())]
            .iter()
            .copied()
            .take_while(|b| *b > 0)
            .collect();
        list.push(Device {
            channel,
            model,
            name: describe(model, variant),
        });
        if start + id_len > p.len() {
            break;
        }
        at += 8 + id.len();
        channel += 1;
    }
    list
}

fn parse_sensors(payload: &[u8], temperature: bool) -> Vec<(usize, f64)> {
    let mut values = Vec::new();
    let Some(&count) = payload.get(6) else {
        return values;
    };
    for i in 0..count as usize {
        let at = 7 + i * 3;
        if at + 2 >= payload.len() {
            break;
        }
        if payload[at] != 0 {
            continue;
        }
        let raw = i16::from_le_bytes([payload[at + 1], payload[at + 2]]);
        values.push((
            i,
            if temperature {
                raw as f64 / 10.0
            } else {
                raw as f64
            },
        ));
    }
    values
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn report_sizes_from_descriptor() {
        // Vendor page, report size 8, count 512 output and 512 input, no report IDs.
        let desc = [
            0x06, 0x42, 0xff, 0x09, 0x01, 0xa1, 0x01, 0x75, 0x08, 0x96, 0x00, 0x02, 0x81, 0x02,
            0x96, 0x00, 0x02, 0x91, 0x02, 0xc0,
        ];
        assert_eq!(report_sizes(&desc), (512, 512));
    }

    #[test]
    fn sensors_and_devices() {
        // payload[6] = count; entries of (status, lo, hi). Channel 1: 2860 rpm; channel 2: not connected.
        let mut p = vec![0u8; 7];
        p[6] = 3;
        p.extend([0, 0, 0, 0, 0x2c, 0x0b, 1, 0, 0]);
        assert_eq!(parse_sensors(&p, false), vec![(0, 0.0), (1, 2860.0)]);
        let mut t = vec![0u8; 7];
        t[6] = 2;
        t.extend([0, 0, 0, 0, 0x2e, 0x01]);
        assert_eq!(parse_sensors(&t, true), vec![(0, 0.0), (1, 30.2)]);

        // Two channels: a TITAN 360 (0x11 variant 5) with id "AB", then an empty one.
        let d = [
            2u8, 0, 0, 0x11, 5, 0, 0, 0, 2, b'A', b'B', 0, 0, 0, 0, 0, 0, 0, 0,
        ];
        let list = parse_devices(&d);
        assert_eq!(list.len(), 1);
        assert_eq!(list[0].channel, 1);
        assert_eq!(list[0].name, "TITAN 360 RX RGB");
        assert!(list[0].is_cooler());
    }

    #[test]
    #[should_panic(expected = "only read commands")]
    fn refuses_write_commands() {
        let mut hub = Hub::new();
        let _ = hub.send(&[0x06, 0x01], &[], None);
    }
}
