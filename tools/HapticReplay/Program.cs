using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using DualSenseHaptics.Core;

namespace DualSenseHaptics.ReplayTool
{
    /// <summary>
    /// Reads a .jsonl log written by the mod, replays its events through a fresh engine with a
    /// simulated clock and a fake controller, and prints what would have reached the controller.
    /// </summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

            if (args.Length == 0 || args[0] == "-h" || args[0] == "--help")
            {
                PrintHelp();
                return args.Length == 0 ? 2 : 0;
            }

            string path = args[0];
            bool verbose = false;
            bool compare = false;
            bool includeSimulated = true;
            HapticSettings settings = new HapticSettings();

            for (int i = 1; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--verbose" || a == "-v") verbose = true;
                else if (a == "--compare") compare = true;
                else if (a == "--no-demo") includeSimulated = false;
                else if (a == "--set" && i + 1 < args.Length)
                {
                    string kv = args[++i];
                    if (!ApplySetting(settings, kv))
                    {
                        Console.Error.WriteLine("Unknown or invalid setting: " + kv);
                        return 2;
                    }
                }
                else
                {
                    Console.Error.WriteLine("Unknown option: " + a);
                    return 2;
                }
            }
            settings.Sanitize();

            if (!File.Exists(path))
            {
                Console.Error.WriteLine("File not found: " + path);
                return 2;
            }

            List<string> lines = File.ReadAllLines(path).ToList();
            List<HapticLogRecord> original = new List<HapticLogRecord>();
            List<string> toReplay = new List<string>();
            foreach (string line in lines)
            {
                HapticLogRecord rec;
                if (!HapticLogRecord.TryParse(line, out rec)) continue;
                original.Add(rec);
                if (rec.Type == HapticLogRecord.TypeEvent && (includeSimulated || !rec.Sim)) toReplay.Add(line);
                if (rec.Type == HapticLogRecord.TypeSession) Console.WriteLine("session: " + rec.Name + " " + rec.Text);
            }

            ReplayResult result = HapticReplay.Run(toReplay, settings);

            Console.WriteLine();
            Console.WriteLine("events replayed : " + result.EventsReplayed);
            Console.WriteLine("simulated time  : " + result.DurationSeconds.ToString("0.00") + " s");
            Console.WriteLine("ended neutral   : " + (result.EndedNeutral ? "yes" : "NO  <-- something was left on"));
            Console.WriteLine();

            Console.WriteLine("effects chosen (replay):");
            foreach (var g in result.Log.Where(r => r.Type == HapticLogRecord.TypeEffect && r.Text == "start").GroupBy(r => r.Name).OrderBy(g => g.Key))
            {
                Console.WriteLine("  " + g.Key.PadRight(20) + g.Count());
            }

            Console.WriteLine();
            Console.WriteLine("events by outcome (replay):");
            foreach (var g in result.Log.Where(r => r.Type == HapticLogRecord.TypeEvent).GroupBy(r => r.Name + " -> " + r.Status).OrderBy(g => g.Key))
            {
                Console.WriteLine("  " + g.Key.PadRight(48) + g.Count());
            }

            Console.WriteLine();
            Console.WriteLine("calls to the controller (replay):");
            foreach (var g in result.Calls.GroupBy(c => c.Kind + " " + c.Status).OrderBy(g => g.Key))
            {
                Console.WriteLine("  " + g.Key.PadRight(28) + g.Count());
            }

            if (compare)
            {
                Console.WriteLine();
                Console.WriteLine("recorded session vs replay:");
                CompareCounts("effect starts", original.Count(r => r.Type == HapticLogRecord.TypeEffect && r.Text == "start" && (includeSimulated || !r.Sim)),
                    result.Log.Count(r => r.Type == HapticLogRecord.TypeEffect && r.Text == "start"));
                CompareCounts("rumble calls", original.Count(r => r.Type == HapticLogRecord.TypeOutput && r.Name == "rumble" && (includeSimulated || !r.Sim)),
                    result.Calls.Count(c => c.Kind == OutputCallKind.Rumble));
                int failed = original.Count(r => r.Type == HapticLogRecord.TypeOutput && r.Status != null && r.Status != "Sent");
                Console.WriteLine("  recorded calls not sent : " + failed);
                Console.WriteLine("  recorded errors         : " + original.Count(r => r.Type == HapticLogRecord.TypeError));
                Console.WriteLine("  (frame timing differs between the game and the replay, so call counts are approximate)");
            }

            if (verbose)
            {
                Console.WriteLine();
                Console.WriteLine("timeline (replay):");
                foreach (HapticLogRecord r in result.Log)
                {
                    if (r.Type == HapticLogRecord.TypeOutput && r.Name == "rumble") continue;
                    Console.WriteLine("  " + r.ToJson());
                }
                Console.WriteLine();
                Console.WriteLine("rumble bursts (replay):");
                double start = -1;
                float peakLow = 0, peakHigh = 0;
                foreach (OutputCall c in result.Calls.Where(c => c.Kind == OutputCallKind.Rumble))
                {
                    bool on = c.A > 0 || c.B > 0;
                    if (on)
                    {
                        if (start < 0) { start = c.Time; peakLow = 0; peakHigh = 0; }
                        peakLow = Math.Max(peakLow, c.A);
                        peakHigh = Math.Max(peakHigh, c.B);
                    }
                    else if (start >= 0)
                    {
                        Console.WriteLine("  " + start.ToString("0.000") + " s  for " + ((c.Time - start) * 1000).ToString("0") + " ms  peak low " + peakLow.ToString("0.00") + " high " + peakHigh.ToString("0.00"));
                        start = -1;
                    }
                }
            }

            return result.EndedNeutral ? 0 : 1;
        }

        private static void CompareCounts(string what, int recorded, int replayed)
        {
            Console.WriteLine("  " + what.PadRight(24) + "recorded " + recorded + ", replay " + replayed);
        }

        /// <summary>Applies "Section.Field=value" (or "Field=value" for top-level fields) to the settings.</summary>
        private static bool ApplySetting(HapticSettings settings, string keyValue)
        {
            int eq = keyValue.IndexOf('=');
            if (eq <= 0) return false;
            string key = keyValue.Substring(0, eq).Trim();
            string value = keyValue.Substring(eq + 1).Trim();
            object target = settings;
            string[] parts = key.Split('.');
            for (int i = 0; i < parts.Length - 1; i++)
            {
                FieldInfo? section = target.GetType().GetField(parts[i], BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (section == null) return false;
                object? next = section.GetValue(target);
                if (next == null) return false;
                target = next;
            }
            FieldInfo? field = target.GetType().GetField(parts[parts.Length - 1], BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (field == null) return false;
            try
            {
                object converted;
                if (field.FieldType == typeof(bool)) converted = bool.Parse(value);
                else if (field.FieldType == typeof(int)) converted = int.Parse(value, CultureInfo.InvariantCulture);
                else if (field.FieldType == typeof(float)) converted = float.Parse(value, CultureInfo.InvariantCulture);
                else return false;
                field.SetValue(target, converted);
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private static void PrintHelp()
        {
            Console.WriteLine("HapticReplay <log.jsonl> [--verbose] [--compare] [--no-demo] [--set Section.Field=value]...");
            Console.WriteLine();
            Console.WriteLine("Replays the events of a mod log in simulation (no game, no controller).");
            Console.WriteLine("  --verbose   print the replay timeline and every rumble burst");
            Console.WriteLine("  --compare   compare the recorded session with the replay");
            Console.WriteLine("  --no-demo   ignore events that came from the in-game demonstration");
            Console.WriteLine("  --set       override a setting, e.g. --set ParryPerfect.DurationMs=60 --set MasterIntensity=0.8");
            Console.WriteLine();
            Console.WriteLine("Exit code 0 when the replay ends with nothing left vibrating, lit or resisting.");
        }
    }
}
