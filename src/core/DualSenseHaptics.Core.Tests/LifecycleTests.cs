using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DualSenseHaptics.Core;
using Xunit;

namespace DualSenseHaptics.Core.Tests
{
    /// <summary>Small helpers shared by the Lifecycle* test classes of this file.</summary>
    internal static class LifecycleUtil
    {
        public const double Frame = TestRig.Frame;
        public const double Eps = 1e-6;
        public const float Tol = 0.0051f;

        /// <summary>Never the machine's culture (pt-BR writes a decimal comma).</summary>
        public static string F(double v)
        {
            return v.ToString("0.######", CultureInfo.InvariantCulture);
        }

        public static void Near(double expected, double actual, double tolerance, string what)
        {
            Assert.True(Math.Abs(expected - actual) <= tolerance,
                what + ": expected " + F(expected) + " +/- " + F(tolerance) + " but was " + F(actual));
        }

        /// <summary>A rumble level as it reaches the output (steps of 0.01).</summary>
        public static void Level(double expected, float actual, string what)
        {
            Near(expected, actual, Tol, what);
        }

        public static bool IsOn(OutputCall c)
        {
            return c.Kind == OutputCallKind.Rumble && (c.A > 0f || c.B > 0f);
        }

        /// <summary>What the motors were doing right after one engine tick.</summary>
        public readonly struct Sample
        {
            public readonly double T;
            public readonly float Low;
            public readonly float High;

            public Sample(double t, float low, float high)
            {
                T = t;
                Low = low;
                High = high;
            }

            public bool On { get { return Low > 0f || High > 0f; } }

            public override string ToString()
            {
                return F(T) + " s (" + F(Low) + ", " + F(High) + ")";
            }
        }

        /// <summary>Same loop as <see cref="TestRig.Run"/>, but remembers the motor state after every tick.</summary>
        public static List<Sample> RunSampled(TestRig rig, double seconds)
        {
            var samples = new List<Sample>();
            double end = rig.Clock.Now + seconds;
            while (rig.Clock.Now < end - 1e-9)
            {
                rig.Clock.Advance(Frame);
                if (rig.EveryFrame != null) rig.EveryFrame(rig.Clock.Now);
                rig.Engine.Tick();
                samples.Add(new Sample(rig.Clock.Now, rig.Output.Low, rig.Output.High));
            }
            return samples;
        }

        /// <summary>Stretches of time with the motors on, from any list of recorded calls (a rig's or a replay's).</summary>
        public static List<(double Start, double End)> BurstsOf(IEnumerable<OutputCall> calls)
        {
            var bursts = new List<(double, double)>();
            double start = -1;
            foreach (OutputCall c in calls)
            {
                if (c.Kind != OutputCallKind.Rumble) continue;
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

        public static List<OutputCall> OnCalls(TestRig rig)
        {
            return rig.Rumble.Where(IsOn).ToList();
        }

        /// <summary>One event that starts a rumble effect of the mod, by name (theory rows stay readable).</summary>
        public static HapticEvent ModEvent(string kind, long contact = 500)
        {
            switch (kind)
            {
                case "ParryPerfect": return HapticEvent.ParryPerfect(contact);
                case "ParryImprecise": return HapticEvent.ParryImprecise(contact);
                case "ParryLate": return HapticEvent.ParryLate(contact);
                case "Damage": return HapticEvent.Damage(30f, 70f, 100f, contact);   // 30% of max health: the strongest, longest impact
                case "TalismanDetonated": return HapticEvent.TalismanDetonated();
                case "TalismanPrepare": return HapticEvent.TalismanPrepare();
                case "Death": return HapticEvent.Death();
                default: throw new ArgumentException("unknown effect: " + kind, "kind");
            }
        }

        /// <summary>How long the effect of <see cref="ModEvent"/> is allowed to last with these settings and no further input.</summary>
        public static double ModSeconds(string kind, HapticSettings s)
        {
            switch (kind)
            {
                case "ParryPerfect": return s.ParryPerfect.DurationMs / 1000.0;
                case "ParryImprecise": return s.ParryImprecise.DurationMs / 1000.0;
                case "ParryLate": return (s.ParryLate.PulseMs * 2 + s.ParryLate.GapMs) / 1000.0;
                case "Damage": return s.Damage.MaxMs / 1000.0;
                case "TalismanDetonated": return s.Talisman.DetonationMs / 1000.0;
                case "TalismanPrepare": return s.Talisman.StaleMs / 1000.0;   // not fed again: treated as interrupted
                case "Death": return s.Death.DurationMs / 1000.0;
                default: throw new ArgumentException("unknown effect: " + kind, "kind");
            }
        }

        public static bool IsZeroRumble(OutputCall c)
        {
            return c.Kind == OutputCallKind.Rumble && c.A == 0f && c.B == 0f;
        }

        /// <summary>Calls recorded from index <paramref name="firstIndex"/> on.</summary>
        public static List<OutputCall> Since(TestRig rig, int firstIndex)
        {
            return rig.Output.Calls.Skip(firstIndex).ToList();
        }

        /// <summary>Calls made at or after <paramref name="time"/> (simulated seconds).</summary>
        public static List<OutputCall> From(TestRig rig, double time)
        {
            return rig.Output.Calls.Where(c => c.Time >= time - Eps).ToList();
        }

        /// <summary>Calls made strictly after <paramref name="time"/> (simulated seconds).</summary>
        public static List<OutputCall> After(TestRig rig, double time)
        {
            return rig.Output.Calls.Where(c => c.Time > time + Eps).ToList();
        }

        public static string? LastStatus(TestRig rig, string eventName)
        {
            return rig.Events(eventName).Last().Status;
        }

        public static List<string> EffectStarts(IEnumerable<HapticLogRecord> log)
        {
            return log.Where(r => r.Type == HapticLogRecord.TypeEffect && r.Text == "start").Select(r => r.Name).ToList();
        }

        public static List<HapticLogRecord> States(TestRig rig, string name)
        {
            return rig.Log.Records.Where(r => r.Type == HapticLogRecord.TypeState && r.Name == name).ToList();
        }

        public static void AssertNonIncreasing(IList<OutputCall> rumbleCalls)
        {
            for (int i = 1; i < rumbleCalls.Count; i++)
            {
                Assert.True(rumbleCalls[i].A <= rumbleCalls[i - 1].A + 1e-6f,
                    "low motor went up at " + rumbleCalls[i].Time.ToString("0.000", CultureInfo.InvariantCulture)
                    + ": " + rumbleCalls[i - 1] + " -> " + rumbleCalls[i]);
                Assert.True(rumbleCalls[i].B <= rumbleCalls[i - 1].B + 1e-6f,
                    "high motor went up at " + rumbleCalls[i].Time.ToString("0.000", CultureInfo.InvariantCulture)
                    + ": " + rumbleCalls[i - 1] + " -> " + rumbleCalls[i]);
            }
        }

        /// <summary>A scratch folder next to the test binaries: inside whichever copy of the sources is being tested.</summary>
        public static string ScratchDir(string name)
        {
            return Path.Combine(AppContext.BaseDirectory, "lifecycle-scratch", name);
        }

        /// <summary>
        /// Ten seconds of scripted play that touch every kind of effect, the alert, the trigger, a death and a pause.
        /// Ends healthy and idle. Events are spaced widely, so nothing in it depends on single-frame timing.
        /// </summary>
        public static TestRig ScriptedSession()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100f, 100f));
            rig.Run(0.25);
            rig.Send(HapticEvent.ParryPerfect(1));
            rig.Run(0.5);
            rig.Send(HapticEvent.ParryImprecise(2));
            rig.Run(0.5);
            rig.Send(HapticEvent.Damage(12f, 88f, 100f, 3));
            rig.Run(0.6);
            rig.Send(HapticEvent.ParryableImpact(4, ImpactFlags.Parryable | ImpactFlags.FacingOk));   // hit by a parryable attack...
            rig.Run(0.05);
            rig.Send(HapticEvent.ParryPressed());                                                     // ...and the press comes 50 ms too late
            rig.Run(0.6);
            rig.Send(HapticEvent.ParryLate(5));
            rig.Run(0.6);
            rig.EveryFrame = _ => rig.Send(HapticEvent.TalismanPrepare());
            rig.Run(0.8);
            rig.EveryFrame = null;
            rig.Send(HapticEvent.TalismanDetonated());
            rig.Run(0.6);
            rig.Send(HapticEvent.NativeRumble(0.4f, 0.2f, 0.3f));
            rig.Run(0.8);
            rig.Send(HapticEvent.Damage(70f, 18f, 100f, 6));       // down to 18%: the alert comes on
            rig.Run(1.0);
            rig.Send(HapticEvent.Health(60f, 100f));
            rig.Run(0.3);
            double chargeStart = rig.Clock.Now;
            rig.EveryFrame = now => rig.Send(HapticEvent.ChargeProgress(TriggerSide.Right, (float)Math.Min(1.0, (now - chargeStart) / 0.5)));
            rig.Run(0.6);
            rig.EveryFrame = null;
            rig.Send(HapticEvent.ChargeEnded());
            rig.Run(0.3);
            rig.Send(HapticEvent.Death());
            rig.Run(1.0);
            rig.Send(HapticEvent.Revive(100f, 100f));
            rig.Run(0.3);
            rig.Send(HapticEvent.Suspend(SuspendReason.Paused));
            rig.Run(0.2);
            rig.Send(HapticEvent.ParryPerfect(7));                 // while paused: dropped
            rig.Run(0.2);
            rig.Send(HapticEvent.Resume(100f, 100f));
            rig.Run(0.3);
            rig.Send(HapticEvent.ParryPerfect(8));
            rig.Run(1.0);
            return rig;
        }

        /// <summary>A rig with a parry, the low-health alert, a talisman preparation and a charge all active.</summary>
        public static TestRig BusyRig()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(10, 100));
            rig.Send(HapticEvent.ParryImprecise(1));
            rig.EveryFrame = _ =>
            {
                rig.Send(HapticEvent.TalismanPrepare(0.9f));
                rig.Send(HapticEvent.ChargeProgress(TriggerSide.Right, 0.8f));
            };
            rig.Run(0.1);
            Assert.True(rig.Output.IsRumbling);
            Assert.True(rig.Output.LightbarOverridden);
            Assert.True(rig.Output.RightTriggerStrength > 0f);
            Assert.True(rig.Engine.IsCharging);
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            return rig;
        }
    }

    /// <summary>A clock a test can move in any direction (the engine's contract says it never goes back; reality may differ).</summary>
    internal sealed class LifecycleClock : IHapticClock
    {
        public double Now { get; set; }
    }

    /// <summary>
    /// A controller that can misbehave on purpose: throw from any member, or answer any call with any status.
    /// Records every attempt, and tracks the state a real controller would be left in (only accepted calls change it).
    /// </summary>
    internal sealed class LifecycleScriptedOutput : IHapticOutput
    {
        private readonly IHapticClock _clock;

        /// <summary>Every attempt, with the status that was answered (Failed when the call threw).</summary>
        public readonly List<OutputCall> Calls = new List<OutputCall>();

        public OutputCapabilities Caps = OutputCapabilities.Rumble | OutputCapabilities.Lightbar | OutputCapabilities.Triggers;
        public bool ThrowFromName;
        public bool ThrowFromCapabilities;
        /// <summary>Decides, per attempt, whether the call throws.</summary>
        public Func<OutputCall, bool>? Throws;
        /// <summary>Decides, per attempt, what the call answers (Sent when null).</summary>
        public Func<OutputCall, OutputStatus>? Answers;
        public int Thrown;

        public float Low;
        public float High;
        public bool LightbarOverridden;
        public float LeftTrigger;
        public float RightTrigger;

        public LifecycleScriptedOutput(IHapticClock clock)
        {
            _clock = clock;
        }

        public bool IsRumbling { get { return Low > 0f || High > 0f; } }
        public bool IsNeutral { get { return !IsRumbling && !LightbarOverridden && LeftTrigger <= 0f && RightTrigger <= 0f; } }

        public string Name
        {
            get
            {
                if (ThrowFromName) throw new InvalidOperationException("boom: Name");
                return "scripted";
            }
        }

        public OutputCapabilities Capabilities
        {
            get
            {
                if (ThrowFromCapabilities) throw new InvalidOperationException("boom: Capabilities");
                return Caps;
            }
        }

        public List<OutputCall> CallsOf(OutputCallKind kind)
        {
            return Calls.Where(c => c.Kind == kind).ToList();
        }

        private OutputStatus Handle(OutputCallKind kind, float a, float b, float c, TriggerSide side)
        {
            var call = new OutputCall { Time = _clock.Now, Kind = kind, A = a, B = b, C = c, Side = side, Status = OutputStatus.Sent };
            if (Throws != null && Throws(call))
            {
                call.Status = OutputStatus.Failed;
                Calls.Add(call);
                Thrown++;
                throw new InvalidOperationException("boom: " + kind);
            }
            if (Answers != null) call.Status = Answers(call);
            Calls.Add(call);
            return call.Status;
        }

        public OutputStatus SetRumble(float lowFrequency, float highFrequency)
        {
            OutputStatus s = Handle(OutputCallKind.Rumble, lowFrequency, highFrequency, 0f, TriggerSide.Left);
            if (s == OutputStatus.Sent) { Low = lowFrequency; High = highFrequency; }
            return s;
        }

        public OutputStatus SetLightbar(byte red, byte green, byte blue)
        {
            OutputStatus s = Handle(OutputCallKind.Lightbar, red, green, blue, TriggerSide.Left);
            if (s == OutputStatus.Sent) LightbarOverridden = true;
            return s;
        }

        public OutputStatus RestoreLightbar()
        {
            OutputStatus s = Handle(OutputCallKind.LightbarRestore, 0f, 0f, 0f, TriggerSide.Left);
            if (s == OutputStatus.Sent) LightbarOverridden = false;
            return s;
        }

        public OutputStatus SetTriggerResistance(TriggerSide side, float startPosition, float strength)
        {
            OutputStatus s = Handle(OutputCallKind.Trigger, startPosition, strength, 0f, side);
            if (s == OutputStatus.Sent)
            {
                if (side == TriggerSide.Left) LeftTrigger = strength; else RightTrigger = strength;
            }
            return s;
        }

        public OutputStatus ClearTrigger(TriggerSide side)
        {
            OutputStatus s = Handle(OutputCallKind.TriggerClear, 0f, 0f, 0f, side);
            if (s == OutputStatus.Sent)
            {
                if (side == TriggerSide.Left) LeftTrigger = 0f; else RightTrigger = 0f;
            }
            return s;
        }
    }

    /// <summary>Like <see cref="TestRig"/>, but with the movable clock and the misbehaving controller above.</summary>
    internal sealed class LifecycleBench
    {
        public readonly LifecycleClock Clock;
        public readonly LifecycleScriptedOutput Output;
        public readonly MemoryHapticLog Log = new MemoryHapticLog();
        public readonly HapticSettings Settings = new HapticSettings();
        public readonly HapticEngine Engine;

        /// <summary>Extra work to run every frame before the engine tick.</summary>
        public Action? EveryFrame;

        public LifecycleBench(double startTime = 0.0, OutputCapabilities caps = OutputCapabilities.Rumble | OutputCapabilities.Lightbar | OutputCapabilities.Triggers)
        {
            Clock = new LifecycleClock { Now = startTime };
            Output = new LifecycleScriptedOutput(Clock) { Caps = caps };
            Engine = new HapticEngine(Clock, Output, Settings, Log);
            Engine.Tick();
        }

        public void Send(HapticEvent e)
        {
            Engine.Submit(e);
        }

        public void Run(double seconds)
        {
            double end = Clock.Now + seconds;
            while (Clock.Now < end - 1e-9)
            {
                Clock.Now += LifecycleUtil.Frame;
                if (EveryFrame != null) EveryFrame();
                Engine.Tick();
            }
        }

        public List<OutputCall> Rumble
        {
            get { return Output.CallsOf(OutputCallKind.Rumble); }
        }

        public List<HapticLogRecord> Errors
        {
            get { return Log.OfType(HapticLogRecord.TypeError); }
        }

        public string? LastStatus(string eventName)
        {
            return Log.Records.Last(r => r.Type == HapticLogRecord.TypeEvent && r.Name == eventName).Status;
        }

        /// <summary>
        /// About three seconds of play that use every channel and every lifecycle transition. Ends alive, resumed,
        /// outside the demo, with real health at 10% (the alert on) and nothing else active.
        /// </summary>
        public void Storyboard()
        {
            Send(HapticEvent.Health(10f, 100f));
            Send(HapticEvent.ParryImprecise(1));
            EveryFrame = () =>
            {
                Send(HapticEvent.TalismanPrepare(0.5f));
                Send(HapticEvent.ChargeProgress(TriggerSide.Right, 0.7f));
            };
            Run(0.3);
            Send(HapticEvent.Damage(20f, 5f, 100f, 2));
            Run(0.2);
            EveryFrame = null;
            Send(HapticEvent.TalismanDetonated());
            Send(HapticEvent.ChargeEnded());
            Run(0.3);
            Send(HapticEvent.NativeRumble(0.5f, 0.5f, 0.2f));
            Run(0.4);
            Send(HapticEvent.ParryLate(3));
            Run(0.2);
            Send(HapticEvent.Death());
            Run(0.3);
            Send(HapticEvent.Revive(10f, 100f));
            EveryFrame = () => Send(HapticEvent.ChargeProgress(TriggerSide.Left, 0.4f));
            Run(0.3);
            Send(HapticEvent.Suspend(SuspendReason.Paused));
            Run(0.3);
            Send(HapticEvent.Resume());
            Run(0.3);
            EveryFrame = null;
            Send(HapticEvent.DemoBegin());
            Send(HapticEvent.ParryPerfect(4).AsSimulated());
            Send(HapticEvent.Health(10f, 100f).AsSimulated());
            Run(0.2);
            Send(HapticEvent.DemoEnd());
            Run(0.2);
        }
    }

    // =====================================================================================
    //  Death and revive
    // =====================================================================================

    public class LifecycleDeathReviveTests
    {
        private const double Frame = LifecycleUtil.Frame;
        private const double Eps = LifecycleUtil.Eps;

        [Fact]
        public void Death_IsOneDecreasingEnvelope_ThatEndsWithinItsDuration()
        {
            var rig = new TestRig();
            double t0 = rig.Clock.Now;
            rig.Send(HapticEvent.Death());
            Assert.Equal(EffectKind.Death, rig.Engine.CurrentEffect);
            rig.Run(3.0);

            var bursts = rig.RumbleBursts();
            Assert.Single(bursts);
            double duration = rig.Settings.Death.DurationMs / 1000.0;
            Assert.True(bursts[0].Start <= t0 + Frame + Eps, "death must start on the first tick");
            Assert.True(bursts[0].End <= t0 + duration + Frame + Eps, "death must end no later than its duration plus one frame, ended at " + LifecycleUtil.F(bursts[0].End));
            Assert.True(bursts[0].End - bursts[0].Start >= duration - 0.1, "death was cut short: " + LifecycleUtil.F(bursts[0].End - bursts[0].Start));

            var on = rig.Rumble.Where(LifecycleUtil.IsOn).ToList();
            Assert.True(on.Count > 20, "expected a smooth envelope, got " + LifecycleUtil.F(on.Count) + " steps");
            Assert.InRange(on[0].A, 0.80f, rig.Settings.Death.StartIntensity + LifecycleUtil.Tol);
            Assert.InRange(on[0].B, 0.30f, rig.Settings.Death.StartIntensity * rig.Settings.Death.HighRatio + LifecycleUtil.Tol);
            LifecycleUtil.AssertNonIncreasing(on);
            Assert.All(on, c => Assert.True(c.A <= rig.Settings.MaxRumble + 1e-6f && c.B <= rig.Settings.MaxRumble + 1e-6f));
            Assert.True(on.Last().A <= 0.05f, "the envelope must fade to (almost) nothing before stopping");

            // Guaranteed end: an explicit zero is the last thing sent, and nothing owns the motors any more.
            Assert.True(LifecycleUtil.IsZeroRumble(rig.Rumble.Last()));
            Assert.False(rig.Output.IsRumbling);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.Equal(new[] { "start", "end: finished" }, rig.Effects("Death").Select(r => r.Text).ToArray());
        }

        [Fact]
        public void Death_WithMasterIntensityAboveOne_StaysCapped_AndNeverIncreases()
        {
            var rig = new TestRig();
            rig.Settings.MasterIntensity = 2f;
            rig.Send(HapticEvent.Death());
            rig.Run(2.0);

            var on = rig.Rumble.Where(LifecycleUtil.IsOn).ToList();
            Assert.NotEmpty(on);
            Assert.Equal(rig.Settings.MaxRumble, on[0].A, 3);
            Assert.All(on, c => Assert.True(c.A <= rig.Settings.MaxRumble + 1e-6f && c.B <= rig.Settings.MaxRumble + 1e-6f, c.ToString()));
            LifecycleUtil.AssertNonIncreasing(on);
            Assert.Single(rig.RumbleBursts());
            Assert.True(rig.RumbleBursts()[0].End <= 0.65 + Frame + Eps);
            Assert.False(rig.Output.IsRumbling);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Death_LongerThanMaxEffectMs_IsCutAtMaxEffectMs(bool sanitize)
        {
            var rig = new TestRig();
            rig.Settings.Death.DurationMs = 60000;
            if (sanitize)
            {
                rig.Settings.Sanitize();
                Assert.Equal(rig.Settings.MaxEffectMs, rig.Settings.Death.DurationMs);
            }
            rig.Send(HapticEvent.Death());
            rig.Run(4.0);

            double limit = rig.Settings.MaxEffectMs / 1000.0 + Frame + Eps;
            Assert.Single(rig.RumbleBursts());
            Assert.True(rig.RumbleBursts()[0].End <= limit, "death ended at " + LifecycleUtil.F(rig.RumbleBursts()[0].End));
            Assert.DoesNotContain(LifecycleUtil.After(rig, limit), LifecycleUtil.IsOn);
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void Death_ClearsEveryOtherEffect_AndTheCharge()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100, 100));
            rig.Send(HapticEvent.ParryImprecise(1));
            rig.Send(HapticEvent.Damage(30, 70, 100, 2));
            rig.EveryFrame = _ =>
            {
                rig.Send(HapticEvent.TalismanPrepare(0.5f));
                rig.Send(HapticEvent.ChargeProgress(TriggerSide.Right, 0.8f));
            };
            rig.Run(0.1);
            Assert.True(rig.Output.IsRumbling);
            Assert.True(rig.Output.RightTriggerStrength > 0f);
            Assert.True(rig.Engine.IsCharging);

            rig.EveryFrame = null;
            double tDeath = rig.Clock.Now;
            int before = rig.Output.Calls.Count;
            rig.Send(HapticEvent.Death());

            // Immediately: charge gone, trigger released, death owns the motors.
            Assert.False(rig.Engine.IsCharging);
            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            Assert.Contains(LifecycleUtil.Since(rig, before), c => c.Kind == OutputCallKind.TriggerClear && c.Side == TriggerSide.Right && c.Time == tDeath);
            Assert.Equal(EffectKind.Death, rig.Engine.CurrentEffect);
            Assert.Contains(rig.Effects("ParryImprecise"), r => r.Text == "end: death");
            Assert.Contains(rig.Effects("Damage"), r => r.Text == "end: death");
            Assert.Contains(rig.Effects("TalismanPrepare"), r => r.Text == "end: death");

            rig.Run(3.0);

            // From the death on, only the death envelope reaches the motors.
            var on = LifecycleUtil.After(rig, tDeath).Where(LifecycleUtil.IsOn).ToList();
            Assert.NotEmpty(on);
            Assert.InRange(on[0].A, 0.80f, 0.85f + LifecycleUtil.Tol);
            LifecycleUtil.AssertNonIncreasing(on);
            Assert.True(on.Last().Time < tDeath + 0.65 + Eps);
            Assert.DoesNotContain(LifecycleUtil.After(rig, tDeath), c => c.Kind == OutputCallKind.Trigger);
            Assert.True(rig.Output.IsNeutral);
        }

        [Fact]
        public void Death_TurnsOffTheLowHealthAlert_AndRestoresTheLightbar()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(10, 100));
            rig.Run(0.5);
            Assert.True(rig.Output.LightbarOverridden);

            double tDeath = rig.Clock.Now;
            rig.Send(HapticEvent.Death());
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.False(rig.Output.LightbarOverridden);
            Assert.Contains(rig.Output.Calls, c => c.Kind == OutputCallKind.LightbarRestore && c.Time == tDeath);

            rig.Run(3.0);
            Assert.DoesNotContain(LifecycleUtil.After(rig, tDeath), c => c.Kind == OutputCallKind.Lightbar);
            Assert.True(rig.Output.IsNeutral);
        }

        [Fact]
        public void SecondDeath_IsADuplicate_AndDoesNotRestartTheEnvelope()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Death());
            rig.Run(0.3);
            rig.Send(HapticEvent.Death());
            Assert.Equal("duplicate", LifecycleUtil.LastStatus(rig, "Death"));
            rig.Run(1.7);
            rig.Send(HapticEvent.Death());
            Assert.Equal("duplicate", LifecycleUtil.LastStatus(rig, "Death"));
            rig.Run(2.0);

            Assert.Equal(new[] { "ok", "duplicate", "duplicate" }, rig.Events("Death").Select(r => r.Status).ToArray());
            Assert.Single(rig.Effects("Death"), r => r.Text == "start");
            Assert.Single(rig.RumbleBursts());
            Assert.True(rig.RumbleBursts()[0].End <= 0.65 + Frame + Eps);
            LifecycleUtil.AssertNonIncreasing(rig.Rumble.Where(LifecycleUtil.IsOn).ToList());
        }

        [Fact]
        public void EventsWhileDead_AreIgnored()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100, 100));
            rig.Send(HapticEvent.Death());
            rig.Run(1.0);
            Assert.False(rig.Output.IsRumbling);
            double t = rig.Clock.Now;

            rig.Send(HapticEvent.ParryPerfect(1));
            rig.Send(HapticEvent.ParryImprecise(2));
            rig.Send(HapticEvent.ParryLate(3));
            rig.Send(HapticEvent.Damage(90, 10, 100, 4));
            rig.Send(HapticEvent.TalismanPrepare());
            rig.Send(HapticEvent.TalismanDetonated());
            rig.Send(HapticEvent.ChargeProgress(TriggerSide.Right, 0.9f));
            foreach (string name in new[] { "ParryPerfect", "ParryImprecise", "ParryLate", "Damage", "TalismanPrepare", "TalismanDetonated", "ChargeProgress" })
            {
                Assert.Equal("dead", LifecycleUtil.LastStatus(rig, name));
            }

            // The late-parry heuristic is also mute: impact, then a press 50 ms later.
            rig.Send(HapticEvent.ParryableImpact(5, ImpactFlags.Parryable | ImpactFlags.FacingOk));
            rig.Run(0.05);
            rig.Send(HapticEvent.ParryPressed());
            Assert.Equal("dead", LifecycleUtil.LastStatus(rig, "ParryPressed"));

            rig.EveryFrame = _ =>
            {
                rig.Send(HapticEvent.TalismanPrepare());
                rig.Send(HapticEvent.ChargeProgress(TriggerSide.Left, 1f));
            };
            rig.Run(1.0);

            var after = LifecycleUtil.After(rig, t - 0.001);
            Assert.DoesNotContain(after, LifecycleUtil.IsOn);
            Assert.DoesNotContain(after, c => c.Kind == OutputCallKind.Trigger || c.Kind == OutputCallKind.Lightbar);
            Assert.False(rig.Engine.IsCharging);
            Assert.False(rig.Engine.IsLowHealthAlertActive);   // health 10% was reported, but the player is dead
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.Equal(new[] { "Death" }, LifecycleUtil.EffectStarts(rig.Log.Records).ToArray());
        }

        [Fact]
        public void Death_Disabled_PlaysNothing_ButStillClearsEffects_AndIgnoresEvents()
        {
            var rig = new TestRig();
            rig.Settings.Death.Enabled = false;
            rig.Send(HapticEvent.Health(100, 100));
            rig.Send(HapticEvent.ParryImprecise(1));
            rig.Run(0.05);
            double tDeath = rig.Clock.Now;
            rig.Send(HapticEvent.Death());
            Assert.Equal("disabled", LifecycleUtil.LastStatus(rig, "Death"));
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            rig.Send(HapticEvent.ParryPerfect(2));
            Assert.Equal("dead", LifecycleUtil.LastStatus(rig, "ParryPerfect"));
            rig.Run(1.0);

            Assert.DoesNotContain(LifecycleUtil.After(rig, tDeath), LifecycleUtil.IsOn);
            Assert.True(LifecycleUtil.After(rig, tDeath).First(c => c.Kind == OutputCallKind.Rumble).Time <= tDeath + Frame + Eps);
            Assert.False(rig.Output.IsRumbling);
            Assert.DoesNotContain(rig.Effects("Death"), r => r.Text == "start");
        }

        [Fact]
        public void Revive_EndsResidualEffects_SendsZero_AndReevaluatesHealth()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100, 100));
            rig.Send(HapticEvent.Death());
            rig.Run(0.2);
            Assert.True(rig.Output.IsRumbling);
            Assert.Equal(EffectKind.Death, rig.Engine.CurrentEffect);

            double tRevive = rig.Clock.Now;
            int before = rig.Output.Calls.Count;
            rig.Send(HapticEvent.Revive(20, 100));

            // The stop is sent by the event itself, not one frame later.
            Assert.False(rig.Output.IsRumbling);
            Assert.Contains(LifecycleUtil.Since(rig, before), c => LifecycleUtil.IsZeroRumble(c) && c.Time == tRevive);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.Contains(rig.Effects("Death"), r => r.Text == "end: revive");
            Assert.Contains(LifecycleUtil.States(rig, "life"), r => r.Text == "revive");

            // Health is evaluated again with the values of the revive: 20% is low.
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            rig.Run(0.1);
            Assert.True(rig.Output.LightbarOverridden);
            Assert.DoesNotContain(LifecycleUtil.Since(rig, before), LifecycleUtil.IsOn);

            // Alive again: effects play.
            rig.Send(HapticEvent.ParryPerfect(9));
            Assert.Equal("ok", LifecycleUtil.LastStatus(rig, "ParryPerfect"));
            rig.Run(0.02);
            Assert.True(rig.Output.IsRumbling);
        }

        [Fact]
        public void Revive_WithHealthyValues_LeavesTheAlertOff()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(10, 100));
            rig.Run(0.3);
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            rig.Send(HapticEvent.Death());
            rig.Run(1.0);
            double tRevive = rig.Clock.Now;
            rig.Send(HapticEvent.Revive(100, 100));
            rig.Run(1.0);

            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.False(rig.Output.LightbarOverridden);
            Assert.DoesNotContain(LifecycleUtil.From(rig, tRevive), c => c.Kind == OutputCallKind.Lightbar);
            Assert.True(rig.Output.IsNeutral);
        }

        [Fact]
        public void Revive_ClearsEffectsThatStartedBeforeIt_EvenWithoutADeath()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100, 100));
            rig.Send(HapticEvent.ParryImprecise(1));
            rig.Send(HapticEvent.Damage(30, 70, 100, 2));
            rig.EveryFrame = _ => rig.Send(HapticEvent.ChargeProgress(TriggerSide.Left, 1f));
            rig.Run(0.08);
            Assert.True(rig.Output.IsRumbling);
            Assert.True(rig.Output.LeftTriggerStrength > 0f);
            rig.EveryFrame = null;

            int before = rig.Output.Calls.Count;
            rig.Send(HapticEvent.Revive(100, 100));
            Assert.True(rig.Output.IsNeutral);
            Assert.False(rig.Engine.IsCharging);
            rig.Run(1.0);
            Assert.DoesNotContain(LifecycleUtil.Since(rig, before), LifecycleUtil.IsOn);
        }

        [Fact]
        public void HealthAboveZero_RevivesImplicitly_OnlyAfterImplicitReviveMs()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100, 100));
            rig.Send(HapticEvent.Death());
            rig.Run(1.0);

            rig.Send(HapticEvent.Health(50, 100));     // 1.0 s after death: too early
            rig.Send(HapticEvent.ParryPerfect(1));
            Assert.Equal("dead", LifecycleUtil.LastStatus(rig, "ParryPerfect"));
            Assert.Empty(LifecycleUtil.States(rig, "life"));

            rig.Run(1.1);
            rig.Send(HapticEvent.Health(0, 100));      // 2.1 s after death but still zero health: not a revive
            rig.Send(HapticEvent.ParryPerfect(2));
            Assert.Equal("dead", LifecycleUtil.LastStatus(rig, "ParryPerfect"));

            rig.Send(HapticEvent.Health(20, 100));     // above zero and late enough
            Assert.Single(LifecycleUtil.States(rig, "life"), r => r.Text == "implicit revive");
            Assert.True(rig.Engine.IsLowHealthAlertActive);   // re-evaluated with the new health
            rig.Send(HapticEvent.ParryPerfect(3));
            Assert.Equal("ok", LifecycleUtil.LastStatus(rig, "ParryPerfect"));
            rig.Run(0.02);
            Assert.True(rig.Output.IsRumbling);
        }

        [Fact]
        public void ImplicitRevive_CanBeDisabled()
        {
            var rig = new TestRig();
            rig.Settings.Death.ImplicitReviveMs = 0;
            rig.Send(HapticEvent.Death());
            rig.Run(5.0);
            rig.Send(HapticEvent.Health(80, 100));
            rig.Send(HapticEvent.ParryPerfect(1));
            Assert.Equal("dead", LifecycleUtil.LastStatus(rig, "ParryPerfect"));
            Assert.Empty(LifecycleUtil.States(rig, "life"));

            rig.Send(HapticEvent.Revive());
            rig.Send(HapticEvent.ParryPerfect(2));
            Assert.Equal("ok", LifecycleUtil.LastStatus(rig, "ParryPerfect"));
        }
    }

    public class LifecycleSuspendResumeTests
    {
        private const double Frame = LifecycleUtil.Frame;
        private const double Eps = LifecycleUtil.Eps;

        public static IEnumerable<object[]> Reasons()
        {
            foreach (SuspendReason reason in Enum.GetValues(typeof(SuspendReason)))
            {
                yield return new object[] { reason };
            }
        }

        [Theory]
        [MemberData(nameof(Reasons))]
        public void Suspend_SilencesRestoresAndClears_Immediately(SuspendReason reason)
        {
            TestRig rig = LifecycleUtil.BusyRig();
            rig.EveryFrame = null;
            double t = rig.Clock.Now;
            int before = rig.Output.Calls.Count;

            rig.Send(HapticEvent.Suspend(reason));

            // Everything is given back by the event itself, at the very same instant.
            var calls = LifecycleUtil.Since(rig, before);
            Assert.All(calls, c => Assert.Equal(t, c.Time));
            Assert.Contains(calls, LifecycleUtil.IsZeroRumble);
            Assert.Contains(calls, c => c.Kind == OutputCallKind.LightbarRestore);
            Assert.Contains(calls, c => c.Kind == OutputCallKind.TriggerClear && c.Side == TriggerSide.Right);
            Assert.DoesNotContain(calls, c => LifecycleUtil.IsOn(c) || c.Kind == OutputCallKind.Lightbar || c.Kind == OutputCallKind.Trigger);
            Assert.True(rig.Output.IsNeutral);

            Assert.True(rig.Engine.IsSuspended);
            Assert.Equal(reason, rig.Engine.SuspendedBecause);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.False(rig.Engine.IsCharging);
            Assert.Single(LifecycleUtil.States(rig, "suspended"), r => r.Text == reason.ToString());
            Assert.Contains(rig.Effects("ParryImprecise"), r => r.Text == "end: suspended");
            Assert.Contains(rig.Effects("TalismanPrepare"), r => r.Text == "end: suspended");

            // And it stays that way while the game keeps ticking.
            rig.Run(1.5);
            Assert.True(rig.Output.IsNeutral);
            var later = LifecycleUtil.After(rig, t);
            Assert.DoesNotContain(later, c => LifecycleUtil.IsOn(c) || c.Kind == OutputCallKind.Lightbar || c.Kind == OutputCallKind.Trigger);
        }

        [Fact]
        public void Suspend_WhenAlreadySilent_StillForcesAZero_AndConfirmsItOnce()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100, 100));
            rig.Run(0.5);
            int rumbleBefore = rig.Rumble.Count;
            double t = rig.Clock.Now;

            rig.Send(HapticEvent.Suspend(SuspendReason.Paused));
            Assert.Equal(rumbleBefore + 1, rig.Rumble.Count);
            Assert.True(LifecycleUtil.IsZeroRumble(rig.Rumble.Last()));
            Assert.Equal(t, rig.Rumble.Last().Time);

            rig.Run(3.0);
            // One more zero after ZeroConfirmMs, then nothing else, ever.
            Assert.Equal(rumbleBefore + 2, rig.Rumble.Count);
            OutputCall confirm = rig.Rumble.Last();
            Assert.True(LifecycleUtil.IsZeroRumble(confirm));
            double expected = t + rig.Settings.ZeroConfirmMs / 1000.0;
            Assert.InRange(confirm.Time, expected - Eps, expected + Frame + Eps);

            // Nothing was owned, so nothing else is touched.
            Assert.DoesNotContain(rig.Output.Calls, c => c.Kind == OutputCallKind.LightbarRestore || c.Kind == OutputCallKind.TriggerClear);
        }

        [Fact]
        public void EventsWhileSuspended_AreDropped()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100, 100));
            rig.Send(HapticEvent.Suspend(SuspendReason.FocusLost));
            double t = rig.Clock.Now;
            int logBefore = rig.Log.Records.Count;

            rig.Send(HapticEvent.ParryPerfect(1));
            rig.Send(HapticEvent.ParryImprecise(2));
            rig.Send(HapticEvent.ParryLate(3));
            rig.Send(HapticEvent.Damage(30, 70, 100, 4));
            rig.Send(HapticEvent.TalismanDetonated());
            rig.Send(HapticEvent.NativeRumble(1f, 1f, 1f));
            rig.Send(HapticEvent.ParryableImpact(5, ImpactFlags.Parryable | ImpactFlags.FacingOk));
            rig.Send(HapticEvent.ParryPressed());
            rig.EveryFrame = _ =>
            {
                rig.Send(HapticEvent.TalismanPrepare());
                rig.Send(HapticEvent.ChargeProgress(TriggerSide.Right, 1f));
            };
            rig.Run(1.0);

            var eventsDuring = rig.Log.Records.Skip(logBefore).Where(r => r.Type == HapticLogRecord.TypeEvent).ToList();
            Assert.True(eventsDuring.Count >= 10);
            Assert.All(eventsDuring, r => Assert.Equal("suspended", r.Status));
            Assert.DoesNotContain(rig.Log.Records.Skip(logBefore), r => r.Type == HapticLogRecord.TypeEffect);

            var after = LifecycleUtil.After(rig, t);
            Assert.DoesNotContain(after, c => LifecycleUtil.IsOn(c) || c.Kind == OutputCallKind.Trigger || c.Kind == OutputCallKind.Lightbar);
            Assert.False(rig.Engine.IsCharging);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.True(rig.Output.IsNeutral);
        }

        [Fact]
        public void HealthIsTrackedWhileSuspended_AndTheAlertReturnsOnResume()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100, 100));
            rig.Send(HapticEvent.Suspend(SuspendReason.Paused));
            rig.Send(HapticEvent.Health(10, 100));
            rig.Run(0.5);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.DoesNotContain(rig.Output.Calls, c => c.Kind == OutputCallKind.Lightbar);

            rig.Send(HapticEvent.Resume());
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            rig.Run(0.1);
            Assert.True(rig.Output.LightbarOverridden);
            Assert.DoesNotContain(rig.Output.Calls, LifecycleUtil.IsOn);   // low health never rumbles
        }

        [Fact]
        public void DamageWhileSuspended_UpdatesHealth_ButIsNeverFelt()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100, 100));
            rig.Send(HapticEvent.Suspend(SuspendReason.SceneChange));
            rig.Send(HapticEvent.Damage(85, 15, 100, 7));
            rig.Run(0.02);
            rig.Send(HapticEvent.Resume());
            rig.Run(1.0);

            Assert.True(rig.Engine.IsLowHealthAlertActive);
            Assert.True(rig.Output.LightbarOverridden);
            Assert.DoesNotContain(rig.Output.Calls, LifecycleUtil.IsOn);
            Assert.Empty(LifecycleUtil.EffectStarts(rig.Log.Records));
        }

        [Fact]
        public void HealthRecoveredWhileSuspended_KeepsTheAlertOffOnResume()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(10, 100));
            rig.Run(0.3);
            Assert.True(rig.Output.LightbarOverridden);
            rig.Send(HapticEvent.Suspend(SuspendReason.Paused));
            Assert.False(rig.Output.LightbarOverridden);
            double t = rig.Clock.Now;
            rig.Send(HapticEvent.Health(90, 100));
            rig.Run(0.3);
            rig.Send(HapticEvent.Resume());
            rig.Run(1.0);

            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.DoesNotContain(LifecycleUtil.After(rig, t), c => c.Kind == OutputCallKind.Lightbar);
            Assert.True(rig.Output.IsNeutral);
        }

        [Fact]
        public void DeathAndReviveAreTrackedWhileSuspended()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100, 100));
            rig.Send(HapticEvent.Suspend(SuspendReason.Paused));
            rig.Send(HapticEvent.Death());
            rig.Run(0.1);
            rig.Send(HapticEvent.Resume());
            rig.Send(HapticEvent.ParryPerfect(1));
            Assert.Equal("dead", LifecycleUtil.LastStatus(rig, "ParryPerfect"));
            rig.Run(1.0);
            Assert.DoesNotContain(rig.Output.Calls, LifecycleUtil.IsOn);   // the death that happened while suspended is not replayed
            Assert.DoesNotContain(rig.Effects("Death"), r => r.Text == "start");

            rig.Send(HapticEvent.Suspend(SuspendReason.Paused));
            rig.Send(HapticEvent.Revive(100, 100));
            rig.Send(HapticEvent.Resume());
            rig.Send(HapticEvent.ParryPerfect(2));
            Assert.Equal("ok", LifecycleUtil.LastStatus(rig, "ParryPerfect"));
            rig.Run(0.02);
            Assert.True(rig.Output.IsRumbling);
        }

        [Fact]
        public void Resume_DoesNotReplay_AnythingFromBeforeOrDuringTheSuspension()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100, 100));
            rig.Send(HapticEvent.ParryImprecise(1));        // 230 ms
            rig.Send(HapticEvent.Damage(30, 70, 100, 2));   // 320 ms
            rig.Run(0.02);
            Assert.True(rig.Output.IsRumbling);

            rig.Send(HapticEvent.Suspend(SuspendReason.Paused));
            int before = rig.Output.Calls.Count;
            int logBefore = rig.Log.Records.Count;
            rig.Send(HapticEvent.ParryPerfect(3));
            rig.Send(HapticEvent.Damage(20, 50, 100, 4));
            rig.Send(HapticEvent.ParryLate(5));
            rig.Send(HapticEvent.TalismanDetonated());
            rig.Run(0.03);

            // Back after 30 ms: every one of those effects would still be audible if it had survived.
            rig.Send(HapticEvent.Resume());
            Assert.False(rig.Engine.IsSuspended);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            rig.Run(2.0);

            Assert.DoesNotContain(LifecycleUtil.Since(rig, before), LifecycleUtil.IsOn);
            Assert.DoesNotContain(rig.Log.Records.Skip(logBefore), r => r.Type == HapticLogRecord.TypeEffect && r.Text == "start");
            Assert.True(rig.Output.IsNeutral);
        }

        [Fact]
        public void LateParryEvidence_DoesNotSurviveASuspension()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100, 100));
            rig.Run(1.0);
            rig.Send(HapticEvent.ParryableImpact(1, ImpactFlags.Parryable | ImpactFlags.FacingOk));
            rig.Run(0.02);
            rig.Send(HapticEvent.Suspend(SuspendReason.FocusLost));
            rig.Run(0.03);
            rig.Send(HapticEvent.Resume());
            rig.Run(0.03);
            rig.Send(HapticEvent.ParryPressed());   // 80 ms after the impact: inside the window, but the evidence is stale
            rig.Run(1.0);

            Assert.NotEqual("ok", LifecycleUtil.LastStatus(rig, "ParryPressed"));
            Assert.DoesNotContain(rig.Output.Calls, LifecycleUtil.IsOn);
            Assert.Empty(rig.Effects("ParryLate"));
        }

        [Fact]
        public void Resume_SendsTheRumbleStateAgain_FromScratch()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100, 100));
            rig.Send(HapticEvent.Suspend(SuspendReason.Disconnected));
            rig.Run(1.0);   // long enough for the zero-confirm to be out of the way
            int rumbleBefore = rig.Rumble.Count;

            rig.Send(HapticEvent.Resume());
            double t = rig.Clock.Now;
            rig.Run(Frame);

            // The controller may be a new one: silence is stated again on the first tick even though nothing changed.
            Assert.Equal(rumbleBefore + 1, rig.Rumble.Count);
            Assert.True(LifecycleUtil.IsZeroRumble(rig.Rumble.Last()));
            Assert.InRange(rig.Rumble.Last().Time, t, t + Frame + Eps);
            rig.Run(2.0);
            Assert.Equal(rumbleBefore + 1, rig.Rumble.Count);
            Assert.Single(LifecycleUtil.States(rig, "suspended"), r => r.Text == "resumed");
        }

        [Fact]
        public void Resume_RecomputesContinuousState_ChargeAndPreparationStartOver()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100, 100));
            rig.EveryFrame = _ =>
            {
                rig.Send(HapticEvent.TalismanPrepare());   // time-based ramp
                rig.Send(HapticEvent.ChargeProgress(TriggerSide.Left, 0.5f));
            };
            rig.Run(1.0);
            float rampedLow = rig.Output.Low;
            Assert.True(rampedLow > 0.3f, "preparation should have ramped up, low=" + LifecycleUtil.F(rampedLow));
            Assert.True(rig.Output.LeftTriggerStrength > 0f);

            rig.Send(HapticEvent.Suspend(SuspendReason.Paused));
            Assert.True(rig.Output.IsNeutral);
            rig.Run(0.2);   // still fed every frame: dropped
            Assert.True(rig.Output.IsNeutral);

            int before = rig.Output.Calls.Count;
            rig.Send(HapticEvent.Resume());
            rig.Run(0.1);

            // The trigger resistance is sent again, and the preparation ramps from its start, not from where it was.
            var calls = LifecycleUtil.Since(rig, before);
            Assert.Contains(calls, c => c.Kind == OutputCallKind.Trigger && c.Side == TriggerSide.Left && c.B > 0f);
            OutputCall firstOn = calls.First(LifecycleUtil.IsOn);
            Assert.True(firstOn.A <= rig.Settings.Talisman.PrepareStartIntensity + 0.03f, "preparation resumed at " + LifecycleUtil.F(firstOn.A));
            Assert.True(firstOn.A < rampedLow);
            Assert.Equal(2, rig.Effects("TalismanPrepare").Count(r => r.Text == "start"));
        }

        [Fact]
        public void RepeatedSuspend_IsIdempotent()
        {
            TestRig rig = LifecycleUtil.BusyRig();
            rig.EveryFrame = null;
            rig.Send(HapticEvent.Suspend(SuspendReason.Paused));
            int restoresAfterFirst = rig.Output.CallsOf(OutputCallKind.LightbarRestore).Count;
            int clearsAfterFirst = rig.Output.CallsOf(OutputCallKind.TriggerClear).Count;
            Assert.Equal(1, restoresAfterFirst);

            rig.Run(0.5);
            int before = rig.Output.Calls.Count;
            rig.Send(HapticEvent.Suspend(SuspendReason.FocusLost));
            rig.Send(HapticEvent.Suspend(SuspendReason.Paused));

            Assert.True(rig.Engine.IsSuspended);
            Assert.True(rig.Output.IsNeutral);
            // A repeated suspend may state silence again, but it never turns anything on or restores twice.
            Assert.All(LifecycleUtil.Since(rig, before), c => Assert.True(LifecycleUtil.IsZeroRumble(c), c.ToString()));
            Assert.Equal(restoresAfterFirst, rig.Output.CallsOf(OutputCallKind.LightbarRestore).Count);
            Assert.Equal(clearsAfterFirst, rig.Output.CallsOf(OutputCallKind.TriggerClear).Count);
            Assert.Single(LifecycleUtil.States(rig, "suspended"));

            rig.Run(2.0);
            Assert.True(rig.Output.IsNeutral);
            Assert.DoesNotContain(LifecycleUtil.Since(rig, before), c => !LifecycleUtil.IsZeroRumble(c));

            // Still a working engine afterwards: the alert comes back because health is still 10%.
            rig.Send(HapticEvent.Resume());
            Assert.False(rig.Engine.IsSuspended);
            rig.Run(0.1);
            Assert.True(rig.Output.LightbarOverridden);
        }

        [Fact]
        public void Resume_WithoutSuspend_OnlyUpdatesHealth()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100, 100));
            rig.Send(HapticEvent.ParryImprecise(1));
            rig.Run(0.05);
            Assert.Equal(EffectKind.ParryImprecise, rig.Engine.CurrentEffect);
            int before = rig.Output.Calls.Count;

            rig.Send(HapticEvent.Resume(10, 100));

            Assert.Equal(before, rig.Output.Calls.Count);                          // the event itself sends nothing
            Assert.Equal(EffectKind.ParryImprecise, rig.Engine.CurrentEffect);     // the running effect is untouched
            Assert.False(rig.Engine.IsSuspended);
            Assert.Empty(LifecycleUtil.States(rig, "suspended"));
            Assert.True(rig.Engine.IsLowHealthAlertActive);                        // health was taken from the event
            rig.Run(0.1);
            Assert.True(rig.Output.LightbarOverridden);
            Assert.True(rig.Output.IsRumbling);                                    // imprecise parry (230 ms) still playing

            rig.Send(HapticEvent.Resume());                                        // unknown health: nothing changes
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            rig.Send(HapticEvent.Resume(100, 100));
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.False(rig.Output.LightbarOverridden);
            rig.Run(1.0);
            Assert.Single(rig.RumbleBursts());
            Assert.True(rig.Output.IsNeutral);
        }

        [Fact]
        public void Reconnect_InTheMiddleOfALongEffect_LeavesNoLeftoverPulse_AndResendsOutputs()
        {
            var rig = new TestRig();
            rig.Settings.ParryImprecise.DurationMs = 1000;
            rig.Settings.Sanitize();
            rig.Send(HapticEvent.Health(10, 100));
            rig.Send(HapticEvent.ParryImprecise(1));
            rig.EveryFrame = _ => rig.Send(HapticEvent.ChargeProgress(TriggerSide.Right, 0.7f));
            rig.Run(0.2);
            Assert.Equal(EffectKind.ParryImprecise, rig.Engine.CurrentEffect);
            Assert.True(rig.Output.IsRumbling);
            Assert.True(rig.Output.LightbarOverridden);
            Assert.True(rig.Output.RightTriggerStrength > 0f);

            // The controller disappears 200 ms into a one-second effect.
            rig.Send(HapticEvent.Suspend(SuspendReason.Disconnected));
            Assert.True(rig.Output.IsNeutral);
            double tGone = rig.Clock.Now;
            rig.Run(0.3);
            Assert.DoesNotContain(LifecycleUtil.After(rig, tGone), c => !LifecycleUtil.IsZeroRumble(c));

            // It comes back 300 ms later: half of the effect would still be left.
            int before = rig.Output.Calls.Count;
            double tBack = rig.Clock.Now;
            rig.Send(HapticEvent.Resume());
            rig.Run(1.5);

            var calls = LifecycleUtil.Since(rig, before);
            Assert.DoesNotContain(calls, LifecycleUtil.IsOn);                                   // no leftover pulse
            OutputCall firstRumble = calls.First(c => c.Kind == OutputCallKind.Rumble);
            Assert.True(LifecycleUtil.IsZeroRumble(firstRumble));                               // silence stated again
            Assert.True(firstRumble.Time <= tBack + Frame + Eps);
            OutputCall firstLight = calls.First(c => c.Kind == OutputCallKind.Lightbar);        // alert returns: health is still low
            Assert.True(firstLight.Time <= tBack + Frame + Eps);
            OutputCall firstTrigger = calls.First(c => c.Kind == OutputCallKind.Trigger);       // charge is still being reported
            Assert.Equal(TriggerSide.Right, firstTrigger.Side);
            Assert.True(firstTrigger.Time <= tBack + Frame + Eps);
            Assert.True(rig.Output.LightbarOverridden);
            Assert.True(rig.Output.RightTriggerStrength > 0f);
            Assert.Single(rig.Effects("ParryImprecise"), r => r.Text == "start");
        }

        [Fact]
        public void Disconnect_WhenTheGiveBackCallsFail_KeepsRetryingUntilTheySucceed()
        {
            TestRig rig = LifecycleUtil.BusyRig();
            rig.EveryFrame = null;

            // The controller is already unreachable when the engine is told about it.
            rig.Output.ForcedStatus = OutputStatus.Unavailable;
            rig.Send(HapticEvent.Suspend(SuspendReason.Disconnected));
            Assert.True(rig.Engine.IsSuspended);
            rig.Run(1.0);
            int restoreAttempts = rig.Output.CallsOf(OutputCallKind.LightbarRestore).Count;
            int clearAttempts = rig.Output.CallsOf(OutputCallKind.TriggerClear).Count;
            Assert.True(restoreAttempts >= 2, "lightbar restore should be retried, attempts=" + LifecycleUtil.F(restoreAttempts));
            Assert.True(clearAttempts >= 2, "trigger clear should be retried, attempts=" + LifecycleUtil.F(clearAttempts));
            Assert.True(restoreAttempts <= 10 && clearAttempts <= 10, "retries must be paced, not once per frame");

            // Reachable again while still suspended: the pending give-backs go through on their own.
            rig.Output.ForcedStatus = null;
            rig.Run(0.5);
            Assert.False(rig.Output.LightbarOverridden);
            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            int restores = rig.Output.CallsOf(OutputCallKind.LightbarRestore).Count;
            int clears = rig.Output.CallsOf(OutputCallKind.TriggerClear).Count;
            rig.Run(2.0);
            Assert.Equal(restores, rig.Output.CallsOf(OutputCallKind.LightbarRestore).Count);   // and then stop
            Assert.Equal(clears, rig.Output.CallsOf(OutputCallKind.TriggerClear).Count);
        }
    }

    public class LifecycleShutdownTests
    {
        [Fact]
        public void Shutdown_SilencesRestoresAndClears_AndMakesTheEngineInert()
        {
            TestRig rig = LifecycleUtil.BusyRig();
            rig.EveryFrame = null;
            double t = rig.Clock.Now;
            int before = rig.Output.Calls.Count;

            rig.Engine.Shutdown();

            var calls = LifecycleUtil.Since(rig, before);
            Assert.All(calls, c => Assert.Equal(t, c.Time));
            Assert.Contains(calls, LifecycleUtil.IsZeroRumble);
            Assert.Contains(calls, c => c.Kind == OutputCallKind.LightbarRestore);
            Assert.Contains(calls, c => c.Kind == OutputCallKind.TriggerClear && c.Side == TriggerSide.Left);
            Assert.Contains(calls, c => c.Kind == OutputCallKind.TriggerClear && c.Side == TriggerSide.Right);
            Assert.DoesNotContain(calls, c => LifecycleUtil.IsOn(c) || c.Kind == OutputCallKind.Lightbar || c.Kind == OutputCallKind.Trigger);
            Assert.True(rig.Output.IsNeutral);
            Assert.True(rig.Engine.IsDisposed);
            Assert.Equal(SuspendReason.Disabled, rig.Engine.SuspendedBecause);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.Single(LifecycleUtil.States(rig, "shutdown"), r => r.Text == "Disabled");

            // Inert: no call, no log line, whatever is submitted afterwards.
            int callCount = rig.Output.Calls.Count;
            int logCount = rig.Log.Records.Count;
            rig.Send(HapticEvent.Resume(10, 100));
            rig.Send(HapticEvent.ParryPerfect(50));
            rig.Send(HapticEvent.Damage(30, 5, 100, 51));
            rig.Send(HapticEvent.Death());
            rig.Send(HapticEvent.NativeRumble(1f, 1f, 1f));
            rig.Send(HapticEvent.DemoBegin());
            rig.EveryFrame = _ =>
            {
                rig.Send(HapticEvent.TalismanPrepare());
                rig.Send(HapticEvent.ChargeProgress(TriggerSide.Left, 1f));
            };
            rig.Run(2.0);
            Assert.Equal(callCount, rig.Output.Calls.Count);
            Assert.Equal(logCount, rig.Log.Records.Count);
            Assert.False(rig.Engine.IsDemoActive);
            Assert.True(rig.Output.IsNeutral);

            // Idempotent.
            rig.Engine.Shutdown();
            rig.Engine.Shutdown(SuspendReason.Quit);
            Assert.Equal(callCount, rig.Output.Calls.Count);
            Assert.Equal(logCount, rig.Log.Records.Count);
            Assert.Equal(SuspendReason.Disabled, rig.Engine.SuspendedBecause);
        }

        [Fact]
        public void Shutdown_RestoresTheLightbar_AndClearsTriggers_IfTheyWereEverTouched()
        {
            var rig = new TestRig();
            // Alert on and off again, charge started and ended: nothing is owned right now.
            rig.Send(HapticEvent.Health(10, 100));
            rig.EveryFrame = _ => rig.Send(HapticEvent.ChargeProgress(TriggerSide.Left, 0.6f));
            rig.Run(0.3);
            rig.EveryFrame = null;
            rig.Send(HapticEvent.ChargeEnded());
            rig.Send(HapticEvent.Health(100, 100));
            rig.Run(0.3);
            Assert.True(rig.Output.IsNeutral);
            int before = rig.Output.Calls.Count;

            rig.Engine.Shutdown(SuspendReason.Quit);

            var calls = LifecycleUtil.Since(rig, before);
            Assert.Contains(calls, LifecycleUtil.IsZeroRumble);
            Assert.Contains(calls, c => c.Kind == OutputCallKind.LightbarRestore);
            Assert.Contains(calls, c => c.Kind == OutputCallKind.TriggerClear && c.Side == TriggerSide.Left);
            Assert.Contains(calls, c => c.Kind == OutputCallKind.TriggerClear && c.Side == TriggerSide.Right);
            Assert.True(rig.Output.IsNeutral);
            Assert.Equal(SuspendReason.Quit, rig.Engine.SuspendedBecause);
            Assert.Single(LifecycleUtil.States(rig, "shutdown"), r => r.Text == "Quit");
        }

        [Fact]
        public void Shutdown_OfAnEngineThatNeverTouchedLightOrTriggers_OnlySendsSilence()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100, 100));
            rig.Send(HapticEvent.ParryPerfect(1));
            rig.Run(0.02);
            Assert.True(rig.Output.IsRumbling);
            int before = rig.Output.Calls.Count;

            rig.Engine.Shutdown();

            var calls = LifecycleUtil.Since(rig, before);
            Assert.NotEmpty(calls);
            Assert.All(calls, c => Assert.True(LifecycleUtil.IsZeroRumble(c), c.ToString()));
            Assert.False(rig.Output.IsRumbling);
            Assert.True(rig.Engine.IsDisposed);
        }

        [Fact]
        public void Shutdown_WhileSuspended_StillGivesEverythingBack()
        {
            TestRig rig = LifecycleUtil.BusyRig();
            rig.EveryFrame = null;
            rig.Send(HapticEvent.Suspend(SuspendReason.Paused));
            rig.Run(0.5);
            int before = rig.Output.Calls.Count;

            rig.Engine.Shutdown(SuspendReason.Quit);

            var calls = LifecycleUtil.Since(rig, before);
            Assert.Contains(calls, LifecycleUtil.IsZeroRumble);
            Assert.Contains(calls, c => c.Kind == OutputCallKind.LightbarRestore);
            Assert.Contains(calls, c => c.Kind == OutputCallKind.TriggerClear && c.Side == TriggerSide.Right);
            Assert.True(rig.Output.IsNeutral);
            Assert.True(rig.Engine.IsDisposed);
        }

        [Fact]
        public void Shutdown_EndsARunningDemo()
        {
            var rig = new TestRig();
            var demo = new HapticDemo(rig.Engine, rig.Clock);
            Assert.True(demo.StartSingle(1));
            rig.EveryFrame = _ => demo.Tick();
            rig.Run(demo.Steps[1].LeadSeconds + 0.05);
            Assert.True(rig.Output.IsRumbling);

            rig.Engine.Shutdown();
            Assert.False(rig.Engine.IsDemoActive);
            Assert.True(rig.Output.IsNeutral);
            int callCount = rig.Output.Calls.Count;
            rig.Run(5.0);
            Assert.False(demo.IsRunning);
            Assert.Equal(callCount, rig.Output.Calls.Count);
            Assert.False(demo.StartAll());
        }
    }

    // =====================================================================================
    //  The game's own vibration: passed through only where the mod has nothing of its own.
    // =====================================================================================

    public class LifecycleNativeTests
    {
        private const double Frame = LifecycleUtil.Frame;
        private const double Eps = LifecycleUtil.Eps;

        /// <summary>A level no effect of the mod ever produces on both motors at once: easy to recognise in the calls.</summary>
        private const float NativeLow = 0.33f;
        private const float NativeHigh = 0.44f;

        private static bool IsNativeLevel(OutputCall c)
        {
            return c.Kind == OutputCallKind.Rumble && Math.Abs(c.A - NativeLow) < 0.004f && Math.Abs(c.B - NativeHigh) < 0.004f;
        }

        private static HapticEvent Native(float seconds)
        {
            return HapticEvent.NativeRumble(NativeLow, NativeHigh, seconds);
        }

        [Fact]
        public void NativeRumble_WithNoModEffect_IsPassedThroughWithItsValuesAndDuration_ThenStops()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.NativeRumble(0.4f, 0.7f, 0.5f));
            Assert.Equal("ok", LifecycleUtil.LastStatus(rig, "NativeRumble"));
            Assert.Equal(EffectKind.Native, rig.Engine.CurrentEffect);
            rig.Run(2.0);

            var bursts = rig.RumbleBursts();
            Assert.Single(bursts);
            Assert.True(bursts[0].Start <= Frame + Eps, "the game's rumble must start on the first tick");
            Assert.InRange(bursts[0].End, 0.5 - Eps, 0.5 + Frame + Eps);

            var on = LifecycleUtil.OnCalls(rig);
            Assert.Single(on);   // a constant level is stated once, not once per frame
            LifecycleUtil.Level(0.4, on[0].A, "low motor");
            LifecycleUtil.Level(0.7, on[0].B, "high motor");

            Assert.True(LifecycleUtil.IsZeroRumble(rig.Rumble.Last()));
            Assert.False(rig.Output.IsRumbling);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.Equal(new[] { "start", "end: finished" }, rig.Effects("Native").Select(r => r.Text).ToArray());
            Assert.DoesNotContain(rig.Output.Calls, c => c.Kind != OutputCallKind.Rumble);   // rumble only: no light, no trigger
        }

        [Theory]
        [InlineData(1.0f, 0.8f, 0.4f, 0.8f, 0.4f)]
        [InlineData(0.5f, 0.8f, 0.4f, 0.4f, 0.2f)]
        [InlineData(0.25f, 1.0f, 0.6f, 0.25f, 0.15f)]
        [InlineData(1.0f, 1.0f, 1.0f, 1.0f, 1.0f)]     // the game's own full strength is not cut by the mod's MaxRumble
        [InlineData(1.0f, 2.0f, 3.0f, 1.0f, 1.0f)]     // out of range: clamped
        [InlineData(1.0f, -1.0f, 0.5f, 0.0f, 0.5f)]
        [InlineData(1.0f, 0.5f, 0.0f, 0.5f, 0.0f)]
        public void NativeRumble_Level_IsTheRequestedOneTimesNativeIntensity(float intensity, float low, float high, float expectedLow, float expectedHigh)
        {
            var rig = new TestRig();
            rig.Settings.Native.Intensity = intensity;
            rig.Send(HapticEvent.NativeRumble(low, high, 0.3f));
            rig.Run(1.0);

            var on = LifecycleUtil.OnCalls(rig);
            Assert.Single(on);
            LifecycleUtil.Level(expectedLow, on[0].A, "low motor");
            LifecycleUtil.Level(expectedHigh, on[0].B, "high motor");
            Assert.Single(rig.RumbleBursts());
            Assert.InRange(rig.RumbleBursts()[0].End, 0.3 - Eps, 0.3 + Frame + Eps);
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void NativeRumble_IsNotScaledByTheModsOwnIntensityOrCeiling()
        {
            var rig = new TestRig();
            rig.Settings.MasterIntensity = 0.5f;
            rig.Settings.MaxRumble = 0.3f;
            rig.Send(HapticEvent.NativeRumble(0.8f, 0.6f, 0.2f));
            rig.Run(1.0);

            var on = LifecycleUtil.OnCalls(rig);
            Assert.Single(on);
            LifecycleUtil.Level(0.8, on[0].A, "low motor");
            LifecycleUtil.Level(0.6, on[0].B, "high motor");
        }

        [Fact]
        public void NativeRumble_WithNativeIntensityZero_IsSilent()
        {
            var rig = new TestRig();
            rig.Settings.Native.Intensity = 0f;
            rig.Send(HapticEvent.NativeRumble(1f, 1f, 1f));
            rig.Run(2.0);
            Assert.DoesNotContain(rig.Output.Calls, LifecycleUtil.IsOn);
            Assert.False(rig.Output.IsRumbling);
        }

        [Theory]
        [InlineData(1000f)]
        [InlineData(float.MaxValue)]
        [InlineData(float.PositiveInfinity)]
        public void NativeRumble_IsCutAtMaxSeconds(float seconds)
        {
            var rig = new TestRig();
            rig.Settings.Native.MaxSeconds = 2;
            rig.Send(HapticEvent.NativeRumble(0.5f, 0.5f, seconds));
            rig.Run(4.0);

            Assert.Single(rig.RumbleBursts());
            Assert.InRange(rig.RumbleBursts()[0].End, 2.0 - Eps, 2.0 + Frame + Eps);
            Assert.False(rig.Output.IsRumbling);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
        }

        [Fact]
        public void NativeRumble_MaxSeconds_CannotBeRaisedAboveThirtySeconds()
        {
            var rig = new TestRig();
            rig.Settings.Native.MaxSeconds = 100000;
            rig.Settings.Sanitize();
            Assert.Equal(30, rig.Settings.Native.MaxSeconds);

            rig.Send(HapticEvent.NativeRumble(0.5f, 0.5f, 100000f));
            rig.Run(32.0);
            Assert.Single(rig.RumbleBursts());
            Assert.InRange(rig.RumbleBursts()[0].End, 30.0 - Eps, 30.0 + Frame + Eps);
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void LaterNativeCall_ReplacesTheEarlierOne_LastCallWins()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.NativeRumble(0.2f, 0.1f, 1.0f));
            rig.Run(0.1);
            double tSecond = rig.Clock.Now;
            rig.Send(HapticEvent.NativeRumble(0.6f, 0.3f, 0.2f));
            rig.Run(2.0);

            // First level, then the second one, then silence: the longer first request does not come back.
            var on = LifecycleUtil.OnCalls(rig);
            Assert.Equal(2, on.Count);
            LifecycleUtil.Level(0.2, on[0].A, "first low");
            LifecycleUtil.Level(0.1, on[0].B, "first high");
            LifecycleUtil.Level(0.6, on[1].A, "second low");
            LifecycleUtil.Level(0.3, on[1].B, "second high");
            Assert.InRange(on[1].Time, tSecond, tSecond + Frame + Eps);

            var bursts = rig.RumbleBursts();
            Assert.Single(bursts);   // one level replaced the other without a gap, and without ever adding up
            Assert.InRange(bursts[0].End, tSecond + 0.2 - Eps, tSecond + 0.2 + Frame + Eps);
            Assert.DoesNotContain(LifecycleUtil.After(rig, bursts[0].End), LifecycleUtil.IsOn);
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void LaterNativeCall_WithTheSameLevel_ExtendsIt_WithoutRestatingTheLevel()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.NativeRumble(0.5f, 0.5f, 0.1f));
            rig.Run(0.05);
            double tSecond = rig.Clock.Now;
            rig.Send(HapticEvent.NativeRumble(0.5f, 0.5f, 0.5f));
            rig.Run(2.0);

            Assert.Single(LifecycleUtil.OnCalls(rig));
            Assert.Single(rig.RumbleBursts());
            Assert.InRange(rig.RumbleBursts()[0].End, tSecond + 0.5 - Eps, tSecond + 0.5 + Frame + Eps);
        }

        [Fact]
        public void NativeRumbleStop_StopsIt_WithinOneFrame()
        {
            var rig = new TestRig();
            rig.Send(Native(5.0f));
            rig.Run(0.3);
            Assert.True(rig.Output.IsRumbling);

            double tStop = rig.Clock.Now;
            rig.Send(HapticEvent.NativeRumbleStop());
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            rig.Run(6.0);

            OutputCall stop = LifecycleUtil.After(rig, tStop).First(c => c.Kind == OutputCallKind.Rumble);
            Assert.True(LifecycleUtil.IsZeroRumble(stop));
            Assert.True(stop.Time <= tStop + Frame + Eps, "stop was sent at " + LifecycleUtil.F(stop.Time));
            Assert.DoesNotContain(LifecycleUtil.After(rig, tStop), LifecycleUtil.IsOn);
            Assert.Single(rig.RumbleBursts());
            Assert.Contains(rig.Effects("Native"), r => r.Text == "end: stopped by the game");
        }

        [Fact]
        public void NativeRumbleStop_WithNothingPlaying_DoesNothing()
        {
            var rig = new TestRig();
            rig.Run(0.5);
            int calls = rig.Output.Calls.Count;
            rig.Send(HapticEvent.NativeRumbleStop());
            rig.Run(1.0);

            Assert.Equal(calls, rig.Output.Calls.Count);
            Assert.Equal("ok", LifecycleUtil.LastStatus(rig, "NativeRumbleStop"));
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeEffect);
        }

        [Theory]
        [InlineData(0f, 0f, 1f)]                    // no intensity
        [InlineData(0.5f, 0.5f, 0f)]                // no duration
        [InlineData(0.5f, 0.5f, -1f)]
        [InlineData(-1f, -1f, 1f)]
        [InlineData(float.NaN, float.NaN, 1f)]
        [InlineData(0.5f, 0.5f, float.NaN)]
        public void ZeroIntensityOrZeroDurationRequest_StopsTheNativeRumble(float low, float high, float seconds)
        {
            var rig = new TestRig();
            rig.Send(Native(5.0f));
            rig.Run(0.3);
            Assert.True(rig.Output.IsRumbling);

            double t = rig.Clock.Now;
            rig.Send(HapticEvent.NativeRumble(low, high, seconds));
            Assert.Equal("zero request", LifecycleUtil.LastStatus(rig, "NativeRumble"));
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            rig.Run(6.0);

            OutputCall stop = LifecycleUtil.After(rig, t).First(c => c.Kind == OutputCallKind.Rumble);
            Assert.True(LifecycleUtil.IsZeroRumble(stop));
            Assert.True(stop.Time <= t + Frame + Eps);
            Assert.DoesNotContain(LifecycleUtil.After(rig, t), LifecycleUtil.IsOn);
            Assert.Single(rig.RumbleBursts());
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void ZeroRequest_WithNothingPlaying_DoesNothing()
        {
            var rig = new TestRig();
            rig.Run(0.5);
            int calls = rig.Output.Calls.Count;
            rig.Send(HapticEvent.NativeRumble(0f, 0f, 0f));
            rig.Send(HapticEvent.NativeRumble(1f, 1f, 0f));
            rig.Send(HapticEvent.NativeRumble(0f, 0f, 10f));
            rig.Run(1.0);

            Assert.Equal(calls, rig.Output.Calls.Count);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.Empty(rig.Effects("Native"));
        }

        public static IEnumerable<object[]> ModEffectsAndDelays()
        {
            // The preparation ramp is not here: it does not replace the game's rumble (see the test after this one).
            foreach (string kind in new[] { "ParryPerfect", "ParryImprecise", "ParryLate", "Damage", "TalismanDetonated", "Death" })
            {
                foreach (int delayMs in new[] { 0, 50, 110 })
                {
                    yield return new object[] { kind, delayMs };
                }
            }
        }

        [Theory]
        [MemberData(nameof(ModEffectsAndDelays))]
        public void NativeRumble_JustBeforeAModEffect_IsReplacedByIt_AndDoesNotResume(string kind, int delayMs)
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100f, 100f));
            Assert.True(delayMs <= rig.Settings.Native.ReplaceWindowMs);
            rig.Send(Native(3.0f));
            rig.Run(delayMs / 1000.0);
            double tMod = rig.Clock.Now;
            rig.Send(LifecycleUtil.ModEvent(kind));
            Assert.NotEqual(EffectKind.Native, rig.Engine.CurrentEffect);
            rig.Run(5.0);

            // From the mod's effect on, the game's level is never heard again: not under it, not after it.
            Assert.DoesNotContain(LifecycleUtil.After(rig, tMod), IsNativeLevel);
            double limit = tMod + LifecycleUtil.ModSeconds(kind, rig.Settings) + Frame + Eps;
            Assert.DoesNotContain(LifecycleUtil.After(rig, limit), LifecycleUtil.IsOn);
            Assert.Contains(LifecycleUtil.After(rig, tMod), LifecycleUtil.IsOn);   // the mod's effect itself did play
            Assert.False(rig.Output.IsRumbling);
            Assert.Single(rig.Effects("Native"), r => r.Text == "start");
            Assert.Single(rig.Effects("Native"), r => r.Text != "start");
            Assert.DoesNotContain(rig.Effects("Native"), r => r.Text == "end: finished");
        }

        [Theory]
        [InlineData(0)]
        [InlineData(50)]
        [InlineData(110)]
        public void NativeRumble_JustBeforeThePreparation_IsKept_EachMotorGetsTheStrongerOfTheTwo_AndItContinuesAlone(int delayMs)
        {
            const float progress = 0.9f;             // ramp at 0.456 / 0.274: above the game's level on the low motor, below it on the high one
            const double prepareSeconds = 0.5;

            // The same half second of preparation, at the same moment, with and without the game's three seconds of rumble.
            Func<bool, bool, (TestRig Rig, double Start, List<LifecycleUtil.Sample> Samples)> play = (withNative, withPreparation) =>
            {
                var rig = new TestRig();
                rig.Send(HapticEvent.Health(100f, 100f));
                if (withNative) rig.Send(Native(3.0f));
                rig.Run(delayMs / 1000.0);
                double start = rig.Clock.Now;
                if (withPreparation)
                {
                    rig.Send(HapticEvent.TalismanPrepare(progress));
                    rig.EveryFrame = _ => rig.Send(HapticEvent.TalismanPrepare(progress));
                }
                List<LifecycleUtil.Sample> samples = LifecycleUtil.RunSampled(rig, prepareSeconds);
                rig.EveryFrame = null;
                if (withPreparation) rig.Send(HapticEvent.TalismanCancelled());
                samples.AddRange(LifecycleUtil.RunSampled(rig, 4.0));
                return (rig, start, samples);
            };

            var native = play(true, false);
            var ramp = play(false, true);
            var both = play(true, true);
            Assert.True(delayMs <= both.Rig.Settings.Native.ReplaceWindowMs);
            Assert.Equal(native.Samples.Count, both.Samples.Count);
            Assert.Equal(ramp.Samples.Count, both.Samples.Count);

            int mixed = 0;
            for (int i = 0; i < both.Samples.Count; i++)
            {
                LifecycleUtil.Sample n = native.Samples[i], r = ramp.Samples[i], b = both.Samples[i];
                Assert.True(b.Low == Math.Max(n.Low, r.Low) && b.High == Math.Max(n.High, r.High),
                    "expected per motor the stronger of the game's " + n + " and the ramp's " + r + " but was " + b);
                if (!r.On) continue;
                // One motor from each of the two: neither replaces the other, and nothing is added up.
                LifecycleUtil.Level(0.456, b.Low, "low motor (the ramp)");
                LifecycleUtil.Level(NativeHigh, b.High, "high motor (the game)");
                mixed++;
            }
            Assert.InRange(mixed, (int)(prepareSeconds / Frame) - 1, (int)(prepareSeconds / Frame) + 1);

            // After the preparation the game's rumble is alone again, and stops at the end it was asked for.
            LifecycleUtil.Sample after = both.Samples.First(s => s.T > both.Start + prepareSeconds + Frame / 2);
            LifecycleUtil.Level(NativeLow, after.Low, "low motor after the preparation");
            LifecycleUtil.Level(NativeHigh, after.High, "high motor after the preparation");
            Assert.Single(both.Rig.RumbleBursts());
            Assert.InRange(both.Rig.RumbleBursts()[0].End, 3.0 - Eps, 3.0 + Frame + Eps);
            Assert.False(both.Rig.Output.IsRumbling);
            Assert.Equal(new[] { "start", "end: finished" }, both.Rig.Effects("Native").Select(r => r.Text).ToArray());
            Assert.Equal(new[] { "start", "end: cancelled" }, both.Rig.Effects("TalismanPrepare").Select(r => r.Text).ToArray());
        }

        [Fact]
        public void NativeRumble_OlderThanTheReplaceWindow_StepsAsideForAModEffect_AndContinuesAfterIt_NeverSummed()
        {
            var rig = new TestRig();
            rig.Send(Native(1.0f));
            rig.Run(0.3);
            double tParry = rig.Clock.Now;
            rig.Send(HapticEvent.ParryPerfect(1));
            rig.Run(2.0);

            var on = LifecycleUtil.OnCalls(rig);
            Assert.Equal(3, on.Count);
            Assert.True(IsNativeLevel(on[0]), on[0].ToString());
            LifecycleUtil.Level(0.30, on[1].A, "pulse low (alone, not 0.63)");
            LifecycleUtil.Level(0.90, on[1].B, "pulse high (alone, capped by MaxRumble)");
            Assert.True(IsNativeLevel(on[2]), on[2].ToString());
            Assert.InRange(on[1].Time, tParry, tParry + Frame + Eps);
            LifecycleUtil.Near(0.045, on[2].Time - on[1].Time, Frame + Eps, "length of the pulse");

            // The game's request keeps its own end: the interruption does not stretch it.
            var bursts = rig.RumbleBursts();
            Assert.Single(bursts);
            Assert.InRange(bursts[0].End, 1.0 - Eps, 1.0 + Frame + Eps);
            Assert.False(rig.Output.IsRumbling);
        }

        [Theory]
        [InlineData("ParryPerfect", 20)]
        [InlineData("ParryImprecise", 50)]
        [InlineData("ParryLate", 20)]            // during the first pulse
        [InlineData("ParryLate", 70)]            // in the silence between the two pulses
        [InlineData("ParryLate", 140)]           // during the second pulse
        [InlineData("Damage", 100)]
        [InlineData("TalismanDetonated", 60)]
        [InlineData("Death", 300)]
        public void NativeRumble_ArrivingWhileAModEffectPlays_IsNotPlayed_NotEvenAfterwards(string kind, int afterMs)
        {
            // Reference: the mod's effect on its own.
            var alone = new TestRig();
            alone.Send(HapticEvent.Health(100f, 100f));
            alone.Send(LifecycleUtil.ModEvent(kind));
            List<LifecycleUtil.Sample> expected = LifecycleUtil.RunSampled(alone, 4.5);

            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100f, 100f));
            rig.Send(LifecycleUtil.ModEvent(kind));
            List<LifecycleUtil.Sample> actual = LifecycleUtil.RunSampled(rig, afterMs / 1000.0);
            rig.Send(Native(3.0f));
            Assert.StartsWith("replaced by ", LifecycleUtil.LastStatus(rig, "NativeRumble"));
            actual.AddRange(LifecycleUtil.RunSampled(rig, 4.0));

            int n = Math.Min(expected.Count, actual.Count);
            Assert.True(n > 400);
            for (int i = 0; i < n; i++)
            {
                Assert.True(actual[i].Low == expected[i].Low && actual[i].High == expected[i].High,
                    "expected " + expected[i] + " but was " + actual[i]);
            }
            Assert.Empty(rig.Effects("Native"));
            Assert.False(rig.Output.IsRumbling);
        }

        [Theory]
        [InlineData(0.0, false)]
        [InlineData(0.05, false)]
        [InlineData(0.14, false)]
        [InlineData(0.16, true)]
        [InlineData(0.5, true)]
        public void NativeRumble_ShortlyAfterAModEffectEnded_IsIgnored_UntilSuppressAfterMsHasPassed(double waitSeconds, bool plays)
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.ParryPerfect(1));
            bool wasOn = false;
            for (int guard = 0; !(wasOn && !rig.Output.IsRumbling); guard++)
            {
                Assert.True(guard < 100, "the pulse never ended");
                rig.Run(Frame);
                wasOn |= rig.Output.IsRumbling;
            }
            double tEnd = rig.Clock.Now;   // the tick on which the pulse ended
            rig.Run(waitSeconds);
            Assert.Equal(plays, rig.Clock.Now - tEnd >= rig.Settings.Native.SuppressAfterMs / 1000.0);

            int before = rig.Output.Calls.Count;
            rig.Send(Native(0.3f));
            double tNative = rig.Clock.Now;
            rig.Run(1.5);

            var calls = LifecycleUtil.Since(rig, before);
            if (plays)
            {
                Assert.Equal("ok", LifecycleUtil.LastStatus(rig, "NativeRumble"));
                Assert.Single(calls, IsNativeLevel);
                OutputCall stop = calls.First(c => LifecycleUtil.IsZeroRumble(c) && c.Time > tNative + 0.1);
                Assert.InRange(stop.Time, tNative + 0.3 - Eps, tNative + 0.3 + Frame + Eps);
            }
            else
            {
                Assert.Equal("suppressed after a mod effect", LifecycleUtil.LastStatus(rig, "NativeRumble"));
                Assert.DoesNotContain(calls, LifecycleUtil.IsOn);
                Assert.Empty(rig.Effects("Native"));
            }
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void SuppressAfterMs_Zero_LetsTheGameRumbleRightAfterAModEffect()
        {
            var rig = new TestRig();
            rig.Settings.Native.SuppressAfterMs = 0;
            rig.Send(HapticEvent.ParryPerfect(1));
            rig.Run(0.1);
            Assert.False(rig.Output.IsRumbling);

            rig.Send(Native(0.2f));
            Assert.Equal("ok", LifecycleUtil.LastStatus(rig, "NativeRumble"));
            rig.Run(Frame);
            Assert.True(rig.Output.IsRumbling);
            rig.Run(1.0);
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void PassThroughDisabled_IgnoresTheGamesRumble_ButNotTheModsEffects()
        {
            var rig = new TestRig();
            rig.Settings.Native.PassThrough = false;
            rig.Send(HapticEvent.NativeRumble(1f, 1f, 1f));
            Assert.Equal("pass-through disabled", LifecycleUtil.LastStatus(rig, "NativeRumble"));
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            rig.Send(HapticEvent.NativeRumbleStop());
            rig.Send(HapticEvent.NativeRumble(0f, 0f, 0f));
            rig.Run(2.0);

            Assert.DoesNotContain(rig.Output.Calls, LifecycleUtil.IsOn);
            Assert.Empty(rig.Effects("Native"));
            Assert.Single(rig.Rumble);   // only the initial "motors off"

            rig.Send(HapticEvent.ParryPerfect(1));
            rig.Run(0.02);
            Assert.True(rig.Output.IsRumbling);
            rig.Run(1.0);
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void RumbleKeepAlive_RestatesAnUnchangedLevel_OnlyWhenConfigured()
        {
            var silent = new TestRig();
            silent.Send(HapticEvent.NativeRumble(0.5f, 0.5f, 1.0f));
            silent.Run(2.0);
            Assert.Single(LifecycleUtil.OnCalls(silent));   // default: an unchanged level is sent once

            var rig = new TestRig();
            rig.Settings.RumbleKeepAliveMs = 100;
            rig.Send(HapticEvent.NativeRumble(0.5f, 0.5f, 1.0f));
            rig.Run(2.0);

            var on = LifecycleUtil.OnCalls(rig);
            Assert.InRange(on.Count, 8, 11);
            Assert.All(on, c => Assert.True(c.A == on[0].A && c.B == on[0].B, c.ToString()));
            for (int i = 1; i < on.Count; i++)
            {
                Assert.InRange(on[i].Time - on[i - 1].Time, 0.1 - Eps, 0.1 + Frame + Eps);
            }
            Assert.Single(rig.RumbleBursts());
            Assert.InRange(rig.RumbleBursts()[0].End, 1.0 - Eps, 1.0 + Frame + Eps);
        }

        [Fact]
        public void NativeRumbleStop_IsHonoured_EvenWhileAModEffectPlays()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100f, 100f));
            rig.Send(Native(5.0f));
            rig.Run(0.5);
            double tHit = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(30f, 70f, 100f, 1));   // 320 ms impact on top of the game's long rumble
            rig.Run(0.05);
            rig.Send(HapticEvent.NativeRumbleStop());          // the game stops its rumble while the impact still plays
            rig.Run(2.0);                                      // still well inside the five seconds first asked for

            Assert.False(rig.Output.IsRumbling);
            Assert.DoesNotContain(LifecycleUtil.After(rig, tHit), IsNativeLevel);
            Assert.DoesNotContain(LifecycleUtil.After(rig, tHit + 0.32 + Frame + Eps), LifecycleUtil.IsOn);
        }

        [Fact]
        public void ZeroRequest_WhileAModEffectPlays_StillStopsTheGamesRumble()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100f, 100f));
            rig.Send(Native(5.0f));
            rig.Run(0.5);
            double tHit = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(30f, 70f, 100f, 1));   // 320 ms impact on top of the game's long rumble
            rig.Run(0.05);
            rig.Send(HapticEvent.NativeRumble(0f, 0f, 0f));    // the game turns its own rumble off while the impact still plays
            rig.Run(2.0);                                      // still well inside the five seconds first asked for

            // After the impact there must be silence: the game asked for it.
            Assert.False(rig.Output.IsRumbling, "the game's rumble came back after the game turned it off");
            Assert.DoesNotContain(LifecycleUtil.After(rig, tHit), IsNativeLevel);
            Assert.DoesNotContain(LifecycleUtil.After(rig, tHit + 0.32 + Frame + Eps), LifecycleUtil.IsOn);
        }

        [Fact]
        public void ZeroRequest_RightAfterAModEffect_StillStopsTheGamesRumble()
        {
            var rig = new TestRig();
            rig.Send(Native(5.0f));
            rig.Run(0.5);
            rig.Send(HapticEvent.ParryPerfect(1));             // 45 ms pulse; the game's long rumble continues after it
            rig.Run(0.1);
            Assert.True(rig.Output.IsRumbling);
            double tStop = rig.Clock.Now;
            rig.Send(HapticEvent.NativeRumble(0f, 0f, 0f));    // 50 ms after the pulse ended the game turns its rumble off
            rig.Run(2.0);                                      // still well inside the five seconds first asked for

            Assert.False(rig.Output.IsRumbling, "the game's rumble kept playing after the game turned it off");
            OutputCall stop = LifecycleUtil.After(rig, tStop).First(c => c.Kind == OutputCallKind.Rumble);
            Assert.True(LifecycleUtil.IsZeroRumble(stop));
            Assert.True(stop.Time <= tStop + Frame + Eps, "stop was sent at " + LifecycleUtil.F(stop.Time));
        }
    }

    // =====================================================================================
    //  One emitter: whatever overlaps, the motors get ONE pattern, chosen by priority.
    // =====================================================================================

    public class LifecyclePriorityTests
    {
        private const double Frame = LifecycleUtil.Frame;

        /// <summary>Highest priority first. The three parry effects share one slot (see the "same family" tests).</summary>
        private static readonly string[] ByPriority =
        {
            "Death", "ParryLate", "ParryPerfect", "ParryImprecise", "TalismanDetonation", "Damage", "TalismanPrepare", "Native",
        };

        private static bool IsParry(string fx)
        {
            return fx.StartsWith("Parry", StringComparison.Ordinal);
        }

        private static HapticEvent StartOf(string fx)
        {
            switch (fx)
            {
                case "Death": return HapticEvent.Death();
                case "ParryLate": return HapticEvent.ParryLate(101);
                case "ParryPerfect": return HapticEvent.ParryPerfect(102);
                case "ParryImprecise": return HapticEvent.ParryImprecise(103);
                case "TalismanDetonation": return HapticEvent.TalismanDetonated();
                case "Damage": return HapticEvent.Damage(30f, 70f, 100f, 104);
                case "TalismanPrepare": return HapticEvent.TalismanPrepare();   // fed again every frame by Trace
                case "Native": return HapticEvent.NativeRumble(0.5f, 0.25f, 0.6f);
                default: throw new ArgumentException("unknown effect: " + fx, "fx");
            }
        }

        /// <summary>How long the effect owns the motors when it is alone (the fed preparation: for as long as we look).</summary>
        private static double SecondsOf(string fx, HapticSettings s)
        {
            switch (fx)
            {
                case "Death": return s.Death.DurationMs / 1000.0;
                case "ParryLate": return (s.ParryLate.PulseMs * 2 + s.ParryLate.GapMs) / 1000.0;
                case "ParryPerfect": return s.ParryPerfect.DurationMs / 1000.0;
                case "ParryImprecise": return s.ParryImprecise.DurationMs / 1000.0;
                case "TalismanDetonation": return s.Talisman.DetonationMs / 1000.0;
                case "Damage": return s.Damage.MaxMs / 1000.0;
                case "TalismanPrepare": return 0.5;
                case "Native": return 0.6;
                default: throw new ArgumentException("unknown effect: " + fx, "fx");
            }
        }

        /// <summary>Starts one or two effects in the same instant (in that order) and records the motors tick by tick.</summary>
        private static List<LifecycleUtil.Sample> Trace(string first, string? second, double seconds, Action<HapticSettings>? tune = null)
        {
            var rig = new TestRig();
            if (tune != null) tune(rig.Settings);
            rig.Send(HapticEvent.Health(100f, 100f));
            rig.Send(StartOf(first));
            if (second != null) rig.Send(StartOf(second));
            if (first == "TalismanPrepare" || second == "TalismanPrepare")
            {
                rig.EveryFrame = _ => rig.Send(HapticEvent.TalismanPrepare());
            }
            List<LifecycleUtil.Sample> samples = LifecycleUtil.RunSampled(rig, seconds);
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeError);
            return samples;
        }

        public static IEnumerable<object[]> Pairs()
        {
            for (int i = 0; i < ByPriority.Length; i++)
            {
                for (int j = i + 1; j < ByPriority.Length; j++)
                {
                    if (IsParry(ByPriority[i]) && IsParry(ByPriority[j])) continue;
                    // The preparation does not silence the game's rumble: see PreparationAndTheGamesRumble_StartedTogether below.
                    if (ByPriority[i] == "TalismanPrepare" && ByPriority[j] == "Native") continue;
                    yield return new object[] { ByPriority[i], ByPriority[j], true };
                    yield return new object[] { ByPriority[i], ByPriority[j], false };
                }
            }
        }

        [Theory]
        [MemberData(nameof(Pairs))]
        public void TwoEffectsStartedTogether_OnlyTheHigherPriorityOneIsFelt_NeverASum(string high, string low, bool highSubmittedFirst)
        {
            var settings = new HapticSettings();
            double window = SecondsOf(high, settings);
            double total = Math.Max(window, SecondsOf(low, settings)) + 1.0;

            List<LifecycleUtil.Sample> highAlone = Trace(high, null, total);
            List<LifecycleUtil.Sample> lowAlone = Trace(low, null, total);
            List<LifecycleUtil.Sample> both = highSubmittedFirst ? Trace(high, low, total) : Trace(low, high, total);
            Assert.Equal(highAlone.Count, both.Count);

            // The row means something: each effect, alone, is on the motors during the time they overlap.
            Assert.Contains(highAlone, s => s.On && s.T < window);
            Assert.Contains(lowAlone, s => s.On && s.T < window);

            bool modOnly = high != "Native" && low != "Native";
            for (int i = 0; i < both.Count; i++)
            {
                LifecycleUtil.Sample b = both[i];
                string where = " (" + high + " over " + low + ") but was " + b;

                // While the stronger effect lasts, the motors do exactly what it does alone, silences included.
                if (b.T < window - Frame / 2)
                {
                    Assert.True(b.Low == highAlone[i].Low && b.High == highAlone[i].High, "expected " + highAlone[i] + where);
                }

                // At no time is anything added up.
                Assert.True(b.Low <= Math.Max(highAlone[i].Low, lowAlone[i].Low) + 1e-6f, "low motor above both effects at " + LifecycleUtil.F(b.T) + where);
                Assert.True(b.High <= Math.Max(highAlone[i].High, lowAlone[i].High) + 1e-6f, "high motor above both effects at " + LifecycleUtil.F(b.T) + where);
                if (modOnly)
                {
                    Assert.True(b.Low <= settings.MaxRumble + 1e-6f && b.High <= settings.MaxRumble + 1e-6f, "above MaxRumble" + where);
                }
            }
            Assert.False(both[both.Count - 1].On && high != "TalismanPrepare" && low != "TalismanPrepare", "still vibrating one second after both effects");
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void PreparationAndTheGamesRumble_StartedTogether_EachMotorGetsTheStrongerOfTheTwo_NeverASum(bool prepareSubmittedFirst)
        {
            var settings = new HapticSettings();
            double native = SecondsOf("Native", settings);
            double total = native + 1.0;

            List<LifecycleUtil.Sample> rampAlone = Trace("TalismanPrepare", null, total);
            List<LifecycleUtil.Sample> nativeAlone = Trace("Native", null, total);
            List<LifecycleUtil.Sample> both = prepareSubmittedFirst ? Trace("TalismanPrepare", "Native", total) : Trace("Native", "TalismanPrepare", total);
            Assert.Equal(rampAlone.Count, both.Count);
            Assert.Equal(nativeAlone.Count, both.Count);

            int together = 0, rampOnly = 0;
            for (int i = 0; i < both.Count; i++)
            {
                LifecycleUtil.Sample r = rampAlone[i], n = nativeAlone[i], b = both[i];
                string where = " (ramp " + r + ", game " + n + ") but was " + b;
                Assert.True(r.On, "the fed preparation is on the motors all the time: " + r);
                Assert.True(b.Low == Math.Max(r.Low, n.Low), "expected the stronger of the two on the low motor" + where);
                Assert.True(b.High == Math.Max(r.High, n.High), "expected the stronger of the two on the high motor" + where);
                if (n.On)
                {
                    Assert.True(b.Low < r.Low + n.Low - 0.005f && b.High < r.High + n.High - 0.005f, "added up" + where);
                    together++;
                }
                else
                {
                    // The game's rumble is over: the ramp is where it would have been without it, not restarted.
                    Assert.True(b.Low == r.Low && b.High == r.High, "expected the ramp alone" + where);
                    rampOnly++;
                }
            }
            Assert.InRange(together, (int)(native / Frame) - 1, (int)(native / Frame) + 1);
            Assert.True(rampOnly > 100, "the ramp must be seen alone after the game's rumble");
        }

        [Theory]
        [InlineData("ParryPerfect", "ParryLate")]
        [InlineData("ParryLate", "ParryPerfect")]
        [InlineData("ParryImprecise", "ParryLate")]
        [InlineData("ParryLate", "ParryImprecise")]
        [InlineData("ParryPerfect", "ParryImprecise")]
        [InlineData("ParryImprecise", "ParryPerfect")]
        public void TwoParryEffectsStartedTogether_TheLaterOneReplacesTheEarlier_AfterAShortSilence_NeverASum(string first, string second)
        {
            var settings = new HapticSettings();
            int gapTicks = (int)Math.Round(settings.RetriggerGapMs / 1000.0 / Frame);
            Assert.Equal(3, gapTicks);   // 25 ms at 120 fps

            List<LifecycleUtil.Sample> alone = Trace(second, null, 1.5);
            List<LifecycleUtil.Sample> both = Trace(first, second, 1.5);

            // The parry effects share one slot: the newer one takes it, after RetriggerGapMs of silence so that
            // two effects of the family never blur into one. Nothing of the earlier effect is felt.
            for (int i = 0; i < gapTicks - 1; i++)
            {
                Assert.False(both[i].On, "expected silence before the replacing effect, got " + both[i]);
            }
            for (int i = 0; i + gapTicks < both.Count; i++)
            {
                LifecycleUtil.Sample expected = alone[i];
                LifecycleUtil.Sample actual = both[i + gapTicks];
                Assert.True(Math.Abs(actual.Low - expected.Low) <= 0.0101f && Math.Abs(actual.High - expected.High) <= 0.0101f,
                    "expected " + second + " alone, " + LifecycleUtil.F(gapTicks) + " frames later: " + expected + " but was " + actual);
            }
            Assert.Equal(alone.Max(s => s.Low), both.Max(s => s.Low));
            Assert.Equal(alone.Max(s => s.High), both.Max(s => s.High));
            Assert.All(both, s => Assert.True(s.Low <= settings.MaxRumble + 1e-6f && s.High <= settings.MaxRumble + 1e-6f, s.ToString()));
        }

        [Fact]
        public void LowerPriorityEffect_ContinuesOnItsOwnClock_AfterTheHigherOneEnds()
        {
            var settings = new HapticSettings();
            double pulse = settings.ParryPerfect.DurationMs / 1000.0;
            List<LifecycleUtil.Sample> damageAlone = Trace("Damage", null, 1.0);
            List<LifecycleUtil.Sample> both = Trace("ParryPerfect", "Damage", 1.0);

            // After the 45 ms pulse the rest of the impact is exactly what it would have been: not restarted, not delayed.
            int compared = 0;
            for (int i = 0; i < both.Count; i++)
            {
                if (both[i].T < pulse + Frame) continue;
                Assert.True(both[i].Low == damageAlone[i].Low && both[i].High == damageAlone[i].High,
                    "expected the impact alone: " + damageAlone[i] + " but was " + both[i]);
                if (damageAlone[i].On) compared++;
            }
            Assert.True(compared > 20, "the impact should outlast the pulse");
        }

        [Fact]
        public void DamageThenLateParry_OfTheSameHit_OnlyTheTwoPulsesAreFelt()
        {
            List<LifecycleUtil.Sample> lateAlone = Trace("ParryLate", null, 1.5);
            List<LifecycleUtil.Sample> both = Trace("Damage", "ParryLate", 1.5);

            for (int i = 0; i < both.Count; i++)
            {
                Assert.True(both[i].Low == lateAlone[i].Low && both[i].High == lateAlone[i].High,
                    "expected the two pulses alone: " + lateAlone[i] + " but was " + both[i]);
            }
            // Two bursts, separated by a real silence.
            Assert.Equal(2, CountBursts(both));
        }

        [Fact]
        public void LateParryThenDamage_OfTheSameHit_OnlyTheTwoPulsesAreFelt()
        {
            List<LifecycleUtil.Sample> lateAlone = Trace("ParryLate", null, 1.5);
            List<LifecycleUtil.Sample> both = Trace("ParryLate", "Damage", 1.5);

            // Same hit, same instant, only the order of the two reports differs from the test above:
            // the ordinary impact must not be felt on top of, or right after, the double pulse.
            for (int i = 0; i < both.Count; i++)
            {
                Assert.True(both[i].Low == lateAlone[i].Low && both[i].High == lateAlone[i].High,
                    "expected the two pulses alone: " + lateAlone[i] + " but was " + both[i]);
            }
            Assert.Equal(2, CountBursts(both));
        }

        [Fact]
        public void EverythingAtOnce_AtDoubleIntensity_StaysUnderMaxRumble_OneEffectAtATime()
        {
            var rig = new TestRig();
            rig.Settings.MasterIntensity = 2f;
            rig.Settings.MaxRumble = 0.5f;
            rig.Send(HapticEvent.Health(100f, 100f));
            rig.Send(HapticEvent.NativeRumble(0.2f, 0.2f, 0.05f));
            rig.Send(HapticEvent.Damage(30f, 70f, 100f, 1));
            rig.Send(HapticEvent.ParryImprecise(2));
            rig.Send(HapticEvent.TalismanDetonated());
            rig.EveryFrame = _ => rig.Send(HapticEvent.TalismanPrepare(1f));
            List<LifecycleUtil.Sample> samples = LifecycleUtil.RunSampled(rig, 0.3);
            rig.Send(HapticEvent.ParryLate(3));
            samples.AddRange(LifecycleUtil.RunSampled(rig, 0.3));
            rig.Send(HapticEvent.Death());
            rig.EveryFrame = null;
            samples.AddRange(LifecycleUtil.RunSampled(rig, 2.0));

            Assert.All(samples, s => Assert.True(s.Low <= 0.5f + 1e-6f && s.High <= 0.5f + 1e-6f, s.ToString()));
            Assert.Contains(samples, s => s.Low == 0.5f);   // the ceiling is reached, never crossed
            Assert.False(samples[samples.Count - 1].On);
            Assert.True(rig.Output.IsNeutral);
        }

        private static int CountBursts(List<LifecycleUtil.Sample> samples)
        {
            int bursts = 0;
            bool on = false;
            foreach (LifecycleUtil.Sample s in samples)
            {
                if (s.On && !on) bursts++;
                on = s.On;
            }
            return bursts;
        }
    }

    // =====================================================================================
    //  Every command is time limited; a stop always reaches the controller.
    // =====================================================================================

    public class LifecycleTimeLimitTests
    {
        private const double Frame = LifecycleUtil.Frame;
        private const double Eps = LifecycleUtil.Eps;

        /// <summary>The first "motors off" after the last time they were turned on.</summary>
        private static OutputCall StopOf(TestRig rig)
        {
            List<OutputCall> rumble = rig.Rumble;
            int lastOn = rumble.FindLastIndex(LifecycleUtil.IsOn);
            Assert.True(lastOn >= 0, "the effect never reached the motors");
            Assert.True(lastOn + 1 < rumble.Count, "the motors were never turned off");
            Assert.True(LifecycleUtil.IsZeroRumble(rumble[lastOn + 1]));
            return rumble[lastOn + 1];
        }

        [Theory]
        [InlineData("ParryPerfect", 45)]
        [InlineData("ParryImprecise", 230)]
        [InlineData("ParryLate", 160)]
        [InlineData("Damage", 320)]
        [InlineData("TalismanDetonated", 160)]
        [InlineData("Death", 650)]
        [InlineData("TalismanPrepare", 350)]     // one report and nothing more: dropped as interrupted
        public void SingleEvent_WithNoFurtherInput_GoesSilentOnTime_AndStaysSilent(string kind, int expectedMs)
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100f, 100f));
            rig.Send(LifecycleUtil.ModEvent(kind));
            rig.Run(6.0);

            OutputCall stop = StopOf(rig);
            Assert.True(stop.Time <= expectedMs / 1000.0 + Frame + Eps, kind + " stopped at " + LifecycleUtil.F(stop.Time));
            Assert.True(stop.Time >= expectedMs / 1000.0 - Frame - Eps, kind + " was cut short at " + LifecycleUtil.F(stop.Time));
            Assert.True(stop.Time <= rig.Settings.MaxEffectMs / 1000.0 + Frame + Eps);
            Assert.DoesNotContain(LifecycleUtil.After(rig, stop.Time), LifecycleUtil.IsOn);
            Assert.False(rig.Output.IsRumbling);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.True(rig.Output.IsNeutral);
        }

        [Theory]
        [InlineData("ParryPerfect")]
        [InlineData("ParryImprecise")]
        [InlineData("ParryLate")]
        [InlineData("Damage")]
        [InlineData("TalismanDetonated")]
        [InlineData("Death")]
        public void EveryFiniteEffect_IsCutAtMaxEffectMs_HoweverLongItIsConfigured(string kind)
        {
            var rig = new TestRig();
            HapticSettings s = rig.Settings;
            s.MaxEffectMs = 400;
            s.ParryPerfect.DurationMs = 60000;
            s.ParryImprecise.DurationMs = 60000;
            s.ParryLate.GapMs = 60000;
            s.Damage.MinMs = 60000;
            s.Damage.MaxMs = 60000;
            s.Talisman.DetonationMs = 60000;
            s.Death.DurationMs = 60000;
            s.Sanitize();

            rig.Send(HapticEvent.Health(100f, 100f));
            rig.Send(LifecycleUtil.ModEvent(kind));
            rig.Run(4.0);

            OutputCall stop = StopOf(rig);
            Assert.True(stop.Time <= 0.4 + Frame + Eps, kind + " stopped at " + LifecycleUtil.F(stop.Time));
            Assert.True(stop.Time >= 0.4 - Frame - Eps, kind + " should use the time it is allowed, stopped at " + LifecycleUtil.F(stop.Time));
            Assert.DoesNotContain(LifecycleUtil.After(rig, stop.Time), LifecycleUtil.IsOn);
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void LateParry_NeverLastsLongerThanMaxEffectMs()
        {
            var rig = new TestRig();
            rig.Settings.MaxEffectMs = 300;
            rig.Settings.ParryLate.PulseMs = 200;
            rig.Settings.ParryLate.GapMs = 20;
            rig.Settings.Sanitize();

            rig.Send(HapticEvent.ParryLate(1));
            rig.Run(3.0);

            OutputCall stop = StopOf(rig);
            Assert.True(stop.Time <= rig.Settings.MaxEffectMs / 1000.0 + Frame + Eps,
                "MaxEffectMs is " + LifecycleUtil.F(rig.Settings.MaxEffectMs) + " but the motors stopped at " + LifecycleUtil.F(stop.Time * 1000.0) + " ms");
        }

        [Fact]
        public void Stop_IsConfirmedExactlyOnce_AfterZeroConfirmMs()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.ParryPerfect(1));
            rig.Run(5.0);

            OutputCall stop = StopOf(rig);
            List<OutputCall> afterStop = LifecycleUtil.After(rig, stop.Time);
            Assert.Single(afterStop);                               // one confirmation, then nothing at all
            Assert.True(LifecycleUtil.IsZeroRumble(afterStop[0]));
            double expected = stop.Time + rig.Settings.ZeroConfirmMs / 1000.0;
            Assert.InRange(afterStop[0].Time, expected - Eps, expected + Frame + Eps);
            Assert.Equal(OutputStatus.Sent, afterStop[0].Status);
        }

        [Fact]
        public void ZeroConfirmMs_Zero_SendsTheStopOnlyOnce()
        {
            var rig = new TestRig();
            rig.Settings.ZeroConfirmMs = 0;
            rig.Send(HapticEvent.ParryPerfect(1));
            rig.Run(5.0);

            OutputCall stop = StopOf(rig);
            Assert.Empty(LifecycleUtil.After(rig, stop.Time));
        }

        [Fact]
        public void PendingConfirmation_DoesNotCutANewEffect()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.ParryPerfect(1));
            rig.Run(0.1);                                           // the pulse ended at 50 ms; its confirmation is due at 170 ms
            rig.Send(HapticEvent.ParryImprecise(2));                // 230 ms: plays right through that moment
            double tSecond = rig.Clock.Now;
            rig.Run(5.0);

            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            LifecycleUtil.Near(0.23, bursts[1].End - tSecond, Frame + Eps, "length of the second effect");
            // Stops: one after each effect, plus a single confirmation after the last one.
            List<OutputCall> zeros = rig.Rumble.Where(c => LifecycleUtil.IsZeroRumble(c) && c.Time > 0.0).ToList();
            Assert.Equal(3, zeros.Count);
            Assert.Equal(bursts[0].End, zeros[0].Time);
            Assert.Equal(bursts[1].End, zeros[1].Time);
            LifecycleUtil.Near(bursts[1].End + 0.12, zeros[2].Time, Frame + Eps, "confirmation");
        }

        [Fact]
        public void StopThatTheOutputRefuses_IsRepeated_UntilItIsAccepted()
        {
            var bench = new LifecycleBench();
            bool refuse = true;
            bench.Output.Answers = c => refuse && LifecycleUtil.IsZeroRumble(c) ? OutputStatus.Failed : OutputStatus.Sent;
            bench.Send(HapticEvent.ParryPerfect(1));
            bench.Run(1.0);

            // The pulse is long over, but the controller never took the stop: it is still vibrating.
            Assert.True(bench.Output.IsRumbling);
            List<OutputCall> attempts = bench.Rumble.Where(c => LifecycleUtil.IsZeroRumble(c) && c.Time > 0.0).ToList();
            Assert.InRange(attempts.Count, 9, 13);                  // about every 100 ms
            Assert.All(attempts, c => Assert.Equal(OutputStatus.Failed, c.Status));
            Assert.InRange(attempts[0].Time, 0.045 - Eps, 0.045 + Frame + Eps);
            for (int i = 1; i < attempts.Count; i++)
            {
                Assert.True(attempts[i].Time - attempts[i - 1].Time <= 0.1 + Frame + Eps,
                    "gap between stop attempts: " + LifecycleUtil.F(attempts[i].Time - attempts[i - 1].Time));
            }

            // The controller answers again: one accepted stop, and then nothing more.
            refuse = false;
            double tBack = bench.Clock.Now;
            int before = bench.Output.Calls.Count;
            bench.Run(3.0);
            List<OutputCall> after = bench.Output.Calls.Skip(before).ToList();
            Assert.Single(after);
            Assert.True(LifecycleUtil.IsZeroRumble(after[0]));
            Assert.Equal(OutputStatus.Sent, after[0].Status);
            Assert.True(after[0].Time <= tBack + 0.1 + Frame + Eps);
            Assert.False(bench.Output.IsRumbling);
            Assert.Empty(bench.Errors);
        }

        [Fact]
        public void StopThatIsNeverAccepted_IsNotRetriedForever()
        {
            var bench = new LifecycleBench();
            bool refuse = true;
            bench.Output.Answers = c => refuse && LifecycleUtil.IsZeroRumble(c) ? OutputStatus.Failed : OutputStatus.Sent;
            bench.Send(HapticEvent.ParryPerfect(1));
            bench.Run(20.0);

            List<OutputCall> attempts = bench.Rumble.Where(c => LifecycleUtil.IsZeroRumble(c) && c.Time > 0.0).ToList();
            Assert.InRange(attempts.Count, 50, 110);                // it does insist for a good while...
            Assert.True(attempts.Last().Time <= 12.0, "last attempt at " + LifecycleUtil.F(attempts.Last().Time));   // ...but not forever
            Assert.DoesNotContain(bench.Output.Calls, c => c.Time > 12.0);

            // The engine is not stuck: the next effect plays, and its stop is tried (and accepted) as usual.
            refuse = false;
            double tNext = bench.Clock.Now;
            bench.Send(HapticEvent.ParryPerfect(2));
            bench.Run(1.0);
            Assert.Single(bench.Rumble, c => LifecycleUtil.IsOn(c) && c.Time > tNext);
            Assert.False(bench.Output.IsRumbling);
        }

        [Fact]
        public void StopAnsweredWithUnavailable_IsNotRetried_BeyondTheConfirmation()
        {
            var bench = new LifecycleBench();
            bench.Output.Answers = c => LifecycleUtil.IsZeroRumble(c) ? OutputStatus.Unavailable : OutputStatus.Sent;
            bench.Send(HapticEvent.ParryPerfect(1));
            bench.Run(5.0);

            // "Unavailable" means there is no controller to stop: the stop and its confirmation, nothing else.
            List<OutputCall> attempts = bench.Rumble.Where(c => LifecycleUtil.IsZeroRumble(c) && c.Time > 0.0).ToList();
            Assert.Equal(2, attempts.Count);
        }

        [Fact]
        public void StopRefusedAtSuspend_KeepsBeingRepeatedWhileSuspended()
        {
            var bench = new LifecycleBench();
            bool refuse = false;
            bench.Output.Answers = c => refuse && LifecycleUtil.IsZeroRumble(c) ? OutputStatus.Failed : OutputStatus.Sent;
            bench.Send(HapticEvent.ParryImprecise(1));
            bench.Run(0.05);
            Assert.True(bench.Output.IsRumbling);

            refuse = true;
            double tSuspend = bench.Clock.Now;
            bench.Send(HapticEvent.Suspend(SuspendReason.Paused));
            Assert.Contains(bench.Rumble, c => LifecycleUtil.IsZeroRumble(c) && c.Time == tSuspend && c.Status == OutputStatus.Failed);
            Assert.True(bench.Output.IsRumbling);                   // the controller did not take it
            bench.Run(0.5);
            int attempts = bench.Rumble.Count(c => LifecycleUtil.IsZeroRumble(c) && c.Time >= tSuspend);
            Assert.InRange(attempts, 5, 8);
            Assert.True(bench.Output.IsRumbling);

            refuse = false;
            bench.Run(0.2);
            Assert.False(bench.Output.IsRumbling);
            int calls = bench.Output.Calls.Count;
            bench.Run(3.0);
            Assert.Equal(calls, bench.Output.Calls.Count);          // accepted: no more attempts
            Assert.True(bench.Engine.IsSuspended);
        }
    }

    // =====================================================================================
    //  Robustness: a broken controller, hostile input, a broken clock.
    // =====================================================================================

    public class LifecycleRobustnessTests
    {
        private const double Frame = LifecycleUtil.Frame;

        private static void Arm(LifecycleScriptedOutput output, string what)
        {
            switch (what)
            {
                case "Rumble": output.Throws = c => c.Kind == OutputCallKind.Rumble; break;
                case "Lightbar": output.Throws = c => c.Kind == OutputCallKind.Lightbar; break;
                case "LightbarRestore": output.Throws = c => c.Kind == OutputCallKind.LightbarRestore; break;
                case "Trigger": output.Throws = c => c.Kind == OutputCallKind.Trigger; break;
                case "TriggerClear": output.Throws = c => c.Kind == OutputCallKind.TriggerClear; break;
                case "AllCalls": output.Throws = _ => true; break;
                case "Capabilities": output.ThrowFromCapabilities = true; break;
                case "Name": output.ThrowFromName = true; break;
                default: throw new ArgumentException("unknown fault: " + what, "what");
            }
        }

        private static void Disarm(LifecycleScriptedOutput output)
        {
            output.Throws = null;
            output.ThrowFromCapabilities = false;
            output.ThrowFromName = false;
        }

        [Theory]
        [InlineData("Rumble", "output:rumble")]
        [InlineData("Lightbar", "output:lightbar")]
        [InlineData("LightbarRestore", "output:lightbar-restore")]
        [InlineData("Trigger", "output:trigger")]
        [InlineData("TriggerClear", "output:trigger-clear")]
        [InlineData("AllCalls", "output:rumble")]
        [InlineData("Capabilities", null)]
        [InlineData("Name", null)]
        public void OutputThatThrows_NeverBreaksTheGameLoop_AndTheEngineKeepsWorking(string what, string? expectedError)
        {
            var b = new LifecycleBench();
            Arm(b.Output, what);

            Exception? escaped = Record.Exception(() => b.Storyboard());
            Assert.Null(escaped);

            // The failure is written down (a bounded number of times) instead of being thrown at the game.
            List<HapticLogRecord> errors = b.Errors;
            if (expectedError == null)
            {
                Assert.Empty(errors);
            }
            else
            {
                Assert.Contains(errors, r => r.Name == expectedError && r.Text != null && r.Text.Contains("InvalidOperationException"));
                Assert.InRange(errors.Count, 1, 50);
                Assert.All(errors, r => Assert.StartsWith("output:", r.Name));
                Assert.True(b.Output.Thrown >= errors.Count);
            }

            // One broken channel does not take the others down with it.
            List<OutputCall> calls = b.Output.Calls;
            if (what == "Capabilities")
            {
                Assert.Single(calls);   // only the "motors off" of the very first tick, before the fault
            }
            else if (what != "AllCalls")
            {
                if (what != "Rumble") Assert.Contains(calls, c => LifecycleUtil.IsOn(c) && c.Status == OutputStatus.Sent);
                if (what != "Lightbar") Assert.Contains(calls, c => c.Kind == OutputCallKind.Lightbar && c.Status == OutputStatus.Sent);
                if (what != "Trigger") Assert.Contains(calls, c => c.Kind == OutputCallKind.Trigger && c.Status == OutputStatus.Sent);
                if (what != "TriggerClear") Assert.Contains(calls, c => c.Kind == OutputCallKind.TriggerClear && c.Status == OutputStatus.Sent);
            }
            if (what == "Name")
            {
                Assert.All(b.Log.OfType(HapticLogRecord.TypeOutput).Skip(1), r => Assert.Equal("", r.Text));
            }

            // The controller behaves again: everything that could not be given back is given back...
            Disarm(b.Output);
            b.Send(HapticEvent.Health(100f, 100f));
            b.Run(1.0);
            Assert.True(b.Output.IsNeutral, "left behind after the fault '" + what + "': rumble=" + b.Output.IsRumbling + " light=" + b.Output.LightbarOverridden
                + " L2=" + LifecycleUtil.F(b.Output.LeftTrigger) + " R2=" + LifecycleUtil.F(b.Output.RightTrigger));

            // ...and every channel works as if nothing had happened.
            double t = b.Clock.Now;
            b.Send(HapticEvent.ParryPerfect(900));
            b.Run(1.0);
            Assert.Single(b.Rumble, c => LifecycleUtil.IsOn(c) && c.Time > t && c.Status == OutputStatus.Sent);
            Assert.False(b.Output.IsRumbling);
            b.Send(HapticEvent.Health(10f, 100f));
            b.EveryFrame = () => b.Send(HapticEvent.ChargeProgress(TriggerSide.Left, 0.5f));
            b.Run(0.3);
            Assert.True(b.Output.LightbarOverridden);
            Assert.True(b.Output.LeftTrigger > 0f);
            b.EveryFrame = null;

            Assert.Null(Record.Exception(() => b.Engine.Shutdown()));
            Assert.True(b.Engine.IsDisposed);
            Assert.True(b.Output.IsNeutral);
        }

        [Fact]
        public void Shutdown_WithAnOutputThatThrowsFromEverything_DoesNotThrow_AndStillTriesToGiveEverythingBack()
        {
            var b = new LifecycleBench();
            b.Send(HapticEvent.Health(10f, 100f));
            b.Send(HapticEvent.ParryImprecise(1));
            b.EveryFrame = () => b.Send(HapticEvent.ChargeProgress(TriggerSide.Right, 0.8f));
            b.Run(0.1);
            b.EveryFrame = null;
            Assert.True(b.Output.IsRumbling);
            Assert.True(b.Output.LightbarOverridden);
            Assert.True(b.Output.RightTrigger > 0f);

            b.Output.Throws = _ => true;
            b.Output.ThrowFromName = true;
            int before = b.Output.Calls.Count;
            Assert.Null(Record.Exception(() => b.Engine.Shutdown(SuspendReason.Quit)));
            Assert.True(b.Engine.IsDisposed);

            List<OutputCall> attempts = b.Output.Calls.Skip(before).ToList();
            Assert.Contains(attempts, LifecycleUtil.IsZeroRumble);
            Assert.Contains(attempts, c => c.Kind == OutputCallKind.LightbarRestore);
            Assert.Contains(attempts, c => c.Kind == OutputCallKind.TriggerClear && c.Side == TriggerSide.Right);

            // Disposed is disposed, even though nothing went through.
            int count = b.Output.Calls.Count;
            b.Send(HapticEvent.ParryPerfect(2));
            b.Run(1.0);
            Assert.Null(Record.Exception(() => b.Engine.Shutdown()));
            Assert.Equal(count, b.Output.Calls.Count);
        }

        [Theory]
        [InlineData(OutputStatus.Unavailable)]
        [InlineData(OutputStatus.Failed)]
        public void OutputThatAnswersEveryCallWithAProblem_IsHandledQuietly_AndStateIsAppliedWhenItReturns(OutputStatus status)
        {
            var b = new LifecycleBench();
            b.Output.Answers = _ => status;

            Assert.Null(Record.Exception(() => b.Storyboard()));
            Assert.Empty(b.Errors);                       // a status is not an error
            Assert.True(b.Output.IsNeutral);              // nothing was ever accepted
            List<HapticLogRecord> outputs = b.Log.OfType(HapticLogRecord.TypeOutput).Skip(1).ToList();
            Assert.True(outputs.Count > 20);
            Assert.All(outputs, r => Assert.Equal(status.ToString(), r.Status));
            Assert.Contains(outputs, r => r.Name == "rumble");
            Assert.Contains(outputs, r => r.Name == "lightbar");
            Assert.Contains(outputs, r => r.Name == "trigger");

            // The controller is back while health is still low and a charge is being reported.
            b.Output.Answers = null;
            b.EveryFrame = () => b.Send(HapticEvent.ChargeProgress(TriggerSide.Right, 0.5f));
            b.Run(0.3);
            Assert.True(b.Output.LightbarOverridden);
            Assert.True(b.Output.RightTrigger > 0f);
            double t = b.Clock.Now;
            b.Send(HapticEvent.ParryPerfect(77));
            b.Run(Frame * 2);
            Assert.True(b.Output.IsRumbling);
            Assert.Contains(b.Rumble, c => LifecycleUtil.IsOn(c) && c.Time > t && c.Status == OutputStatus.Sent);

            b.EveryFrame = null;
            b.Send(HapticEvent.ChargeEnded());
            b.Send(HapticEvent.Health(100f, 100f));
            b.Run(1.0);
            Assert.True(b.Output.IsNeutral);
        }

        [Fact]
        public void OutputWithoutAnyCapability_IsNeverCalled_AndEachChannelIsReportedOnce()
        {
            var b = new LifecycleBench(caps: OutputCapabilities.None);
            b.Storyboard();
            b.Engine.Shutdown();

            Assert.Empty(b.Output.Calls);
            Assert.Empty(b.Errors);
            foreach (string channel in new[] { "rumble", "lightbar", "trigger" })
            {
                Assert.Single(b.Log.Records, r => r.Type == HapticLogRecord.TypeOutput && r.Name == channel);
            }
            Assert.All(b.Log.OfType(HapticLogRecord.TypeOutput), r => Assert.Equal("Unsupported", r.Status));
            // The engine itself still follows the game: effects are chosen, only nothing is sent.
            Assert.Contains("ParryImprecise", LifecycleUtil.EffectStarts(b.Log.Records));
            Assert.Contains("Death", LifecycleUtil.EffectStarts(b.Log.Records));
        }

        [Fact]
        public void UnknownEventKinds_AndDefaultEvents_AreIgnored()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100f, 100f));
            rig.Run(0.2);
            int calls = rig.Output.Calls.Count;
            int logged = rig.Log.Records.Count;

            rig.Send(default(HapticEvent));
            rig.Send(new HapticEvent { Kind = (HapticEventKind)999, ContactId = 5, A = 1f, B = 1f, C = 1f, Arg = 1 });
            rig.Send(new HapticEvent { Kind = (HapticEventKind)(-7), A = float.NaN });
            rig.Send(new HapticEvent { Kind = (HapticEventKind)12345, Arg = int.MinValue });
            rig.Run(2.0);

            Assert.Equal(calls, rig.Output.Calls.Count);
            List<HapticLogRecord> added = rig.Log.Records.Skip(logged).ToList();
            Assert.Equal(4, added.Count);                                         // each one is noted, none does anything
            Assert.All(added, r => Assert.Equal(HapticLogRecord.TypeEvent, r.Type));
            Assert.Equal("ignored", added[0].Status);
            Assert.Equal("None", added[0].Name);
            Assert.All(added.Skip(1), r => Assert.Equal("unknown event", r.Status));
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);

            // Whatever the state, they stay harmless.
            rig.Send(new HapticEvent { Kind = (HapticEventKind)999, Simulated = true });
            Assert.Equal("no demo running", rig.Log.Records.Last().Status);
            rig.Send(HapticEvent.Suspend(SuspendReason.Paused));
            rig.Send(new HapticEvent { Kind = (HapticEventKind)999 });
            Assert.Equal("suspended", rig.Log.Records.Last().Status);
            rig.Send(HapticEvent.Resume());
            rig.Send(HapticEvent.DemoBegin());
            rig.Send(new HapticEvent { Kind = (HapticEventKind)999 });
            Assert.Equal("demo running", rig.Log.Records.Last().Status);
            rig.Send(new HapticEvent { Kind = (HapticEventKind)999, Simulated = true });
            Assert.Equal("unknown event", rig.Log.Records.Last().Status);
            rig.Send(HapticEvent.DemoEnd());
            rig.Run(1.0);

            Assert.DoesNotContain(rig.Output.Calls, c => LifecycleUtil.IsOn(c) || c.Kind == OutputCallKind.Lightbar || c.Kind == OutputCallKind.Trigger);
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeError || r.Type == HapticLogRecord.TypeEffect);

            rig.Send(HapticEvent.ParryPerfect(1));
            rig.Run(0.02);
            Assert.True(rig.Output.IsRumbling);
        }

        [Fact]
        public void EveryEventKind_WithHostilePayloads_NeverCausesAnInternalError_OrAnInvalidCommand()
        {
            var rig = new TestRig();
            float[] nasty =
            {
                0f, -1f, 1f, 0.5f, float.NaN, float.PositiveInfinity, float.NegativeInfinity,
                float.MaxValue, float.MinValue, float.Epsilon, 1e-20f, 1e20f,
            };
            int[] args = { 0, 1, -1, 2, 7, int.MinValue, int.MaxValue };
            long[] contacts = { 0, 1, -1, long.MinValue, long.MaxValue };
            int n = 0;

            Action<int, bool?> sweep = (kind, simulated) =>
            {
                for (int i = 0; i < nasty.Length; i++)
                {
                    rig.Send(new HapticEvent
                    {
                        Kind = (HapticEventKind)kind,
                        A = nasty[i],
                        B = nasty[(i * 7 + n) % nasty.Length],
                        C = nasty[(i * 5 + n / 3 + 1) % nasty.Length],
                        Arg = args[n % args.Length],
                        ContactId = contacts[n % contacts.Length],
                        Simulated = simulated ?? (n % 4 == 3),
                    });
                    rig.Clock.Advance(Frame);
                    rig.Engine.Tick();
                    n++;
                }
            };

            // 1. Every kind (and a few numbers that are no kind at all), in order, from the normal state.
            for (int kind = -2; kind <= 25; kind++) sweep(kind, null);
            // 2. In reverse: this time the demo and the suspension begin first, so the rest arrives in those states.
            for (int kind = 25; kind >= -2; kind--) sweep(kind, null);
            // 3. Everything as simulated events inside a demo.
            rig.Send(HapticEvent.Resume());
            rig.Send(HapticEvent.DemoBegin());
            for (int kind = 1; kind <= 15; kind++) sweep(kind, true);
            sweep(20, true);
            sweep(21, true);
            Assert.True(n > 800);

            // Nothing blew up inside (an internal exception would have been logged as an error)...
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeError);
            // ...every record can be written and read back...
            Assert.All(rig.Log.Records, r =>
            {
                HapticLogRecord parsed;
                Assert.True(HapticLogRecord.TryParse(r.ToJson(), out parsed), r.ToJson());
            });
            // ...and the controller only ever received commands it can execute.
            Assert.True(rig.Output.Calls.Count > 50);
            foreach (OutputCall c in rig.Output.Calls)
            {
                switch (c.Kind)
                {
                    case OutputCallKind.Rumble:
                        Assert.True(c.A >= 0f && c.A <= 1f && c.B >= 0f && c.B <= 1f, c.ToString());
                        break;
                    case OutputCallKind.Lightbar:
                        Assert.True(c.A >= 0f && c.A <= 255f && c.B >= 0f && c.B <= 255f && c.C >= 0f && c.C <= 255f, c.ToString());
                        break;
                    case OutputCallKind.Trigger:
                        Assert.True(c.A >= 0f && c.A <= 0.9f + 1e-6f && c.B >= 0f && c.B <= 1f, c.ToString());
                        break;
                }
            }

            // Back to a sane game: nothing is stuck.
            rig.Send(HapticEvent.DemoEnd());
            rig.Send(HapticEvent.Resume(100f, 100f));
            rig.Send(HapticEvent.Revive(100f, 100f));
            rig.Send(HapticEvent.Health(100f, 100f));
            rig.Send(HapticEvent.ChargeEnded());
            rig.Send(HapticEvent.TalismanCancelled());
            rig.Send(HapticEvent.NativeRumbleStop());
            rig.Run(2.0);
            Assert.False(rig.Engine.IsSuspended);
            Assert.False(rig.Engine.IsDemoActive);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.True(rig.Output.IsNeutral);

            int before = rig.Output.Calls.Count;
            rig.Send(HapticEvent.ParryPerfect(424242));
            rig.Run(1.0);
            Assert.Single(LifecycleUtil.Since(rig, before), LifecycleUtil.IsOn);
            Assert.True(rig.Output.IsNeutral);
        }

        [Fact]
        public void GarbageSettings_AreSanitized_AndNeverProduceAnInvalidCommand()
        {
            var b = new LifecycleBench();
            var garbage = new HapticSettings
            {
                MasterIntensity = 1e9f,
                MaxRumble = float.PositiveInfinity,
                MaxEffectMs = int.MaxValue,
                DuplicateWindowMs = -5,
                CoalesceWindowMs = int.MinValue,
                RetriggerGapMs = 99999,
                RumbleKeepAliveMs = -1,
                ZeroConfirmMs = int.MaxValue,
                ParryPerfect = new ParrySettings { DurationMs = int.MaxValue, Low = float.NaN, High = 1e9f, TextureHz = float.PositiveInfinity, TextureDepth = -3f },
                ParryImprecise = null!,
                ParryLate = null!,
                Damage = new DamageSettings { MinIntensity = 5f, MaxIntensity = -5f, MinMs = int.MaxValue, MaxMs = int.MinValue, FullScaleFraction = 0f, HighRatio = float.NaN, CombineWindowMs = -1 },
                LowHealth = new LowHealthSettings { EnterFraction = 9f, ExitFraction = -9f, BeatsPerMinute = float.NaN, Red = 999, Green = -1, Blue = int.MinValue, FloorBrightness = 7f, UpdateHz = 0 },
                Charge = new ChargeSettings { StartPosition = 9f, MinStrength = 9f, MaxStrength = -9f, StaleMs = 0, UpdateHz = int.MaxValue },
                Talisman = null!,
                Death = new DeathSettings { DurationMs = int.MaxValue, StartIntensity = float.PositiveInfinity, HighRatio = 99f, ImplicitReviveMs = -1 },
                Native = new NativeRumbleSettings { Intensity = float.NaN, ReplaceWindowMs = -1, SuppressAfterMs = int.MaxValue, MaxSeconds = int.MaxValue },
            };

            b.Engine.Settings = garbage;                 // assigning sanitizes
            Assert.Same(garbage, b.Engine.Settings);
            Assert.NotNull(garbage.ParryImprecise);
            Assert.NotNull(garbage.ParryLate);
            Assert.NotNull(garbage.Talisman);
            Assert.InRange(garbage.MasterIntensity, 0f, 2f);
            Assert.InRange(garbage.MaxRumble, 0f, 1f);
            Assert.InRange(garbage.MaxEffectMs, 50, 5000);
            Assert.InRange(garbage.Death.DurationMs, 50, garbage.MaxEffectMs);
            Assert.InRange(garbage.Native.MaxSeconds, 1, 30);
            Assert.True(garbage.LowHealth.ExitFraction >= garbage.LowHealth.EnterFraction);

            Assert.Null(Record.Exception(() => b.Storyboard()));
            Assert.Empty(b.Errors);
            foreach (OutputCall c in b.Output.Calls)
            {
                switch (c.Kind)
                {
                    case OutputCallKind.Rumble:
                        Assert.True(c.A >= 0f && c.A <= 1f && c.B >= 0f && c.B <= 1f, c.ToString());
                        break;
                    case OutputCallKind.Trigger:
                        Assert.True(c.A >= 0f && c.A <= 1f && c.B >= 0f && c.B <= 1f, c.ToString());
                        break;
                }
            }

            // No settings at all means the defaults, not a crash.
            b.Engine.Settings = null!;
            Assert.NotNull(b.Engine.Settings);
            Assert.Equal(new HapticSettings().MaxEffectMs, b.Engine.Settings.MaxEffectMs);
            b.Send(HapticEvent.Health(100f, 100f));
            b.Send(HapticEvent.Revive(100f, 100f));
            b.Run(6.0);
            Assert.True(b.Output.IsNeutral);
        }

        [Fact]
        public void Constructor_RequiresAClockAndAnOutput_ButNeitherSettingsNorALog()
        {
            var clock = new ManualClock();
            var output = new RecordingOutput(clock);
            Assert.Throws<ArgumentNullException>(() => new HapticEngine(null!, output));
            Assert.Throws<ArgumentNullException>(() => new HapticEngine(clock, null!));

            var engine = new HapticEngine(clock, output, null, null);
            Assert.NotNull(engine.Settings);
            engine.WriteSessionHeader("game", "1.0");
            engine.LogError("where", "what");
            engine.LogState("name", "text");
            engine.Submit(HapticEvent.ParryPerfect(1));
            clock.Advance(Frame);
            engine.Tick();
            Assert.True(output.IsRumbling);
            engine.Shutdown();
            Assert.True(output.IsNeutral);
        }

        [Fact]
        public void ClockJumpingFarAhead_EndsEverythingTimed_AtOnce()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(10f, 100f));
            rig.Send(HapticEvent.ParryImprecise(1));
            rig.EveryFrame = _ =>
            {
                rig.Send(HapticEvent.TalismanPrepare());
                rig.Send(HapticEvent.ChargeProgress(TriggerSide.Right, 0.5f));
            };
            rig.Run(0.1);
            rig.EveryFrame = null;
            Assert.True(rig.Output.IsRumbling);
            Assert.True(rig.Output.RightTriggerStrength > 0f);

            rig.Clock.Advance(3600.0);                    // the machine slept for an hour
            rig.Engine.Tick();

            Assert.False(rig.Output.IsRumbling);
            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            Assert.False(rig.Engine.IsCharging);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.True(rig.Engine.IsLowHealthAlertActive);   // low health is a state, not a pulse: it stays
            rig.Run(1.0);
            Assert.True(rig.Output.LightbarOverridden);
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeError);
        }

        [Fact]
        public void ClockJumpingBackwards_NeverThrows_AndTheMotorsDoNotStayOn()
        {
            var b = new LifecycleBench(startTime: 100.0);
            b.Send(HapticEvent.Health(100f, 100f));
            b.Send(HapticEvent.ParryImprecise(1));
            b.Run(0.05);
            Assert.True(b.Output.IsRumbling);

            b.Clock.Now -= 30.0;                          // the clock breaks its promise, once
            Exception? escaped = Record.Exception(() => b.Run(40.0));   // long enough to pass the old time again
            Assert.Null(escaped);
            Assert.Empty(b.Errors);
            Assert.False(b.Output.IsRumbling);
            Assert.Equal(EffectKind.None, b.Engine.CurrentEffect);
            Assert.All(b.Rumble, c => Assert.True(c.A >= 0f && c.A <= 1f && c.B >= 0f && c.B <= 1f, c.ToString()));

            // And it is a working engine afterwards.
            double t = b.Clock.Now;
            b.Send(HapticEvent.ParryPerfect(2));
            b.Run(1.0);
            Assert.Single(b.Rumble, c => LifecycleUtil.IsOn(c) && c.Time > t);
            Assert.False(b.Output.IsRumbling);
            b.Send(HapticEvent.Health(10f, 100f));
            b.Run(0.2);
            Assert.True(b.Output.LightbarOverridden);
            b.Engine.Shutdown();
            Assert.True(b.Output.IsNeutral);
        }

        [Fact]
        public void ClockJumpingBackwards_DoesNotKeepAnAbandonedPreparationOnTheMotors()
        {
            var b = new LifecycleBench(startTime: 100.0);
            b.EveryFrame = () => b.Send(HapticEvent.TalismanPrepare(0.8f));
            b.Run(0.5);
            Assert.True(b.Output.IsRumbling);

            b.EveryFrame = null;                          // the game stops reporting the preparation...
            b.Clock.Now -= 30.0;                          // ...at the moment the clock steps back
            b.Run(2.0);                                   // StaleMs is 350 ms; even PrepareMaxMs is only 8 s

            Assert.False(b.Output.IsRumbling, "two seconds after the last report the preparation still vibrates at ("
                + LifecycleUtil.F(b.Output.Low) + ", " + LifecycleUtil.F(b.Output.High) + ")");
        }

        [Fact]
        public void ClockJumpingBackwards_DoesNotReplayAnOldEffectLater()
        {
            var b = new LifecycleBench(startTime: 100.0);
            b.Send(HapticEvent.Death());
            b.Run(0.3);
            Assert.True(b.Output.IsRumbling);

            b.Clock.Now -= 5.0;
            // Whatever the engine makes of the jump, an effect of at most 650 ms cannot still be heard seconds later.
            var onAfter = new List<double>();
            for (int tick = 1; tick <= 8 * 120; tick++)
            {
                b.Run(Frame);
                if (b.Output.IsRumbling && tick > 2 * 120) onAfter.Add(tick * Frame);
            }
            Assert.True(onAfter.Count == 0, "the motors were on again " + (onAfter.Count == 0 ? "" : LifecycleUtil.F(onAfter[0])) + " s after the jump");
        }

        [Fact]
        public void ClockJumpingBackwards_DoesNotMuteNewEvents()
        {
            var b = new LifecycleBench(startTime: 100.0);
            b.Send(HapticEvent.Health(100f, 100f));
            b.Send(HapticEvent.ParryPerfect());           // no contact id, as a simple adapter sends it
            b.Run(1.0);

            b.Clock.Now -= 30.0;
            b.Run(1.0);
            int before = b.Output.Calls.Count;
            b.Send(HapticEvent.ParryPerfect());           // a new parry, a full second of play later
            Assert.Equal("ok", b.LastStatus("ParryPerfect"));
            b.Run(0.5);
            Assert.Contains(b.Output.Calls.Skip(before), LifecycleUtil.IsOn);
        }
    }

    // [[LIFECYCLE-APPEND]]
}
