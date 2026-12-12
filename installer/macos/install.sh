#!/bin/sh
# Installs the robeem attendance agent as the launchd service "com.robeem.agent" (starts with the computer, restarts if it stops).
#
# Run it as an administrator from the unpacked package folder, the one that holds robeem.Agent, agent.bin and this script:
#   sudo ./install.sh
# Nothing of any tenant is in the agent itself: agent.bin (this tenant's and this agent's configuration, sealed) is imported from beside
# this script into /usr/local/robeem-agent, readable by root only. Run it again with a newer package to update the agent.
set -eu

HERE=$(cd "$(dirname "$0")" && pwd)
DEST=/usr/local/robeem-agent
LABEL=com.robeem.agent
PLIST="/Library/LaunchDaemons/$LABEL.plist"

if [ "$(id -u)" -ne 0 ]; then
    echo "Run this as an administrator: sudo ./install.sh" >&2
    exit 1
fi

if [ ! -f "$HERE/robeem.Agent" ] || [ ! -f "$HERE/$LABEL.plist" ]; then
    echo "robeem.Agent or $LABEL.plist was not found next to install.sh. Unpack the whole package, then run install.sh from that folder." >&2
    exit 1
fi

# A computer that has the agent already: stop it while its files are replaced.
launchctl bootout "system/$LABEL" >/dev/null 2>&1 || true

mkdir -p "$DEST"
install -m 0755 "$HERE/robeem.Agent" "$DEST/robeem.Agent"

# The agent is not signed by Apple: a program that came from a download is held back until its quarantine mark is removed.
xattr -dr com.apple.quarantine "$DEST" >/dev/null 2>&1 || true

# The agent opens agent.bin, checks it, and keeps its own copy (readable by its owner only). A package that cannot be used stops here.
"$DEST/robeem.Agent" --import-config-beside "$HERE/install.sh"

install -m 0644 -o root -g wheel "$HERE/$LABEL.plist" "$PLIST"
launchctl bootstrap system "$PLIST"
launchctl enable "system/$LABEL"
launchctl kickstart -k "system/$LABEL"

echo "robeem attendance agent installed and started."
echo "  status page: http://127.0.0.1:5199/ (on this computer)"
echo "  log:         /Library/Application Support/robeem Agent/logs/"
