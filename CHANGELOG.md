# Changelog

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
