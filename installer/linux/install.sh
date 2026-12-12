#!/bin/sh
# Installs the robeem attendance agent as the systemd service "robeem-agent".
#
# Run it as root from the unpacked package folder, the one that holds robeem.Agent, agent.bin and this script:
#   sudo ./install.sh
# Nothing of any tenant is in the agent itself: agent.bin (this tenant's and this agent's configuration, sealed) is imported from beside
# this script into /opt/robeem-agent, readable only by the service's user. Run it again with a newer package to update the agent.
set -eu

HERE=$(cd "$(dirname "$0")" && pwd)
DEST=/opt/robeem-agent
SERVICE=robeem-agent
ACCOUNT=robeem-agent

if [ "$(id -u)" -ne 0 ]; then
    echo "Run this as root: sudo ./install.sh" >&2
    exit 1
fi

if ! command -v systemctl >/dev/null 2>&1; then
    echo "This installer needs systemd (systemctl). Run the agent by hand: $HERE/robeem.Agent" >&2
    exit 1
fi

if [ ! -f "$HERE/robeem.Agent" ] || [ ! -f "$HERE/$SERVICE.service" ]; then
    echo "robeem.Agent or $SERVICE.service was not found next to install.sh. Unpack the whole package, then run install.sh from that folder." >&2
    exit 1
fi

# A computer that has the agent already: stop it while its files are replaced.
systemctl stop "$SERVICE" >/dev/null 2>&1 || true

if ! id "$ACCOUNT" >/dev/null 2>&1; then
    useradd --system --no-create-home --shell /usr/sbin/nologin "$ACCOUNT"
fi

mkdir -p "$DEST"
install -m 0755 "$HERE/robeem.Agent" "$DEST/robeem.Agent"

# The agent opens agent.bin, checks it, and keeps its own copy (readable by its owner only). A package that cannot be used stops here.
"$DEST/robeem.Agent" --import-config-beside "$HERE/install.sh"
if [ -f "$DEST/agent.bin" ]; then
    chown "$ACCOUNT:$ACCOUNT" "$DEST/agent.bin"
    chmod 0600 "$DEST/agent.bin"
fi

install -m 0644 "$HERE/$SERVICE.service" "/etc/systemd/system/$SERVICE.service"
systemctl daemon-reload
systemctl enable --now "$SERVICE"

echo "robeem attendance agent installed and started."
echo "  status page: http://127.0.0.1:5199/ (on this computer)"
echo "  log:         journalctl -u $SERVICE   and   /var/lib/$SERVICE/logs/"
echo "A folder of exported files the agent watches must be readable and writable by the user '$ACCOUNT'."
