#!/usr/bin/env bash
# Installs Claude Usage Notch for the current user. No sudo.
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
uuid="claude-usage-notch@chhari07.github.io"
data="${XDG_DATA_HOME:-$HOME/.local/share}"
ext="$data/gnome-shell/extensions/$uuid"

command -v python3 >/dev/null || { echo "Python 3 is needed."; exit 1; }
version="$(gnome-shell --version 2>/dev/null | grep -oE '[0-9]+' | head -1 || true)"
if [ "$version" != 46 ]; then
  echo "This needs GNOME 46 (Ubuntu 24.04). Found: ${version:-no GNOME Shell}."
  exit 1
fi

mkdir -p "$ext" "$data/claude-usage-notch"
chmod 700 "$data/claude-usage-notch"
cp "$here"/extension/* "$ext/"
cp "$here/claude_notch.py" "$data/claude-usage-notch/"
python3 "$data/claude-usage-notch/claude_notch.py" connect

# A running shell only finds new extensions at login, so switch it on in the settings too.
if ! gnome-extensions enable "$uuid" 2>/dev/null; then
  python3 - "$uuid" <<'PY'
import ast, subprocess, sys
key = ["org.gnome.shell", "enabled-extensions"]
out = subprocess.run(["gsettings", "get", *key], capture_output=True, text=True, check=True).stdout.strip()
items = ast.literal_eval(out.removeprefix("@as "))
if sys.argv[1] not in items:
    subprocess.run(["gsettings", "set", *key, str(items + [sys.argv[1]])], check=True)
PY
fi
echo "Installed. Log out and back in, then start Claude Code in a terminal."
