#!/usr/bin/env bash
# Builds a fake /sys and /proc with an AMD CPU, a Radeon GPU, a Nuvoton fan chip, an NVMe disk
# and two network interfaces, then checks what titan-monitor --once reads from it.
set -euo pipefail
bin="${1:?path to titan-monitor}"
root="$(mktemp -d)"
trap 'rm -rf "$root"' EXIT
w() { mkdir -p "$(dirname "$root/$1")"; printf '%s\n' "$2" > "$root/$1"; }

w proc/cpuinfo "model name	: AMD Ryzen 7 7800X3D 8-Core Processor"
w proc/stat "cpu  1000 0 500 8000 100 0 0 0 0 0"
w proc/meminfo "$(printf 'MemTotal:       65536000 kB\nMemAvailable:   45875200 kB')"
w proc/net/route "$(printf 'Iface\tDestination\tGateway\tFlags\tRefCnt\tUse\tMetric\tMask\nenp5s0\t00000000\t0101A8C0\t0003\t0\t0\t100\t00000000')"
w sys/class/dmi/id/board_vendor "ASUSTeK COMPUTER INC."
w sys/class/dmi/id/board_name "TUF GAMING B650M-PLUS"
w sys/devices/system/cpu/cpu0/cpufreq/scaling_cur_freq 4950000
w sys/devices/system/cpu/cpu1/cpufreq/scaling_cur_freq 3200000
w sys/class/powercap/intel-rapl:0/energy_uj 1000000
w sys/class/powercap/intel-rapl:0/max_energy_range_uj 65532610987

h=sys/class/hwmon
w $h/hwmon0/name k10temp
w $h/hwmon0/temp1_input 62125
w $h/hwmon0/temp1_label Tctl
w $h/hwmon0/temp3_input 58000
w $h/hwmon0/temp3_label Tccd1
w $h/hwmon1/name amdgpu
w $h/hwmon1/temp1_input 53000
w $h/hwmon1/temp1_label edge
w $h/hwmon1/temp2_input 64000
w $h/hwmon1/temp2_label junction
w $h/hwmon1/power1_average 182000000
w $h/hwmon1/fan1_input 1450
w $h/hwmon1/device/gpu_busy_percent 94
w $h/hwmon1/device/mem_info_vram_used 4294967296
w $h/hwmon1/device/mem_info_vram_total 17163091968
w $h/hwmon1/device/pp_dpm_sclk "$(printf '0: 500Mhz\n1: 2535Mhz *')"
w $h/hwmon2/name nct6798
w $h/hwmon2/fan1_input 1120
w $h/hwmon2/fan1_label "CPU Fan"
w $h/hwmon2/fan2_input 2861
w $h/hwmon2/fan2_label "AIO Pump"
w $h/hwmon2/temp1_input 34000
w $h/hwmon2/temp1_label SYSTIN
w $h/hwmon2/temp2_input -128000
w $h/hwmon3/name nvme
w $h/hwmon3/temp1_input 46850
w $h/hwmon3/device/model "Samsung SSD 980 PRO 1TB"

for n in enp5s0 docker0; do
  w sys/class/net/$n/operstate up
  w sys/class/net/$n/statistics/rx_bytes 1000
  w sys/class/net/$n/statistics/tx_bytes 500
done
w sys/class/net/enp5s0/speed 2500

# The second reading sees one second more of CPU time, energy and traffic.
( sleep 0.6
  w proc/stat "cpu  1100 0 550 8150 100 0 0 0 0 0"
  w sys/class/powercap/intel-rapl:0/energy_uj 46000000
  w sys/class/net/enp5s0/statistics/rx_bytes 5001000
  w sys/class/net/enp5s0/statistics/tx_bytes 625500 ) &

out="$(TITANMON_ROOT="$root" TITANMON_CONFIG=/dev/null "$bin" --once)"
wait
echo "$out" | python3 -c '
import json, sys
t = json.load(sys.stdin)
checks = {
    "cpu name": t["cpu"]["name"].startswith("AMD Ryzen 7 7800X3D"),
    "cpu temp": t["cpu"]["temp"] == 62.1,
    "cpu load": 40 <= t["cpu"]["load"] <= 50,
    "cpu power": 30 <= t["cpu"]["power"] <= 60,
    "cpu clock": t["cpu"]["clock"] == 4950,
    "gpu": t["gpu"]["temp"] == 53 and t["gpu"]["hot"] == 64 and t["gpu"]["power"] == 182 and t["gpu"]["load"] == 94 and t["gpu"]["clock"] == 2535,
    "ram": t["ram"]["total"] == 62.5 and t["ram"]["load"] == 30,
    "board": t["hub"]["board"] == "ASUSTeK COMPUTER INC. TUF GAMING B650M-PLUS",
    "board fans": [f["name"] for f in t["fans"]] == ["CPU Fan", "AIO Pump"],
    "bogus temp dropped": not any(d["l"] == "temp2" for d in t["details"]),
    "disk": t["disks"] == [{"name": "Samsung SSD 980 PRO 1TB", "temp": 47, "used": None}],
    "primary adapter": t["net"]["name"] == "enp5s0" and t["net"]["link"] == 2.5e9,
    "throughput": 20e6 <= t["net"]["down"] <= 80e6,
    "hub not found": t["hub"]["state"] == "notfound",
}
bad = [k for k, ok in checks.items() if not ok]
print(json.dumps({k: t[k] for k in ("cpu", "gpu", "net")}, indent=1)[:600] if bad else "")
for k, ok in checks.items(): print(("ok  " if ok else "FAIL"), k)
sys.exit(1 if bad else 0)
'
