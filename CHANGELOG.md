# Changelog

## 1.3.0

- Phone and browser dashboard: the same interface, read-only, from any device on the local network,
  protected by an access code. Allowed through the Windows firewall on private networks only.
- Prometheus metrics at `/metrics` on the same address (bearer token: the access code).
- Home Assistant: readings published over MQTT with discovery, so the sensors appear by themselves;
  the device goes unavailable when the PC shuts down. The broker password is encrypted for the
  Windows user.
- Settings → About shows how much CPU and memory Titan Monitor and its window use.
- The interface adapts to phones and narrow windows.
- Linux preview: a small service (Rust, about 1 MB) that reads hwmon, RAPL, AMD and NVIDIA GPUs,
  network and the iCUE LINK hub, and serves the same interface to the browser. Overview, charts and
  sensors for now. Builds for x86-64 and 64-bit Arm (Raspberry Pi 4/5), runs as its own
  unprivileged user and updates itself daily from the releases, with a rollback if the new
  version does not start.
- Kiosk view (`/kiosk.html`) for small touch displays: one screen at 800×480, a tap shows the last
  hour, dimmed at night. Raspberry Pi SoC temperature, fan, per-core load, disk use and uptime.

## 1.2.0

- Cooling health: compares, at the same CPU load, how far the liquid rises above the room, how far
  the CPU sits above the liquid and how fast the pump spins with a reference taken over the first
  days. Warns once a week when the cooling is clearly worse, for example a dusty radiator.
  The room temperature comes from iCUE LINK fan sensors when present.
- Gaming sessions: a game running full screen is recorded; at the end a notification and the
  Sessions page show duration, peak and average temperatures and power, compared with the last
  session of the same game.
- Discord: alerts, cooling warnings and, optionally, session summaries sent to a webhook, with an
  optional mention.
- Alert when an iCUE LINK fan stops while the others spin.

## 1.1.0

- English interface, with Italian: Settings → Language. Automatic follows the Windows display
  language; alerts, tray menu and notifications follow the same choice. The installer uses the
  Windows language.
- The installer files are now `Install.cmd` and `Uninstall.cmd`.

## 1.0.2

- After an update started from the window, the new version reopens the window instead of
  starting in the tray only. A notification confirms every update.

## 1.0.1

- Network: download and upload of the active adapter on the overview, a one-hour chart and every
  adapter on the Sensors page.
- Works on any PC: without a Corsair hub the cooler section, its alerts and its settings are hidden.
- Report a problem from the settings or the tray menu: opens a GitHub issue with the system details.
- The taskbar, Start menu and desktop shortcuts show the new logo.
- A fast case fan is no longer taken for a pump on PCs without a liquid cooler.
- Proprietary license.

## 1.0.0

- New interface: overview, charts, sensors, alerts and settings.
- Automatic updates from GitHub, with rollback if the new version does not start.
- PawnIO driver check, with a Repair button.
- The window frees its memory when closed; only the tray icon stays.
- New logo.
