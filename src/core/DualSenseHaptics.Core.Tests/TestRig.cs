using System;
using System.Collections.Generic;
using System.Linq;
using DualSenseHaptics.Core;

namespace DualSenseHaptics.Core.Tests
{
    /// <summary>Engine + simulated clock + fake controller + in-memory log, stepped like a game at 120 fps.</summary>
    public sealed class TestRig
    {
        public const double Frame = 1.0 / 120.0;

        public readonly ManualClock Clock = new ManualClock();
        public readonly RecordingOutput Output;
        public readonly MemoryHapticLog Log = new MemoryHapticLog();
        public readonly HapticSettings Settings = Reference.Settings();
        public readonly HapticEngine Engine;

        /// <summary>Extra work to run every frame before the engine tick (per-frame game events, demo).</summary>
        public Action<double>? EveryFrame;

        public TestRig(OutputCapabilities caps = OutputCapabilities.Rumble | OutputCapabilities.Lightbar | OutputCapabilities.Triggers)
        {
            Output = new RecordingOutput(Clock, caps);
            Engine = new HapticEngine(Clock, Output, Settings, Log);
            Engine.Tick();
        }

        public void Send(HapticEvent e)
        {
            Engine.Submit(e);
        }

        /// <summary>Runs the simulated game for a while, one frame at a time.</summary>
        public void Run(double seconds)
        {
            double end = Clock.Now + seconds;
            while (Clock.Now < end - 1e-9)
            {
                Clock.Advance(Frame);
                if (EveryFrame != null) EveryFrame(Clock.Now);
                Engine.Tick();
            }
        }

        public List<OutputCall> Rumble
        {
            get { return Output.CallsOf(OutputCallKind.Rumble); }
        }

        /// <summary>Stretches of time with the motors on, as (start, end) pairs, from the recorded calls.</summary>
        public List<(double Start, double End)> RumbleBursts()
        {
            var bursts = new List<(double, double)>();
            double start = -1;
            foreach (OutputCall c in Rumble)
            {
                bool on = c.A > 0f || c.B > 0f;
                if (on && start < 0) start = c.Time;
                else if (!on && start >= 0)
                {
                    bursts.Add((start, c.Time));
                    start = -1;
                }
            }
            if (start >= 0) bursts.Add((start, double.PositiveInfinity));
            return bursts;
        }

        public float PeakLow(double from, double to)
        {
            return Rumble.Where(c => c.Time >= from - 1e-9 && c.Time <= to + 1e-9).Select(c => c.A).DefaultIfEmpty(0f).Max();
        }

        public float PeakHigh(double from, double to)
        {
            return Rumble.Where(c => c.Time >= from - 1e-9 && c.Time <= to + 1e-9).Select(c => c.B).DefaultIfEmpty(0f).Max();
        }

        public IEnumerable<HapticLogRecord> Effects(string name)
        {
            return Log.Records.Where(r => r.Type == HapticLogRecord.TypeEffect && r.Name == name);
        }

        public IEnumerable<HapticLogRecord> Events(string name)
        {
            return Log.Records.Where(r => r.Type == HapticLogRecord.TypeEvent && r.Name == name);
        }
    }
}
