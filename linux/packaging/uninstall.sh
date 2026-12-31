#!/bin/sh
# Removes Titan Monitor. The configuration in /etc/titan-monitor.conf is kept.
set -eu
[ "$(id -u)" -eq 0 ] || { echo "Run as root: sudo $0" >&2; exit 1; }
systemctl disable --now titan-monitor-update.timer titan-monitor.service 2>/dev/null || true
rm -f /etc/systemd/system/titan-monitor.service /etc/systemd/system/titan-monitor-update.service \
      /etc/systemd/system/titan-monitor-update.timer /usr/local/bin/titan-monitor \
      /usr/local/bin/titan-monitor.previous /etc/udev/rules.d/70-titan-monitor.rules \
      /etc/tmpfiles.d/titan-monitor.conf \
      /usr/share/applications/titan-monitor.desktop /usr/share/icons/hicolor/scalable/apps/titan-monitor.svg
rm -rf /var/lib/titan-monitor
systemctl daemon-reload
udevadm control --reload-rules 2>/dev/null || true
userdel titan-monitor 2>/dev/null || true
echo "Titan Monitor removed. /etc/titan-monitor.conf was kept."
