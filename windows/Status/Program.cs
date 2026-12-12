using System;
using System.IO;
using System.Text;

namespace ClaudeNotch
{
    /// <summary>Claude Code runs "claude-notch-status status" and sends JSON on standard input.</summary>
    static class Program
    {
        static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            var self = System.Reflection.Assembly.GetExecutingAssembly().Location;
            try
            {
                switch (args.Length == 1 ? args[0] : "")
                {
                    case "status": return Collector.RunStatus(Console.OpenStandardInput(), Console.Out);
                    case "stats": Collector.RunStats(); return 0;
                    case "connect": Console.WriteLine(Collector.Connect(true, self)); return 0;
                    case "disconnect": Console.WriteLine(Collector.Connect(false, self)); return 0;
                }
                Console.WriteLine("Usage: claude-notch-status status | stats | connect | disconnect");
                return 2;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)
            {
                Console.Error.WriteLine("Claude Code's settings were not changed: " + e.Message);
                return 1;
            }
        }
    }
}
