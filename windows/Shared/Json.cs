using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ClaudeNotch
{
    using Map = Dictionary<string, object>;

    /// <summary>Small JSON helpers, so the app needs no extra libraries.</summary>
    public static class Json
    {
        public static object Parse(string text) =>
            new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 1000 }.DeserializeObject(text);

        public static Map ReadFile(string path)
        {
            try
            {
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(f, Encoding.UTF8))
                    return Parse(r.ReadToEnd()) as Map;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)
            {
                return null;
            }
        }

        /// <summary>Write in one step, so a reader never sees half a file.</summary>
        public static void WriteFile(string path, object value, bool pretty = false)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            var sb = new StringBuilder();
            Write(sb, value, pretty ? 0 : -1);
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
            try
            {
                for (var attempt = 0; ; attempt++)
                {
                    try
                    {
                        if (File.Exists(path)) File.Replace(tmp, path, null);
                        else File.Move(tmp, path);
                        return;
                    }
                    catch (IOException) when (attempt < 5) { System.Threading.Thread.Sleep(20); }
                }
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }

        static void Write(StringBuilder sb, object v, int depth)
        {
            switch (v)
            {
                case null: sb.Append("null"); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case string s: Quote(sb, s); break;
                case IDictionary d:
                    var first = true;
                    sb.Append('{');
                    foreach (DictionaryEntry e in d)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        Line(sb, depth, 1);
                        Quote(sb, (string)e.Key);
                        sb.Append(depth < 0 ? ":" : ": ");
                        Write(sb, e.Value, depth < 0 ? -1 : depth + 1);
                    }
                    if (!first) Line(sb, depth, 0);
                    sb.Append('}');
                    break;
                case IEnumerable list:
                    var start = true;
                    sb.Append('[');
                    foreach (var item in list)
                    {
                        if (!start) sb.Append(',');
                        start = false;
                        Line(sb, depth, 1);
                        Write(sb, item, depth < 0 ? -1 : depth + 1);
                    }
                    if (!start) Line(sb, depth, 0);
                    sb.Append(']');
                    break;
                case double n: sb.Append(n.ToString("R", CultureInfo.InvariantCulture)); break;
                default: sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture)); break;
            }
        }

        static void Line(StringBuilder sb, int depth, int extra)
        {
            if (depth >= 0) sb.Append('\n').Append(' ', (depth + extra) * 2);
        }

        static void Quote(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (var c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\t') sb.Append("\\t");
                else if (c == '\r') sb.Append("\\r");
                else if (c < ' ' || char.IsSurrogate(c)) sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            sb.Append('"');
        }

        // forgiving getters: a missing or odd value becomes the default
        public static object Get(this Map m, string key) => m != null && m.TryGetValue(key, out var v) ? v : null;
        public static Map Sub(this Map m, string key) => m.Get(key) as Map;
        public static string Str(this Map m, string key) => m.Get(key) as string ?? "";
        public static double Num(this Map m, string key) => ToNum(m.Get(key));
        public static bool Flag(this Map m, string key) => m.Get(key) is bool b && b;

        public static double ToNum(object v) =>
            v is int || v is long || v is decimal || v is double ? Convert.ToDouble(v, CultureInfo.InvariantCulture) : 0;
    }
}
