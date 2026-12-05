# Roadmap

Titan Monitor stays read-only and light. The goal is not more numbers but answers: whether the
cooler is ageing, how a gaming session went, and getting told without having the app open.

## Next: 1.2

### Cooler health

Track, over weeks, how well the cooling works at the same load, and say what changed.

- How far the liquid rises above the room per watt of CPU power (radiator and fans). The room
  temperature comes from the fans' own sensors (iCUE LINK QX) when present; otherwise the day's
  idle liquid temperature is the reference.
- How far the CPU sits above the liquid per watt (contact, thermal paste, pump flow).
- Pump speed against its usual speed, and fans that stop while the others spin.
- A reference taken over the first days of use, reset after cleaning or remounting.
- Alerts such as "4 °C warmer than a month ago at the same load: clean the radiator".
- On PCs without a liquid cooler, the same comparison for the CPU cooler.

### Gaming sessions

- A session starts when a game runs full screen and ends when it closes.
- Summary: duration, peak and average temperatures, power and load, compared with the last
  session of the same game.
- Optional notification at the end of each session.

### Discord alerts

- Alerts and cooler health warnings sent to a Discord webhook, with an optional mention.

## Later

- **Home Assistant:** MQTT with discovery, so sensors appear in Home Assistant without bridges.
- **Prometheus:** a metrics endpoint for Grafana.
- **Phone dashboard:** the same interface served on the local network, read-only, with an
  access code. No app to install.
- **Footprint page:** the CPU and memory Titan Monitor itself uses, measured.

## Considering

- **Linux and macOS:** a Rust and Tauri version reading `hwmon` on Linux; the interface is
  already HTML.

## Not planned

- Fan or pump control and the pump LCD: they need write commands, and Titan Monitor only reads.
  Fan Control covers fan curves well.

Ideas and requests: [open an issue](https://github.com/Renato161997/titan-monitor/issues/new/choose).
