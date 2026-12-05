#!/bin/sh
# Installs Titan Monitor as a systemd service. Run as root: sudo ./install.sh
set -eu
here="$(cd "$(dirname "$0")" && pwd)"
[ "$(id -u)" -eq 0 ] || { echo "Run as root: sudo $0" >&2; exit 1; }
command -v systemctl >/dev/null || { echo "systemd is required." >&2; exit 1; }

install -m 0755 "$here/titan-monitor" /usr/local/bin/titan-monitor
install -m 0644 "$here/titan-monitor.service" /etc/systemd/system/titan-monitor.service
if [ ! -f /etc/titan-monitor.conf ]; then
  install -m 0600 "$here/titan-monitor.conf" /etc/titan-monitor.conf
  code="$(tr -dc 'abcdefghjkmnpqrstuvwxyz23456789' < /dev/urandom | head -c 10)"
  printf '# code = %s\n' "$code" >> /etc/titan-monitor.conf
fi
install -Dm 0644 "$here/titan-monitor.desktop" /usr/share/applications/titan-monitor.desktop
install -Dm 0644 "$here/titan-monitor.svg" /usr/share/icons/hicolor/scalable/apps/titan-monitor.svg

systemctl daemon-reload
systemctl enable --now titan-monitor.service
sleep 1
systemctl --no-pager --lines=0 status titan-monitor.service || true
echo
echo "Titan Monitor is running: open http://127.0.0.1:8765/"
echo "Phone access: edit /etc/titan-monitor.conf (listen and code), then: sudo systemctl restart titan-monitor"
