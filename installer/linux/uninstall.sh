#!/bin/sh
# Removes the robeem attendance agent. Run it as root: sudo ./uninstall.sh
# The agent's queue and logs in /var/lib/robeem-agent are kept (a punch not yet sent is in them); delete that folder by hand to remove them too.
set -eu

SERVICE=robeem-agent

if [ "$(id -u)" -ne 0 ]; then
    echo "Run this as root: sudo ./uninstall.sh" >&2
    exit 1
fi

systemctl disable --now "$SERVICE" >/dev/null 2>&1 || true
rm -f "/etc/systemd/system/$SERVICE.service"
systemctl daemon-reload || true

# agent.bin holds the agent's token: it goes with the program.
rm -rf /opt/robeem-agent

echo "robeem attendance agent removed. Its queue and logs are kept in /var/lib/$SERVICE."
