# Claude Usage Notch

A small notch at the top of your screen that shows how much of your Claude Code limit you've used, when it resets, and which habits use the most tokens. For Ubuntu and Windows.

![Usage panel on Ubuntu](docs/media/ubuntu-usage.png)

*Screenshots use sample numbers.*

Unofficial. Not made or endorsed by Anthropic.

## What it does

- **At a glance:** percent of your 5-hour window used, and the time left until it resets. Dots move while Claude is replying.
- **Hover to open:** your pace, use per half hour, the weekly limit and the size of the current chat.
- **Save tokens:** your biggest drains over the last 30 days, each with a button that copies the command that helps.
- **At 80%:** opens once per window and tells you when you'll run out.
- **At 100%:** counts down, keeps a draft of your next prompt and can notify you when you're back.

| Save tokens (Ubuntu) | Limit reached (Windows) |
|---|---|
| ![Save tokens tab](docs/media/ubuntu-save.png) | ![Limit panel](docs/media/windows-limit.png) |

## Install on Ubuntu

Needs Ubuntu 24.04 (GNOME 46). Other GNOME versions aren't supported yet. No sudo.

```bash
git clone https://github.com/chhari07/claude-usage-notch.git
cd claude-usage-notch
./ubuntu/install.sh
```

Log out and back in, then start `claude` in a terminal. The GNOME clock moves to the right to make room.

To remove it: `./ubuntu/uninstall.sh`

## Install on Windows

![Usage panel on Windows](docs/media/windows-usage.png)

Needs Windows 10 or 11. No administrator rights.

1. Download `ClaudeUsageNotch-windows.zip` from [Releases](https://github.com/chhari07/claude-usage-notch/releases/latest) and extract it.
2. In the extracted folder, right-click an empty area, choose **Open in Terminal**, and run:

   ```powershell
   powershell -ExecutionPolicy Bypass -File install.ps1
   ```

3. Start `claude` in a terminal.

The app isn't code-signed, so Windows may warn you about it. It starts with Windows; you can turn that off from the ring icon in the taskbar (look under **^**). When an app is maximised the notch shrinks to a thin strip, and in full screen it hides.

To remove it, run `uninstall.ps1` from `%LOCALAPPDATA%\ClaudeUsageNotch\app` the same way.

## Good to know

- **Limits need a paid Claude plan.** They appear after the first reply in a session. With an API key you see the size of your chat instead.
- **Claude Code has to run in a terminal.** The numbers come from its [status line](https://code.claude.com/docs/en/statusline).
- **The installer changes one setting:** `statusLine` in `~/.claude/settings.json`. A copy of the old file is kept next to it. If you already had a status line it keeps working, and uninstalling puts it back.
- **"On pace for" is an estimate.** It assumes you carry on at your average speed for this window.

## Privacy

Everything stays on your computer. The app makes no network requests and needs no login or API key.

It reads Claude Code's logs in `~/.claude/projects` to count tokens, and saves only counts, times, file paths, the model name and any draft you type. Your chats are never copied. The files are in `~/.local/share/claude-usage-notch` on Ubuntu and `%LOCALAPPDATA%\ClaudeUsageNotch` on Windows.

## Build and test

```bash
python3 tests/test_collector.py          # Ubuntu collector
TZ=UTC node tests/test_model.mjs         # what the notch says
```

On Windows, with the .NET SDK: `dotnet run --project windows/Tests -- tests`, then `windows/package.ps1` builds the zip.

Both apps follow the same rules and are checked against the same [`tests/cases.json`](tests/cases.json), which `tests/make_cases.py` generates. Every push also installs the Windows app on a clean machine, uses it with a real mouse, and uninstalls it.

## License

[MIT](LICENSE)
