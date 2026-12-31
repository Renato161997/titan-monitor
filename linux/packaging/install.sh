#!/bin/sh
# Installs or updates Titan Monitor as a systemd service. Run as root: sudo ./install.sh
#   --no-auto-update   do not enable the daily update check
#   --update           used by titan-monitor --update: refresh files, keep the timer as it is
set -eu
here="$(cd "$(dirname "$0")" && pwd)"
[ "$(id -u)" -eq 0 ] || { echo "Run as root: sudo $0" >&2; exit 1; }
command -v systemctl >/dev/null || { echo "systemd is required." >&2; exit 1; }
mode=install
for a in "$@"; do
  case "$a" in
    --no-auto-update) mode=manual ;;
    --update) mode=update ;;
    *) echo "Unknown option: $a" >&2; exit 1 ;;
  esac
done

if ! getent passwd titan-monitor >/dev/null; then
  useradd --system --no-create-home --home-dir /nonexistent --shell /usr/sbin/nologin \
          --user-group titan-monitor
fi

install -m 0755 "$here/titan-monitor" /usr/local/bin/titan-monitor.new
mv -f /usr/local/bin/titan-monitor.new /usr/local/bin/titan-monitor
for unit in titan-monitor.service titan-monitor-update.service titan-monitor-update.timer; do
  install -m 0644 "$here/$unit" "/etc/systemd/system/$unit"
done
install -Dm 0644 "$here/titan-monitor.rules" /etc/udev/rules.d/70-titan-monitor.rules
install -Dm 0644 "$here/titan-monitor-tmpfiles.conf" /etc/tmpfiles.d/titan-monitor.conf
if [ ! -f /etc/titan-monitor.conf ]; then
  install -m 0640 -g titan-monitor "$here/titan-monitor.conf" /etc/titan-monitor.conf
  code="$(tr -dc 'abcdefghjkmnpqrstuvwxyz23456789' < /dev/urandom | head -c 10)"
  printf '# code = %s\n' "$code" >> /etc/titan-monitor.conf
else
  # Earlier versions ran as root with a root-only file; the service user needs to read it.
  chgrp titan-monitor /etc/titan-monitor.conf && chmod 0640 /etc/titan-monitor.conf
fi
install -Dm 0644 "$here/titan-monitor.desktop" /usr/share/applications/titan-monitor.desktop
install -Dm 0644 "$here/titan-monitor.svg" /usr/share/icons/hicolor/scalable/apps/titan-monitor.svg

udevadm control --reload-rules 2>/dev/null && udevadm trigger --subsystem-match=hidraw 2>/dev/null || true
systemd-tmpfiles --create /etc/tmpfiles.d/titan-monitor.conf 2>/dev/null || true
systemctl daemon-reload
systemctl enable titan-monitor.service >/dev/null 2>&1
systemctl restart titan-monitor.service
case "$mode" in
  install)
    command -v curl >/dev/null || echo "Note: automatic updates need curl (install it with your package manager)."
    systemctl enable --now titan-monitor-update.timer >/dev/null 2>&1 ;;
  manual) systemctl disable --now titan-monitor-update.timer >/dev/null 2>&1 || true ;;
  update) exit 0 ;;
esac
sleep 1
systemctl --no-pager --lines=0 status titan-monitor.service || true
echo
echo "Titan Monitor is running: open http://127.0.0.1:8765/ (small touch display: /kiosk.html)"
echo "Phone access: edit /etc/titan-monitor.conf (listen and code), then: sudo systemctl restart titan-monitor"
[ "$mode" = install ] && echo "Updates: checked daily (sudo systemctl disable --now titan-monitor-update.timer to turn off)."
true
