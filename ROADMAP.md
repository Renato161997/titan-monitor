# Roadmap

Titan Monitor stays read-only and light. The goal is not more numbers but answers: whether the
cooler is ageing, how a gaming session went, and getting told without having the app open.

## Done in 1.2

- **Cooling health:** liquid rise above the room (or the day's idle) and CPU rise above the liquid per
  100 W, pump speed, against a reference from the first days; weekly trend and a weekly warning.
- **Gaming sessions:** full-screen games recorded, summary and comparison with the last session.
- **Discord alerts:** alerts, cooling warnings and session summaries, with an optional mention.

## Done in 1.3

- **Phone dashboard:** the same interface, read-only, on the local network, with an access code.
- **Prometheus:** metrics at `/metrics`.
- **Home Assistant:** MQTT with discovery.
- **Footprint:** CPU and memory used by Titan Monitor and its window.
- **Linux preview:** a Rust service with the same interface in the browser, for x86-64 and Arm,
  unprivileged, with daily automatic updates.
- **Kiosk view:** one screen for small touch displays such as the Raspberry Pi panel.

## Next

- **Linux:** cooling health, gaming sessions, alerts and MQTT, as on Windows; a .deb package.
- **macOS:** the same service, if there is interest (sensors need a different approach).

## Not planned

- Fan or pump control and the pump LCD: they need write commands, and Titan Monitor only reads.
  Fan Control covers fan curves well.

Ideas and requests: [open an issue](https://github.com/Renato161997/titan-monitor/issues/new/choose).
