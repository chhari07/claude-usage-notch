using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace ClaudeNotch
{
    using Map = Dictionary<string, object>;

    /// <summary>Reads what Claude Code reports and logs. Saves only counts and times, never chat text.</summary>
    public static class Collector
    {
        const double LongChat = 200000, Away = 3600, ReloadMin = 20000, Quick = 180;
        const int Days = 30, Slot = 300, Recent = 6 * 3600, CacheVersion = 1;
        static readonly string[] DayKeys = { "input", "long", "returns", "reloaded", "prompts", "quick", "calls", "opus" };

        public static string DataDir => Path.Combine(
            Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ClaudeUsageNotch");
        public static string InData(string name) => Path.Combine(DataDir, name);
        public static string ClaudeDir
        {
            get
            {
                var dir = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
                return string.IsNullOrEmpty(dir)
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude") : dir;
            }
        }
        public static double Now => (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;

        // ---------------------------------------------------------- status line
        public static Map MergeStatus(Map raw, Map old, double now)
        {
            object Limit(string name)
            {
                var w = raw.Sub("rate_limits").Sub(name);
                if (w.Get("used_percentage") != null && w.Num("resets_at") > 0)
                    return new Map { ["used_percentage"] = w.Get("used_percentage"), ["resets_at"] = w.Get("resets_at") };
                // a new session has no limits until its first reply: keep the last known ones
                return old.Get(name);
            }
            var ctx = raw.Sub("context_window");
            return new Map
            {
                ["updated_at"] = Math.Floor(now),
                ["session_id"] = raw.Str("session_id"),
                ["transcript_path"] = raw.Str("transcript_path"),
                ["model"] = raw.Sub("model").Str("display_name"),
                ["five_hour"] = Limit("five_hour"),
                ["seven_day"] = Limit("seven_day"),
                ["chat_tokens"] = ctx.Num("total_input_tokens"),
                ["chat_size"] = ctx.Num("context_window_size"),
            };
        }

        public static string StatusLine(Map s, double now)
        {
            var parts = new List<string>();
            var five = s.Sub("five_hour");
            if (five.Num("resets_at") > now)
                parts.Add($"5h {Math.Floor(five.Num("used_percentage"))}%, resets {View.Clock(five.Num("resets_at"))}");
            if (s.Num("chat_tokens") > 0) parts.Add("chat " + View.Tokens(s.Num("chat_tokens")));
            return string.Join(" | ", parts);
        }

        public static int RunStatus(Stream input, TextWriter output)
        {
            string text;
            using (var r = new StreamReader(input, new UTF8Encoding(false))) text = r.ReadToEnd();
            Map status = null;
            try
            {
                if (Json.Parse(text) is Map raw)
                {
                    status = MergeStatus(raw, Json.ReadFile(InData("status.json")), Now);
                    Json.WriteFile(InData("status.json"), status);
                }
            }
            catch (Exception) { /* never break the user's status line */ }
            var previous = Json.ReadFile(InData("config.json")).Sub("previous_status_line").Str("command");
            if (previous != "") return RunPrevious(previous, text, output);
            if (status != null) output.WriteLine(StatusLine(status, Now));
            return 0;
        }

        /// <summary>Claude Code uses Git Bash when it is installed and PowerShell otherwise, so do the same.</summary>
        static int RunPrevious(string command, string text, TextWriter output)
        {
            var bash = new[]
            {
                Environment.GetEnvironmentVariable("CLAUDE_CODE_GIT_BASH_PATH"),
                @"C:\Program Files\Git\bin\bash.exe",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Git\bin\bash.exe"),
            }.FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(p));
            var info = bash != null
                ? new ProcessStartInfo(bash, "-c " + QuoteArg(command))
                : new ProcessStartInfo("powershell.exe", "-NoProfile -Command " + QuoteArg(command));
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardInput = info.RedirectStandardOutput = true;
            info.StandardOutputEncoding = new UTF8Encoding(false);
            using (var p = Process.Start(info))
            {
                var read = p.StandardOutput.ReadToEndAsync();
                var bytes = new UTF8Encoding(false).GetBytes(text);
                try
                {
                    p.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                    p.StandardInput.Close();
                }
                catch (IOException) { /* it didn't read its input */ }
                output.Write(read.Result);
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        /// <summary>Quote one argument the way Windows programs split them again.</summary>
        static string QuoteArg(string s)
        {
            var sb = new StringBuilder("\"");
            var slashes = 0;
            foreach (var c in s)
            {
                if (c == '\\') { slashes++; continue; }
                sb.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
                slashes = 0;
            }
            return sb.Append('\\', slashes * 2).Append('"').ToString();
        }

        // ---------------------------------------------------------------- stats
        static double? Time(Map d) =>
            DateTimeOffset.TryParse(d.Str("timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t)
                ? t.ToUnixTimeMilliseconds() / 1000.0 : (double?)null;

        static bool IsPrompt(Map d)
        {
            if (d.Flag("isMeta") || d.Flag("isSidechain")) return false;
            var origin = d.Sub("origin");
            if (origin != null && origin.Str("kind") != "human") return false;
            var content = d.Sub("message").Get("content");
            if (content is object[] blocks)
            {
                var maps = blocks.OfType<Map>().ToList();
                if (maps.Any(b => b.Str("type") == "tool_result")) return false;
                content = maps.FirstOrDefault(b => b.Str("type") == "text").Str("text");
            }
            return content is string s && s.Trim() != "" && !s.StartsWith("<", StringComparison.Ordinal);
        }

        static Map NewState() => new Map
        {
            ["offset"] = 0.0, ["last_call"] = 0.0, ["last_prompt"] = 0.0,
            ["ids"] = new object[0], ["days"] = new Map(), ["slots"] = new Map(),
        };
        static Map NewDay() => DayKeys.ToDictionary(k => k, k => (object)0.0);
        static void Add(Map m, string key, double n) => m[key] = m.Num(key) + n;

        static void AddRecord(Map st, Map d)
        {
            if (!(Time(d) is double t)) return;
            var days = st.Sub("days");
            var dayKey = Math.Floor(t / 86400).ToString("0", CultureInfo.InvariantCulture);
            if (days.Sub(dayKey) == null) days[dayKey] = NewDay();
            var day = days.Sub(dayKey);
            if (d.Str("type") == "user")
            {
                if (!IsPrompt(d)) return;
                Add(day, "prompts", 1);
                var last = st.Num("last_prompt");
                if (last > 0 && t >= last && t - last <= Quick) Add(day, "quick", 1);
                st["last_prompt"] = t;
                return;
            }
            var msg = d.Sub("message");
            var use = msg.Sub("usage");
            if (use == null || msg.Str("model") == "<synthetic>") return;
            var id = msg.Str("id") != "" ? msg.Str("id") : d.Str("uuid");
            var ids = ((IEnumerable)st["ids"]).Cast<object>().ToList();
            if (ids.Contains(id)) return;   // one reply is logged once per content block
            ids.Add(id);
            st["ids"] = ids.Skip(Math.Max(0, ids.Count - 20)).ToArray();
            var fresh = use.Num("cache_creation_input_tokens");
            var read = use.Num("input_tokens") + fresh + use.Num("cache_read_input_tokens");
            Add(day, "calls", 1);
            if (msg.Str("model").Contains("opus")) Add(day, "opus", 1);
            Add(day, "input", read);
            if (read > LongChat) Add(day, "long", read);
            if (!d.Flag("isSidechain"))
            {
                var last = st.Num("last_call");
                if (last > 0 && t - last > Away && fresh >= ReloadMin)
                {
                    Add(day, "returns", 1);
                    Add(day, "reloaded", fresh);
                }
                st["last_call"] = t;
            }
            Add(st.Sub("slots"), (Math.Floor(t / Slot) * Slot).ToString("0", CultureInfo.InvariantCulture), read + use.Num("output_tokens"));
        }

        /// <summary>Read only what was added since last time, up to the last finished line.</summary>
        static void ScanFile(string path, Map st)
        {
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16))
            {
                var offset = (long)st.Num("offset");
                f.Seek(offset, SeekOrigin.Begin);
                var chunk = new byte[1 << 20];
                var line = new MemoryStream();
                int n;
                while ((n = f.Read(chunk, 0, chunk.Length)) > 0)
                {
                    var from = 0;
                    int end;
                    while ((end = Array.IndexOf(chunk, (byte)'\n', from, n - from)) >= 0)
                    {
                        line.Write(chunk, from, end - from);
                        offset += line.Length + 1;
                        ScanLine(Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length), st);
                        line.SetLength(0);
                        from = end + 1;
                    }
                    line.Write(chunk, from, n - from);
                }
                st["offset"] = (double)offset;
            }
        }

        static void ScanLine(string line, Map st)
        {
            if (line.IndexOf("\"type\":\"assistant\"", StringComparison.Ordinal) < 0
                && line.IndexOf("\"type\":\"user\"", StringComparison.Ordinal) < 0) return;
            try
            {
                if (Json.Parse(line) is Map d && (d.Str("type") == "assistant" || d.Str("type") == "user")) AddRecord(st, d);
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException) { /* damaged line */ }
        }

        public static Map Collect(string projects, Map cache, double now)
        {
            var files = new Map();
            var oldest = now - Days * 86400;
            if (!Directory.Exists(projects)) return files;
            foreach (var path in Directory.EnumerateFiles(projects, "*.jsonl", SearchOption.AllDirectories))
            {
                Map st;
                try
                {
                    var info = new FileInfo(path);
                    if (new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeSeconds() < oldest) continue;
                    st = cache.Sub(path);
                    if (st == null || info.Length < st.Num("offset")) st = NewState();
                    if (info.Length > st.Num("offset")) ScanFile(path, st);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { continue; }
                st["slots"] = st.Sub("slots").Where(s => Key(s) > now - Recent).ToDictionary(s => s.Key, s => s.Value);
                st["days"] = st.Sub("days").Where(s => (Key(s) + 1) * 86400 > oldest).ToDictionary(s => s.Key, s => s.Value);
                files[path] = st;
            }
            return files;
        }
        static double Key(KeyValuePair<string, object> p) => double.Parse(p.Key, CultureInfo.InvariantCulture);

        public static Map Summarise(Map files, double now)
        {
            var total = NewDay();
            var slots = new SortedDictionary<double, double>();
            foreach (var st in files.Values.Cast<Map>())
            {
                foreach (var day in st.Sub("days").Values.Cast<Map>())
                    foreach (var k in DayKeys) Add(total, k, day.Num(k));
                foreach (var s in st.Sub("slots"))
                {
                    slots.TryGetValue(Key(s), out var n);
                    slots[Key(s)] = n + Json.ToNum(s.Value);
                }
            }
            return new Map
            {
                ["generated_at"] = Math.Floor(now),
                ["slots"] = slots.Select(s => new object[] { s.Key, s.Value }).ToArray(),
                ["habits"] = total,
            };
        }

        public static void RunStats()
        {
            var cache = Json.ReadFile(InData("cache.json"));
            cache = cache.Num("version") == CacheVersion ? cache.Sub("files") : null;
            var dir = Json.ReadFile(InData("config.json")).Str("claude_dir");
            var files = Collect(Path.Combine(dir != "" ? dir : ClaudeDir, "projects"), cache, Now);
            Json.WriteFile(InData("cache.json"), new Map { ["version"] = CacheVersion, ["files"] = files });
            Json.WriteFile(InData("stats.json"), Summarise(files, Now));
        }

        // --------------------------------------------------- connect/disconnect
        static bool IsOurs(Map line) => line.Str("command").Contains("claude-notch-status");

        public static bool IsConnected =>
            IsOurs(Json.ReadFile(Path.Combine(ClaudeDir, "settings.json")).Sub("statusLine"));

        /// <summary>Add or remove our status line in Claude Code's settings. Throws if they can't be read.</summary>
        public static string Connect(bool on, string statusExe)
        {
            var path = Path.Combine(ClaudeDir, "settings.json");
            var settings = new Map();
            if (File.Exists(path))
            {
                var text = File.ReadAllText(path);
                if (text.Trim() != "")
                    settings = Json.Parse(text) as Map ?? throw new InvalidOperationException("settings.json isn't a JSON object");
            }
            var config = Json.ReadFile(InData("config.json")) ?? new Map();
            var line = settings.Sub("statusLine");
            if (on)
            {
                config["claude_dir"] = ClaudeDir;
                if (!IsOurs(line)) config["previous_status_line"] = line;
                var mine = line == null ? new Map() : new Map(line);
                mine["type"] = "command";
                mine["command"] = StatusCommand(statusExe);
                Json.WriteFile(InData("config.json"), config, true);
                settings["statusLine"] = mine;
            }
            else
            {
                if (!IsOurs(line)) return "Claude Code wasn't connected. Nothing was changed.";
                if (config.Sub("previous_status_line") is Map previous) settings["statusLine"] = previous;
                else settings.Remove("statusLine");
                config.Remove("previous_status_line");
                Json.WriteFile(InData("config.json"), config, true);
            }
            if (File.Exists(path)) File.Copy(path, path + ".before-claude-notch", true);
            Json.WriteFile(path, settings, true);
            return on ? "Connected to Claude Code." : "Disconnected. Your previous status line is back.";
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int GetShortPathName(string path, StringBuilder result, int size);

        /// <summary>
        /// Has to run in Git Bash and in PowerShell. Quoting differs between them, so avoid spaces:
        /// first write the home folder as ~, then try the Windows short name of the folder.
        /// </summary>
        static string StatusCommand(string exe)
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (exe.Contains(" ") && exe.StartsWith(home + "\\", StringComparison.OrdinalIgnoreCase)
                && !exe.Substring(home.Length).Contains(" "))
                exe = "~" + exe.Substring(home.Length);
            if (exe.Contains(" "))
            {
                var folder = new StringBuilder(1024);
                if (GetShortPathName(Path.GetDirectoryName(exe), folder, folder.Capacity) > 0)
                    exe = Path.Combine(folder.ToString(), Path.GetFileName(exe));
            }
            exe = exe.Replace('\\', '/');
            // short names can be switched off: quote it for Git Bash, the usual setup
            return exe.Contains(" ") ? $"\"{exe}\" status" : exe + " status";
        }
    }
}
