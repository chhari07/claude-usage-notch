#!/usr/bin/env bash
# Removes Claude Usage Notch and puts the previous Claude Code status line back.
set -euo pipefail
uuid="claude-usage-notch@chhari07.github.io"
data="${XDG_DATA_HOME:-$HOME/.local/share}"
gnome-extensions disable "$uuid" 2>/dev/null || true
if [ -f "$data/claude-usage-notch/claude_notch.py" ]; then
  python3 "$data/claude-usage-notch/claude_notch.py" disconnect
fi
rm -rf "${data:?}/gnome-shell/extensions/$uuid" "${data:?}/claude-usage-notch"
echo "Removed. The clock goes back to the middle of the top bar."
