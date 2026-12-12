using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ClaudeNotch
{
    using Map = Dictionary<string, object>;

    /// <summary>Runs tests/cases.json and the sample log. Argument: the tests folder. Needs a UTC clock.</summary>
    static class Tests
    {
        static int failed;

        static void Check(string name, object got, object want)
        {
            string Text(object o) { var p = Path.GetTempFileName(); Json.WriteFile(p, o); var t = File.ReadAllText(p); File.Delete(p); return t; }
            if (Text(got) == Text(want)) return;
            failed++;
            Console.WriteLine($"FAIL {name}\n  got  {Text(got)}\n  want {Text(want)}");
        }

        static object Flat(View v, string key)
        {
            object M(Meter m) => m == null ? null : new Map { ["value"] = m.Value, ["pct"] = m.Pct, ["level"] = m.Level, ["note"] = m.Note };
            switch (key)
            {
                case "state": return v.State;
                case "left": return v.Left;
                case "right": return v.Right;
                case "level": return v.Level;
                case "pct": return v.Pct;
                case "title": return v.Title;
                case "pace": return v.Pace;
                case "reset": return v.Reset;
                case "barStart": return v.BarStart;
                case "barNow": return v.BarNow;
                case "bars": return v.Bars;
                case "week": return M(v.Week);
                case "chat": return M(v.Chat);
                case "tips": return v.Tips.Select(t => new object[] { t.Title, t.Detail, t.Button }).ToArray();
                case "warn": return v.Warn == null ? null : new Map { ["title"] = v.Warn.Title, ["lines"] = v.Warn.Lines, ["button"] = v.Warn.Button, ["copy"] = v.Warn.Copy };
            }
            throw new ArgumentException(key);
        }

        static int Main(string[] args)
        {
            var cases = ((object[])Json.Parse(File.ReadAllText(Path.Combine(args[0], "cases.json")))).Cast<Map>().ToList();
            foreach (var c in cases)
            {
                var work = c.Sub("work");
                var v = View.Make(c.Sub("status"), c.Sub("stats"), c.Num("now"), work.Flag("active"), work.Num("added"));
                foreach (var want in c.Sub("expect")) Check(c.Str("name") + ": " + want.Key, Flat(v, want.Key), want.Value);
            }
            Console.WriteLine($"{cases.Count} model cases");

            const double now = 1800000000;
            var expect = new Map
            {
                ["input"] = 326540, ["long"] = 250010, ["returns"] = 1, ["reloaded"] = 40000,
                ["prompts"] = 3, ["quick"] = 1, ["calls"] = 4, ["opus"] = 3,
            };
            var dir = Path.Combine(Path.GetTempPath(), "cun-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var log = Path.Combine(dir, "s.jsonl");
            var bytes = File.ReadAllBytes(Path.Combine(args[0], "logs", "demo", "session.jsonl"));
            void Put(int n)
            {
                File.WriteAllBytes(log, bytes.Take(n).ToArray());
                File.SetLastWriteTimeUtc(log, new DateTime(2027, 1, 15, 8, 0, 0, DateTimeKind.Utc));
            }
            Put(bytes.Length);
            Check("sample log", Collector.Summarise(Collector.Collect(dir, null, now), now).Sub("habits"), expect);
            Put(bytes.Length / 2);
            var half = Path.Combine(dir, "half.json");
            Json.WriteFile(half, Collector.Collect(dir, null, now));
            Put(bytes.Length);
            Check("sample log in two parts", Collector.Summarise(Collector.Collect(dir, Json.ReadFile(half), now), now).Sub("habits"), expect);
            Directory.Delete(dir, true);

            var odd = "{\"a\":[1,2.5,true,null,{}],\"b\":\"\\\"q\\\\ \\u00e9 \\n\"}";
            Check("JSON round trip", Json.Parse(odd), new Map { ["a"] = new object[] { 1, 2.5m, true, null, new Map() }, ["b"] = "\"q\\ é \n" });
            Console.WriteLine(failed == 0 ? "All passed" : failed + " failed");
            return failed == 0 ? 0 : 1;
        }
    }
}
