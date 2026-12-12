#!/bin/sh
# Removes the robeem attendance agent. Run it as an administrator: sudo ./uninstall.sh
# The agent's queue and logs in "/Library/Application Support/robeem Agent" are kept (a punch not yet sent is in them); delete that folder by hand to remove them too.
set -eu

LABEL=com.robeem.agent

if [ "$(id -u)" -ne 0 ]; then
    echo "Run this as an administrator: sudo ./uninstall.sh" >&2
    exit 1
fi

launchctl bootout "system/$LABEL" >/dev/null 2>&1 || true
rm -f "/Library/LaunchDaemons/$LABEL.plist"

# agent.bin holds the agent's token: it goes with the program.
rm -rf /usr/local/robeem-agent

echo "robeem attendance agent removed. Its queue and logs are kept in \"/Library/Application Support/robeem Agent\"."
