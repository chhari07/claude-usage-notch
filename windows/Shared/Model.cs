using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ClaudeNotch
{
    using Map = Dictionary<string, object>;

    public class Meter { public string Value, Note, Level; public int Pct; }
    public class Tip { public string Title, Detail, Button, Copy; }
    public class Warning { public string Title, Button, Copy; public string[] Lines; }

    /// <summary>
    /// Turns saved numbers into what the notch says. Follows the same rules as
    /// ubuntu/extension/model.js; tests/cases.json checks both.
    /// </summary>
    public class View
    {
        public const double Window = 5 * 3600;
        const double Alive = 30 * 60, Fresh = 4;
        public const string Template = "File: \r\nChange: 1. \r\n        2. \r\nKeep: \r\nDone when: ";

        public string State = "idle", Left = "", Right = "", Level = "ok", Model = "";
        public string Title = "No limits to show yet", Pace = "They appear after your first reply on a paid Claude plan.";
        public string Reset = "", BarStart = "";
        public int Pct, BarNow = -1;
        public double ResetAt;
        public double[] Bars = new double[0];
        public Meter Week, Chat;
        public List<Tip> Tips = new List<Tip>();
        public Warning Warn;

        public static DateTime Local(double t) =>
            new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(Math.Floor(t)).ToLocalTime();
        public static string Clock(double t) => Local(t).ToString("HH:mm", CultureInfo.InvariantCulture);
        static double Round(double n) => Math.Floor(n + 0.5);
        static string N(double n) => n.ToString("0", CultureInfo.InvariantCulture);

        public static string Tokens(double n)
        {
            if (n >= 999500) return (Round(n / 1e5) / 10).ToString("0.0", CultureInfo.InvariantCulture) + "M";
            return n >= 1000 ? N(Round(n / 1000)) + "K" : N(Math.Floor(n));
        }

        public static string Duration(double seconds, bool longForm = false)
        {
            var m = Math.Max(1, (int)Math.Ceiling(seconds / 60));
            int h = m / 60, r = m % 60;
            if (longForm) return h > 0 ? (r > 0 ? $"{h} h {r} min" : $"{h} h") : $"{m} min";
            return h > 0 ? (r > 0 ? $"{h}h {r}m" : $"{h}h") : $"{m}m";
        }

        static string LevelOf(double p) => p >= 100 ? "stop" : p >= 70 ? "warn" : "ok";
        static int Percent(double p) => (int)Math.Max(0, Math.Min(100, Math.Floor(p)));

        static string PaceText(int p, double reset, double now, out double eta)
        {
            eta = 0;
            var elapsed = Window - (reset - now);
            if (p >= 100) return "Claude Code is paused until then.";
            if (elapsed < 900 || p <= 0) return "This window has just started.";
            var end = p * Window / elapsed;
            if (end < 100) return $"On pace for {N(Round(end))}% by then, so keep this speed.";
            eta = now + (100 - p) * elapsed / p;
            return $"At this speed you'll reach the limit around {Clock(eta)}.";
        }

        static List<Tip> MakeTips(Map h)
        {
            var list = new List<Tip>();
            if (h == null) return list;
            double Share(string a, string b) => h.Num(b) > 0 ? Round(h.Num(a) * 100 / h.Num(b)) : 0;
            void Add(string title, string detail, string button, string copy) =>
                list.Add(new Tip { Title = title, Detail = detail, Button = button, Copy = copy });
            double longShare = Share("long", "input"), quick = Share("quick", "prompts"), opus = Share("opus", "calls");
            if (longShare >= 20)
                Add("Compact long chats", $"{N(longShare)}% of your input came from chats past 200K.", "/compact", "/compact");
            if (h.Num("returns") >= 5)
                Add("Start new tasks clean", $"{N(h.Num("returns"))} returns after an hour away reloaded {Tokens(h.Num("reloaded"))} tokens.", "/clear", "/clear");
            if (quick >= 15)
                Add("Put follow-ups in one message", $"{N(quick)}% of your prompts came within 3 min of the last.", "Copy template", Template);
            if (opus >= 50)
                Add("Use Sonnet for small fixes", $"Opus handled {N(opus)}% of your calls.", "/model sonnet", "/model sonnet");
            return list;
        }

        public static View Make(Map status, Map stats, double now, bool working = false, double added = 0)
        {
            var v = new View { Model = status.Str("model"), Tips = MakeTips(stats.Sub("habits")) };
            if (status == null) return v;
            var five = status.Sub("five_hour");
            var reset = five.Num("resets_at");
            var alive = working || now - status.Num("updated_at") < Alive;
            var open = five != null && reset > now;
            var p = open ? Percent(five.Num("used_percentage")) : 0;

            double size = status.Num("chat_size") > 0 ? status.Num("chat_size") : 200000, chat = status.Num("chat_tokens");
            var chatPct = (int)Math.Min(100, Math.Floor(chat * 100 / size));
            bool isLong = chat >= 200000 || chatPct >= 70, mid = chat >= 100000;
            v.Chat = new Meter
            {
                Value = Tokens(chat), Pct = chatPct, Level = isLong ? "warn" : "ok",
                Note = isLong ? "Long. Every reply re-reads all of it."
                    : mid ? "Getting long. Compact at a good stopping point." : "Light. Nothing to do.",
            };
            var week = status.Sub("seven_day");
            var weekReset = week.Num("resets_at");
            if (week != null && weekReset > now)
            {
                var wp = Percent(week.Num("used_percentage"));
                v.Week = new Meter
                {
                    Value = wp + "%", Pct = wp, Level = LevelOf(wp),
                    Note = $"Resets {Local(weekReset).ToString("dddd", CultureInfo.InvariantCulture)} {Clock(weekReset)}",
                };
            }

            var start = open ? reset - Window : now - Window;
            v.Bars = new double[10];
            if (stats.Get("slots") is IEnumerable slots)
                foreach (var pair in slots.OfType<IEnumerable>().Select(s => s.Cast<object>().ToArray()).Where(s => s.Length == 2))
                {
                    var i = (int)Math.Floor((Json.ToNum(pair[0]) - start) / 1800);
                    if (i >= 0 && i < 10) v.Bars[i] += Json.ToNum(pair[1]);
                }
            v.BarStart = Clock(start);
            v.BarNow = open ? (int)Math.Min(9, Math.Floor((now - start) / 1800)) : 9;

            if (open)
            {
                v.Pct = p;
                v.Level = LevelOf(p);
                v.Reset = Clock(reset);
                v.ResetAt = reset;
                v.Title = "Resets in " + Duration(reset - now, true);
                v.Pace = PaceText(p, reset, now, out var eta);
                v.Left = p >= 100 ? "Limit" : p + "%";
                v.Right = Duration(reset - now);
                var heavy = mid || isLong;
                v.Warn = new Warning
                {
                    Title = eta > 0 ? $"You'll reach the limit around {Clock(eta)}" : $"You've used {p}% of this window",
                    Lines = heavy
                        ? new[] { $"It resets at {v.Reset}. This chat is {v.Chat.Value} tokens,", "so compacting makes every next reply lighter." }
                        : new[] { $"It resets at {v.Reset}. This chat is still light,", "so save any big task for after the reset." },
                    Button = heavy ? "Copy /compact" : "OK",
                    Copy = heavy ? "/compact" : "",
                };
            }
            else if (five != null)
            {
                v.Title = "A new window is ready";
                v.Pace = "It starts with your next message.";
                v.Left = "0%";
                v.Right = "5h";
            }
            else
            {
                v.Left = v.Chat.Value;
                v.Right = "chat";
                v.Pct = chatPct;
                v.Level = v.Chat.Level;
            }

            if (five != null && !open && now - reset < Fresh) { v.State = "fresh"; v.Left = "Reset"; }
            else if (open && p >= 100) v.State = "stop";
            else if (!alive) v.State = "idle";
            else if (v.Level != "ok") v.State = "warn";
            else if (working)
            {
                v.State = "work";
                if (added >= 500) v.Right = "+" + Tokens(added);
            }
            else v.State = "calm";
            return v;
        }
    }
}
