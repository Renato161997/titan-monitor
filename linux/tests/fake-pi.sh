#!/usr/bin/env bash
# Builds a fake /sys and /proc of a Raspberry Pi 5 (no DMI, no RAPL, SoC temperature only in the
# thermal zone, a PWM fan) and checks what titan-monitor --once reads from it.
set -euo pipefail
bin="${1:?path to titan-monitor}"
root="$(mktemp -d)"
trap 'rm -rf "$root"' EXIT
w() { mkdir -p "$(dirname "$root/$1")"; printf '%s\n' "$2" > "$root/$1"; }

cpuinfo=""
for i in 0 1 2 3; do cpuinfo+="processor	: $i"$'\n'"CPU part	: 0xd0b"$'\n\n'; done
w proc/cpuinfo "$cpuinfo"
w proc/device-tree/model "Raspberry Pi 5 Model B Rev 1.0"
stat() { printf 'cpu  %s\ncpu0 %s\ncpu1 %s\ncpu2 %s\ncpu3 %s\n' "$@"; }
w proc/stat "$(stat '400 0 0 3600 0 0 0 0' '100 0 0 900 0 0 0 0' '100 0 0 900 0 0 0 0' '100 0 0 900 0 0 0 0' '100 0 0 900 0 0 0 0')"
w proc/meminfo "$(printf 'MemTotal:        8245000 kB\nMemAvailable:    6184000 kB')"
w proc/loadavg "0.42 0.30 0.25 1/180 1234"
w proc/uptime "93784.12 300000.00"
w proc/sys/kernel/hostname "pi5-display"
# Empty mount-point directories are not storage devices.
mkdir -p "$root/srv/"{homenas,homebackup,homelab}
w run/homepulse/status.json '{"services":{"SMB":"up","Demo":"down"},"compose":{"Example":"up"},"internal":"not-for-ui"}'
w run/homepulse/titan.prom 'titanmon_load_percent{sensor="cpu"} 37.5'
w sys/class/thermal/thermal_zone0/temp 51350
w sys/class/hwmon/hwmon2/name pwmfan
w sys/class/hwmon/hwmon2/fan1_input 3120

( sleep 0.6
  w proc/stat "$(stat '600 0 0 3800 0 0 0 0' '200 0 0 900 0 0 0 0' '100 0 0 1000 0 0 0 0' '150 0 0 950 0 0 0 0' '150 0 0 950 0 0 0 0')" ) &

out="$(TITANMON_ROOT="$root" TITANMON_CONFIG=/dev/null "$bin" --once)"
wait
echo "$out" | python3 -c '
import json, sys
t = json.load(sys.stdin)
h = t["host"]
checks = {
    "cpu name": t["cpu"]["name"] == "4× Cortex-A76",
    "soc temp": t["cpu"]["temp"] == 51.4,
    "board": t["hub"]["board"] == "Raspberry Pi 5 Model B Rev 1.0",
    "fan": t["fans"] == [{"name": "Fan", "source": "board", "rpm": 3120}] or [f["name"] for f in t["fans"]] == ["Fan"],
    "per-core load": h["cores"] == [100.0, 0.0, 50.0, 50.0],
    "load average": h["load"] == [0.42, 0.3, 0.25],
    "uptime": h["uptime"] == 93784.12,
    "hostname": h["hostname"] == "pi5-display",
    "missing mounts": h["volumes"] == {"homenas": None, "homebackup": None, "homelab": None},
    "SMB separate": h["smb"] == "up",
    "PC sample": h["pulse"]["pc"] == {"mode":"instant","cpu":37.5},
    "service sample": h["pulse"]["services"]["Demo"] == "down" and "not-for-ui" not in json.dumps(h),
    "disk": h["disk"] is None or 0 <= h["disk"]["percent"] <= 100,
}
bad = [k for k, ok in checks.items() if not ok]
if bad: print(json.dumps({"cpu": t["cpu"], "fans": t["fans"], "host": h}, indent=1))
for k, ok in checks.items(): print(("ok  " if ok else "FAIL"), k)
sys.exit(1 if bad else 0)
'
