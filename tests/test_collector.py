import json
import os
import pathlib
import shutil
import subprocess
import sys
import tempfile
import unittest

HERE = pathlib.Path(__file__).resolve().parent
SCRIPT = HERE.parent / "ubuntu" / "claude_notch.py"
sys.path.insert(0, str(SCRIPT.parent))
import claude_notch as cn  # noqa: E402

NOW = 1_800_000_000
EXPECT = {"input": 1510 + 250_010 + 35_010 + 40_010, "long": 250_010, "returns": 1, "reloaded": 40_000,
          "prompts": 3, "quick": 1, "calls": 4, "opus": 3}


class Stats(unittest.TestCase):
    def test_counts(self):
        with tempfile.TemporaryDirectory() as tmp:
            log = shutil.copy(HERE / "logs/demo/session.jsonl", tmp)
            os.utime(log, (NOW, NOW))   # the sample's clock is fixed, so its file time must be too
            got = cn.summarise(cn.collect(tmp, {}, NOW), NOW)
        self.assertEqual(got["habits"], EXPECT)
        self.assertEqual(sum(n for _, n in got["slots"]), EXPECT["input"] + 400)

    def test_reads_only_new_lines(self):
        with tempfile.TemporaryDirectory() as tmp:
            log = pathlib.Path(tmp, "p", "s.jsonl")
            log.parent.mkdir()
            lines = (HERE / "logs/demo/session.jsonl").read_bytes().splitlines(keepends=True)
            log.write_bytes(b"".join(lines[:5]) + lines[5][:20])
            os.utime(log, (NOW, NOW))
            files = cn.collect(tmp, {}, NOW)
            files = json.loads(json.dumps(files))
            log.write_bytes(b"".join(lines))
            os.utime(log, (NOW, NOW))
            self.assertEqual(cn.summarise(cn.collect(tmp, files, NOW), NOW)["habits"], EXPECT)


class Connect(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp)
        self.claude = pathlib.Path(self.tmp, "my claude")
        self.claude.mkdir()
        self.settings = self.claude / "settings.json"
        self.env = dict(os.environ, XDG_DATA_HOME=self.tmp + "/data", CLAUDE_CONFIG_DIR=str(self.claude), TZ="UTC")
        self.data = pathlib.Path(self.tmp, "data/claude-usage-notch")
        self.data.mkdir(parents=True)
        shutil.copy(SCRIPT, self.data)

    def run_(self, cmd, text=""):
        return subprocess.run([sys.executable, str(SCRIPT), cmd], input=text, capture_output=True, text=True, env=self.env)

    def status(self, **kw):
        command = json.loads(self.settings.read_text())["statusLine"]["command"]
        return subprocess.run(command, shell=True, input=json.dumps(kw), capture_output=True, text=True, env=self.env)

    def test_round_trip_keeps_other_settings(self):
        before = {"theme": "dark", "statusLine": {"type": "command", "command": "cat | wc -c", "padding": 2}}
        self.settings.write_text(json.dumps(before))
        self.run_("connect")
        self.run_("connect")    # twice must not lose the first status line
        self.assertEqual(json.loads(self.settings.read_text())["statusLine"]["padding"], 2)
        self.assertEqual(self.status(a=1).stdout.strip(), "8")  # the old line still prints
        self.run_("disconnect")
        self.assertEqual(json.loads(self.settings.read_text()), before)

    def test_no_settings_file(self):
        self.run_("connect")
        limits = {"five_hour": {"used_percentage": 23.5, "resets_at": 4_000_000_000}}
        out = self.status(context_window={"total_input_tokens": 15_500}, rate_limits=limits).stdout
        self.assertEqual(out.strip(), "5h 23%, resets 07:06 | chat 16K")
        self.status(context_window=None)    # a new session without limits keeps the last ones
        self.assertEqual(json.loads((self.data / "status.json").read_text())["five_hour"], limits["five_hour"])
        self.run_("disconnect")
        self.assertEqual(json.loads(self.settings.read_text()), {})

    def test_broken_settings_are_left_alone(self):
        self.settings.write_text("{oops")
        self.assertEqual(self.run_("connect").returncode, 1)
        self.assertEqual(self.settings.read_text(), "{oops")

    def test_bad_input_never_fails(self):
        for text in ("", "nope", "[]", '{"model":3}'):
            self.assertEqual(self.run_("status", text).returncode, 0, text)


if __name__ == "__main__":
    unittest.main()
