using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace ClaudeNotch
{
    static class App
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "ClaudeUsageNotch";
        static string Here => AppDomain.CurrentDomain.BaseDirectory;

        [STAThread]
        static void Main()
        {
            using (var one = new Mutex(true, @"Local\ClaudeUsageNotch", out var first))
            {
                if (!first) return;
                Directory.CreateDirectory(Collector.DataDir);
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var notch = new Notch();
                using (var tray = new Tray(notch, app.Shutdown))
                {
                    notch.Show();
                    notch.Start();
                    app.Run();
                }
                GC.KeepAlive(one);
            }
        }

        /// <summary>The taskbar ring, so the number stays visible when a full-screen app hides the notch.</summary>
        class Tray : IDisposable
        {
            [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
            readonly Forms.NotifyIcon icon = new Forms.NotifyIcon();
            string last;

            public Tray(Notch notch, Action quit)
            {
                var menu = new Forms.ContextMenuStrip();
                menu.Items.Add("Open", null, (_, e) => notch.Open());
                var link = new Forms.ToolStripMenuItem("Connected to Claude Code");
                link.Click += (_, e) => Link(!link.Checked);
                var auto = new Forms.ToolStripMenuItem("Start with Windows");
                auto.Click += (_, e) => AutoStart = !AutoStart;
                menu.Items.Add(link);
                menu.Items.Add(auto);
                menu.Items.Add(new Forms.ToolStripSeparator());
                menu.Items.Add("Quit", null, (_, e) => quit());
                menu.Opening += (_, e) => { link.Checked = Collector.IsConnected; auto.Checked = AutoStart; };
                icon.ContextMenuStrip = menu;
                icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) notch.Toggle(); };
                notch.Updated += Update;
                notch.Notify += (title, text) => icon.ShowBalloonTip(8000, title, text, Forms.ToolTipIcon.Info);
                Update(notch.Now);
                icon.Visible = true;
            }

            static bool AutoStart
            {
                get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k?.GetValue(RunName) != null; }
                set
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                        if (value) k.SetValue(RunName, "\"" + Path.Combine(Here, "ClaudeNotch.exe") + "\"");
                        else k.DeleteValue(RunName, false);
                }
            }

            void Link(bool on)
            {
                try { Collector.Connect(on, Path.Combine(Here, "claude-notch-status.exe")); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)
                {
                    icon.ShowBalloonTip(8000, "Claude Code's settings were not changed", e.Message, Forms.ToolTipIcon.Warning);
                }
            }

            void Update(View v)
            {
                var has = v.ResetAt > 0;
                var text = has ? $"Claude Code: {v.Pct}% used, resets at {v.Reset}" : "Claude Usage Notch";
                var pct = has ? v.Pct : 0;
                if (last == text) return;
                last = text;
                icon.Text = text;
                using (var b = new Bitmap(32, 32))
                using (var g = Graphics.FromImage(b))
                using (var track = new Pen(Color.FromArgb(130, 140, 140, 150), 6))
                using (var arc = new Pen(ColorTranslator.FromHtml(Page.LevelColor(v.Level)), 6))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.DrawEllipse(track, 4, 4, 24, 24);
                    if (pct > 0) g.DrawArc(arc, 4, 4, 24, 24, -90, 3.6f * pct);
                    var handle = b.GetHicon();
                    using (var borrowed = Icon.FromHandle(handle))
                    {
                        var old = icon.Icon;
                        icon.Icon = (Icon)borrowed.Clone();
                        old?.Dispose();
                    }
                    DestroyIcon(handle);
                }
            }

            public void Dispose() => icon.Dispose();
        }
    }
}
