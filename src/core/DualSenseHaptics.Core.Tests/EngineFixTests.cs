using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DualSenseHaptics.Core;
using Xunit;

namespace DualSenseHaptics.Core.Tests
{
    // =====================================================================================
    //  Helpers of this file. Simulated time only; the only "random" numbers come from a
    //  fixed-seed generator, so every run is the same run.
    // =====================================================================================

    internal static class EngineFixKit
    {
        public const double Frame = TestRig.Frame;
        public const double Eps = 1e-6;
        public const string StartedLate = "started late (long frame)";
        public const string Coalesced = "coalesced with the previous parry";
        public const ImpactFlags Clean = ImpactFlags.Parryable | ImpactFlags.FacingOk;

        /// <summary>Never the machine's culture (pt-BR writes a decimal comma).</summary>
        public static string F(double v)
        {
            return v.ToString("0.######", CultureInfo.InvariantCulture);
        }

        public static bool IsOn(OutputCall c)
        {
            return c.Kind == OutputCallKind.Rumble && (c.A > 0f || c.B > 0f);
        }

        /// <summary>The only commands allowed while the engine is suspended: stop, give the light back, release the triggers.</summary>
        public static bool GivesBack(OutputCall c)
        {
            return (c.Kind == OutputCallKind.Rumble && c.A == 0f && c.B == 0f)
                || c.Kind == OutputCallKind.LightbarRestore
                || c.Kind == OutputCallKind.TriggerClear;
        }

        public static List<(double Start, double End)> Bursts(IEnumerable<OutputCall> calls)
        {
            var bursts = new List<(double, double)>();
            double start = double.NaN;
            foreach (OutputCall c in calls)
            {
                if (c.Kind != OutputCallKind.Rumble) continue;
                bool on = IsOn(c);
                if (on && double.IsNaN(start)) start = c.Time;
                else if (!on && !double.IsNaN(start))
                {
                    bursts.Add((start, c.Time));
                    start = double.NaN;
                }
            }
            if (!double.IsNaN(start)) bursts.Add((start, double.PositiveInfinity));
            return bursts;
        }

        public static string Dump(IEnumerable<OutputCall> calls)
        {
            return string.Join("\n", calls.Select(c => c.ToString()));
        }

        public static void Between(double min, double max, double actual, string what)
        {
            Assert.True(actual >= min - Eps && actual <= max + Eps, what + ": expected " + F(min) + ".." + F(max) + " but was " + F(actual));
        }

        /// <summary>One event per short effect, by name, so theory rows stay readable.</summary>
        public static HapticEvent Event(string kind, long contact = 700)
        {
            switch (kind)
            {
                case "ParryPerfect": return HapticEvent.ParryPerfect(contact);
                case "ParryImprecise": return HapticEvent.ParryImprecise(contact);
                case "ParryLate": return HapticEvent.ParryLate(contact);
                case "DamageLight": return HapticEvent.Damage(1f, 90f, 100f, contact);      // 1% of max health: 117 ms
                case "DamageHeavy": return HapticEvent.Damage(30f, 60f, 100f, contact);     // full scale: 320 ms
                case "Detonation": return HapticEvent.TalismanDetonated();
                case "Native": return HapticEvent.NativeRumble(0.6f, 0.4f, 0.05f);
                case "Death": return HapticEvent.Death();
                default: throw new ArgumentException("unknown effect: " + kind, "kind");
            }
        }

        public static string EffectName(string kind)
        {
            switch (kind)
            {
                case "DamageLight":
                case "DamageHeavy": return "Damage";
                case "Detonation": return "TalismanDetonation";
                default: return kind;
            }
        }

        /// <summary>When the motors should be on, in milliseconds from the start of the effect (default settings).</summary>
        public static (int From, int To)[] Shape(string kind)
        {
            switch (kind)
            {
                case "ParryPerfect": return new[] { (0, 45) };
                case "ParryImprecise": return new[] { (0, 230) };
                case "ParryLate": return new[] { (0, 40), (120, 160) };
                case "DamageLight": return new[] { (0, 117) };
                case "DamageHeavy": return new[] { (0, 320) };
                case "Detonation": return new[] { (0, 160) };
                case "Native": return new[] { (0, 50) };
                case "Death": return new[] { (0, 650) };
                default: throw new ArgumentException("unknown effect: " + kind, "kind");
            }
        }

        /// <summary>The bursts are the effect's own shape, counted from <paramref name="origin"/>, give or take one frame.</summary>
        public static void HasShape(string kind, double origin, EngineFixBench b, double frame = Frame)
        {
            (int From, int To)[] shape = Shape(kind);
            var bursts = Bursts(b.Output.Calls);
            Assert.True(shape.Length == bursts.Count, kind + ": expected " + shape.Length + " burst(s), got " + bursts.Count + "\n" + Dump(b.Output.Calls));
            for (int i = 0; i < shape.Length; i++)
            {
                double from = origin + shape[i].From / 1000.0;
                double to = origin + shape[i].To / 1000.0;
                Between(from, from + frame, bursts[i].Start, kind + " burst " + i + " start");
                Between(to - frame, to + frame, bursts[i].End, kind + " burst " + i + " end");
            }
        }

        /// <summary>Same commands with the same values at the same moments, once <paramref name="shift"/> is added to the first list.</summary>
        public static void SameCalls(IList<OutputCall> expected, double shift, IList<OutputCall> actual)
        {
            string both = "expected (shifted by " + F(shift) + "):\n" + Dump(expected) + "\nactual:\n" + Dump(actual);
            Assert.True(expected.Count == actual.Count, both);
            for (int i = 0; i < expected.Count; i++)
            {
                OutputCall e = expected[i], a = actual[i];
                Assert.True(e.Kind == a.Kind && Math.Abs(e.A - a.A) < 0.0101f && Math.Abs(e.B - a.B) < 0.0101f && Math.Abs(e.C - a.C) < 0.0101f
                    && e.Side == a.Side && Math.Abs(e.Time + shift - a.Time) < 1e-4, "call " + i + " differs\n" + both);
            }
        }

        public static void LogTimesNeverDecrease(IList<HapticLogRecord> log)
        {
            double last = 0.0;
            for (int i = 0; i < log.Count; i++)
            {
                Assert.True(log[i].T >= last, "record " + i + " goes back from " + F(last) + ": " + log[i].ToJson());
                last = log[i].T;
            }
        }
    }

    /// <summary>What the engine is told the time is: real (simulated) time, passed through a fault.</summary>
    internal sealed class EngineFixClock : IHapticClock
    {
        private readonly ManualClock _real;
        public Func<double, double>? Read;

        public EngineFixClock(ManualClock real)
        {
            _real = real;
        }

        public double Now { get { return Read == null ? _real.Now : Read(_real.Now); } }
    }

    /// <summary>
    /// The engine on a clock that may lie, against a controller that records in REAL time.
    /// Unlike <see cref="TestRig"/>, ticks and events are placed exactly where the test wants them.
    /// </summary>
    internal sealed class EngineFixBench
    {
        public readonly ManualClock Real = new ManualClock();
        public readonly EngineFixClock Clock;
        public readonly RecordingOutput Output;
        public readonly MemoryHapticLog Log = new MemoryHapticLog();
        public readonly HapticSettings Settings = Reference.Settings();
        public readonly HapticEngine Engine;
        public Action? EveryFrame;

        public EngineFixBench(Func<double, double>? read = null, Action<HapticSettings>? tune = null)
        {
            Clock = new EngineFixClock(Real) { Read = read };
            Output = new RecordingOutput(Real);
            if (tune != null) tune(Settings);
            Engine = new HapticEngine(Clock, Output, Settings, Log);
            Engine.Tick();
        }

        public double Now { get { return Real.Now; } }

        public string? Send(HapticEvent e)
        {
            Engine.Submit(e);
            return Log.Records[Log.Records.Count - 1].Status;
        }

        public string? SendAt(double t, HapticEvent e)
        {
            Real.Set(t);
            return Send(e);
        }

        public void TickAt(double t)
        {
            Real.Set(t);
            Engine.Tick();
        }

        public void Run(double seconds, double frame = EngineFixKit.Frame)
        {
            double origin = Real.Now;
            int frames = (int)Math.Round(seconds / frame);
            for (int i = 1; i <= frames; i++)
            {
                Real.Set(origin + i * frame);
                if (EveryFrame != null) EveryFrame();
                Engine.Tick();
            }
        }

        /// <summary>Submits everything now and lets one frame of this length pass before the engine ticks again.</summary>
        public double LongFrame(int frameMs, params HapticEvent[] events)
        {
            foreach (HapticEvent e in events) Engine.Submit(e);
            double tick = Real.Now + frameMs / 1000.0;
            TickAt(tick);
            return tick;
        }

        public List<string> Texts(string type, string name)
        {
            return Log.Records.Where(r => r.Type == type && r.Name == name).Select(r => r.Text ?? "").ToList();
        }

        public List<string> EffectTexts(string name)
        {
            return Texts(HapticLogRecord.TypeEffect, name);
        }

        public List<string?> Statuses(string eventName)
        {
            return Log.Records.Where(r => r.Type == HapticLogRecord.TypeEvent && r.Name == eventName).Select(r => r.Status).ToList();
        }

        public int LateStarts { get { return Log.Records.Count(r => r.Type == HapticLogRecord.TypeEffect && r.Text == EngineFixKit.StartedLate); } }

        public List<OutputCall> OnCalls { get { return Output.Calls.Where(EngineFixKit.IsOn).ToList(); } }
    }

    // =====================================================================================
    //  C8: effects asked for during one long frame
    // =====================================================================================

    public class EngineFixLongFrameTests
    {
        private const double Frame = EngineFixKit.Frame;

        private static EngineFixBench Quiet(Action<HapticSettings>? tune = null)
        {
            var b = new EngineFixBench(null, tune);
            b.Run(0.5);
            Assert.Empty(b.OnCalls);
            return b;
        }

        [Theory]
        [InlineData("ParryPerfect", 46)]
        [InlineData("ParryPerfect", 100)]
        [InlineData("ParryPerfect", 249)]
        [InlineData("ParryImprecise", 231)]
        [InlineData("ParryImprecise", 249)]
        [InlineData("ParryLate", 161)]
        [InlineData("ParryLate", 249)]
        [InlineData("DamageLight", 118)]
        [InlineData("DamageLight", 249)]
        [InlineData("Detonation", 161)]
        [InlineData("Detonation", 249)]
        [InlineData("Native", 51)]
        [InlineData("Native", 249)]
        public void EffectThatWouldHaveFitInsideTheLongFrame_IsPlayedWhole_FromTheFirstTick(string kind, int frameMs)
        {
            var b = Quiet();
            double tick = b.LongFrame(frameMs, EngineFixKit.Event(kind));
            Assert.True(b.Output.IsRumbling, "nothing is felt at the first tick");
            b.Run(3.0);

            EngineFixKit.HasShape(kind, tick, b);
            Assert.Equal(new[] { "start", EngineFixKit.StartedLate, "end: finished" }, b.EffectTexts(EngineFixKit.EffectName(kind)));
            Assert.Equal(1, b.LateStarts);
        }

        [Theory]
        [InlineData("ParryPerfect", 20)]
        [InlineData("ParryPerfect", 33)]
        [InlineData("ParryImprecise", 20)]
        [InlineData("ParryImprecise", 200)]
        [InlineData("ParryLate", 20)]
        [InlineData("DamageLight", 100)]
        [InlineData("DamageHeavy", 100)]
        [InlineData("DamageHeavy", 300)]
        [InlineData("Detonation", 140)]
        [InlineData("Native", 33)]
        [InlineData("Death", 250)]
        [InlineData("Death", 500)]
        public void EffectStillRunningAtTheFirstTick_PlaysItsRemainder_AndEndsAtItsOwnTime(string kind, int frameMs)
        {
            var b = Quiet();
            double asked = b.Now;
            double tick = b.LongFrame(frameMs, EngineFixKit.Event(kind));
            Assert.True(b.Output.IsRumbling, "nothing is felt at the first tick");
            b.Run(3.0);

            (int From, int To)[] shape = EngineFixKit.Shape(kind);
            var bursts = EngineFixKit.Bursts(b.Output.Calls);
            Assert.Equal(shape.Length, bursts.Count);
            Assert.Equal(tick, bursts[0].Start, 6);
            for (int i = 0; i < shape.Length; i++)
            {
                double end = asked + shape[i].To / 1000.0;
                EngineFixKit.Between(end - Frame, end + Frame, bursts[i].End, "end of burst " + i);
            }
            Assert.Equal(0, b.LateStarts);
        }

        [Theory]
        [InlineData("ParryPerfect", 251)]
        [InlineData("ParryPerfect", 2000)]
        [InlineData("ParryImprecise", 251)]
        [InlineData("ParryImprecise", 500)]
        [InlineData("ParryLate", 251)]
        [InlineData("ParryLate", 1000)]
        [InlineData("DamageLight", 251)]
        [InlineData("DamageHeavy", 321)]
        [InlineData("DamageHeavy", 2000)]
        [InlineData("Detonation", 251)]
        [InlineData("Native", 251)]
        [InlineData("Death", 651)]
        [InlineData("Death", 2000)]
        public void EffectOlderThanTheLimit_IsNotPlayed(string kind, int frameMs)
        {
            var b = Quiet();
            b.LongFrame(frameMs, EngineFixKit.Event(kind));
            b.Run(3.0);

            Assert.Empty(b.OnCalls);
            Assert.Equal(new[] { "start", "end: finished" }, b.EffectTexts(EngineFixKit.EffectName(kind)));
            Assert.Equal(0, b.LateStarts);
        }

        [Fact]
        public void ShortenedDeath_IsRescuedLikeAnyOtherShortEffect_AndStaysDecreasing()
        {
            var b = Quiet(s => s.Death.DurationMs = 200);
            double tick = b.LongFrame(220, HapticEvent.Death());
            b.Run(3.0);

            var burst = Assert.Single(EngineFixKit.Bursts(b.Output.Calls));
            Assert.Equal(tick, burst.Start, 6);
            EngineFixKit.Between(0.2 - Frame, 0.2 + Frame, burst.End - burst.Start, "length");
            List<OutputCall> on = b.OnCalls;
            Assert.Equal(0.85f, on[0].A, 2);
            for (int i = 1; i < on.Count; i++) Assert.True(on[i].A <= on[i - 1].A && on[i].B <= on[i - 1].B, EngineFixKit.Dump(on));
        }

        [Theory]
        [InlineData(50)]
        [InlineData(100)]
        [InlineData(119)]
        [InlineData(130)]
        [InlineData(155)]
        public void LateParry_AfterALongFrame_IsStillTwoPulses(int frameMs)
        {
            var b = Quiet();
            b.LongFrame(frameMs, HapticEvent.ParryLate(1));
            b.Run(3.0);

            // Two pulses are the whole meaning of this signal: one alone reads as a parry that worked.
            Assert.Equal(2, EngineFixKit.Bursts(b.Output.Calls).Count);
        }

        [Theory]
        [InlineData("ParryPerfect")]
        [InlineData("ParryImprecise")]
        [InlineData("DamageLight")]
        [InlineData("Detonation")]
        [InlineData("Native")]
        public void EffectThatWasAlreadyFelt_IsNotStartedAgain_AfterALongFrame(string kind)
        {
            var b = Quiet();
            double asked = b.Now;
            b.Send(EngineFixKit.Event(kind));
            b.Engine.Tick();                               // felt at once...
            Assert.True(b.Output.IsRumbling);
            b.TickAt(asked + 0.24);                        // ...and long over at the next tick
            Assert.False(b.Output.IsRumbling);
            b.Run(3.0);

            var burst = Assert.Single(EngineFixKit.Bursts(b.Output.Calls));
            Assert.Equal(asked, burst.Start, 6);
            Assert.Equal(asked + 0.24, burst.End, 6);
            Assert.Equal(0, b.LateStarts);
        }

        [Fact]
        public void ConfirmedLateParry_ThatWasAlreadyFelt_IsNotStartedAgain_AfterALongFrame()
        {
            var b = Quiet();
            b.Send(HapticEvent.ParryableImpact(5, EngineFixKit.Clean));
            b.Run(0.05);
            b.Send(HapticEvent.ParryPressStatus(PressStatus.Held));
            b.Send(HapticEvent.ParryPressed());
            b.Run(0.05);
            b.Send(HapticEvent.ParryPressStatus(PressStatus.Unused));
            b.Engine.Tick();                               // confirmed and felt in this very tick
            Assert.True(b.Output.IsRumbling);
            b.TickAt(b.Now + 0.2);                         // the 160 ms signal is over by now
            Assert.False(b.Output.IsRumbling, "the signal starts again");
            b.Run(3.0);

            Assert.Single(EngineFixKit.Bursts(b.Output.Calls));
            Assert.Equal(0, b.LateStarts);
        }

        [Theory]
        [InlineData("ParryImprecise", "Detonation", 240)]
        [InlineData("ParryImprecise", "DamageLight", 240)]
        [InlineData("Detonation", "DamageLight", 200)]
        [InlineData("ParryLate", "DamageLight", 200)]
        [InlineData("ParryLate", "Detonation", 200)]
        [InlineData("ParryPerfect", "Native", 100)]
        [InlineData("DamageLight", "Native", 200)]
        public void EffectsQueuedInOneLongFrame_OnlyTheTopOneIsFelt(string top, string lower, int frameMs)
        {
            var alone = Quiet();
            alone.LongFrame(frameMs, EngineFixKit.Event(top, 1));
            alone.Run(3.0);

            foreach (bool topFirst in new[] { true, false })
            {
                var b = Quiet();
                HapticEvent t = EngineFixKit.Event(top, 1), l = EngineFixKit.Event(lower, 2);
                double tick = b.LongFrame(frameMs, topFirst ? t : l, topFirst ? l : t);
                b.Run(3.0);

                // Not "roughly": the very same commands as if the other effect had never been asked for.
                EngineFixKit.SameCalls(alone.Output.Calls, 0.0, b.Output.Calls);
                EngineFixKit.HasShape(top, tick, b);
            }
        }

        [Fact]
        public void DeathQueuedWithOtherEffects_IsTheOnlyOneFelt()
        {
            var alone = Quiet();
            alone.LongFrame(200, HapticEvent.Death());
            alone.Run(3.0);

            var b = Quiet();
            b.LongFrame(200, HapticEvent.ParryImprecise(1), HapticEvent.Damage(30f, 0f, 100f, 2), HapticEvent.TalismanDetonated(),
                HapticEvent.Death(), HapticEvent.ParryPerfect(3), HapticEvent.Damage(10f, 0f, 100f, 4), HapticEvent.ParryLate(5));
            b.Run(3.0);

            EngineFixKit.SameCalls(alone.Output.Calls, 0.0, b.Output.Calls);
            Assert.Equal(new string?[] { "dead" }, b.Statuses("ParryPerfect"));
            Assert.Equal(new string?[] { "dead" }, b.Statuses("ParryLate"));
        }

        [Fact]
        public void LongerEffectQueuedUnderAShorterOne_BehavesAsIfBothHadComeAtThatTick()
        {
            // Without any long frame, the rest of an impact is felt after a parry of the same instant. Same here.
            var normal = Quiet();
            normal.Send(HapticEvent.ParryPerfect(1));
            normal.Send(HapticEvent.Damage(1f, 90f, 100f, 2));
            normal.Engine.Tick();
            normal.Run(3.0);

            var b = Quiet();
            b.LongFrame(200, HapticEvent.ParryPerfect(1), HapticEvent.Damage(1f, 90f, 100f, 2));
            b.Run(3.0);

            Assert.Equal(2, b.LateStarts);
            EngineFixKit.SameCalls(normal.Output.Calls.Where(c => c.Time >= 0.5 - 1e-9).ToList(), 0.2, b.Output.Calls.Where(c => c.Time > 0.5 + 1e-9).ToList());
            Assert.All(b.OnCalls, c => Assert.True(c.A <= b.Settings.MaxRumble && c.B <= b.Settings.MaxRumble, c.ToString()));
        }

        [Fact]
        public void HitsInsideOneLongFrame_AreCombined_AndRepeatedReportsCountOnce()
        {
            var expected = Quiet();
            expected.LongFrame(240, HapticEvent.Damage(3f, 90f, 100f, 9));
            expected.Run(3.0);

            var b = Quiet();
            b.Send(HapticEvent.Damage(1f, 92f, 100f, 1));
            b.SendAt(0.51, HapticEvent.Damage(1f, 92f, 100f, 1));       // reported again
            b.SendAt(0.54, HapticEvent.Damage(2f, 90f, 100f, 2));       // another hit, 40 ms later: one impact
            b.TickAt(0.74);
            b.Run(3.0);

            Assert.Equal(new string?[] { "ok", "duplicate", "ok" }, b.Statuses("Damage"));
            EngineFixKit.SameCalls(expected.Output.Calls, 0.0, b.Output.Calls);
        }

        [Theory]
        [InlineData("SuspendResume")]
        [InlineData("ReconnectWithTicks")]
        [InlineData("Death")]
        [InlineData("Revive")]
        [InlineData("DemoBegin")]
        [InlineData("DemoBeginEnd")]
        [InlineData("Shutdown")]
        public void NothingIsResurrected_AcrossAChangeOfState_InsideTheLongFrame(string barrier)
        {
            foreach (string kind in new[] { "ParryPerfect", "ParryImprecise", "ParryLate", "DamageLight", "DamageHeavy", "Detonation", "Native", "Death" })
            {
                // Dying twice is one death; and with the death effect off the game keeps its own vibration by design.
                if (barrier == "Death" && (kind == "Death" || kind == "Native")) continue;

                var b = Quiet(s => s.Death.Enabled = kind == "Death");
                double t0 = b.Now;
                b.Send(EngineFixKit.Event(kind));
                b.Real.Set(t0 + 0.02);
                switch (barrier)
                {
                    case "SuspendResume":
                        b.Send(HapticEvent.Suspend(SuspendReason.FocusLost));
                        b.SendAt(t0 + 0.06, HapticEvent.Resume(90f, 100f));
                        break;
                    case "ReconnectWithTicks":
                        b.Send(HapticEvent.Suspend(SuspendReason.Disconnected));
                        b.Run(0.05);
                        b.Send(HapticEvent.Resume(90f, 100f));
                        break;
                    case "Death": b.Send(HapticEvent.Death()); break;
                    case "Revive": b.Send(HapticEvent.Revive(90f, 100f)); break;
                    case "DemoBegin": b.Send(HapticEvent.DemoBegin()); break;
                    case "DemoBeginEnd": b.Send(HapticEvent.DemoBegin()); b.Send(HapticEvent.DemoEnd()); break;
                    case "Shutdown": b.Engine.Shutdown(SuspendReason.Quit); break;
                }
                b.TickAt(t0 + 0.12);
                b.Run(3.0);

                Assert.True(b.OnCalls.Count == 0, kind + " came back after " + barrier + "\n" + EngineFixKit.Dump(b.Output.Calls));
                Assert.True(b.LateStarts == 0, kind + " was started late after " + barrier);
            }
        }

        [Fact]
        public void EffectOfTheDemo_IsNotCarriedIntoTheRealGame_ByALongFrame()
        {
            var b = Quiet();
            b.Send(HapticEvent.DemoBegin());
            b.Send(HapticEvent.ParryPerfect(1).AsSimulated());
            b.SendAt(b.Now + 0.05, HapticEvent.DemoEnd());
            b.TickAt(b.Now + 0.05);
            b.Run(3.0);

            Assert.Empty(b.OnCalls);
            Assert.Equal(new[] { "start", "end: demo ended" }, b.EffectTexts("ParryPerfect"));
        }

        [Fact]
        public void Preparation_IsNeverStartedLate_AndOneNotReportedForTooLongIsNotFelt()
        {
            var b = Quiet();
            double tick = b.LongFrame(200, HapticEvent.TalismanPrepare(0.5f));
            Assert.True(b.Output.IsRumbling);              // still reported recently enough: it goes on
            b.Run(1.0);
            var burst = Assert.Single(EngineFixKit.Bursts(b.Output.Calls));
            Assert.Equal(tick, burst.Start, 6);
            EngineFixKit.Between(0.5 + 0.35, 0.5 + 0.35 + Frame, burst.End, "end (StaleMs after the last report)");

            var old = Quiet();
            old.LongFrame(400, HapticEvent.TalismanPrepare(0.5f));
            old.Run(1.0);
            Assert.Empty(old.OnCalls);
            Assert.Equal(new[] { "start", "end: interrupted (no longer reported)" }, old.EffectTexts("TalismanPrepare"));
            Assert.Equal(0, b.LateStarts + old.LateStarts);
        }

        [Fact]
        public void LateStart_IsLoggedOnce_AtTheTickThatPlaysIt_BeforeTheCommand()
        {
            var b = Quiet();
            double tick = b.LongFrame(120, HapticEvent.ParryPerfect(1));
            b.Run(1.0);

            List<HapticLogRecord> log = b.Log.Records;
            int late = log.FindIndex(r => r.Text == EngineFixKit.StartedLate);
            Assert.Equal(HapticLogRecord.TypeEffect, log[late].Type);
            Assert.Equal("ParryPerfect", log[late].Name);
            Assert.Equal(tick, log[late].T, 6);
            Assert.Equal(late, log.FindLastIndex(r => r.Text == EngineFixKit.StartedLate));
            HapticLogRecord next = log[late + 1];
            Assert.Equal(HapticLogRecord.TypeOutput, next.Type);
            Assert.Equal("rumble", next.Name);
            Assert.Equal(tick, next.T, 6);
            Assert.True(next.B > 0f);
        }
    }

    // =====================================================================================
    //  C9: distinct pulses stay distinct, whatever the frame rate
    // =====================================================================================

    public class EngineFixSeparationTests
    {
        private const double Gap = 0.025;

        /// <summary>Ticks of a fixed rate, or an irregular but repeatable sequence that never exceeds 24 ms ("irregular").</summary>
        private static IEnumerable<double> Ticks(string rate, double phase, double until)
        {
            double t = phase;
            if (rate == "irregular")
            {
                var rnd = new EngineFixRandom(77);
                while (t < until)
                {
                    yield return t;
                    t += 0.001 + rnd.Next(24) / 1000.0;
                }
                yield break;
            }
            double frame = 1.0 / int.Parse(rate, CultureInfo.InvariantCulture);
            for (int i = 0; phase + i * frame < until; i++) yield return phase + i * frame;
        }

        /// <summary>Longest frame of <see cref="Ticks"/>, in seconds.</summary>
        private static double Longest(string rate)
        {
            return rate == "irregular" ? 0.024 : 1.0 / int.Parse(rate, CultureInfo.InvariantCulture);
        }

        /// <summary>Each event at its own time, the engine only on its ticks, like hooks firing between frames.</summary>
        private static EngineFixBench Play(string rate, double phase, params (double T, HapticEvent E)[] script)
        {
            var b = new EngineFixBench();
            int next = 0;
            foreach (double t in Ticks(rate, phase, 2.5))
            {
                while (next < script.Length && script[next].T <= t) { b.SendAt(script[next].T, script[next].E); next++; }
                b.TickAt(t);
            }
            Assert.Equal(script.Length, next);
            return b;
        }

        private static HapticEvent Parry(string kind, long contact)
        {
            return EngineFixKit.Event(kind, contact);
        }

        [Theory]
        [InlineData("60")]
        [InlineData("120")]
        [InlineData("240")]
        [InlineData("irregular")]
        public void InterruptedPulse_IsFollowedByTheRetriggerSilence_WhereverTheTicksFall(string rate)
        {
            double frame = Longest(rate);
            foreach (string first in new[] { "ParryPerfect", "ParryImprecise" })
            {
                foreach (string second in new[] { "ParryPerfect", "ParryImprecise", "ParryLate" })
                {
                    if (first == second && first == "ParryPerfect") continue;       // over or coalesced: see the next tests
                    double spacing = first == "ParryPerfect" ? 0.035 : 0.1;         // always while the first is still playing
                    for (int k = 0; k < 17; k++)
                    {
                        double t1 = 0.5 + k * 0.001, t2 = t1 + spacing;
                        var b = Play(rate, 0.0, (t1, Parry(first, 1)), (t2, Parry(second, 2)));
                        var bursts = EngineFixKit.Bursts(b.Output.Calls);
                        string what = first + " then " + second + " at " + rate + ", phase " + k;
                        Assert.True(bursts.Count == (second == "ParryLate" ? 3 : 2), what + "\n" + EngineFixKit.Dump(b.Output.Calls));
                        EngineFixKit.Between(t2, t2 + frame, bursts[0].End, what + ": the first one is cut");
                        EngineFixKit.Between(t2 + Gap, t2 + Gap + frame, bursts[1].Start, what + ": the second one starts");
                        EngineFixKit.Between(Gap - frame, Gap + frame, bursts[1].Start - bursts[0].End, what + ": silence");
                    }
                }
            }
        }

        [Theory]
        [InlineData(30)]
        [InlineData(60)]
        [InlineData(120)]
        [InlineData(240)]
        public void ParryReportedInTheSameFrameAsTheTick_AlwaysGetsTheWholeRetriggerSilence(int fps)
        {
            // How a game mod really runs: the hook fires, and the engine ticks at the end of the same frame.
            double frame = 1.0 / fps;
            foreach (string first in new[] { "ParryPerfect", "ParryImprecise" })
            {
                foreach (string second in new[] { "ParryPerfect", "ParryImprecise", "ParryLate" })
                {
                    if (first == second && first == "ParryPerfect") continue;       // never interrupted: it is over before it stops being absorbed
                    var b = new EngineFixBench();
                    b.Run(0.5, frame);
                    b.Send(Parry(first, 1));
                    b.Engine.Tick();
                    int framesApart = first == second ? (int)Math.Ceiling(0.081 / frame) : 1;
                    b.Run((framesApart - 1) * frame, frame);
                    double t2 = b.Now + frame;
                    b.Real.Set(t2);
                    Assert.Equal("ok", b.Send(Parry(second, 2)));
                    b.Engine.Tick();
                    Assert.False(b.Output.IsRumbling);
                    b.Run(1.0, frame);

                    var bursts = EngineFixKit.Bursts(b.Output.Calls);
                    Assert.Equal(second == "ParryLate" ? 3 : 2, bursts.Count);
                    double silence = bursts[1].Start - bursts[0].End;
                    EngineFixKit.Between(Gap, Gap + frame, silence, first + " then " + second + ": silence");
                }
            }
        }

        [Theory]
        [InlineData("ParryPerfect", "ParryPerfect", 50)]
        [InlineData("ParryPerfect", "ParryImprecise", 50)]
        [InlineData("ParryPerfect", "ParryLate", 60)]
        [InlineData("ParryImprecise", "ParryImprecise", 235)]
        [InlineData("ParryImprecise", "ParryPerfect", 300)]
        [InlineData("ParryLate", "ParryPerfect", 165)]
        public void PulseOverByTheClock_ButStillOnTheMotors_IsSwitchedOffBeforeTheNextOne(string first, string second, int spacingMs)
        {
            var b = new EngineFixBench();
            b.Run(0.5);
            double t1 = b.Now, t2 = t1 + spacingMs / 1000.0;
            b.Send(Parry(first, 1));
            b.Engine.Tick();                               // on the motors from here, with no further tick
            Assert.True(b.Output.IsRumbling);
            Assert.Equal("ok", b.SendAt(t2, Parry(second, 2)));
            b.TickAt(t2 + 0.004);
            Assert.False(b.Output.IsRumbling, "the second pulse is glued to the first");
            b.Run(1.0);

            var bursts = EngineFixKit.Bursts(b.Output.Calls);
            Assert.Equal(second == "ParryLate" ? 3 : 2, bursts.Count);
            Assert.Equal(t2 + 0.004, bursts[0].End, 6);
            EngineFixKit.Between(t2 + Gap, t2 + Gap + EngineFixKit.Frame, bursts[1].Start, "start of the second");
            (int From, int To) firstPulse = EngineFixKit.Shape(second)[0];
            EngineFixKit.Between(firstPulse.To / 1000.0 - EngineFixKit.Frame, firstPulse.To / 1000.0 + EngineFixKit.Frame, bursts[1].End - bursts[1].Start, "length of the second");
        }

        [Fact]
        public void PulseAlreadySwitchedOffByATick_DelaysTheNextOne_OnlyByTheRestOfTheSilence()
        {
            var b = new EngineFixBench();
            b.Run(0.5);
            b.Send(HapticEvent.ParryPerfect(1));
            b.Engine.Tick();
            b.Run(0.05);
            Assert.False(b.Output.IsRumbling);
            double t2 = b.Now;
            Assert.Equal("ok", b.Send(HapticEvent.ParryPerfect(2)));
            b.Engine.Tick();
            Assert.False(b.Output.IsRumbling);             // the motors stopped only a moment ago
            b.Run(1.0);
            var bursts = EngineFixKit.Bursts(b.Output.Calls);
            Assert.InRange(bursts[0].End, 0.5, t2);
            EngineFixKit.Between(bursts[0].End + Gap, bursts[0].End + Gap + EngineFixKit.Frame, bursts[1].Start, "start of the second");

            // After the whole silence there is nothing left to wait for.
            double t3 = b.Now;
            b.Send(HapticEvent.ParryPerfect(3));
            b.Engine.Tick();
            Assert.True(b.Output.IsRumbling);
            b.Run(1.0);
            Assert.Equal(t3, EngineFixKit.Bursts(b.Output.Calls)[2].Start, 6);
        }

        [Theory]
        [InlineData("ParryPerfect", "ParryImprecise", 35)]
        [InlineData("ParryImprecise", "ParryPerfect", 100)]
        [InlineData("ParryImprecise", "ParryImprecise", 100)]
        [InlineData("ParryPerfect", "ParryPerfect", 47)]
        public void InterruptedPulse_IsSwitchedOffBeforeTheNextOne_At30Fps_WhereverTheTicksFall(string first, string second, int spacingMs)
        {
            var merged = new List<string>();
            for (int k = 0; k < 34; k++)
            {
                double t1 = 0.5 + k * 0.001;
                var b = Play("30", 0.0, (t1, Parry(first, 1)), (t1 + spacingMs / 1000.0, Parry(second, 2)));
                if (EngineFixKit.Bursts(b.Output.Calls).Count != 2) merged.Add("+" + k + " ms");
            }
            Assert.True(merged.Count == 0, "one merged vibration when the first parry comes at frame phase " + string.Join(", ", merged));
        }

        [Fact]
        public void InterruptedPulse_IsSwitchedOffBeforeTheNextOne_AfterALongFrame()
        {
            var b = new EngineFixBench();
            b.Run(0.5);
            b.Send(HapticEvent.ParryImprecise(1));
            b.Engine.Tick();
            b.Run(0.1);
            b.Send(HapticEvent.ParryPerfect(2));
            b.TickAt(b.Now + 0.06);
            b.Run(1.0);

            Assert.Equal(2, EngineFixKit.Bursts(b.Output.Calls).Count);
        }

        [Theory]
        [InlineData("ParryPerfect", 10, false)]
        [InlineData("ParryPerfect", 30, false)]
        [InlineData("ParryPerfect", 44, false)]
        [InlineData("ParryPerfect", 46, true)]
        [InlineData("ParryPerfect", 60, true)]
        [InlineData("ParryPerfect", 79, true)]
        [InlineData("ParryPerfect", 81, true)]
        [InlineData("ParryPerfect", 150, true)]
        [InlineData("ParryImprecise", 10, false)]
        [InlineData("ParryImprecise", 44, false)]
        [InlineData("ParryImprecise", 79, false)]
        [InlineData("ParryImprecise", 81, true)]
        [InlineData("ParryImprecise", 200, true)]
        [InlineData("ParryImprecise", 300, true)]
        public void SecondParryOfTheSameKind_IsAbsorbedOrDistinct_RegardlessOfTheFrameRate(string kind, int spacingMs, bool distinct)
        {
            string expected = distinct ? "ok" : EngineFixKit.Coalesced;
            foreach (string rate in new[] { "30", "60", "120", "240", "irregular" })
            {
                for (int k = 0; k < 17; k += 2)
                {
                    double t1 = 0.5 + k * 0.001;
                    var b = Play(rate, 0.0, (t1, Parry(kind, 1)), (t1 + spacingMs / 1000.0, Parry(kind, 2)));
                    string what = spacingMs + " ms apart at " + rate + ", phase " + k;
                    Assert.True(b.Statuses(kind).SequenceEqual(new string?[] { "ok", expected }), what + ": " + string.Join(" | ", b.Statuses(kind)));
                    // At 30 fps the silence itself can fall between two ticks: that has its own test above.
                    if (rate == "30" && distinct) continue;
                    int bursts = EngineFixKit.Bursts(b.Output.Calls).Count;
                    Assert.True(bursts == (distinct ? 2 : 1), what + ": " + bursts + " bursts\n" + EngineFixKit.Dump(b.Output.Calls));
                }
            }
        }

        [Fact]
        public void TwoKindsWithNoTickBetweenThem_OnlyTheLastIsFelt_Whole()
        {
            foreach (string first in new[] { "ParryPerfect", "ParryImprecise", "ParryLate" })
            {
                foreach (string second in new[] { "ParryPerfect", "ParryImprecise", "ParryLate" })
                {
                    if (first == second) continue;
                    var b = new EngineFixBench();
                    b.Run(0.5);
                    b.Send(Parry(first, 1));
                    b.SendAt(0.505, Parry(second, 2));
                    b.TickAt(0.508);
                    b.Run(1.0);

                    // The replaced one never reached the motors; the other keeps its full shape after the usual gap.
                    EngineFixKit.HasShape(second, 0.505 + Gap, b);
                    Assert.Equal(new[] { "start", "replaced by " + second }, b.EffectTexts(first));
                }
            }
        }

        [Fact]
        public void RandomParrySchedules_GiveOneBurstPerAcceptedParry_AtIrregularFrameTimes()
        {
            for (ulong seed = 1; seed <= 200; seed++)
            {
                var rnd = new EngineFixRandom(seed);
                var b = new EngineFixBench();
                b.Run(0.1);
                double tick = b.Now, parry = tick + 0.01;
                string trace = "";
                for (int n = 0; n < 12; )
                {
                    double nextTick = tick + 0.001 + rnd.Next(23) / 1000.0;
                    while (n < 12 && parry <= nextTick)
                    {
                        string kind = rnd.Next(2) == 0 ? "ParryPerfect" : "ParryImprecise";
                        string? status = b.SendAt(parry, Parry(kind, 100 + n));
                        trace += EngineFixKit.F(parry) + " " + kind + " -> " + status + "\n";
                        n++;
                        parry += 0.05 + rnd.Next(300) / 1000.0;     // never two inside one frame or one silence
                    }
                    b.TickAt(nextTick);
                    tick = nextTick;
                }
                b.Run(1.0);

                int accepted = b.Statuses("ParryPerfect").Concat(b.Statuses("ParryImprecise")).Count(s => s == "ok");
                var bursts = EngineFixKit.Bursts(b.Output.Calls);
                Assert.True(accepted == bursts.Count, "seed " + seed + ": " + accepted + " accepted, " + bursts.Count + " felt\n" + trace + EngineFixKit.Dump(b.Output.Calls));
                Assert.All(bursts, x => Assert.True(x.End - x.Start <= 0.230 + 0.024 + EngineFixKit.Eps, "seed " + seed + ": a merged vibration"));
            }
        }
    }

    // =====================================================================================
    //  C10: a clock that breaks its promise
    // =====================================================================================

    public class EngineFixClockTests
    {
        private const double Frame = EngineFixKit.Frame;

        /// <summary>Clock faults by name. Steps are lasting: after them the clock runs normally from the wrong value.</summary>
        private static Func<double, double> Fault(string name)
        {
            int reads = 0;
            switch (name)
            {
                case "none": return t => t;
                case "back-1us-every-read": return t => t - 1e-6 * ++reads;
                case "back-1ms-once": return t => t >= 1.45 ? t - 0.001 : t;
                case "back-30s-once": return t => t >= 1.45 ? t - 30.0 : t;
                case "back-1e6s-once": return t => t >= 1.45 ? t - 1e6 : t;
                case "back-20ms-every-half-second": return t => t - 0.020 * Math.Floor(t / 0.5);
                case "back-100s-every-half-second": return t => t - 100.0 * Math.Floor(t / 0.5);
                case "back-1e6s-every-second": return t => t - 1e6 * Math.Floor(t);
                case "nan-for-a-while": return t => t >= 1.4 && t < 1.55 ? double.NaN : t;
                case "+inf-for-a-while": return t => t >= 1.4 && t < 1.55 ? double.PositiveInfinity : t;
                case "-inf-for-a-while": return t => t >= 1.4 && t < 1.55 ? double.NegativeInfinity : t;
                case "every-7th-read-nan": return t => ++reads % 7 == 0 ? double.NaN : t;
                case "starts-at-1e6": return t => t + 1e6;
                case "starts-at-1e9": return t => t + 1e9;
                case "starts-at--0.5": return t => t - 0.5;
                case "starts-at--1000": return t => t - 1000.0;
                case "starts-at--1e6-then-back-30s": return t => t - 1e6 - (t >= 1.45 ? 30.0 : 0.0);
                default: throw new ArgumentException("unknown fault: " + name, "name");
            }
        }

        public static TheoryData<string> Faults()
        {
            var data = new TheoryData<string>();
            foreach (string name in new[]
            {
                "back-1us-every-read", "back-1ms-once", "back-30s-once", "back-1e6s-once", "back-20ms-every-half-second",
                "back-100s-every-half-second", "back-1e6s-every-second", "nan-for-a-while", "+inf-for-a-while", "-inf-for-a-while",
                "every-7th-read-nan", "starts-at-1e6", "starts-at-1e9", "starts-at--0.5", "starts-at--1000", "starts-at--1e6-then-back-30s",
            }) data.Add(name);
            return data;
        }

        /// <summary>Six seconds with every short effect, spaced apart. Nine bursts: the late signal has two.</summary>
        private static EngineFixBench Session(string fault)
        {
            var b = new EngineFixBench(Fault(fault));
            var script = new (double T, HapticEvent E)[]
            {
                (0.2, HapticEvent.Health(100f, 100f)),
                (0.5, HapticEvent.ParryPerfect()),              // contact 0, as a simple adapter sends it
                (1.0, HapticEvent.ParryImprecise()),
                (1.6, HapticEvent.Damage(12f, 88f, 100f, 3)),
                (2.2, HapticEvent.ParryableImpact(4, EngineFixKit.Clean)),
                (2.25, HapticEvent.ParryPressed()),
                (2.9, HapticEvent.TalismanDetonated()),
                (3.4, HapticEvent.NativeRumble(0.5f, 0.3f, 0.195f)),      // no effect ends exactly on a tick
                (4.0, HapticEvent.Death()),
                (5.0, HapticEvent.Revive(100f, 100f)),
                (5.5, HapticEvent.ParryPerfect()),
            };
            int next = 0;
            for (int i = 1; i <= 7 * 120; i++)
            {
                b.Real.Set(i * Frame);
                while (next < script.Length && script[next].T <= b.Now + 1e-9) b.Send(script[next++].E);
                b.Engine.Tick();
            }
            Assert.Equal(script.Length, next);
            return b;
        }

        [Theory]
        [MemberData(nameof(Faults))]
        public void WholeSession_IsFeltTheSame_WhateverTheClockDoes(string fault)
        {
            EngineFixBench good = Session("none");
            EngineFixBench b = Session(fault);

            Assert.DoesNotContain(b.Log.Records, r => r.Type == HapticLogRecord.TypeError);
            Assert.All(b.Log.OfType(HapticLogRecord.TypeEvent), r => Assert.Equal("ok", r.Status));
            EngineFixKit.LogTimesNeverDecrease(b.Log.Records);

            var expected = EngineFixKit.Bursts(good.Output.Calls);
            var actual = EngineFixKit.Bursts(b.Output.Calls);
            Assert.Equal(9, expected.Count);
            Assert.True(actual.Count == 9, actual.Count + " bursts\n" + EngineFixKit.Dump(b.Output.Calls));
            for (int i = 0; i < 9; i++)
            {
                EngineFixKit.Between(expected[i].Start - Frame, expected[i].Start + 2 * Frame, actual[i].Start, "start of burst " + i);
                // Each step back holds the engine's time for at most one frame.
                EngineFixKit.Between(expected[i].End - expected[i].Start - 2 * Frame, expected[i].End - expected[i].Start + 3 * Frame, actual[i].End - actual[i].Start, "length of burst " + i);
            }
            Assert.True(b.Output.IsNeutral);
        }

        [Theory]
        [InlineData("starts-at-1e6")]
        [InlineData("starts-at-1e9")]
        public void EveryCommand_IsTheSame_WithAClockThatStartsAtAHugeValue(string fault)
        {
            EngineFixKit.SameCalls(Session("none").Output.Calls, 0.0, Session(fault).Output.Calls);
        }

        [Fact]
        public void EveryCommand_IsTheSame_WithAClockThatStartsBelowZero()
        {
            EngineFixKit.SameCalls(Session("none").Output.Calls, 0.0, Session("starts-at--1000").Output.Calls);
        }

        [Theory]
        [InlineData(0.001)]
        [InlineData(0.05)]
        [InlineData(0.5)]
        [InlineData(5.0)]
        [InlineData(1e6)]
        public void OldEffects_AreNotReplayed_WhenTheClockPassesTheirTimeAgain(double back)
        {
            foreach (string kind in new[] { "ParryPerfect", "ParryImprecise", "ParryLate", "DamageHeavy", "Detonation", "Native", "Death" })
            {
                double shift = 0.0;
                var b = new EngineFixBench(t => t + 50.0 - shift);
                b.Run(0.2);
                b.Send(EngineFixKit.Event(kind));
                b.Engine.Tick();
                b.Run(0.7);
                Assert.False(b.Output.IsRumbling);
                int before = b.OnCalls.Count;
                Assert.True(before > 0);

                for (int n = 0; n < 5; n++)
                {
                    shift += back;                         // each time the old moments go by again
                    b.Run(1.2);
                }
                Assert.True(b.OnCalls.Count == before, kind + " was felt again after the clock stepped back " + EngineFixKit.F(back) + " s");
                Assert.Equal(0, b.LateStarts);
            }
        }

        [Fact]
        public void EffectPlayingWhenTheClockStepsBack_KeepsItsLength_GiveOrTakeAFrame()
        {
            foreach (string kind in new[] { "ParryPerfect", "ParryImprecise", "ParryLate", "DamageHeavy", "Detonation", "Death" })
            {
                double shift = 0.0;
                var b = new EngineFixBench(t => t + 50.0 - shift);
                b.Run(0.2);
                double t0 = b.Now;
                b.Send(EngineFixKit.Event(kind));
                b.Engine.Tick();
                b.Run(2 * Frame);
                shift = 30.0;
                b.Run(2.0);

                EngineFixKit.HasShape(kind, t0, b, 2 * Frame);
            }
        }

        [Theory]
        [InlineData(0.001)]
        [InlineData(0.3)]
        [InlineData(30.0)]
        [InlineData(1e6)]
        public void NewEvents_AreNotMuted_AfterTheClockStepsBack(double back)
        {
            // The same contact numbers on purpose: only a clock that went back could make them look repeated.
            foreach (string kind in new[] { "ParryPerfect", "ParryImprecise", "ParryLate", "DamageLight", "Detonation" })
            {
                double shift = 0.0;
                var b = new EngineFixBench(t => t + 50.0 - shift);
                b.Run(0.2);
                Assert.Equal("ok", b.Send(EngineFixKit.Event(kind, 7)));
                b.Engine.Tick();
                b.Run(0.5);
                shift = back;
                b.Run(0.1);
                int before = b.OnCalls.Count;
                Assert.Equal("ok", b.Send(EngineFixKit.Event(kind, 7)));
                b.Engine.Tick();
                Assert.True(b.OnCalls.Count > before, kind + " was accepted but not felt");
            }
        }

        [Fact]
        public void LateHeuristic_AndTheGamesOwnRumble_AreNotMuted_AfterTheClockStepsBack()
        {
            double shift = 0.0;
            var b = new EngineFixBench(t => t + 50.0 - shift);
            b.Run(0.2);
            for (int n = 0; n < 4; n++)
            {
                Assert.Equal("ok", b.Send(HapticEvent.ParryableImpact(10, EngineFixKit.Clean)));
                b.Run(0.05);
                Assert.Equal("ok", b.Send(HapticEvent.ParryPressed()));             // not "cooldown", not "too close", not "pressed before"
                b.Engine.Tick();
                Assert.True(b.Output.IsRumbling);
                b.Run(0.35);
                Assert.Equal("ok", b.Send(HapticEvent.NativeRumble(0.4f, 0.4f, 0.1f)));   // not "suppressed after a mod effect"
                b.Engine.Tick();
                Assert.True(b.Output.IsRumbling);
                b.Run(0.3);
                shift += 60.0;                             // back to before all of this
                b.Run(0.1);
            }
            Assert.Equal(4 * 3, EngineFixKit.Bursts(b.Output.Calls).Count);
        }

        [Fact]
        public void WindowsStillWork_AcrossAStepBack()
        {
            // The guards must not be blinded either: a real duplicate, a real coalesced parry, a press at the
            // same instant and a real cooldown are still recognised when the clock steps back in the middle.
            double shift = 0.0;
            var b = new EngineFixBench(t => t + 50.0 - shift);
            b.Run(0.2);
            Assert.Equal("ok", b.Send(HapticEvent.ParryImprecise(7)));
            shift += 30.0;
            Assert.Equal("duplicate", b.Send(HapticEvent.ParryImprecise(7)));
            b.Run(0.05);
            Assert.Equal(EngineFixKit.Coalesced, b.Send(HapticEvent.ParryImprecise(8)));
            b.Run(1.0);
            Assert.Equal("ok", b.Send(HapticEvent.ParryableImpact(9, EngineFixKit.Clean)));
            shift += 30.0;
            Assert.Equal("discarded: press and impact at the same instant", b.Send(HapticEvent.ParryPressed()));
            b.Run(1.0);
            Assert.Equal("ok", b.Send(HapticEvent.ParryableImpact(10, EngineFixKit.Clean)));
            b.Run(0.05);
            Assert.Equal("ok", b.Send(HapticEvent.ParryPressed()));
            shift += 30.0;
            b.Settings.ParryLate.AmbiguityWindowMs = 0;
            b.Settings.ParryLate.PrePressGuardMs = 0;
            b.Run(0.2);
            Assert.Equal("ok", b.Send(HapticEvent.ParryableImpact(11, EngineFixKit.Clean)));
            b.Run(0.05);
            Assert.Equal("discarded: cooldown", b.Send(HapticEvent.ParryPressed()));
        }

        [Theory]
        [MemberData(nameof(Faults))]
        public void PreparationNoLongerReported_StillEnds(string fault)
        {
            var b = new EngineFixBench(Fault(fault));
            b.EveryFrame = () => b.Send(HapticEvent.TalismanPrepare(0.8f));
            b.Run(1.45);                                   // the one-off faults happen exactly here
            Assert.True(b.Output.IsRumbling);
            b.EveryFrame = null;
            double last = b.Now;
            b.Run(3.0);

            var burst = Assert.Single(EngineFixKit.Bursts(b.Output.Calls));
            Assert.True(burst.End >= last && burst.End <= last + 0.35 + 3 * Frame + EngineFixKit.Eps,
                "ended " + EngineFixKit.F(burst.End - last) + " s after the last report");
            Assert.Equal("end: interrupted (no longer reported)", b.EffectTexts("TalismanPrepare").Last());
        }

        [Theory]
        [MemberData(nameof(Faults))]
        public void LowHealthHeartbeat_KeepsASteadyRhythm(string fault)
        {
            var b = new EngineFixBench(Fault(fault), s => s.LowHealth.UpdateHz = 60);
            b.Run(0.2);
            b.Send(HapticEvent.Health(10f, 100f));
            b.Run(9.0);

            // 75 beats per minute: a strong beat every 0.8 s (the second, weaker one stays below 0.67 of full).
            var beats = new List<double>();
            foreach (OutputCall c in b.Output.CallsOf(OutputCallKind.Lightbar))
            {
                if (c.A >= 0.72f * 255f && (beats.Count == 0 || c.Time - beats[beats.Count - 1] > 0.2)) beats.Add(c.Time);
            }
            Assert.InRange(beats.Count, 11, 12);
            for (int i = 1; i < beats.Count; i++)
            {
                // The faults that hide the time for 150 ms may move one beat while they last, never the ones after it.
                bool blind = fault.Contains("for-a-while") && beats[i - 1] < 1.6 && beats[i] > 1.4;
                double tolerance = blind ? 0.16 : 4 * Frame;
                EngineFixKit.Between(0.8 - tolerance, 0.8 + tolerance, beats[i] - beats[i - 1], fault + ": beat " + i);
            }
            Assert.DoesNotContain(b.Output.Calls, EngineFixKit.IsOn);
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        public void ClockWithoutATime_HoldsTheMoment_AndTheFirstGoodReadingEndsWhatIsOver(double nonsense)
        {
            bool broken = false;
            var b = new EngineFixBench(t => broken ? nonsense : t + 50.0);
            b.Run(0.5);
            b.Send(HapticEvent.ParryPerfect(1));
            b.Engine.Tick();
            broken = true;
            Assert.Null(Record.Exception(() => b.Run(0.3)));
            Assert.Equal("duplicate", b.Send(HapticEvent.ParryPerfect(1)));       // no time has passed, as far as anyone knows
            broken = false;
            b.Run(Frame);
            Assert.False(b.Output.IsRumbling);
            b.Run(2.0);

            Assert.Single(EngineFixKit.Bursts(b.Output.Calls));
            EngineFixKit.LogTimesNeverDecrease(b.Log.Records);
            Assert.Equal("ok", b.Send(HapticEvent.ParryPerfect(1)));
            b.Engine.Tick();
            Assert.True(b.Output.IsRumbling);
            b.Run(1.0);
            Assert.True(b.Output.IsNeutral);
        }

        [Fact]
        public void OneBadLowReading_IsSafe_NothingIsReplayedOrLeftOn_AndNewEventsAreFelt()
        {
            foreach (double bad in new[] { 0.0, -1e6, 49.9 })
            {
                bool glitch = false;
                var b = new EngineFixBench(t => glitch ? bad : t + 50.0);
                b.Run(0.5);
                b.Send(HapticEvent.ParryImprecise(1));
                b.Engine.Tick();
                b.Run(0.05);
                glitch = true;
                b.Engine.Tick();
                glitch = false;                            // right again at the very next reading
                b.Run(2.0);
                var burst = Assert.Single(EngineFixKit.Bursts(b.Output.Calls));
                Assert.True(burst.End - burst.Start <= 0.230 + Frame + EngineFixKit.Eps);
                Assert.Equal("ok", b.Send(HapticEvent.ParryPerfect(1)));
                b.Engine.Tick();
                Assert.True(b.Output.IsRumbling);
                b.Run(0.045 + Frame);
                Assert.False(b.Output.IsRumbling);
                EngineFixKit.LogTimesNeverDecrease(b.Log.Records);
            }
        }

        [Theory]
        [InlineData(1e18)]
        [InlineData(-1e18)]
        [InlineData(double.MaxValue)]
        [InlineData(double.MinValue)]
        public void OneAbsurdReading_DoesNotFreezeTheEngine(double absurd)
        {
            bool glitch = false;
            var b = new EngineFixBench(t => glitch ? absurd : t + 50.0);
            b.Run(0.5);
            glitch = true;
            b.Engine.Tick();
            glitch = false;
            b.Run(0.5);
            b.Send(HapticEvent.ParryPerfect(1));
            b.Engine.Tick();
            Assert.True(b.Output.IsRumbling);
            b.Run(2.0);
            Assert.False(b.Output.IsRumbling, "a 45 ms pulse is still on after two seconds");
        }

        [Fact]
        public void ClockThatIsNotReadyAtFirst_ThenStartsBelowZero_DoesNotReplayAnOldPulse()
        {
            var b = new EngineFixBench(t => t < 0.1 ? double.NaN : t - 10.0);
            b.SendAt(0.05, HapticEvent.ParryPerfect(1));
            b.Run(15.0);

            EngineFixKit.LogTimesNeverDecrease(b.Log.Records);
            Assert.DoesNotContain(b.OnCalls, c => c.Time > 1.0);
        }

        [Fact]
        public void LogTimes_NeverDecrease_WhenTheOutputThrows_AndTheClockKeepsRunning()
        {
            int reads = 0;
            var real = new ManualClock();
            var clock = new EngineFixClock(real) { Read = t => t + 1e-6 * ++reads };       // like a stopwatch: every reading is later
            var output = new EngineFixFlakyOutput(real, 1) { Mode = EngineFixFlakyOutput.Behaviour.AlwaysThrows };
            var log = new MemoryHapticLog();
            var engine = new HapticEngine(clock, output, Reference.Settings(), log);
            engine.Submit(HapticEvent.ParryPerfect(1));
            engine.Tick();
            Assert.Contains(log.Records, r => r.Type == HapticLogRecord.TypeError);
            EngineFixKit.LogTimesNeverDecrease(log.Records);
        }
    }

    // =====================================================================================
    //  Invariants over generated sequences
    // =====================================================================================

    /// <summary>A small linear congruential generator: same seed, same numbers, on every machine.</summary>
    internal sealed class EngineFixRandom
    {
        private ulong _state;

        public EngineFixRandom(ulong seed)
        {
            _state = seed * 0x9E3779B97F4A7C15UL + 0x1234567UL;
            Next(2);
        }

        /// <summary>0 .. max-1</summary>
        public int Next(int max)
        {
            _state = unchecked(_state * 6364136223846793005UL + 1442695040888963407UL);
            return (int)((_state >> 33) % (ulong)max);
        }

        public float Unit()
        {
            return Next(1001) / 1000f;
        }

        public bool Chance(int percent)
        {
            return Next(100) < percent;
        }

        public T Pick<T>(params T[] options)
        {
            return options[Next(options.Length)];
        }
    }

    /// <summary>Time passes, then maybe an event arrives, then maybe the engine ticks.</summary>
    internal struct EngineFixStep
    {
        public double Advance;
        public HapticEvent? Event;
        public bool Tick;

        public override string ToString()
        {
            var sb = new StringBuilder("+").Append(EngineFixKit.F(Advance * 1000.0)).Append(" ms");
            if (Event.HasValue)
            {
                HapticEvent e = Event.Value;
                sb.Append("; ").Append(e.Kind).Append("(A=").Append(EngineFixKit.F(e.A)).Append(" B=").Append(EngineFixKit.F(e.B))
                    .Append(" C=").Append(EngineFixKit.F(e.C)).Append(" Arg=").Append(e.Arg.ToString(CultureInfo.InvariantCulture))
                    .Append(" contact=").Append(e.ContactId.ToString(CultureInfo.InvariantCulture)).Append(e.Simulated ? " simulated" : "").Append(')');
            }
            if (Tick) sb.Append("; Tick");
            return sb.ToString();
        }
    }

    /// <summary>
    /// A controller that misbehaves: refuses, disappears or throws, by chance or always. Tracks the state a
    /// real one would be left in. A refused command may have been carried out all the same.
    /// </summary>
    internal sealed class EngineFixFlakyOutput : IHapticOutput
    {
        public enum Behaviour { Healthy, Random, AlwaysThrows }

        private readonly IHapticClock _real;
        private readonly EngineFixRandom _rnd;
        public readonly List<OutputCall> Calls = new List<OutputCall>();
        public Behaviour Mode = Behaviour.Random;
        public float Low, High, Left, Right;
        public bool LightbarOverridden;

        public EngineFixFlakyOutput(IHapticClock real, ulong seed)
        {
            _real = real;
            _rnd = new EngineFixRandom(seed + 5000);
        }

        public string Name { get { return "flaky"; } }
        public OutputCapabilities Capabilities { get { return OutputCapabilities.Rumble | OutputCapabilities.Lightbar | OutputCapabilities.Triggers; } }
        public bool IsRumbling { get { return Low > 0f || High > 0f; } }
        public bool IsNeutral { get { return !IsRumbling && !LightbarOverridden && Left <= 0f && Right <= 0f; } }

        private OutputStatus Do(OutputCallKind kind, float a, float b, float c, TriggerSide side, Action apply)
        {
            int dice = Mode == Behaviour.Healthy ? 0 : (Mode == Behaviour.AlwaysThrows ? 99 : _rnd.Next(100));
            OutputStatus status = dice < 60 ? OutputStatus.Sent : (dice < 70 ? OutputStatus.Unavailable : OutputStatus.Failed);
            Calls.Add(new OutputCall { Time = _real.Now, Kind = kind, A = a, B = b, C = c, Side = side, Status = status });
            if (status == OutputStatus.Unavailable)
            {
                Low = 0f;                                  // no controller there: nothing can be vibrating
                High = 0f;
                return status;
            }
            bool mayHaveArrived = status == OutputStatus.Failed && Mode == Behaviour.Random && _rnd.Chance(50);
            if (status == OutputStatus.Sent || mayHaveArrived) apply();
            if (dice >= 85) throw new InvalidOperationException("boom: " + kind);
            return status;
        }

        public OutputStatus SetRumble(float lowFrequency, float highFrequency)
        {
            return Do(OutputCallKind.Rumble, lowFrequency, highFrequency, 0f, TriggerSide.Left, () => { Low = lowFrequency; High = highFrequency; });
        }

        public OutputStatus SetLightbar(byte red, byte green, byte blue)
        {
            return Do(OutputCallKind.Lightbar, red, green, blue, TriggerSide.Left, () => LightbarOverridden = true);
        }

        public OutputStatus RestoreLightbar()
        {
            return Do(OutputCallKind.LightbarRestore, 0f, 0f, 0f, TriggerSide.Left, () => LightbarOverridden = false);
        }

        public OutputStatus SetTriggerResistance(TriggerSide side, float startPosition, float strength)
        {
            return Do(OutputCallKind.Trigger, startPosition, strength, 0f, side, () => { if (side == TriggerSide.Left) Left = strength; else Right = strength; });
        }

        public OutputStatus ClearTrigger(TriggerSide side)
        {
            return Do(OutputCallKind.TriggerClear, 0f, 0f, 0f, side, () => { if (side == TriggerSide.Left) Left = 0f; else Right = 0f; });
        }
    }

    /// <summary>
    /// What the game told the engine, in the owner's words: is there a match, is the player alive, how much
    /// health is left. Written from the requirements, and silent ("maybe") where they leave room.
    /// </summary>
    internal sealed class EngineFixModel
    {
        private enum Life { Alive, Dead, Maybe }

        private struct Player
        {
            public Life Life;
            public bool Known;
            public float Fraction;

            public void Health(float current, float max)
            {
                if (float.IsNaN(current) || float.IsInfinity(current) || float.IsNaN(max) || float.IsInfinity(max) || max <= 0f || current < 0f) return;
                Known = true;
                Fraction = current / max;
            }
        }

        private Player _real, _demo;
        public bool Suspended { get; private set; }
        public bool Demo { get; private set; }
        /// <summary>Since the last pause, revive or change between game and demo, nothing happened that could be felt.</summary>
        public bool NothingToFeel { get; private set; }

        public void Apply(HapticEvent e)
        {
            bool heard = !Suspended && e.Simulated == Demo;
            switch (e.Kind)
            {
                case HapticEventKind.Suspend: NothingToFeel = true; break;
                case HapticEventKind.DemoBegin: NothingToFeel |= !Suspended && !Demo; break;
                case HapticEventKind.DemoEnd: NothingToFeel |= Demo; break;
                case HapticEventKind.Revive: NothingToFeel |= heard; break;
                case HapticEventKind.None:
                case HapticEventKind.Resume:
                case HapticEventKind.Health:
                case HapticEventKind.HealthUnknown:
                case HapticEventKind.ParryableImpact:
                case HapticEventKind.ParryPressStatus: break;
                default: if (heard) NothingToFeel = false; break;
            }
            switch (e.Kind)
            {
                case HapticEventKind.Suspend: Suspended = true; Demo = false; return;
                case HapticEventKind.Resume: Suspended = false; _real.Health(e.B, e.C); return;
                case HapticEventKind.DemoBegin: if (!Suspended && !Demo) { Demo = true; _demo = default(Player); } return;
                case HapticEventKind.DemoEnd: Demo = false; return;
            }
            if (!e.Simulated) Feed(ref _real, e);
            else if (Demo) Feed(ref _demo, e);
        }

        private static void Feed(ref Player p, HapticEvent e)
        {
            switch (e.Kind)
            {
                case HapticEventKind.Damage: p.Health(e.B, e.C); break;
                case HapticEventKind.Health:
                    p.Health(e.B, e.C);
                    if (p.Life == Life.Dead && e.B > 0f) p.Life = Life.Maybe;       // may count as an implicit revive
                    break;
                case HapticEventKind.HealthUnknown: p.Known = false; break;
                case HapticEventKind.Death: p.Life = Life.Dead; break;
                case HapticEventKind.Revive: p.Life = Life.Alive; p.Health(e.B, e.C); break;
            }
        }

        private Player Current { get { return Demo ? _demo : _real; } }

        public bool AlertMustBeOff(HapticSettings s)
        {
            Player p = Current;
            return Suspended || !s.LowHealth.Enabled || p.Life == Life.Dead || !p.Known || p.Fraction > s.LowHealth.ExitFraction;
        }

        public bool AlertMustBeOn(HapticSettings s)
        {
            Player p = Current;
            return !Suspended && s.LowHealth.Enabled && p.Life == Life.Alive && p.Known && p.Fraction <= s.LowHealth.EnterFraction;
        }
    }

    /// <summary>Generates sequences, runs them, checks the invariants after every step and shrinks what fails.</summary>
    internal static class EngineFixFuzz
    {
        internal sealed class Options
        {
            public bool Flaky;
            public bool RandomSettings;
            public bool BrokenClock;
            /// <summary>An extra rule, for testing the harness itself. Returns null when satisfied.</summary>
            public Func<HapticEngine, EngineFixStep, string?>? ExtraRule;
        }

        internal sealed class Failure
        {
            /// <summary>Which invariant broke (shrinking keeps only sequences that break the same one).</summary>
            public string Rule = "";
            public string Detail = "";
            /// <summary>Steps needed to see it.</summary>
            public int Steps;
        }

        private sealed class Broken : Exception
        {
            public readonly string Rule;
            public Broken(string rule, string detail) : base(detail) { Rule = rule; }
        }

        private const double Frame = EngineFixKit.Frame;
        /// <summary>The longest vibration of the game itself that is ever generated, in seconds.</summary>
        private const float NativeMaxSeconds = 1.0f;

        // ---------------------------------------------------------------- generation

        public static List<EngineFixStep> Generate(ulong seed)
        {
            var rnd = new EngineFixRandom(seed);
            bool withNative = seed % 2 == 0;               // odd seeds: only the mod's own effects, held to the mod's ceiling
            var steps = new List<EngineFixStep>();
            int count = 40 + rnd.Next(60);
            bool demo = false;
            while (steps.Count < count)
            {
                HapticEvent e = RandomEvent(rnd, withNative);
                if (e.Kind == HapticEventKind.DemoBegin) demo = true;
                else if (e.Kind == HapticEventKind.DemoEnd || e.Kind == HapticEventKind.Suspend) demo = false;
                else if (e.Kind != HapticEventKind.Resume) e.Simulated = rnd.Chance(demo ? 75 : 5);

                bool continuous = e.Kind == HapticEventKind.TalismanPrepare || e.Kind == HapticEventKind.ChargeProgress;
                int repeat = continuous ? 1 + rnd.Next(12) : 1;
                for (int i = 0; i < repeat; i++)
                {
                    steps.Add(new EngineFixStep { Advance = RandomDelay(rnd), Event = e, Tick = rnd.Chance(60) });
                    if (e.A >= 0f && e.A <= 0.9f && continuous) e.A += 0.05f;
                }
                int ticks = rnd.Next(4);
                for (int i = 0; i < ticks; i++) steps.Add(new EngineFixStep { Advance = RandomDelay(rnd), Tick = true });
            }
            return steps;
        }

        private static double RandomDelay(EngineFixRandom rnd)
        {
            int d = rnd.Next(100);
            if (d < 15) return 0.0;
            if (d < 65) return rnd.Pick(1.0 / 240.0, 1.0 / 120.0, 1.0 / 60.0, 1.0 / 30.0);
            if (d < 85) return rnd.Next(60) / 1000.0;
            if (d < 97) return rnd.Next(400) / 1000.0;
            return rnd.Pick(0.7, 1.3, 2.1);
        }

        private static float Odd(EngineFixRandom rnd, float sane)
        {
            return rnd.Chance(94) ? sane : rnd.Pick(float.NaN, -1f, 0f, float.PositiveInfinity, float.NegativeInfinity, 1e20f, float.Epsilon);
        }

        private static HapticEvent RandomEvent(EngineFixRandom rnd, bool withNative)
        {
            long contact = rnd.Next(6);
            float max = rnd.Pick(1f, 80f, 100f, 250f);
            float current = max * (rnd.Chance(50) ? rnd.Unit() : 0.2f + 0.15f * rnd.Unit());      // half of them around the alert limits
            while (true)
            {
                switch ((HapticEventKind)rnd.Next(24))
                {
                    case HapticEventKind.None: return rnd.Chance(20) ? default(HapticEvent) : HapticEvent.ParryPerfect(contact);
                    case HapticEventKind.ParryPerfect: return HapticEvent.ParryPerfect(contact);
                    case HapticEventKind.ParryImprecise: return HapticEvent.ParryImprecise(contact);
                    case HapticEventKind.ParryableImpact: return HapticEvent.ParryableImpact(contact, rnd.Chance(75) ? EngineFixKit.Clean : (ImpactFlags)rnd.Next(8));
                    case HapticEventKind.ParryPressed: return HapticEvent.ParryPressed();
                    case HapticEventKind.Damage: return HapticEvent.Damage(Odd(rnd, max * rnd.Unit() * 0.5f), Odd(rnd, current), Odd(rnd, max), contact);
                    case HapticEventKind.Health: return HapticEvent.Health(Odd(rnd, current), Odd(rnd, max));
                    case HapticEventKind.ChargeProgress: return HapticEvent.ChargeProgress(rnd.Pick<TriggerSide?>(TriggerSide.Left, TriggerSide.Right, null), Odd(rnd, rnd.Unit()));
                    case HapticEventKind.ChargeEnded: return HapticEvent.ChargeEnded();
                    case HapticEventKind.TalismanPrepare: return HapticEvent.TalismanPrepare(rnd.Chance(50) ? -1f : Odd(rnd, rnd.Unit()));
                    case HapticEventKind.TalismanDetonated: return HapticEvent.TalismanDetonated();
                    case HapticEventKind.TalismanCancelled: return HapticEvent.TalismanCancelled();
                    case HapticEventKind.Death: if (rnd.Chance(50)) return HapticEvent.Death(); break;
                    case HapticEventKind.Revive: return rnd.Chance(30) ? HapticEvent.Revive() : HapticEvent.Revive(Odd(rnd, current), Odd(rnd, max));
                    case HapticEventKind.NativeRumble:
                        if (!withNative) break;
                        return HapticEvent.NativeRumble(Odd(rnd, rnd.Unit()), Odd(rnd, rnd.Unit()), rnd.Chance(90) ? NativeMaxSeconds * rnd.Unit() : rnd.Pick(0f, -1f, float.NaN));
                    case HapticEventKind.NativeRumbleStop: return HapticEvent.NativeRumbleStop();
                    case HapticEventKind.Suspend: if (rnd.Chance(50)) return HapticEvent.Suspend((SuspendReason)rnd.Next(7)); break;
                    case HapticEventKind.Resume: return rnd.Chance(40) ? HapticEvent.Resume() : HapticEvent.Resume(Odd(rnd, current), Odd(rnd, max));
                    case HapticEventKind.DemoBegin: if (rnd.Chance(50)) return HapticEvent.DemoBegin(); break;
                    case HapticEventKind.DemoEnd: return HapticEvent.DemoEnd();
                    case HapticEventKind.ParryLate: return HapticEvent.ParryLate(contact);
                    case HapticEventKind.HealthUnknown: if (rnd.Chance(40)) return HapticEvent.HealthUnknown(); break;
                    case HapticEventKind.ParryPressStatus: return HapticEvent.ParryPressStatus((PressStatus)rnd.Next(3));
                    default: return new HapticEvent { Kind = (HapticEventKind)(90 + rnd.Next(5)), A = rnd.Unit(), Arg = rnd.Next(9) - 4 };
                }
            }
        }

        private static void Randomize(HapticSettings s, EngineFixRandom rnd)
        {
            s.MasterIntensity = 2f * rnd.Unit();
            s.MaxRumble = 0.2f + 0.8f * rnd.Unit();
            s.MaxEffectMs = 50 + rnd.Next(2500);
            s.DuplicateWindowMs = rnd.Next(120);
            s.CoalesceWindowMs = rnd.Next(300);
            s.RetriggerGapMs = rnd.Next(120);
            s.RumbleKeepAliveMs = rnd.Chance(30) ? 10 + rnd.Next(200) : 0;
            s.ZeroConfirmMs = rnd.Next(300);
            s.ParryPerfect.Enabled = rnd.Chance(90);
            s.ParryPerfect.DurationMs = 10 + rnd.Next(300);
            s.ParryImprecise.DurationMs = 10 + rnd.Next(3000);
            s.ParryImprecise.TextureHz = rnd.Next(60);
            s.ParryLate.Enabled = rnd.Chance(90);
            s.ParryLate.PulseMs = rnd.Next(250);
            s.ParryLate.GapMs = rnd.Next(450);
            s.ParryLate.ConfirmMs = rnd.Chance(50) ? 0 : rnd.Next(500);
            s.ParryLate.CooldownMs = rnd.Next(500);
            s.Damage.Enabled = rnd.Chance(90);
            s.Damage.MaxMs = rnd.Next(3000);
            s.Damage.CombineWindowMs = rnd.Next(500);
            s.LowHealth.Enabled = rnd.Chance(90);
            s.LowHealth.EnterFraction = rnd.Unit();
            s.LowHealth.ExitFraction = rnd.Unit();
            s.LowHealth.BeatsPerMinute = 200f * rnd.Unit();
            s.Charge.StaleMs = rnd.Next(800);
            s.Talisman.StaleMs = rnd.Next(800);
            s.Talisman.PrepareMaxMs = rnd.Next(3000);
            s.Talisman.PrepareEndIntensity = rnd.Unit();
            s.Death.Enabled = rnd.Chance(80);
            s.Death.DurationMs = rnd.Next(3000);
            s.Native.Intensity = rnd.Unit();
            s.Sanitize();
        }

        /// <summary>A clock that now and then steps back for good, by anything from a microsecond to days, or has no reading.</summary>
        private sealed class FaultyClock
        {
            private readonly EngineFixRandom _rnd;
            private double _offset;
            private bool _started;
            public bool Calm;

            public FaultyClock(ulong seed)
            {
                _rnd = new EngineFixRandom(seed + 9000);
                _offset = _rnd.Pick(0.0, -500.0, 1e6);
            }

            public double Read(double real)
            {
                // The first reading is always good: a clock that is not ready at first has its own test.
                if (!_started) _started = true;
                else if (!Calm)
                {
                    int d = _rnd.Next(100);
                    if (d < 4) _offset -= _rnd.Pick(1e-6, 0.001, 0.02, 0.5, 100.0, 1e6);
                    else if (d < 7) return _rnd.Pick(double.NaN, double.PositiveInfinity, double.NegativeInfinity);
                }
                return real + _offset;
            }
        }

        // ---------------------------------------------------------------- running

        public static Failure? Run(ulong seed, IList<EngineFixStep> steps, Options o)
        {
            int done = 0;
            try
            {
                RunChecked(seed, steps, o, ref done);
                return null;
            }
            catch (Broken x)
            {
                return new Failure { Rule = x.Rule, Detail = x.Message, Steps = Math.Min(done, steps.Count) };
            }
        }

        private static void Check(bool ok, string rule, Func<string> detail)
        {
            if (!ok) throw new Broken(rule, detail());
        }

        private static void Guard(string what, Action action)
        {
            try { action(); }
            catch (Exception ex) { throw new Broken("no exception escapes", what + " threw " + ex.GetType().Name + ": " + ex.Message); }
        }

        private static void RunChecked(ulong seed, IList<EngineFixStep> steps, Options o, ref int done)
        {
            var real = new ManualClock();
            var faulty = new FaultyClock(seed);
            var clock = new EngineFixClock(real);
            if (o.BrokenClock) clock.Read = faulty.Read;
            RecordingOutput? healthy = o.Flaky ? null : new RecordingOutput(real);
            EngineFixFlakyOutput? flaky = o.Flaky ? new EngineFixFlakyOutput(real, seed) : null;
            List<OutputCall> calls = healthy != null ? healthy.Calls : flaky!.Calls;
            var s = Reference.Settings();
            if (o.RandomSettings) Randomize(s, new EngineFixRandom(seed + 3000));
            var log = new MemoryHapticLog();
            var engine = new HapticEngine(clock, healthy != null ? healthy : (IHapticOutput)flaky!, s, log);
            var model = new EngineFixModel();
            float strongestNative = 0f;
            int seenCalls = 0, seenLog = 0;
            double lastLogT = 0.0;

            Action<string> verify = where =>
            {
                for (; seenCalls < calls.Count; seenCalls++)
                {
                    OutputCall c = calls[seenCalls];
                    if (c.Kind == OutputCallKind.Rumble)
                    {
                        Check(c.A >= 0f && c.A <= 1f && c.B >= 0f && c.B <= 1f, "rumble within 0..1", () => where + c);
                        float ceiling = Math.Max(s.MaxRumble, strongestNative) + 0.0051f;          // levels are sent in steps of 0.01
                        Check(c.A <= ceiling && c.B <= ceiling, "the mod's effects stay under MaxRumble", () => where + c + " > " + EngineFixKit.F(ceiling));
                    }
                    if (c.Kind == OutputCallKind.Trigger)
                    {
                        Check(c.A >= 0f && c.A <= 1f && c.B >= 0f && c.B <= 1f, "trigger within 0..1", () => where + c);
                    }
                    if (model.Suspended) Check(EngineFixKit.GivesBack(c), "nothing but give-back commands while suspended", () => where + c);
                    if (model.NothingToFeel) Check(!EngineFixKit.IsOn(c), "nothing old is felt after a pause, a revive or a demo", () => where + c);
                }
                for (; seenLog < log.Records.Count; seenLog++)
                {
                    HapticLogRecord r = log.Records[seenLog];
                    if (r.Type == HapticLogRecord.TypeError) Check(o.Flaky && r.Name.StartsWith("output:", StringComparison.Ordinal), "no internal error", () => where + r.ToJson());
                    // An output error on a clock that moves within one call: EngineFixClockTests has a test of its own for that.
                    if (o.Flaky && o.BrokenClock) continue;
                    Check(r.T >= lastLogT, "log times never decrease", () => where + EngineFixKit.F(lastLogT) + " then " + r.ToJson());
                    lastLogT = r.T;
                }
                Check(engine.IsSuspended == model.Suspended, "suspended exactly when told", () => where + "engine=" + engine.IsSuspended);
                Check(engine.IsDemoActive == model.Demo, "demo exactly when told", () => where + "engine=" + engine.IsDemoActive);
                bool alert = engine.IsLowHealthAlertActive;
                Check(!(alert && model.AlertMustBeOff(s)), "no low-health alert without low health", () => where + "the alert is on");
                Check(alert || !model.AlertMustBeOn(s), "low health always raises the alert", () => where + "the alert is off");
                if (healthy != null)
                {
                    Check(!(healthy.LightbarOverridden && model.AlertMustBeOff(s)), "the lightbar is the user's outside the alert", () => where + "still overridden");
                    Check(engine.IsCharging || (healthy.LeftTriggerStrength <= 0f && healthy.RightTriggerStrength <= 0f), "triggers are free without a charge", () => where + "resistance left on");
                    Check(!model.Suspended || healthy.IsNeutral, "neutral while suspended", () => where + "something was left on");
                }
            };

            for (; done < steps.Count; )
            {
                EngineFixStep step = steps[done++];
                string where = "after step " + done + ": ";
                real.Advance(step.Advance);
                if (step.Event.HasValue)
                {
                    HapticEvent e = step.Event.Value;
                    model.Apply(e);
                    if (e.Kind == HapticEventKind.NativeRumble)
                    {
                        strongestNative = Math.Max(strongestNative, Math.Max(e.A > 0f ? Math.Min(e.A, 1f) : 0f, e.B > 0f ? Math.Min(e.B, 1f) : 0f));
                    }
                    Guard("Submit", () => engine.Submit(e));
                    verify(where);
                }
                if (step.Tick)
                {
                    Guard("Tick", engine.Tick);
                    verify(where);
                }
                if (o.ExtraRule != null)
                {
                    string? broken = o.ExtraRule(engine, step);
                    Check(broken == null, "extra rule", () => where + broken);
                }
            }

            // No further input: everything ends on its own.
            faulty.Calm = true;
            if (flaky != null) flaky.Mode = EngineFixFlakyOutput.Behaviour.Healthy;
            double limit = s.MaxEffectMs / 1000.0;
            if (o.RandomSettings)
            {
                // Settings may ask for a longer wait before an effect than the effect itself.
                limit = Math.Max(limit + (s.RetriggerGapMs + s.ParryLate.ConfirmMs) / 1000.0, Math.Max(s.Talisman.StaleMs / 1000.0, NativeMaxSeconds));
            }
            double lastInput = real.Now;
            double silentFrom = lastInput + limit + Frame;
            while (real.Now < silentFrom + 3.0)
            {
                real.Advance(Frame);
                Guard("Tick", engine.Tick);
                verify("in the tail, " + EngineFixKit.F(real.Now - lastInput) + " s after the last event: ");
                bool on = healthy != null ? healthy.IsRumbling : flaky!.IsRumbling;
                Check(!on || real.Now < silentFrom - 1e-6, "the motors stop on their own, and stay off", () =>
                    EngineFixKit.F(real.Now - lastInput) + " s after the last event " + engine.CurrentEffect + " is on; last commands:\n"
                    + EngineFixKit.Dump(calls.Skip(Math.Max(0, calls.Count - 5))));
            }
            if (flaky != null)
            {
                Check(!(flaky.LightbarOverridden && model.AlertMustBeOff(s)), "the lightbar is given back once the controller answers", () => "still overridden");
                Check(flaky.Left <= 0f && flaky.Right <= 0f, "the triggers are given back once the controller answers", () => "resistance left on");
            }

            // The end.
            Guard("Shutdown", () => engine.Shutdown());
            Check(healthy != null ? healthy.IsNeutral : flaky!.IsNeutral, "neutral after shutdown", () => EngineFixKit.Dump(calls.Skip(Math.Max(0, calls.Count - 8))));
            Check(engine.IsDisposed, "disposed after shutdown", () => "");
            int after = calls.Count, logged = log.Records.Count;
            Guard("use after shutdown", () =>
            {
                for (int i = 0; i < steps.Count; i++)
                {
                    if (steps[i].Event.HasValue) engine.Submit(steps[i].Event!.Value);
                    real.Advance(Frame);
                    engine.Tick();
                }
                engine.Shutdown();
            });
            Check(calls.Count == after && log.Records.Count == logged, "inert after shutdown", () => EngineFixKit.Dump(calls.Skip(after)));
        }

        // ---------------------------------------------------------------- reporting

        /// <summary>The shortest prefix that fails, then without every step that is not needed for the same failure.</summary>
        public static List<EngineFixStep> Shrink(ulong seed, IList<EngineFixStep> steps, Failure failure, Options o)
        {
            List<EngineFixStep> best = steps.Take(failure.Steps).ToList();
            Failure? again = Run(seed, best, o);
            if (again == null || again.Rule != failure.Rule) return best;
            bool smaller = true;
            for (int round = 0; smaller && round < 5; round++)
            {
                smaller = false;
                for (int i = best.Count - 1; i >= 0; i--)
                {
                    var candidate = new List<EngineFixStep>(best);
                    candidate.RemoveAt(i);
                    Failure? f = Run(seed, candidate, o);
                    if (f == null || f.Rule != failure.Rule) continue;
                    best = candidate;
                    smaller = true;
                }
            }
            return best;
        }

        public static string Describe(ulong seed, Failure failure, IList<EngineFixStep> shortest)
        {
            return "seed " + seed.ToString(CultureInfo.InvariantCulture) + " breaks \"" + failure.Rule + "\" at step " + failure.Steps
                + " (" + failure.Detail + ")\nshortest sequence found (" + shortest.Count + " steps):\n  " + string.Join("\n  ", shortest);
        }

        public static void AssertAll(ulong firstSeed, int sequences, Options o)
        {
            for (ulong seed = firstSeed; seed < firstSeed + (ulong)sequences; seed++)
            {
                List<EngineFixStep> steps = Generate(seed);
                Failure? failure = Run(seed, steps, o);
                if (failure == null) continue;
                Assert.Fail(Describe(seed, failure, Shrink(seed, steps, failure, o)));
            }
        }
    }

    public class EngineFixInvariantTests
    {
        [Fact]
        public void AnySequence_WithAWorkingController_KeepsEveryPromise()
        {
            EngineFixFuzz.AssertAll(1, 400, new EngineFixFuzz.Options());
        }

        [Fact]
        public void AnySequence_WithAControllerThatRefusesDisappearsOrThrows_KeepsEveryPromise()
        {
            EngineFixFuzz.AssertAll(1001, 400, new EngineFixFuzz.Options { Flaky = true });
        }

        [Fact]
        public void AnySequence_WithAnySettings_KeepsEveryPromise()
        {
            EngineFixFuzz.AssertAll(2001, 400, new EngineFixFuzz.Options { RandomSettings = true });
        }

        [Fact]
        public void AnySequence_WithAClockThatStepsBackOrHasNoReading_KeepsEveryPromise()
        {
            EngineFixFuzz.AssertAll(3001, 400, new EngineFixFuzz.Options { BrokenClock = true });
        }

        [Fact]
        public void AnySequence_WithEverythingWrongAtOnce_KeepsEveryPromise()
        {
            EngineFixFuzz.AssertAll(4001, 300, new EngineFixFuzz.Options { Flaky = true, RandomSettings = true, BrokenClock = true });
        }

        [Fact]
        public void Generator_IsRepeatable_AndReachesEveryEventKindAndEffect()
        {
            Assert.Equal(EngineFixFuzz.Generate(42).Select(x => x.ToString()), EngineFixFuzz.Generate(42).Select(x => x.ToString()));

            var kinds = new HashSet<HapticEventKind>();
            var effects = new HashSet<EffectKind>();
            var seen = new HashSet<string>();
            for (ulong seed = 1; seed <= 400; seed++)
            {
                List<EngineFixStep> steps = EngineFixFuzz.Generate(seed);
                foreach (EngineFixStep step in steps) if (step.Event.HasValue) kinds.Add(step.Event.Value.Kind);
                EngineFixFuzz.Run(seed, steps, new EngineFixFuzz.Options
                {
                    ExtraRule = (engine, step) =>
                    {
                        effects.Add(engine.CurrentEffect);
                        if (engine.IsLowHealthAlertActive) seen.Add(engine.IsDemoActive ? "alert in the demo" : "alert");
                        if (engine.IsCharging) seen.Add("charge");
                        if (engine.IsSuspended) seen.Add("suspended");
                        return null;
                    },
                });
            }
            // Sequences that never got anywhere would keep every promise too.
            foreach (HapticEventKind kind in Enum.GetValues<HapticEventKind>()) Assert.Contains(kind, kinds);
            foreach (EffectKind effect in Enum.GetValues<EffectKind>()) Assert.Contains(effect, effects);
            foreach (string state in new[] { "alert", "alert in the demo", "charge", "suspended" }) Assert.Contains(state, seen);
        }

        [Fact]
        public void Harness_ReportsTheSeedAndTheShortestSequence()
        {
            // A rule that is false on purpose: "the engine never plays a detonation".
            var o = new EngineFixFuzz.Options
            {
                ExtraRule = (engine, step) => engine.CurrentEffect == EffectKind.TalismanDetonation ? "a detonation is playing" : null,
            };
            for (ulong seed = 1; seed < 50; seed++)
            {
                List<EngineFixStep> steps = EngineFixFuzz.Generate(seed);
                EngineFixFuzz.Failure? failure = EngineFixFuzz.Run(seed, steps, o);
                if (failure == null) continue;

                List<EngineFixStep> shortest = EngineFixFuzz.Shrink(seed, steps, failure, o);
                Assert.True(shortest.Count <= failure.Steps);
                Assert.Contains(shortest, x => x.Event.HasValue && x.Event.Value.Kind == HapticEventKind.TalismanDetonated);
                Assert.True(shortest.Count <= 2, "a detonation needs one event (two inside a demo), not:\n" + string.Join("\n", shortest));
                string report = EngineFixFuzz.Describe(seed, failure, shortest);
                Assert.Contains("seed " + seed.ToString(CultureInfo.InvariantCulture), report);
                Assert.Contains("TalismanDetonated", report);
                return;
            }
            Assert.Fail("no generated sequence plays a detonation");
        }

        [Fact]
        public void LightbarWriteThatFailedButArrived_IsStillGivenBack()
        {
            var real = new ManualClock();
            var output = new EngineFixArrivesButFailsOutput();
            var engine = new HapticEngine(real, output, Reference.Settings());
            engine.Submit(HapticEvent.Health(10f, 100f));
            for (int i = 0; i < 60; i++) { real.Advance(EngineFixKit.Frame); engine.Tick(); }
            Assert.True(output.Overridden);

            engine.Submit(HapticEvent.Health(100f, 100f));
            engine.Shutdown();
            Assert.False(output.Overridden, "the lightbar stays red after recovery and shutdown");
        }
    }

    /// <summary>Lightbar writes reach the controller, but the transport reports them as failed.</summary>
    internal sealed class EngineFixArrivesButFailsOutput : IHapticOutput
    {
        public bool Overridden;
        public string Name { get { return "arrives-but-fails"; } }
        public OutputCapabilities Capabilities { get { return OutputCapabilities.Rumble | OutputCapabilities.Lightbar | OutputCapabilities.Triggers; } }
        public OutputStatus SetRumble(float lowFrequency, float highFrequency) { return OutputStatus.Sent; }
        public OutputStatus SetLightbar(byte red, byte green, byte blue) { Overridden = true; return OutputStatus.Failed; }
        public OutputStatus RestoreLightbar() { Overridden = false; return OutputStatus.Sent; }
        public OutputStatus SetTriggerResistance(TriggerSide side, float startPosition, float strength) { return OutputStatus.Sent; }
        public OutputStatus ClearTrigger(TriggerSide side) { return OutputStatus.Sent; }
    }
}
