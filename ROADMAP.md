# Roadmap

Titan Monitor stays read-only and light. The goal is not more numbers but answers: whether the
cooler is ageing, how a gaming session went, and getting told without having the app open.

## Done in 1.2

- **Cooling health:** liquid rise above the room (or the day's idle) and CPU rise above the liquid per
  100 W, pump speed, against a reference from the first days; weekly trend and a weekly warning.
- **Gaming sessions:** full-screen games recorded, summary and comparison with the last session.
- **Discord alerts:** alerts, cooling warnings and session summaries, with an optional mention.

## Next

- **Home Assistant:** MQTT with discovery, so sensors appear in Home Assistant without bridges.
- **Footprint page:** the CPU and memory Titan Monitor itself uses, measured.

## Later

- **Prometheus:** a metrics endpoint for Grafana.
- **Phone dashboard:** the same interface served on the local network, read-only, with an
  access code. No app to install.

## Considering

- **Linux and macOS:** a Rust and Tauri version reading `hwmon` on Linux; the interface is
  already HTML.

## Not planned

- Fan or pump control and the pump LCD: they need write commands, and Titan Monitor only reads.
  Fan Control covers fan curves well.

Ideas and requests: [open an issue](https://github.com/Renato161997/titan-monitor/issues/new/choose).
