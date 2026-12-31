<p align="center"><img src="assets/logo.png" width="96" alt=""></p>
<h1 align="center">Titan Monitor</h1>

<p align="center">A lightweight hardware monitor for Windows: CPU, GPU, memory, disks, network<br>
and, with a Corsair iCUE LINK cooler, liquid temperature, pump and fans.</p>

## Features

- Temperatures, load, clocks and power for CPU and GPU; memory, disks and motherboard fans.
- Network throughput for the active adapter, with a one-hour history.
- Corsair iCUE LINK coolers (TITAN and other System Hub devices): liquid temperature, pump and
  fan speeds. Read-only: it never sends commands that change the pump or the fans.
- **Cooling health:** at the same CPU load, compares how far the liquid rises above the room, how far
  the CPU sits above the liquid and how fast the pump spins with the first days of use, and says
  when the radiator needs cleaning or the paste or pump are ageing.
- **Gaming sessions:** each game played full screen gets a summary (duration, peak and average
  temperatures, power) compared with the last time you played it.
- Charts for the last hour, alerts for a slow pump, a stopped fan or high temperatures, a live
  value in the tray, and alerts on Discord if you want them.
- Updates itself from GitHub releases and rolls back if a new version fails to start.

The interface is in English and Italian: by default it follows the Windows display language.

What comes next is in the [roadmap](ROADMAP.md).

## Requirements

- Windows 10 or 11, 64-bit. .NET Framework 4.8 and the WebView2 runtime are already part of Windows.
- Administrator rights to install, since reading the sensors needs a driver.
- The [PawnIO](https://pawnio.eu) driver for CPU temperature, clocks and power and for motherboard
  fans. The installer adds it.

## Compatibility

| | |
|---|---|
| CPU, GPU, memory, disks, network | Most Intel and AMD CPUs, NVIDIA, AMD and Intel GPUs |
| Motherboard fans and temperatures | Depends on the board's monitoring chip; laptops expose few |
| Liquid, pump and radiator fans | Corsair iCUE LINK System Hub; another AIO's pump if it is on a motherboard header |

Without a Corsair hub the cooler section is hidden and the app works as a general system monitor.
Windows on ARM is not tested.

## Install

1. Download `TitanMon-x.y.z.zip` from the [latest release](https://github.com/Renato161997/titan-monitor/releases/latest) and extract it.
2. Double-click **Install.cmd** and confirm the Windows prompt.

The executable is not code-signed, so SmartScreen may show "Windows protected your PC": choose
**More info → Run anyway**.

The app starts at sign-in in the notification area and keeps itself up to date.
Uninstall it from **Installed apps** or with `Uninstall.cmd`.

## Linux (preview)

A separate service for Linux reads the same sensors (hwmon, RAPL power, AMD and NVIDIA GPUs, network
and the iCUE LINK hub) and serves the same interface to your browser. It covers the overview, charts
and sensors for now; cooling health, sessions and alerts are Windows-only.

```sh
tar xzf titan-monitor-x.y.z-linux-x86_64.tar.gz     # or -linux-aarch64 on a Raspberry Pi / Arm board
cd titan-monitor-x.y.z-linux-x86_64
sudo ./install.sh            # systemd service, then open http://127.0.0.1:8765/
```

It is a single static binary for any x86-64 or 64-bit Arm distribution with systemd. It runs as
its own `titan-monitor` user; the installer gives that user read access to CPU package power and
the iCUE LINK hub only. To open it from your phone, set `listen = 0.0.0.0:8765` and a `code` in
`/etc/titan-monitor.conf`, then restart the service.

**Updates.** A daily timer installs the latest release for your architecture: the download must
match the release's SHA-256, and if the service does not answer within 30 seconds the previous
version is put back. Install with `--no-auto-update`, or run
`sudo systemctl disable --now titan-monitor-update.timer`, to turn it off; update by hand with
`sudo titan-monitor --update`.

**Small touch displays.** `/kiosk.html` is a single screen made for 800×480 panels (Raspberry Pi
touch display and similar): temperature, CPU per core, memory, network and disk, tap a tile for
the last hour, dimmed from 23:00 to 07:00 (a touch wakes it).

**HomePulse on the local Linux kiosk.** When the listener is loopback-only and
the host has a HomePulse runtime directory or one of the mount directories,
the kiosk also displays HomeNAS, HomeBackup and HomeLab. Tap a volume to
compare used, available and reserved space. Switch between volumes in the
detail view. Use HomePulse for PC readings, services and Compose status.

| Tile | Mount | Accepted file system |
| --- | --- | --- |
| HomeNAS | /srv/homenas | ntfs3 or fuseblk |
| HomeBackup | /srv/homebackup | ntfs3 or fuseblk |
| HomeLab | /srv/homelab | ext4 |

Titan checks each mount every ten seconds and reads filesystem statistics
from the open directory descriptor. It never lists any files. Missing or
ambiguous mounts remain unavailable. The bar uses the same denominator as df, excluding reserved
blocks. The detail view shows the reserved space separately. Host mount units
remain responsible for device identity.

On a local HomePulse installation, if a mounted NTFS-3G disk (`fuseblk`)
does not return capacity directly, Titan can read the matching capacity from
`http://127.0.0.1:8796/status.json`. This is one loopback request per refresh
at most, only with the HomePulse runtime directory present. The client sends
no sensor data, follows no redirects and limits responses to 64 KiB and 350 ms.
Only valid byte counts for the same mount ID, device and driver before and
after the request are used. The next refresh discards a missing reading.

An optional local producer can supply /run/homepulse/status.json with
services and compose state maps (up, down, degraded or unknown), services.SMB,
lab and smart.foto, smart.homebackup and smart.homelab (ok, fail or unknown).
SMB describes the service, independently of whether a volume is present.
Titan reads PC loads and temperatures from /run/homepulse/titan.prom or the
projected /run/homepulse-pc/sample.json. Only regular, recent samples up to
64 KiB and 90 seconds old are accepted. Missing readings stay unknown.
These features need no Docker socket, network sharing or additional permissions.
Anyone on the local machine with access to the loopback monitor can see them.

## Problems

Use **Report a problem** in the app's settings or tray menu: it opens a
[GitHub issue](https://github.com/Renato161997/titan-monitor/issues/new/choose) with your system
details filled in. If the CPU shows no temperature, press **Repair** on the driver banner first.

## Development

See [CONTRIBUTING.md](CONTRIBUTING.md) to build and contribute, and [SECURITY.md](SECURITY.md) to report a vulnerability.

- `src/TitanMon`: the app (.NET Framework 4.8, WinForms + WebView2), interface in `ui/`.
- `installer`: install, uninstall and `update.ps1`, which installs a verified release and restores
  the previous version if the new one produces no readings within 90 seconds.
- `tools/package.ps1 -Version x.y.z`: build and package into `dist/`.
- `tools/preview/render.py`: interface screenshots with sample data.

Publish a release from **Actions → release → Run workflow** with the version number (or by pushing
a `vX.Y.Z` tag): it builds, self-tests the executable, creates the tag and attaches the zip and
its SHA-256. Installed apps pick it up within 6 hours. Release notes come from `CHANGELOG.md`.

## License

Proprietary, all rights reserved. The source is visible but may not be copied, modified or
redistributed. Official releases are free to download and use for personal purposes. See
[LICENSE](LICENSE); third-party components keep their own licenses
([THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)).
