using System.Collections.Generic;
using System.Diagnostics;

namespace DualSenseHaptics.Core
{
    /// <summary>Real monotonic clock. Does not depend on any game engine.</summary>
    public sealed class StopwatchClock : IHapticClock
    {
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        public double Now { get { return _watch.Elapsed.TotalSeconds; } }
    }

    /// <summary>Clock moved by hand. For tests, demos on paper and log replays.</summary>
    public sealed class ManualClock : IHapticClock
    {
        public double Now { get; private set; }

        public ManualClock(double start = 0.0)
        {
            Now = start;
        }

        public void Advance(double seconds)
        {
            if (seconds > 0.0) Now += seconds;
        }

        public void Set(double seconds)
        {
            if (seconds > Now) Now = seconds;
        }
    }

    public enum OutputCallKind
    {
        Rumble = 0,
        Lightbar = 1,
        LightbarRestore = 2,
        Trigger = 3,
        TriggerClear = 4,
    }

    /// <summary>One call the engine made to the output.</summary>
    public struct OutputCall
    {
        public double Time;
        public OutputCallKind Kind;
        public float A;
        public float B;
        public float C;
        public TriggerSide Side;
        public OutputStatus Status;

        public override string ToString()
        {
            return Time.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + " " + Kind + " "
                + A.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " "
                + B.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " "
                + C.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
                + (Kind == OutputCallKind.Trigger || Kind == OutputCallKind.TriggerClear ? " " + Side : "")
                + " " + Status;
        }
    }

    /// <summary>
    /// Fake controller: records every call and tracks the resulting state. Lets tests and
    /// replays check what would have reached the controller without one being connected.
    /// </summary>
    public sealed class RecordingOutput : IHapticOutput
    {
        private readonly IHapticClock _clock;

        public readonly List<OutputCall> Calls = new List<OutputCall>();

        public RecordingOutput(IHapticClock clock, OutputCapabilities capabilities = OutputCapabilities.Rumble | OutputCapabilities.Lightbar | OutputCapabilities.Triggers)
        {
            _clock = clock;
            Capabilities = capabilities;
        }

        public string Name { get { return "recording"; } }
        public OutputCapabilities Capabilities { get; set; }

        /// <summary>Makes every call answer with this status instead of Sent (to simulate a missing controller).</summary>
        public OutputStatus? ForcedStatus { get; set; }

        public float Low { get; private set; }
        public float High { get; private set; }
        public bool LightbarOverridden { get; private set; }
        public byte Red { get; private set; }
        public byte Green { get; private set; }
        public byte Blue { get; private set; }
        public float LeftTriggerStrength { get; private set; }
        public float RightTriggerStrength { get; private set; }

        public bool IsRumbling { get { return Low > 0f || High > 0f; } }
        public bool IsNeutral { get { return !IsRumbling && !LightbarOverridden && LeftTriggerStrength <= 0f && RightTriggerStrength <= 0f; } }

        private OutputStatus Record(OutputCallKind kind, OutputCapabilities needed, float a, float b, float c, TriggerSide side)
        {
            OutputStatus status;
            if ((Capabilities & needed) == 0) status = OutputStatus.Unsupported;
            else status = ForcedStatus ?? OutputStatus.Sent;
            Calls.Add(new OutputCall { Time = _clock.Now, Kind = kind, A = a, B = b, C = c, Side = side, Status = status });
            return status;
        }

        public OutputStatus SetRumble(float lowFrequency, float highFrequency)
        {
            OutputStatus s = Record(OutputCallKind.Rumble, OutputCapabilities.Rumble, lowFrequency, highFrequency, 0f, TriggerSide.Left);
            if (s == OutputStatus.Sent) { Low = lowFrequency; High = highFrequency; }
            return s;
        }

        public OutputStatus SetLightbar(byte red, byte green, byte blue)
        {
            OutputStatus s = Record(OutputCallKind.Lightbar, OutputCapabilities.Lightbar, red, green, blue, TriggerSide.Left);
            if (s == OutputStatus.Sent) { LightbarOverridden = true; Red = red; Green = green; Blue = blue; }
            return s;
        }

        public OutputStatus RestoreLightbar()
        {
            OutputStatus s = Record(OutputCallKind.LightbarRestore, OutputCapabilities.Lightbar, 0f, 0f, 0f, TriggerSide.Left);
            if (s == OutputStatus.Sent) { LightbarOverridden = false; Red = 0; Green = 0; Blue = 0; }
            return s;
        }

        public OutputStatus SetTriggerResistance(TriggerSide side, float startPosition, float strength)
        {
            OutputStatus s = Record(OutputCallKind.Trigger, OutputCapabilities.Triggers, startPosition, strength, 0f, side);
            if (s == OutputStatus.Sent)
            {
                if (side == TriggerSide.Left) LeftTriggerStrength = strength; else RightTriggerStrength = strength;
            }
            return s;
        }

        public OutputStatus ClearTrigger(TriggerSide side)
        {
            OutputStatus s = Record(OutputCallKind.TriggerClear, OutputCapabilities.Triggers, 0f, 0f, 0f, side);
            if (s == OutputStatus.Sent)
            {
                if (side == TriggerSide.Left) LeftTriggerStrength = 0f; else RightTriggerStrength = 0f;
            }
            return s;
        }

        public List<OutputCall> CallsOf(OutputCallKind kind)
        {
            List<OutputCall> list = new List<OutputCall>();
            for (int i = 0; i < Calls.Count; i++)
            {
                if (Calls[i].Kind == kind) list.Add(Calls[i]);
            }
            return list;
        }
    }
}
