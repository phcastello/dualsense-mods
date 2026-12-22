using System;
using System.Collections.Generic;

namespace DualSenseHaptics.Core
{
    /// <summary>What a replay produced: the calls that would reach the controller and the engine's own log.</summary>
    public sealed class ReplayResult
    {
        public readonly List<OutputCall> Calls = new List<OutputCall>();
        public readonly List<HapticLogRecord> Log = new List<HapticLogRecord>();
        public int EventsReplayed;
        public int LinesIgnored;
        public double DurationSeconds;
        /// <summary>True when nothing was left vibrating, lit or resisting at the end.</summary>
        public bool EndedNeutral;
    }

    /// <summary>
    /// Feeds the events of a recorded log into a fresh engine with a simulated clock and a fake
    /// controller. Lets a recorded session be reproduced, with the same or different settings,
    /// without the game or the controller.
    /// </summary>
    public static class HapticReplay
    {
        /// <summary>A line with a later time than this is damaged (a session does not last a week).</summary>
        private const double MaxLogSeconds = 7.0 * 24.0 * 3600.0;
        private const double MaxTailSeconds = 3600.0;

        /// <param name="lines">Lines of a JSONL log written by the engine.</param>
        /// <param name="settings">Settings to replay with (defaults when null).</param>
        /// <param name="stepSeconds">Simulated frame time.</param>
        /// <param name="tailSeconds">Extra simulated time after the last event, so effects can finish.</param>
        public static ReplayResult Run(IEnumerable<string> lines, HapticSettings? settings = null, double stepSeconds = 1.0 / 120.0, double tailSeconds = 3.0)
        {
            if (lines == null) throw new ArgumentNullException("lines");
            if (!(stepSeconds > 0.0)) stepSeconds = 1.0 / 120.0;
            if (stepSeconds > 0.1) stepSeconds = 0.1;
            if (!(tailSeconds >= 0.0)) tailSeconds = 0.0;
            if (tailSeconds > MaxTailSeconds) tailSeconds = MaxTailSeconds;

            ReplayResult result = new ReplayResult();
            List<KeyValuePair<double, HapticEvent>> events = new List<KeyValuePair<double, HapticEvent>>();
            foreach (string line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                HapticLogRecord rec;
                if (!HapticLogRecord.TryParse(line, out rec))
                {
                    result.LinesIgnored++;
                    continue;
                }
                if (rec.Type != HapticLogRecord.TypeEvent) continue;
                HapticEvent e;
                if (!TryToEvent(rec, out e) || !(rec.T <= MaxLogSeconds))
                {
                    result.LinesIgnored++;
                    continue;
                }
                events.Add(new KeyValuePair<double, HapticEvent>(rec.T, e));
            }
            // A log is normally ordered already. Sort by time and keep the recorded order of events of
            // the same instant (List.Sort alone is not stable): "start, end" must not become "end, start".
            int[] order = new int[events.Count];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            List<KeyValuePair<double, HapticEvent>> recorded = events;
            Array.Sort(order, (a, b) =>
            {
                int byTime = recorded[a].Key.CompareTo(recorded[b].Key);
                return byTime != 0 ? byTime : a.CompareTo(b);
            });
            events = new List<KeyValuePair<double, HapticEvent>>(order.Length);
            for (int i = 0; i < order.Length; i++) events.Add(recorded[order[i]]);

            ManualClock clock = new ManualClock(0.0);
            RecordingOutput output = new RecordingOutput(clock);
            MemoryHapticLog log = new MemoryHapticLog();
            HapticEngine engine = new HapticEngine(clock, output, settings, log);

            double end = (events.Count > 0 ? events[events.Count - 1].Key : 0.0) + tailSeconds;
            int next = 0;
            double frame = 0.0;
            while (true)
            {
                // Every event at its own recorded moment, then one tick at the end of the frame:
                // the distance between two events decides things (a late parry, a duplicate).
                while (next < events.Count && events[next].Key <= frame + 1e-9)
                {
                    clock.Set(events[next].Key);
                    engine.Submit(events[next].Value);
                    next++;
                    result.EventsReplayed++;
                }
                clock.Set(frame);
                engine.Tick();
                if (frame >= end) break;
                frame += stepSeconds;
            }

            result.DurationSeconds = clock.Now;
            result.EndedNeutral = output.IsNeutral;
            result.Calls.AddRange(output.Calls);
            result.Log.AddRange(log.Records);
            return result;
        }

        /// <summary>Rebuilds the submitted event from its log line.</summary>
        public static bool TryToEvent(HapticLogRecord rec, out HapticEvent e)
        {
            e = default(HapticEvent);
            if (rec.Type != HapticLogRecord.TypeEvent || string.IsNullOrEmpty(rec.Name)) return false;
            HapticEventKind kind;
            if (!Enum.TryParse(rec.Name, false, out kind) || !Enum.IsDefined(typeof(HapticEventKind), kind)) return false;
            if (kind == HapticEventKind.None) return false;
            e.Kind = kind;
            e.ContactId = rec.Contact;
            e.A = rec.A;
            e.B = rec.B;
            e.C = rec.C;
            e.Arg = rec.Arg;
            e.Simulated = rec.Sim;
            return true;
        }
    }
}
