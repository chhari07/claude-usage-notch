#!/usr/bin/env python3
"""Data collector for Claude Usage Notch. Standard library only, no network.

  claude_notch.py status      Claude Code's status line calls this (JSON on stdin)
  claude_notch.py stats       summarise token use from Claude Code's local logs
  claude_notch.py connect     add the status line to Claude Code's settings
  claude_notch.py disconnect  put the previous status line back

Only counts and times are saved. Chat text is never written anywhere.
"""
import datetime
import json
import os
import shutil
import subprocess
import sys
import tempfile
import time

LONG_CHAT = 200_000     # a call that reads more than this counts as a long chat
AWAY = 3600             # a gap longer than this counts as coming back
RELOAD_MIN = 20_000     # ignore small reloads after a gap
QUICK = 180             # a prompt this soon after the last one is a follow-up
DAYS = 30
SLOT = 300              # recent use is kept in 5-minute slots
RECENT = 6 * 3600
CACHE_VERSION = 1


def data_dir():
    base = os.environ.get("XDG_DATA_HOME") or os.path.expanduser("~/.local/share")
    return os.path.join(base, "claude-usage-notch")


def claude_dir():
    return os.environ.get("CLAUDE_CONFIG_DIR") or os.path.expanduser("~/.claude")


def read_json(path, default):
    try:
        with open(path, encoding="utf-8") as f:
            return json.load(f)
    except (OSError, ValueError):
        return default


def write_json(path, value, indent=None):
    """Write in one step, so a reader never sees half a file. Follows symlinks."""
    path = os.path.realpath(path)
    folder = os.path.dirname(path)
    os.makedirs(folder, exist_ok=True)
    fd, tmp = tempfile.mkstemp(dir=folder, prefix=".claude-notch-")
    try:
        with os.fdopen(fd, "w", encoding="utf-8") as f:
            json.dump(value, f, indent=indent, ensure_ascii=False)
            if indent:
                f.write("\n")
        if os.path.exists(path):
            shutil.copymode(path, tmp)
        os.replace(tmp, path)
    except BaseException:
        if os.path.exists(tmp):
            os.unlink(tmp)
        raise


# ------------------------------------------------------------------ status line
def short_tokens(n):
    if n >= 999_500:
        return f"{n / 1e6:.1f}M"
    return f"{int(n / 1000 + 0.5)}K" if n >= 1000 else str(int(n))


def merge_status(raw, old, now):
    """Keep only the fields the notch shows."""
    def window(name):
        w = (raw.get("rate_limits") or {}).get(name)
        if isinstance(w, dict) and w.get("used_percentage") is not None and w.get("resets_at"):
            return {"used_percentage": w["used_percentage"], "resets_at": w["resets_at"]}
        # a new session has no limits until its first reply: keep the last known ones
        return old.get(name)

    ctx = raw.get("context_window") or {}
    return {
        "updated_at": now,
        "session_id": raw.get("session_id") or "",
        "transcript_path": raw.get("transcript_path") or "",
        "model": (raw.get("model") or {}).get("display_name") or "",
        "five_hour": window("five_hour"),
        "seven_day": window("seven_day"),
        "chat_tokens": ctx.get("total_input_tokens") or 0,
        "chat_size": ctx.get("context_window_size") or 0,
    }


def status_line(s, now):
    parts = []
    five = s.get("five_hour")
    if five and five["resets_at"] > now:
        at = time.strftime("%H:%M", time.localtime(five["resets_at"]))
        parts.append(f"5h {int(five['used_percentage'])}%, resets {at}")
    if s["chat_tokens"]:
        parts.append(f"chat {short_tokens(s['chat_tokens'])}")
    return " | ".join(parts)


def cmd_status():
    text = sys.stdin.read()
    now = int(time.time())
    status = None
    try:
        raw = json.loads(text)
        path = os.path.join(data_dir(), "status.json")
        status = merge_status(raw, read_json(path, {}), now)
        write_json(path, status)
    except (ValueError, AttributeError, TypeError, OSError):
        pass    # never break the user's status line
    previous = read_json(os.path.join(data_dir(), "config.json"), {}).get("previous_status_line")
    if isinstance(previous, dict) and previous.get("command"):
        return subprocess.run(previous["command"], shell=True, input=text, text=True).returncode
    if status:
        print(status_line(status, now))
    return 0


# ------------------------------------------------------------------------ stats
def parse_time(s):
    try:
        return datetime.datetime.fromisoformat(s.replace("Z", "+00:00")).timestamp()
    except (AttributeError, ValueError):
        return None


def is_prompt(d):
    """True for something a person typed, not tool results or injected text."""
    if d.get("isMeta") or d.get("isSidechain"):
        return False
    origin = d.get("origin")
    if isinstance(origin, dict) and origin.get("kind") != "human":
        return False
    content = (d.get("message") or {}).get("content")
    if isinstance(content, list):
        if any(isinstance(b, dict) and b.get("type") == "tool_result" for b in content):
            return False
        content = next((b.get("text") or "" for b in content if isinstance(b, dict) and b.get("type") == "text"), "")
    return isinstance(content, str) and bool(content.strip()) and not content.startswith("<")


def new_state():
    return {"offset": 0, "last_call": 0, "last_prompt": 0, "ids": [], "days": {}, "slots": {}}


DAY_KEYS = ("input", "long", "returns", "reloaded", "prompts", "quick", "calls", "opus")


def add_record(st, d):
    t = parse_time(d.get("timestamp"))
    if t is None:
        return
    day = st["days"].setdefault(str(int(t // 86400)), dict.fromkeys(DAY_KEYS, 0))
    if d.get("type") == "user":
        if is_prompt(d):
            day["prompts"] += 1
            if st["last_prompt"] and 0 <= t - st["last_prompt"] <= QUICK:
                day["quick"] += 1
            st["last_prompt"] = t
        return
    msg = d.get("message") or {}
    use = msg.get("usage")
    if not isinstance(use, dict) or msg.get("model") == "<synthetic>":
        return
    key = msg.get("id") or d.get("uuid")
    if key in st["ids"]:    # one reply is logged once per content block
        return
    st["ids"] = (st["ids"] + [key])[-20:]
    fresh = use.get("cache_creation_input_tokens") or 0
    read = (use.get("input_tokens") or 0) + fresh + (use.get("cache_read_input_tokens") or 0)
    day["calls"] += 1
    day["opus"] += "opus" in (msg.get("model") or "")
    day["input"] += read
    if read > LONG_CHAT:
        day["long"] += read
    if not d.get("isSidechain"):
        if st["last_call"] and t - st["last_call"] > AWAY and fresh >= RELOAD_MIN:
            day["returns"] += 1
            day["reloaded"] += fresh
        st["last_call"] = t
    slot = str(int(t // SLOT * SLOT))
    st["slots"][slot] = st["slots"].get(slot, 0) + read + (use.get("output_tokens") or 0)


def scan_file(path, st):
    """Read only what was added since last time."""
    with open(path, "rb") as f:
        f.seek(st["offset"])
        for line in f:
            if not line.endswith(b"\n"):
                break       # still being written
            st["offset"] += len(line)
            if b'"type":"assistant"' not in line and b'"type":"user"' not in line:
                continue
            try:
                d = json.loads(line)
            except ValueError:
                continue
            if isinstance(d, dict) and d.get("type") in ("assistant", "user"):
                add_record(st, d)


def collect(projects, cache, now):
    files = {}
    oldest = now - DAYS * 86400
    for root, _dirs, names in os.walk(projects):
        for name in names:
            path = os.path.join(root, name)
            if not name.endswith(".jsonl"):
                continue
            try:
                info = os.stat(path)
                if info.st_mtime < oldest:
                    continue
                st = cache.get(path) or new_state()
                if info.st_size < st["offset"]:
                    st = new_state()
                if info.st_size > st["offset"]:
                    scan_file(path, st)
            except OSError:
                continue
            st["slots"] = {k: v for k, v in st["slots"].items() if int(k) > now - RECENT}
            st["days"] = {k: v for k, v in st["days"].items() if (int(k) + 1) * 86400 > oldest}
            files[path] = st
    return files


def summarise(files, now):
    total = dict.fromkeys(DAY_KEYS, 0)
    slots = {}
    for st in files.values():
        for day in st["days"].values():
            for k in DAY_KEYS:
                total[k] += day[k]
        for k, v in st["slots"].items():
            slots[int(k)] = slots.get(int(k), 0) + v
    return {"generated_at": now, "slots": [[k, slots[k]] for k in sorted(slots)], "habits": total}


def cmd_stats():
    now = int(time.time())
    folder = data_dir()
    cache_path = os.path.join(folder, "cache.json")
    cache = read_json(cache_path, {})
    cache = cache.get("files", {}) if cache.get("version") == CACHE_VERSION else {}
    base = read_json(os.path.join(folder, "config.json"), {}).get("claude_dir") or claude_dir()
    files = collect(os.path.join(base, "projects"), cache, now)
    write_json(cache_path, {"version": CACHE_VERSION, "files": files})
    write_json(os.path.join(folder, "stats.json"), summarise(files, now))
    return 0


# ----------------------------------------------------------- connect/disconnect
def is_ours(line):
    return isinstance(line, dict) and "claude_notch.py" in str(line.get("command", ""))


def load_settings(path):
    if not os.path.exists(path):
        return {}
    with open(path, encoding="utf-8") as f:
        text = f.read()
    value = json.loads(text) if text.strip() else {}
    if not isinstance(value, dict):
        raise ValueError("expected a JSON object")
    return value


def cmd_connect(on):
    path = os.path.join(claude_dir(), "settings.json")
    config_path = os.path.join(data_dir(), "config.json")
    try:
        settings = load_settings(path)
    except (OSError, ValueError) as e:
        print(f"Couldn't read {path} ({e}). Nothing was changed.", file=sys.stderr)
        return 1
    config = read_json(config_path, {})
    line = settings.get("statusLine")
    if on:
        config["claude_dir"] = claude_dir()
        if not is_ours(line):
            config["previous_status_line"] = line
        mine = dict(line) if isinstance(line, dict) else {}
        script = os.path.join(data_dir(), "claude_notch.py")
        mine.update(type="command", command=f"python3 '{script}' status")
        write_json(config_path, config, 2)
        if line == mine:
            print("Claude Code is already connected.")
            return 0
        settings["statusLine"] = mine
    else:
        if not is_ours(line):
            print("Claude Code wasn't connected. Nothing was changed.")
            return 0
        previous = config.pop("previous_status_line", None)
        if previous:
            settings["statusLine"] = previous
        else:
            del settings["statusLine"]
        write_json(config_path, config, 2)
    if os.path.exists(path):
        shutil.copy2(path, path + ".before-claude-notch")
    write_json(path, settings, 2)
    print("Connected to Claude Code." if on else "Disconnected. Your previous status line is back.")
    return 0


def main():
    cmd = sys.argv[1] if len(sys.argv) == 2 else ""
    if cmd == "status":
        return cmd_status()
    if cmd == "stats":
        return cmd_stats()
    if cmd in ("connect", "disconnect"):
        return cmd_connect(cmd == "connect")
    print(__doc__.strip())
    return 2


if __name__ == "__main__":
    sys.exit(main())
