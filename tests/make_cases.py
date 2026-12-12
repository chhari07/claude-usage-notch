"""Writes cases.json and logs/. Times are UTC; 1800000000 is Friday 15 Jan 2027, 08:00."""
import json
import os
from datetime import datetime, timezone

HERE = os.path.dirname(os.path.abspath(__file__))
NOW = 1_800_000_000


def status(p=68, left=3000, chat=212_000, size=1_000_000, age=5, week=41, **extra):
    s = {"updated_at": NOW - age, "model": "Opus 5.5", "chat_tokens": chat, "chat_size": size,
         "five_hour": {"used_percentage": p, "resets_at": NOW + left},
         "seven_day": {"used_percentage": week, "resets_at": NOW + 3 * 86400 + 3600}}
    s.update(extra)
    return s


HABITS = {"input": 1000, "long": 620, "returns": 24, "reloaded": 2_900_000,
          "prompts": 200, "quick": 60, "calls": 100, "opus": 90}
START = NOW + 3000 - 18000
cases = [
    ("no data", None, None, None, {"state": "idle", "chat": None, "week": None, "bars": [], "warn": None}),
    ("calm", status(chat=20_000), None, None, {
        "state": "calm", "left": "68%", "right": "50m", "pct": 68, "level": "ok", "title": "Resets in 50 min",
        "pace": "On pace for 82% by then, so keep this speed.", "reset": "08:50", "barStart": "03:50", "barNow": 8,
        "week": {"value": "41%", "pct": 41, "level": "ok", "note": "Resets Monday 09:00"},
        "chat": {"value": "20K", "pct": 2, "level": "ok", "note": "Light. Nothing to do."}}),
    ("long chat", status(), None, None, {
        "state": "calm", "chat": {"value": "212K", "pct": 21, "level": "warn", "note": "Long. Every reply re-reads all of it."}}),
    ("getting long", status(chat=120_000), None, None, {
        "chat": {"value": "120K", "pct": 12, "level": "ok", "note": "Getting long. Compact at a good stopping point."}}),
    ("replying", status(), None, {"active": True, "added": 14_000}, {"state": "work", "right": "+14K"}),
    ("replying, nothing new yet", status(), None, {"active": True, "added": 0}, {"state": "work", "right": "50m"}),
    ("replying wakes an old session", status(age=9000), None, {"active": True, "added": 0}, {"state": "work"}),
    ("old session", status(age=1801), None, None, {"state": "idle"}),
    ("warning, over pace", status(82.9, 6000, 310_000), None, None, {
        "state": "warn", "left": "82%", "right": "1h 40m", "title": "Resets in 1 h 40 min",
        "pace": "At this speed you'll reach the limit around 08:43.",
        "warn": {"title": "You'll reach the limit around 08:43",
                 "lines": ["It resets at 09:40. This chat is 310K tokens,", "so compacting makes every next reply lighter."],
                 "button": "Copy /compact", "copy": "/compact"}}),
    ("warning, light chat, on pace", status(85, 600, 9_000), None, None, {
        "state": "warn", "warn": {"title": "You've used 85% of this window",
                                  "lines": ["It resets at 08:10. This chat is still light,", "so save any big task for after the reset."],
                                  "button": "OK", "copy": ""}}),
    ("limit", status(100, 3360, age=9000), None, None, {
        "state": "stop", "left": "Limit", "right": "56m", "level": "stop", "pace": "Claude Code is paused until then."}),
    ("just started", status(3, 17700), None, None, {"state": "calm", "pace": "This window has just started.", "barNow": 0}),
    ("just reset", status(100, -2), None, None, {"state": "fresh", "left": "Reset", "right": "5h", "pct": 0}),
    ("after reset", status(100, -60), None, None, {"state": "calm", "left": "0%", "right": "5h", "title": "A new window is ready"}),
    ("no limits (API key)", status(five_hour=None, seven_day=None), None, None, {
        "state": "warn", "left": "212K", "right": "chat", "pct": 21, "week": None, "title": "No limits to show yet"}),
    ("bars and tips", status(), {"slots": [[START - 10, 99], [START, 5], [START + 1799, 5], [START + 1800, 7], [NOW, 3]], "habits": HABITS}, None, {
        "bars": [10, 7, 0, 0, 0, 0, 0, 0, 3, 0],
        "tips": [["Compact long chats", "62% of your input came from chats past 200K.", "/compact"],
                 ["Start new tasks clean", "24 returns after an hour away reloaded 2.9M tokens.", "/clear"],
                 ["Put follow-ups in one message", "30% of your prompts came within 3 min of the last.", "Copy template"],
                 ["Use Sonnet for small fixes", "Opus handled 90% of your calls.", "/model sonnet"]]}),
    ("good habits", status(), {"slots": [], "habits": dict(HABITS, long=10, returns=1, quick=3, opus=5)}, None, {"tips": []}),
]
with open(os.path.join(HERE, "cases.json"), "w") as f:
    json.dump([dict(name=n, now=NOW, status=s, stats=st, work=w or {"active": False, "added": 0}, expect=e)
               for n, s, st, w, e in cases], f, indent=1)


def at(t):
    return datetime.fromtimestamp(t, timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.000Z")


def reply(t, id_, read, fresh=0, out=100, model="claude-opus-5-5", **kw):
    return dict(type="assistant", timestamp=at(t), uuid=id_ + str(t), message={
        "id": id_, "model": model, "content": [],
        "usage": {"input_tokens": 10, "cache_creation_input_tokens": fresh, "cache_read_input_tokens": read, "output_tokens": out}}, **kw)


def prompt(t, text="hello", **kw):
    return dict(type="user", timestamp=at(t), message={"role": "user", "content": text}, **kw)


T = NOW - 4 * 3600
rows = [
    {"type": "mode", "mode": "x"},
    prompt(T), reply(T + 5, "a", 1000, 500), reply(T + 6, "a", 1000, 500),          # one reply, logged twice
    prompt(T + 60, origin={"kind": "human"}),                                       # follow-up
    prompt(T + 70, [{"type": "tool_result", "content": "x"}]),                      # not typed
    prompt(T + 71, "<command-name>/clear</command-name>"),                          # not typed
    prompt(T + 72, "injected", isMeta=True),                                        # not typed
    prompt(T + 73, "done", origin={"kind": "task-notification"}),                   # not typed
    reply(T + 80, "b", 250_000, 0, model="claude-sonnet-5-5"),                      # long chat
    reply(T + 90, "s", 5000, 30_000, isSidechain=True),                             # subagent
    prompt(T + 8000), reply(T + 8010, "c", 0, 40_000),                              # back after an hour
    {"type": "assistant", "timestamp": at(T + 8020), "message": {"id": "d", "model": "<synthetic>", "usage": {"input_tokens": 9}}},
]
with open(os.path.join(HERE, "logs", "demo", "session.jsonl"), "w", newline="\n") as f:
    for r in rows:
        f.write(json.dumps(r, separators=(",", ":")) + "\n")
    f.write('{"type":"assistant","half written')
