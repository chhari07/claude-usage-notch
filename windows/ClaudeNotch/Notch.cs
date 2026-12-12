using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ClaudeNotch
{
    using Map = Dictionary<string, object>;

    /// <summary>The always-on-top notch. What it says is decided in Model.cs.</summary>
    public class Notch : Window
    {
        const double Wide = 900, Tall = 440, Working = 8, StatsEvery = 600;
        const int CompactDepth = 37, TuckedDepth = 7;

        readonly Grid root = new Grid();
        readonly Glass glass = new Glass();
        readonly Canvas stage = new Canvas();
        readonly Dictionary<string, DispatcherTimer> timers = new Dictionary<string, DispatcherTimer>();
        readonly Map saved;
        Map status, stats;
        string panel, tab = "usage", lastKey = "";
        bool working, tucked, covered, statsRunning;
        double workBase, added, statsAsked;
        TextBox draft;
        DispatcherTimer resize = new DispatcherTimer();

        public View Now { get; private set; }
        public event Action<View> Updated;
        public event Action<string, string> Notify;

        public Notch()
        {
            Title = "Claude Usage Notch";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = null;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            Width = Wide;
            Height = Tall;
            Place();
            SystemParameters.StaticPropertyChanged += (_, e) => { if (e.PropertyName == "PrimaryScreenWidth") Place(); };

            glass.HorizontalAlignment = HorizontalAlignment.Center;
            stage.HorizontalAlignment = HorizontalAlignment.Center;
            glass.Changed += () => stage.Clip = glass.Outline();
            root.Children.Add(glass);
            root.Children.Add(stage);
            root.MouseEnter += (_, e) => HoverChanged();
            root.MouseLeave += (_, e) => HoverChanged();
            root.MouseLeftButtonDown += (_, e) => Open();
            Content = root;
            root.Visibility = Visibility.Hidden;    // until the first tick
            saved = Json.ReadFile(Collector.InData("notch.json")) ?? new Map();

            SourceInitialized += (_, e) => Focusable_(false);
            Deactivated += (_, e) => ReleaseKeys();
            Now = View.Make(null, null, 0);
        }

        public void Start()
        {
            Tick();
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            t.Tick += (_, e) => Tick();
            t.Start();
        }

        void Place()
        {
            Left = (SystemParameters.PrimaryScreenWidth - Wide) / 2;
            Top = 0;
        }

        // --------------------------------------------------------------- Win32
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")] static extern int GetStyle(IntPtr h, int i);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")] static extern int SetStyle(IntPtr h, int i, int v);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int t, uint flags);
        struct RECT { public int L, T, R, B; }

        IntPtr Handle => new WindowInteropHelper(this).Handle;

        /// <summary>The notch never takes the keyboard, except while the draft box is in use.</summary>
        void Focusable_(bool on)
        {
            const int exStyle = -20, toolWindow = 0x80, noActivate = 0x8000000;
            var style = GetStyle(Handle, exStyle) | toolWindow;
            SetStyle(Handle, exStyle, on ? style & ~noActivate : style | noActivate);
        }

        void LookAtForeground()
        {
            tucked = covered = false;
            var h = GetForegroundWindow();
            if (h == IntPtr.Zero || h == Handle || !GetWindowRect(h, out var r)) return;
            var name = new StringBuilder(64);
            GetClassName(h, name, 64);
            if (new[] { "Progman", "WorkerW", "Shell_TrayWnd", "XamlExplorerHostIslandWindow" }.Contains(name.ToString())) return;
            var s = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            if (IsZoomed(h)) tucked = r.L < s.Right && r.R > s.Left && r.T < s.Top + 10 && r.B > s.Top;
            else covered = r.L <= s.Left && r.T <= s.Top && r.R >= s.Right && r.B >= s.Bottom;
        }

        // ---------------------------------------------------------------- data
        static double Modified(string path)
        {
            try { return path != "" && File.Exists(path) ? (File.GetLastWriteTimeUtc(path) - new DateTime(1970, 1, 1)).TotalSeconds : 0; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException) { return 0; }
        }

        readonly Dictionary<string, double> seen = new Dictionary<string, double>();
        Map Load(string name, Map old)
        {
            var m = Modified(Collector.InData(name));
            if (seen.TryGetValue(name, out var last) && last == m) return old;
            var value = m > 0 ? Json.ReadFile(Collector.InData(name)) : null;
            if (m > 0 && value == null) return old;     // being replaced: try again next time
            seen[name] = m;
            return value;
        }

        void Tick()
        {
            status = Load("status.json", status);
            stats = Load("stats.json", stats);
            var wrote = Modified(status.Str("transcript_path"));
            var active = wrote > 0 && Collector.Now - wrote < Working;
            var chat = status.Num("chat_tokens");
            if (active && !working) workBase = chat;
            working = active;
            added = active ? Math.Max(0, chat - workBase) : 0;
            if (active || panel != null) RefreshStats();
            LookAtForeground();
            AutoOpen();
            Render();
            SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x13);  // stay on top; no move, size or focus
        }

        void RefreshStats()
        {
            if (statsRunning || Collector.Now - statsAsked < StatsEvery) return;
            statsAsked = Collector.Now;
            statsRunning = true;
            new Thread(() =>
            {
                try { Collector.RunStats(); }
                catch (Exception e) { System.Diagnostics.Trace.WriteLine(e); }
                Dispatcher.BeginInvoke(new Action(() => statsRunning = false));
            }) { IsBackground = true, Priority = ThreadPriority.Lowest }.Start();
        }

        void Save()
        {
            try { Json.WriteFile(Collector.InData("notch.json"), saved); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        void AutoOpen()
        {
            var now = Collector.Now;
            var v = View.Make(status, stats, now, working, added);
            var reset = status.Sub("five_hour").Num("resets_at");
            void Once(string key, string kind)
            {
                if (saved.Num(key) == reset) return;
                saved[key] = reset;
                Save();
                panel = kind;
                After("close", 14000, Close_);
            }
            if (saved.Num("notify") > 0 && now >= saved.Num("notify"))
            {
                saved["notify"] = 0.0;
                Save();
                Notify?.Invoke("Your Claude window has reset",
                    saved.Str("draft") != "" ? "Your saved prompt is ready in the notch." : "You can carry on now.");
            }
            if (v.ResetAt > 0 && v.Pct >= 100) Once("stopped", "stop");
            else if (v.State == "warn" && v.ResetAt > 0 && v.Pct >= 80) Once("warned", "warn");
            else if (reset > 0 && reset <= now && saved.Str("draft") != "" && saved.Num("stopped") == reset) Once("greeted", "back");
        }

        // ------------------------------------------------------ open and close
        void After(string name, int ms, Action fn)
        {
            Clear(name);
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += (_, e) => { Clear(name); fn(); };
            timers[name] = t;
            t.Start();
        }
        void Clear(string name)
        {
            if (timers.TryGetValue(name, out var t)) t.Stop();
            timers.Remove(name);
        }

        bool Typing => draft != null && draft.IsKeyboardFocused;

        void HoverChanged()
        {
            if (root.IsMouseOver)
            {
                Clear("close");
                if (panel == null) After("open", tucked ? 400 : 220, () => { if (root.IsMouseOver) Open(); });
            }
            else
            {
                Clear("open");
                if (panel != null) After("close", 400, Close_);
            }
        }

        public void Open()
        {
            if (panel != null) return;
            panel = Now.State == "stop" ? "stop" : tab;
            RefreshStats();
            Render();
        }

        /// <summary>The tray icon opens the panel even when the notch is hidden.</summary>
        public void Toggle()
        {
            if (panel != null) { Dismiss(); return; }
            Open();
            After("close", 8000, Close_);
        }

        void Close_()
        {
            if (Typing || root.IsMouseOver) { After("close", 1500, Close_); return; }
            Dismiss();
        }

        void Dismiss()
        {
            Clear("close");
            panel = null;
            tab = "usage";
            Render();
        }

        void TakeKeys()
        {
            Focusable_(true);
            Activate();
        }

        void ReleaseKeys()
        {
            if (Handle == IntPtr.Zero) return;
            Focusable_(false);
            Keyboard.ClearFocus();
            Save();
            if (panel != null && !root.IsMouseOver) After("close", 400, Close_);
        }

        static void Copy(string text, Button b)
        {
            try
            {
                Clipboard.SetDataObject(text, true);
                ((TextBlock)b.Content).Text = "Copied";
            }
            catch (ExternalException) { ((TextBlock)b.Content).Text = "Try again"; }   // another app holds the clipboard
        }

        // -------------------------------------------------------------- render
        void Render()
        {
            Now = View.Make(status, stats, Collector.Now, working, added);
            Updated?.Invoke(Now);
            var visible = panel != null || (Now.State != "idle" && !covered);
            root.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
            var v = Now;
            // .NET Framework's Join returns "" when the first value is null, hence the "-"
            var key = string.Join("|", panel ?? "-", tucked, working, v.State, v.Left, v.Right, v.Pct, v.Title, v.Pace, v.Model,
                string.Join(",", v.Bars), v.Chat?.Value, v.Week?.Value, v.Tips.Count, string.Join(",", v.Tips.Select(t => t.Detail)),
                saved.Num("notify"), stats != null);
            if (key == lastKey || Typing) return;
            lastKey = key;
            Draw(panel, v);
        }

        void Show_(double w, double h, string glow, double strength, Action<Page> fill)
        {
            stage.Children.Clear();
            draft = null;
            var p = new Page();
            fill(p);
            stage.Children.Add(p);
            glass.SetGlow(glow, strength);
            Resize(w, h);
        }

        /// <summary>Ease the body to a new size.</summary>
        void Resize(double w, double h)
        {
            double w0 = glass.Body, h0 = glass.Depth;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            resize.Stop();
            resize = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
            resize.Tick += (me, e) =>
            {
                var t = Math.Min(1, clock.ElapsedMilliseconds / 300.0);
                var k = 1 - Math.Pow(1 - t, 3);
                glass.Body = w0 + (w - w0) * k;
                glass.Depth = h0 + (h - h0) * k;
                if (t >= 1) ((DispatcherTimer)me).Stop();
            };
            resize.Start();
        }

        void Draw(string kind, View v)
        {
            var colour = Page.LevelColor(v.Level);
            switch (kind)
            {
                case "usage": Show_(780, 384, Page.Coral, 0.2, p => Usage(p, v)); return;
                case "save": Show_(780, v.Tips.Count > 0 ? 138 + 69 * v.Tips.Count : 210, Page.Coral, 0.2, p => Tips(p, v)); return;
                case "warn": if (v.Warn != null) { Show_(620, 168, "#ffb02e", 0.3, p => Warn(p, v)); return; } break;
                case "stop": Show_(660, 226, "#ff5147", 0.26, p => Stop(p, v)); return;
                case "back": Show_(620, 168, "#3dff8a", 0.26, p => Back(p)); return;
            }
            var glow = v.State == "calm" || v.State == "work" ? Page.Coral : colour;
            if (tucked) { Show_(200, TuckedDepth, glow, 0.9, p => { }); return; }
            Show_(362, CompactDepth, glow, 0.3, p =>
            {
                p.Spark(-138, 18, 8.5);
                p.Text(-121, 23, v.Left, 14, 600, v.State == "warn" || v.State == "stop" ? colour : "#ffffff");
                p.Ring(139, 18, 7.5, v.State == "fresh" ? 0 : v.Pct, colour, 3.2);
                p.Text(124, 23, v.Right, 14, 600, "#d6d6da", TextAlignment.Right);
                if (working && v.State != "stop") p.Dots(0, 18);
            });
        }

        void Header(Page p, View v, string on)
        {
            p.Spark(-345, 46, 11);
            var name = p.Text(-324, 52, "Claude Code", 17, 600);
            p.Text(-324 + name.DesiredSize.Width + 12, 52, v.Model, 14, 400, "#a5a5ad", max: 200);
            p.Rect(140, 30, 216, 34, 17, "#1d1d21");
            foreach (var (id, label, x, w) in new[] { ("usage", "Usage", 142.0, 100.0), ("save", "Save tokens", 242.0, 112.0) })
            {
                void Pick(Button b) { panel = tab = id; Render(); }
                if (id == on) p.Button(x, 32, w, 30, label, "#f4f4f6", "#f4f4f6", Pick, "#111111");
                else p.Button(x, 32, w, 30, label, "#1d1d21", "#303037", Pick, Page.Grey);
            }
        }

        void Usage(Page p, View v)
        {
            const double x = -356, r = 356, tx = x + 186;
            Header(p, v, "usage");
            p.Ring(x + 76, 172, 64, v.ResetAt > 0 ? v.Pct : 0, Page.LevelColor(v.Level), 12);
            p.Text(x + 76, 181, (v.ResetAt > 0 ? v.Pct : 0) + "%", 32, 600, align: TextAlignment.Center);
            p.Text(x + 76, 202, "used", 13, 400, "#a5a5ad", TextAlignment.Center);
            p.Text(tx, 122, v.Title, 25, 600);
            p.Text(r, 122, v.Reset, 15, 600, "#d6d6da", TextAlignment.Right);
            p.Text(tx, 146, v.Pace, 14, 400, Page.Grey);
            double bw = (r - tx) / 10, top = Math.Max(1, v.Bars.DefaultIfEmpty(0).Max());
            for (var i = 0; i < 10; i++)
            {
                var bx = tx + i * bw;
                if (i <= v.BarNow)
                {
                    var h = Math.Max(3, v.Bars[i] / top * 52);
                    p.Rect(bx, 218 - h, bw - 6, h, Math.Min(5, h / 2), i == v.BarNow ? Page.Coral : "#7b7b85");
                }
                else p.Rect(bx, 204, bw - 6, 14, 5, "#5c5c66", 1, true);
            }
            p.Text(tx, 238, v.BarStart, 12, 400, "#8d8d96");
            if (v.BarNow > 0) p.Text(tx + (v.BarNow + 0.5) * bw - 3, 238, "Now", 12, 600, align: TextAlignment.Center);
            p.Rect(x, 262, r - x, 1, 0, "#ffffff", 0.12);
            void Row(double y, string name, Meter m, string none)
            {
                p.Text(x, y, name, 14, 600);
                p.Meter(tx, y - 8, 190, m?.Pct ?? 0, Page.LevelColor(m?.Level ?? "ok"));
                p.Text(r, y, m?.Note ?? none, 13, 400, Page.Grey, TextAlignment.Right);
                if (m != null) p.Text(tx - 22, y, m.Value, 14, 600, align: TextAlignment.Right);
            }
            Row(294, "This week", v.Week, "Not reported yet");
            Row(344, "This chat", v.Chat, "No chat yet");
        }

        void Tips(Page p, View v)
        {
            const double x = -356, r = 356;
            Header(p, v, "save");
            if (v.Tips.Count == 0)
            {
                p.Text(x, 122, stats != null ? "No big drains in your last 30 days." : "Reading your last 30 days…", 20, 600);
                p.Text(x, 150, "Tips show up here when a habit costs you a lot of tokens.", 14, 400, Page.Grey);
                return;
            }
            p.Text(x, 102, "Your biggest drains, last 30 days", 14, 600, Page.Grey);
            for (var i = 0; i < v.Tips.Count; i++)
            {
                var t = v.Tips[i];
                double y = 118 + i * 69;
                p.Rect(x, y, r - x, 61, 15, "#ffffff", i == 0 ? 0.12 : 0.065);
                p.Text(x + 18, y + 26, t.Title, 15, 600);
                p.Text(x + 18, y + 46, t.Detail, 13, 400, Page.Grey);
                if (i == 0) p.Primary(r - 154, y + 14, 142, 33, t.Button, b => Copy(t.Copy, b));
                else p.Plain(r - 154, y + 14, 142, 33, t.Button, b => Copy(t.Copy, b));
            }
        }

        void Warn(Page p, View v)
        {
            const double x = -278, r = 278;
            p.Ring(x + 38, 76, 33, v.Pct, Page.LevelColor(v.Level), 8);
            p.Text(x + 38, 82, v.Pct + "%", 16, 600, align: TextAlignment.Center);
            p.Text(x + 96, 60, v.Warn.Title, 18, 600);
            for (var i = 0; i < v.Warn.Lines.Length; i++) p.Text(x + 96, 84 + i * 19, v.Warn.Lines[i], 14, 400, "#c6c6cd");
            if (v.Warn.Copy != "") p.Plain(r - 264, 118, 84, 32, "Later", b => Dismiss());
            p.Primary(r - 172, 118, 172, 32, v.Warn.Button, b => { if (v.Warn.Copy != "") Copy(v.Warn.Copy, b); else Dismiss(); });
        }

        void Stop(Page p, View v)
        {
            const double x = -298, r = 298;
            p.Ring(x + 38, 74, 33, v.Pct, Page.LevelColor(v.Level), 8);
            p.Text(x + 38, 79, v.Right, v.Right.Length > 5 ? 12 : 15, 600, align: TextAlignment.Center);
            p.Text(x + 96, 64, v.ResetAt > 0 ? $"Limit reached. Back at {v.Reset}." : "Your window has reset.", 20, 600);
            p.Text(x + 96, 89, "Write your next prompt now and copy it when the window resets.", 14, 400, "#c6c6cd");
            p.Rect(x, 122, r - x, 42, 13, "#1b1b1f").Stroke = Page.Paint("#45454d");
            var note = p.Text(x, 198, "", 13, 400, "#a5a5ad");
            var hint = p.Text(x + 18, 148, "Your next prompt", 14, 400, "#8d8d96");
            var box = p.Put(new TextBox
            {
                Text = saved.Str("draft"), FontSize = 14, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                Foreground = Page.Paint("#ececf0"), CaretBrush = Brushes.White, VerticalContentAlignment = VerticalAlignment.Center,
                FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
            }, x + 14, 123, r - x - 28, 40);
            void Describe()
            {
                note.Text = box.Text != "" ? "Draft saved" : "Nothing saved yet";
                hint.Visibility = box.Text != "" ? Visibility.Hidden : Visibility.Visible;
            }
            Describe();
            box.TextChanged += (_, e) => { saved["draft"] = box.Text; Describe(); After("save", 400, Save); };
            box.PreviewMouseDown += (_, e) => TakeKeys();
            box.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape || e.Key == Key.Enter) { e.Handled = true; ReleaseKeys(); } };
            draft = box;
            p.Plain(r - 258, 178, 90, 32, "Copy", b => { if (box.Text != "") Copy(box.Text, b); });
            var on = saved.Num("notify") > 0 && saved.Num("notify") == v.ResetAt;
            void Flip(Button b) { saved["notify"] = on ? 0.0 : v.ResetAt; Save(); Render(); }
            if (on) p.Plain(r - 158, 178, 158, 32, "Will notify at " + v.Reset, Flip);
            else p.Primary(r - 158, 178, 158, 32, "Notify me at " + v.Reset, Flip);
        }

        void Back(Page p)
        {
            const double x = -278, r = 278;
            p.Ring(x + 38, 76, 33, 100, "#3dff8a", 8);
            p.Spark(x + 38, 76, 13);
            p.Text(x + 96, 60, "Your window has reset", 18, 600);
            p.Text(x + 96, 84, saved.Str("draft"), 14, 400, "#c6c6cd", max: r - x - 96);
            p.Plain(r - 264, 118, 84, 32, "Later", b => Dismiss());
            p.Primary(r - 172, 118, 172, 32, "Copy my prompt", b => Copy(saved.Str("draft"), b));
        }
    }
}
