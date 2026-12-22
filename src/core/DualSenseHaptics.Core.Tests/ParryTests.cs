using System;
using System.Collections.Generic;
using System.Linq;
using DualSenseHaptics.Core;
using Xunit;

namespace DualSenseHaptics.Core.Tests
{
    /// <summary>Helpers of the parry tests. Everything runs on simulated time; nothing here is random.</summary>
    internal static class ParryKit
    {
        public const double Frame = TestRig.Frame;
        /// <summary>Floating point slack for comparisons of simulated times.</summary>
        public const double Slack = 1e-6;
        /// <summary>The engine sends rumble rounded to 0.01, so a level may be 0.005 away from the configured one.</summary>
        public const float LevelTolerance = 0.006f;
        /// <summary>An impact that could have been parried: the only kind the late heuristic may use.</summary>
        public const ImpactFlags Clean = ImpactFlags.Parryable | ImpactFlags.FacingOk;

        /// <summary>
        /// Runs the game at 120 fps until exactly <paramref name="t"/>: whole frames, then one shorter frame,
        /// so the engine has ticked at <paramref name="t"/> and the next event is submitted at that very time.
        /// </summary>
        public static void RunTo(TestRig rig, double t)
        {
            while (rig.Clock.Now + Frame < t - 1e-9) Step(rig, rig.Clock.Now + Frame);
            if (rig.Clock.Now < t - 1e-12) Step(rig, t);
        }

        private static void Step(TestRig rig, double t)
        {
            rig.Clock.Set(t);
            if (rig.EveryFrame != null) rig.EveryFrame(rig.Clock.Now);
            rig.Engine.Tick();
        }

        public static void SendAt(TestRig rig, double t, HapticEvent e)
        {
            RunTo(rig, t);
            rig.Send(e);
        }

        /// <summary>
        /// Ticks only on a fixed frame grid and submits each event between ticks at its own time,
        /// as a hook does when the engine runs on a real clock.
        /// </summary>
        public static void PlayOnGrid(TestRig rig, double frame, double until, params (double T, HapticEvent E)[] script)
        {
            double origin = rig.Clock.Now;
            int n = 1;
            foreach ((double T, HapticEvent E) step in script)
            {
                while (origin + n * frame <= step.T)
                {
                    rig.Clock.Set(origin + n * frame);
                    rig.Engine.Tick();
                    n++;
                }
                rig.Clock.Set(step.T);
                rig.Send(step.E);
            }
            while (origin + n * frame <= until)
            {
                rig.Clock.Set(origin + n * frame);
                rig.Engine.Tick();
                n++;
            }
        }

        public static bool IsOn(OutputCall c)
        {
            return c.A > 0f || c.B > 0f;
        }

        /// <summary>Rumble calls that switch the motors on (or change their level while on).</summary>
        public static List<OutputCall> On(TestRig rig)
        {
            return rig.Rumble.Where(IsOn).ToList();
        }

        /// <summary>Same, restricted to from &lt; time &lt;= to.</summary>
        public static List<OutputCall> On(TestRig rig, double from, double to)
        {
            return rig.Rumble.Where(c => IsOn(c) && c.Time > from + Slack && c.Time <= to + Slack).ToList();
        }

        public static bool IsNear(float expected, float actual)
        {
            return Math.Abs(expected - actual) <= LevelTolerance;
        }

        public static void Near(float expected, float actual)
        {
            Assert.InRange(actual, expected - LevelTolerance, expected + LevelTolerance);
        }

        public static void Level(float low, float high, OutputCall c)
        {
            Assert.Equal(OutputCallKind.Rumble, c.Kind);
            Near(low, c.A);
            Near(high, c.B);
        }

        public static void Off(OutputCall c)
        {
            Assert.Equal(OutputCallKind.Rumble, c.Kind);
            Assert.Equal(0f, c.A);
            Assert.Equal(0f, c.B);
        }

        /// <summary>A stretch of rumble has the expected length, give or take one frame.</summary>
        public static void Lasts(double seconds, (double Start, double End) burst, double frame = Frame)
        {
            Assert.False(double.IsInfinity(burst.End), "the motors were left on");
            Assert.InRange(burst.End - burst.Start, seconds - frame - Slack, seconds + frame + Slack);
        }

        /// <summary>A length of time measured between two ticks equals the expected one, give or take one frame.</summary>
        public static void About(double expectedSeconds, double actualSeconds, double frame = Frame)
        {
            Assert.InRange(actualSeconds, expectedSeconds - frame - Slack, expectedSeconds + frame + Slack);
        }

        /// <summary>The motors came on at the first tick after the event, not later.</summary>
        public static void StartsRightAfter(double eventTime, (double Start, double End) burst, double frame = Frame)
        {
            Assert.InRange(burst.Start, eventTime - Slack, eventTime + frame + Slack);
        }

        /// <summary>Nothing vibrates at or after <paramref name="t"/>, and nothing is left on.</summary>
        public static void SilentFrom(TestRig rig, double t)
        {
            Assert.DoesNotContain(rig.Rumble, c => c.Time >= t - Slack && IsOn(c));
            Assert.False(rig.Output.IsRumbling);
        }

        public static string[] Statuses(TestRig rig, HapticEventKind kind)
        {
            return rig.Events(kind.ToString()).Select(r => r.Status ?? "").ToArray();
        }

        public static string[] Texts(TestRig rig, EffectKind kind)
        {
            return rig.Effects(kind.ToString()).Select(r => r.Text ?? "").ToArray();
        }

        public static int Starts(TestRig rig, EffectKind kind)
        {
            return rig.Effects(kind.ToString()).Count(r => r.Text == "start");
        }

        public static string Dump(TestRig rig)
        {
            return string.Join("\n", rig.Rumble.Select(c => c.ToString()));
        }

        /// <summary>Both rigs sent exactly the same rumble commands at the same simulated times.</summary>
        public static void SameRumble(TestRig expected, TestRig actual)
        {
            Assert.Equal(Dump(expected), Dump(actual));
        }

        public static void NoErrors(TestRig rig)
        {
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeError);
        }

        /// <summary>Rumble commands sent after <paramref name="t"/>.</summary>
        public static List<OutputCall> After(TestRig rig, double t)
        {
            return rig.Rumble.Where(c => c.Time > t + Slack).ToList();
        }

        /// <summary>After <paramref name="t"/> both rigs sent exactly the same rumble commands at the same simulated times.</summary>
        public static void SameRumbleAfter(TestRig expected, TestRig actual, double t)
        {
            Assert.Equal(
                string.Join("\n", After(expected, t).Select(c => c.ToString())),
                string.Join("\n", After(actual, t).Select(c => c.ToString())));
        }

        public static bool IsLevel(OutputCall c, float low, float high)
        {
            return IsNear(low, c.A) && IsNear(high, c.B);
        }

        /// <summary>Stretches of time with the motors on, from a plain list of calls (a replay has no rig).</summary>
        public static List<(double Start, double End)> Bursts(IEnumerable<OutputCall> calls)
        {
            var bursts = new List<(double Start, double End)>();
            double start = -1;
            foreach (OutputCall c in calls)
            {
                if (c.Kind != OutputCallKind.Rumble) continue;
                if (IsOn(c) && start < 0)
                {
                    start = c.Time;
                }
                else if (!IsOn(c) && start >= 0)
                {
                    bursts.Add((start, c.Time));
                    start = -1;
                }
            }
            if (start >= 0) bursts.Add((start, double.PositiveInfinity));
            return bursts;
        }

        /// <summary>The event that makes the engine play the given parry effect.</summary>
        public static HapticEvent EventFor(EffectKind kind, long contact)
        {
            switch (kind)
            {
                case EffectKind.ParryPerfect: return HapticEvent.ParryPerfect(contact);
                case EffectKind.ParryImprecise: return HapticEvent.ParryImprecise(contact);
                case EffectKind.ParryLate: return HapticEvent.ParryLate(contact);
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        /// <summary>Length of a parry effect with the default settings (see ParryDefaultsTests).</summary>
        public static double LengthOf(EffectKind kind)
        {
            switch (kind)
            {
                case EffectKind.ParryPerfect: return 0.045;
                case EffectKind.ParryImprecise: return 0.230;
                case EffectKind.ParryLate: return 0.160;
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }
    }

    // ====================================================================== defaults

    public class ParryDefaultsTests
    {
        /// <summary>
        /// The other parry tests are written against these defaults (45 ms, 230 ms, 40+80+40 ms...).
        /// If a default is retuned on purpose, this is the test that says so first.
        /// </summary>
        [Fact]
        public void Defaults_AreTheValuesTheParryTestsAreWrittenFor()
        {
            var s = new HapticSettings();

            Assert.Equal(1.0f, s.MasterIntensity);
            Assert.Equal(0.9f, s.MaxRumble);
            Assert.Equal(1500, s.MaxEffectMs);
            Assert.Equal(30, s.DuplicateWindowMs);
            Assert.Equal(80, s.CoalesceWindowMs);
            Assert.Equal(25, s.RetriggerGapMs);
            Assert.Equal(0, s.RumbleKeepAliveMs);

            Assert.True(s.ParryPerfect.Enabled);
            Assert.Equal(45, s.ParryPerfect.DurationMs);
            Assert.Equal(0.30f, s.ParryPerfect.Low);
            Assert.Equal(1.00f, s.ParryPerfect.High);
            Assert.Equal(0f, s.ParryPerfect.TextureHz);
            Assert.Equal(0f, s.ParryPerfect.TextureDepth);

            Assert.True(s.ParryImprecise.Enabled);
            Assert.Equal(230, s.ParryImprecise.DurationMs);
            Assert.Equal(0.60f, s.ParryImprecise.Low);
            Assert.Equal(0.20f, s.ParryImprecise.High);
            Assert.Equal(14f, s.ParryImprecise.TextureHz);
            Assert.Equal(0.7f, s.ParryImprecise.TextureDepth);

            Assert.True(s.ParryLate.Enabled);
            Assert.True(s.ParryLate.HeuristicEnabled);
            Assert.Equal(40, s.ParryLate.PulseMs);
            Assert.Equal(80, s.ParryLate.GapMs);
            Assert.Equal(0.15f, s.ParryLate.Low);
            Assert.Equal(0.85f, s.ParryLate.High);
            Assert.Equal(180, s.ParryLate.WindowMs);
            Assert.Equal(1, s.ParryLate.MinDelayMs);
            Assert.Equal(450, s.ParryLate.PrePressGuardMs);
            Assert.Equal(250, s.ParryLate.AmbiguityWindowMs);
            Assert.Equal(400, s.ParryLate.CooldownMs);
        }

        [Fact]
        public void Defaults_HaveTheShapesTheBriefAsksFor()
        {
            var s = new HapticSettings();

            // Perfect: short and dry.
            Assert.InRange(s.ParryPerfect.DurationMs, 20, 80);
            Assert.True(s.ParryPerfect.TextureHz == 0f || s.ParryPerfect.TextureDepth == 0f);
            // Imprecise: clearly longer, with another texture.
            Assert.True(s.ParryImprecise.DurationMs >= 3 * s.ParryPerfect.DurationMs);
            Assert.True(s.ParryImprecise.TextureHz > 0f && s.ParryImprecise.TextureDepth > 0f);
            // Late: two short pulses with a silence at least as long as a pulse.
            Assert.InRange(s.ParryLate.PulseMs, 20, 80);
            Assert.True(s.ParryLate.GapMs >= s.ParryLate.PulseMs);
            // A press at the very instant of the impact is never evidence.
            Assert.True(s.ParryLate.MinDelayMs >= 1);

            RumblePattern late = EffectPatterns.ParryLate(s);
            Assert.Equal(3, late.SegmentCount);
            Assert.Equal((2 * s.ParryLate.PulseMs + s.ParryLate.GapMs) / 1000.0, late.TotalSeconds, 9);
            Assert.Equal(s.ParryPerfect.DurationMs / 1000.0, EffectPatterns.ParryPerfect(s).TotalSeconds, 9);
            Assert.Equal(s.ParryImprecise.DurationMs / 1000.0, EffectPatterns.ParryImprecise(s).TotalSeconds, 9);
        }

        [Fact]
        public void Sanitize_KeepsTheDefaults_AndClampsWildParryValues()
        {
            var s = new HapticSettings();
            s.Sanitize();
            Assert.Equal(45, s.ParryPerfect.DurationMs);
            Assert.Equal(230, s.ParryImprecise.DurationMs);
            Assert.Equal(40, s.ParryLate.PulseMs);
            Assert.Equal(80, s.ParryLate.GapMs);
            Assert.Equal(180, s.ParryLate.WindowMs);

            s.ParryPerfect.DurationMs = 0;
            s.ParryPerfect.Low = -1f;
            s.ParryPerfect.High = 7f;
            s.ParryImprecise.DurationMs = 999999;
            s.ParryImprecise.TextureHz = 5000f;
            s.ParryImprecise.TextureDepth = float.NaN;
            s.ParryLate.PulseMs = 100000;
            s.ParryLate.GapMs = -5;
            s.ParryLate.High = float.PositiveInfinity;
            s.ParryLate.WindowMs = 1;
            s.ParryLate.MinDelayMs = 100000;
            s.ParryLate.CooldownMs = -1;
            s.ParryLate.PrePressGuardMs = -1;
            s.ParryLate.AmbiguityWindowMs = -1;
            s.Sanitize();

            Assert.Equal(10, s.ParryPerfect.DurationMs);
            Assert.Equal(0f, s.ParryPerfect.Low);
            Assert.Equal(1f, s.ParryPerfect.High);
            Assert.Equal(s.MaxEffectMs, s.ParryImprecise.DurationMs);
            Assert.Equal(60f, s.ParryImprecise.TextureHz);
            Assert.Equal(0f, s.ParryImprecise.TextureDepth);
            Assert.Equal(200, s.ParryLate.PulseMs);
            Assert.Equal(20, s.ParryLate.GapMs);
            Assert.Equal(1f, s.ParryLate.High);
            Assert.Equal(20, s.ParryLate.WindowMs);
            Assert.Equal(20, s.ParryLate.MinDelayMs);
            Assert.Equal(0, s.ParryLate.CooldownMs);
            Assert.Equal(0, s.ParryLate.PrePressGuardMs);
            Assert.Equal(0, s.ParryLate.AmbiguityWindowMs);

            s.ParryPerfect = null!;
            s.ParryImprecise = null!;
            s.ParryLate = null!;
            s.Sanitize();
            Assert.NotNull(s.ParryPerfect);
            Assert.NotNull(s.ParryImprecise);
            Assert.NotNull(s.ParryLate);
        }
    }

    // ====================================================================== perfect parry

    public class ParryPerfectTests
    {
        private const double Frame = ParryKit.Frame;
        private const double Slack = ParryKit.Slack;

        [Fact]
        public void Perfect_IsStillFelt_WhenTheFrameAfterItIsLongerThanThePulse()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryPerfect(1));
            // One 60 ms frame (a hitch): the next Tick comes after the 45 ms of the pulse.
            rig.Clock.Set(0.56);
            rig.Engine.Tick();
            rig.Run(1.0);

            var burst = Assert.Single(rig.RumbleBursts());
            Assert.True(burst.End - burst.Start <= 0.045 + Frame + Slack, "still a short pulse");
        }

        [Fact]
        public void Perfect_IsExactlyOneShortBurst_ThenSilence()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryPerfect(1));
            rig.Run(2.0);

            var burst = Assert.Single(rig.RumbleBursts());
            ParryKit.StartsRightAfter(0.5, burst);
            ParryKit.Lasts(0.045, burst);
            ParryKit.SilentFrom(rig, burst.End);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            ParryKit.NoErrors(rig);
        }

        [Fact]
        public void Perfect_IsDry_OneConstantLevelWithoutTexture()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryPerfect(1));
            rig.Run(1.0);

            // The level is only sent when it changes: a dry pulse is one "on" command and one "off".
            OutputCall on = Assert.Single(ParryKit.On(rig));
            // Defaults: Low 0.30, High 1.00; the high value is cut by MaxRumble 0.90.
            ParryKit.Level(0.30f, 0.90f, on);
            Assert.True(on.B > on.A, "the light (high-frequency) motor leads a dry pulse");
        }

        [Theory]
        [InlineData(1.0f, 0.9f, 0.30f, 0.90f)]
        [InlineData(0.5f, 0.9f, 0.15f, 0.50f)]
        [InlineData(2.0f, 0.9f, 0.60f, 0.90f)]
        [InlineData(1.0f, 0.4f, 0.30f, 0.40f)]
        [InlineData(1.0f, 1.0f, 0.30f, 1.00f)]
        [InlineData(2.0f, 0.25f, 0.25f, 0.25f)]
        public void Perfect_PeakFollowsMasterIntensity_AndIsCappedByMaxRumble(float master, float maxRumble, float expectedLow, float expectedHigh)
        {
            var rig = new TestRig();
            rig.Settings.MasterIntensity = master;
            rig.Settings.MaxRumble = maxRumble;
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryPerfect(1));
            rig.Run(1.0);

            OutputCall on = Assert.Single(ParryKit.On(rig));
            ParryKit.Level(expectedLow, expectedHigh, on);
            ParryKit.Near(expectedLow, rig.PeakLow(0.0, 10.0));
            ParryKit.Near(expectedHigh, rig.PeakHigh(0.0, 10.0));
            ParryKit.Lasts(0.045, Assert.Single(rig.RumbleBursts()));
        }

        [Fact]
        public void Perfect_PeakFollowsItsOwnIntensitySettings()
        {
            var rig = new TestRig();
            rig.Settings.ParryPerfect.Low = 0.5f;
            rig.Settings.ParryPerfect.High = 0.7f;
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryPerfect(1));
            rig.Run(1.0);

            ParryKit.Level(0.5f, 0.7f, Assert.Single(ParryKit.On(rig)));
        }

        [Fact]
        public void Perfect_WithMasterIntensityZero_IsSilent()
        {
            var rig = new TestRig();
            rig.Settings.MasterIntensity = 0f;
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryPerfect(1));
            rig.Run(1.0);

            Assert.Empty(ParryKit.On(rig));
            Assert.Empty(rig.RumbleBursts());
        }

        [Theory]
        [InlineData(20)]
        [InlineData(45)]
        [InlineData(100)]
        [InlineData(250)]
        public void Perfect_DurationFollowsSettings(int durationMs)
        {
            var rig = new TestRig();
            rig.Settings.ParryPerfect.DurationMs = durationMs;
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryPerfect(1));
            rig.Run(1.0);

            var burst = Assert.Single(rig.RumbleBursts());
            ParryKit.StartsRightAfter(0.5, burst);
            ParryKit.Lasts(durationMs / 1000.0, burst);
            // Still dry, whatever its length.
            Assert.Single(ParryKit.On(rig));
        }

        [Fact]
        public void Perfect_OwnsTheMotorsOnlyWhileItPlays()
        {
            var rig = new TestRig();
            ParryKit.RunTo(rig, 0.5);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);

            rig.Send(HapticEvent.ParryPerfect(1));
            Assert.Equal(EffectKind.ParryPerfect, rig.Engine.CurrentEffect);
            rig.Run(2 * Frame);
            Assert.Equal(EffectKind.ParryPerfect, rig.Engine.CurrentEffect);
            Assert.True(rig.Output.IsRumbling);

            rig.Run(0.1);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.False(rig.Output.IsRumbling);
        }

        [Theory]
        [InlineData(120)]
        [InlineData(300)]
        [InlineData(0)]
        public void Perfect_SendsOneOnCommand_OneStop_AndConfirmsTheStopOnce(int zeroConfirmMs)
        {
            var rig = new TestRig();
            rig.Settings.ZeroConfirmMs = zeroConfirmMs;
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryPerfect(1));
            rig.Run(2.0);

            List<OutputCall> after = ParryKit.After(rig, 0.5);
            Assert.Equal(zeroConfirmMs > 0 ? 3 : 2, after.Count);
            ParryKit.Level(0.30f, 0.90f, after[0]);
            ParryKit.Off(after[1]);
            ParryKit.About(0.045, after[1].Time - after[0].Time);
            if (zeroConfirmMs > 0)
            {
                // The stop is repeated once, in case the first one was lost on the way to the controller.
                ParryKit.Off(after[2]);
                ParryKit.About(zeroConfirmMs / 1000.0, after[2].Time - after[1].Time);
            }
            Assert.All(after, c => Assert.Equal(OutputStatus.Sent, c.Status));
            // A parry never touches the lightbar or the triggers.
            Assert.All(rig.Output.Calls, c => Assert.Equal(OutputCallKind.Rumble, c.Kind));
        }

        [Theory]
        [InlineData(60, 0.500)]
        [InlineData(60, 0.503)]
        [InlineData(60, 0.512)]
        [InlineData(30, 0.500)]
        [InlineData(30, 0.520)]
        [InlineData(30, 0.530)]
        public void Perfect_IsOneShortPulse_AtLowerFrameRates_WhereverTheParryFallsInTheFrame(int fps, double parryAt)
        {
            double frame = 1.0 / fps;
            var rig = new TestRig();
            ParryKit.PlayOnGrid(rig, frame, 2.0, (parryAt, HapticEvent.ParryPerfect(1)));

            var burst = Assert.Single(rig.RumbleBursts());
            ParryKit.StartsRightAfter(parryAt, burst, frame);
            ParryKit.Lasts(0.045, burst, frame);
            ParryKit.Level(0.30f, 0.90f, Assert.Single(ParryKit.On(rig)));
            ParryKit.SilentFrom(rig, burst.End);
        }

        [Fact]
        public void Perfect_WhenItsStopIsRefused_TheStopIsRepeatedUntilTheControllerTakesIt()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryPerfect(1));
            ParryKit.RunTo(rig, 0.53);
            Assert.True(rig.Output.IsRumbling);

            // The controller refuses every command for a while: the stop of the pulse (at 0.545) does not get through.
            rig.Output.ForcedStatus = OutputStatus.Failed;
            ParryKit.RunTo(rig, 0.90);
            Assert.True(rig.Output.IsRumbling, "the fake controller should still be vibrating: no stop was accepted");
            List<OutputCall> refused = rig.Rumble.Where(c => c.Status == OutputStatus.Failed).ToList();
            Assert.True(refused.Count >= 3, "expected the stop to be tried again and again:\n" + ParryKit.Dump(rig));
            Assert.All(refused, ParryKit.Off);
            Assert.InRange(refused[0].Time, 0.545 - Slack, 0.545 + Frame + Slack);

            rig.Output.ForcedStatus = null;
            rig.Run(0.2);
            Assert.False(rig.Output.IsRumbling, "a short pulse must never be left on the motors");

            // Once the stop was taken the engine has nothing more to say.
            int calls = rig.Output.Calls.Count;
            rig.Run(1.0);
            Assert.Equal(calls, rig.Output.Calls.Count);
        }

        [Fact]
        public void Perfect_WithKeepAlive_RepeatsTheSameLevel_AndIsStillOneShortPulse()
        {
            var rig = new TestRig();
            rig.Settings.RumbleKeepAliveMs = 10;
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryPerfect(1));
            rig.Run(2.0);

            List<OutputCall> on = ParryKit.On(rig);
            Assert.True(on.Count >= 2, "expected the level to be sent again while the pulse lasts:\n" + ParryKit.Dump(rig));
            Assert.All(on, c => ParryKit.Level(0.30f, 0.90f, c));
            var burst = Assert.Single(rig.RumbleBursts());
            ParryKit.StartsRightAfter(0.5, burst);
            ParryKit.Lasts(0.045, burst);
            ParryKit.SilentFrom(rig, burst.End);
        }

        [Fact]
        public void Perfect_IsWrittenToTheLog_WithTheChosenEffectAndTheOutputUsed()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryPerfect(77));
            rig.Run(1.0);

            HapticLogRecord ev = Assert.Single(rig.Events("ParryPerfect"));
            Assert.Equal("ok", ev.Status);
            Assert.Equal(77L, ev.Contact);
            Assert.Equal(0.5, ev.T, 6);
            Assert.False(ev.Sim);

            List<HapticLogRecord> fx = rig.Effects("ParryPerfect").ToList();
            Assert.Equal(new[] { "start", "end: finished" }, fx.Select(r => r.Text ?? "").ToArray());
            Assert.Equal(0.5, fx[0].T, 6);
            Assert.Equal(0.045f, fx[0].A, 4);
            Assert.InRange(fx[1].T, 0.545 - Slack, 0.545 + Frame + Slack);

            List<HapticLogRecord> outs = rig.Log.Records
                .Where(r => r.Type == HapticLogRecord.TypeOutput && r.Name == "rumble" && r.T > 0.5 + Slack)
                .ToList();
            Assert.True(outs.Count >= 2, "expected at least the on and the off command in the log");
            Assert.All(outs, r => Assert.Equal("Sent", r.Status));
            Assert.All(outs, r => Assert.Equal("recording", r.Text));
            ParryKit.Near(0.30f, outs[0].A);
            ParryKit.Near(0.90f, outs[0].B);
            Assert.InRange(outs[0].T, 0.5, 0.5 + Frame + Slack);
            Assert.Equal(0f, outs[1].A);
            Assert.Equal(0f, outs[1].B);
            ParryKit.NoErrors(rig);
        }
    }

    // ====================================================================== imprecise parry

    public class ParryImpreciseTests
    {
        private const double Frame = ParryKit.Frame;
        private const double Slack = ParryKit.Slack;

        private static TestRig PlayOne(Action<HapticSettings>? tune = null)
        {
            var rig = new TestRig();
            if (tune != null) tune(rig.Settings);
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryImprecise(1));
            rig.Run(2.5);
            return rig;
        }

        [Fact]
        public void Imprecise_IsOneBurst_OfTheConfiguredDuration_ThenSilence()
        {
            TestRig rig = PlayOne();

            var burst = Assert.Single(rig.RumbleBursts());
            ParryKit.StartsRightAfter(0.5, burst);
            ParryKit.Lasts(0.230, burst);
            ParryKit.SilentFrom(rig, burst.End);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.Equal(new[] { "start", "end: finished" }, ParryKit.Texts(rig, EffectKind.ParryImprecise));
            ParryKit.NoErrors(rig);
        }

        [Fact]
        public void Imprecise_IsTextured_TheLevelSwitchesBetweenFullAndDimmed()
        {
            TestRig rig = PlayOne();

            ParrySettings p = rig.Settings.ParryImprecise;
            float dim = 1f - p.TextureDepth;
            double halfPeriod = 0.5 / p.TextureHz;
            List<OutputCall> on = ParryKit.On(rig);

            // A level is only sent when it changes, so during the sustain (the first 65%) every
            // command is one switch of the texture: full, dimmed, full, dimmed, full.
            Assert.True(on.Count >= 5, "expected a modulated vibration, got:\n" + ParryKit.Dump(rig));
            ParryKit.Level(p.Low, p.High, on[0]);
            ParryKit.Level(p.Low * dim, p.High * dim, on[1]);
            ParryKit.Level(p.Low, p.High, on[2]);
            ParryKit.Level(p.Low * dim, p.High * dim, on[3]);
            ParryKit.Level(p.Low, p.High, on[4]);
            for (int i = 1; i <= 4; i++)
            {
                ParryKit.About(halfPeriod, on[i].Time - on[i - 1].Time);
            }
            // The texture never switches the motors off: it is one vibration, not a series of pulses.
            Assert.Single(rig.RumbleBursts());
        }

        [Fact]
        public void Imprecise_FadesOutAtTheEnd()
        {
            TestRig rig = PlayOne();

            ParrySettings p = rig.Settings.ParryImprecise;
            double total = p.DurationMs / 1000.0;
            double sustain = total * 0.65;
            List<OutputCall> on = ParryKit.On(rig);

            ParryKit.Near(p.Low, rig.PeakLow(0.0, 10.0));
            ParryKit.Near(p.High, rig.PeakHigh(0.0, 10.0));
            // After the sustain no command is above the straight line that goes down to zero at the end.
            List<OutputCall> tail = on.Where(c => c.Time > 0.5 + sustain + Frame).ToList();
            Assert.True(tail.Count >= 3, "expected the fade to be visible in several steps");
            foreach (OutputCall c in tail)
            {
                double left = (0.5 + total - c.Time) / (total - sustain);
                Assert.True(c.A <= p.Low * left + ParryKit.LevelTolerance, "low motor above the fade line at " + c);
                Assert.True(c.B <= p.High * left + ParryKit.LevelTolerance, "high motor above the fade line at " + c);
            }
            Assert.True(on[on.Count - 1].A < 0.25f * p.Low, "the last command before the stop should be weak");
        }

        [Fact]
        public void Imprecise_IsClearlyDifferentFromPerfect()
        {
            var perfect = new TestRig();
            ParryKit.SendAt(perfect, 0.5, HapticEvent.ParryPerfect(1));
            perfect.Run(2.5);
            TestRig imprecise = PlayOne();

            var p = Assert.Single(perfect.RumbleBursts());
            var i = Assert.Single(imprecise.RumbleBursts());
            Assert.True((i.End - i.Start) >= 3.0 * (p.End - p.Start), "imprecise must last clearly longer");

            // Different texture: one flat level against a level that keeps changing.
            Assert.Single(ParryKit.On(perfect));
            Assert.True(ParryKit.On(imprecise).Count >= 5);

            // Different balance between the motors: light motor leads the perfect pulse, heavy motor the imprecise one.
            Assert.True(perfect.PeakHigh(0.0, 10.0) > perfect.PeakLow(0.0, 10.0));
            Assert.True(imprecise.PeakLow(0.0, 10.0) > imprecise.PeakHigh(0.0, 10.0));
        }

        [Fact]
        public void Imprecise_WithFullDepthTexture_IsVisiblyOnAndOff()
        {
            TestRig rig = PlayOne(s => s.ParryImprecise.TextureDepth = 1f);

            double halfPeriod = 0.5 / rig.Settings.ParryImprecise.TextureHz;
            var bursts = rig.RumbleBursts();
            // 230 ms at 14 Hz: on, off, on, off, on, off, and a last short piece of the fade.
            Assert.Equal(4, bursts.Count);
            for (int k = 0; k < 3; k++)
            {
                ParryKit.Lasts(halfPeriod, bursts[k]);
                ParryKit.About(halfPeriod, bursts[k + 1].Start - bursts[k].End);
            }
            Assert.True(bursts[3].End - bursts[3].Start <= halfPeriod + Frame + Slack);
            Assert.True(bursts[3].End <= 0.5 + 0.230 + Frame + Slack, "the effect must not outlive its duration");
            ParryKit.SilentFrom(rig, bursts[3].End);
        }

        [Fact]
        public void Imprecise_WithoutTexture_IsSmooth()
        {
            TestRig rig = PlayOne(s => s.ParryImprecise.TextureHz = 0f);

            List<OutputCall> on = ParryKit.On(rig);
            ParryKit.Level(0.60f, 0.20f, on[0]);
            for (int k = 1; k < on.Count; k++)
            {
                Assert.True(on[k].A <= on[k - 1].A, "without texture the level may only go down:\n" + ParryKit.Dump(rig));
                Assert.True(on[k].B <= on[k - 1].B, "without texture the level may only go down:\n" + ParryKit.Dump(rig));
            }
            ParryKit.Lasts(0.230, Assert.Single(rig.RumbleBursts()));
        }

        [Theory]
        [InlineData(1.0f, 0.9f, 0.60f, 0.20f)]
        [InlineData(0.5f, 0.9f, 0.30f, 0.10f)]
        [InlineData(1.5f, 0.9f, 0.90f, 0.30f)]
        [InlineData(2.0f, 0.9f, 0.90f, 0.40f)]
        [InlineData(1.0f, 0.4f, 0.40f, 0.20f)]
        public void Imprecise_PeakFollowsMasterIntensity_AndIsCappedByMaxRumble(float master, float maxRumble, float expectedLow, float expectedHigh)
        {
            TestRig rig = PlayOne(s =>
            {
                s.MasterIntensity = master;
                s.MaxRumble = maxRumble;
            });

            ParryKit.Near(expectedLow, rig.PeakLow(0.0, 10.0));
            ParryKit.Near(expectedHigh, rig.PeakHigh(0.0, 10.0));
            Assert.All(rig.Rumble, c =>
            {
                Assert.True(c.A <= maxRumble + ParryKit.LevelTolerance);
                Assert.True(c.B <= maxRumble + ParryKit.LevelTolerance);
            });
        }

        [Theory]
        [InlineData(120)]
        [InlineData(230)]
        [InlineData(500)]
        public void Imprecise_DurationFollowsSettings(int durationMs)
        {
            // Without texture, so the only thing measured is the length.
            TestRig rig = PlayOne(s =>
            {
                s.ParryImprecise.DurationMs = durationMs;
                s.ParryImprecise.TextureHz = 0f;
            });

            var burst = Assert.Single(rig.RumbleBursts());
            ParryKit.StartsRightAfter(0.5, burst);
            // The fade reaches a level that rounds to zero slightly before the nominal end.
            Assert.InRange(burst.End - burst.Start, durationMs / 1000.0 - 2 * Frame - Slack, durationMs / 1000.0 + Frame + Slack);
        }
    }

    // ====================================================================== several parries in a row

    public class ParrySequenceTests
    {
        private const double Frame = ParryKit.Frame;
        private const double Slack = ParryKit.Slack;
        private const string Coalesced = "coalesced with the previous parry";

        [Theory]
        [InlineData(60)]
        [InlineData(150)]
        [InlineData(400)]
        public void ConsecutivePerfectParries_GiveOneDistinctPulseEach_NeverALongerMergedOne(int spacingMs)
        {
            const int count = 5;
            double spacing = spacingMs / 1000.0;
            var rig = new TestRig();
            for (int i = 0; i < count; i++)
            {
                ParryKit.SendAt(rig, 0.5 + i * spacing, HapticEvent.ParryPerfect(100 + i));
            }
            rig.Run(1.5);

            var bursts = rig.RumbleBursts();
            Assert.Equal(count, bursts.Count);
            for (int i = 0; i < count; i++)
            {
                ParryKit.StartsRightAfter(0.5 + i * spacing, bursts[i]);
                ParryKit.Lasts(0.045, bursts[i]);
                if (i > 0)
                {
                    double silence = bursts[i].Start - bursts[i - 1].End;
                    Assert.True(silence >= Frame - Slack, "pulses " + (i - 1) + " and " + i + " are not separated");
                    ParryKit.About(spacing - 0.045, silence);
                }
            }
            Assert.All(ParryKit.Statuses(rig, HapticEventKind.ParryPerfect), s => Assert.Equal("ok", s));
            Assert.Equal(count, ParryKit.Starts(rig, EffectKind.ParryPerfect));
            // Every "on" command is the same dry level: nothing was added up.
            Assert.All(ParryKit.On(rig), c => ParryKit.Level(0.30f, 0.90f, c));
            ParryKit.SilentFrom(rig, bursts[count - 1].End);
        }

        [Fact]
        public void ConsecutivePerfectParries_60msApart_StayDistinctAt60Fps()
        {
            double frame = 1.0 / 60.0;
            var rig = new TestRig();
            ParryKit.PlayOnGrid(rig, frame, 2.0,
                (0.50, HapticEvent.ParryPerfect(1)),
                (0.56, HapticEvent.ParryPerfect(2)),
                (0.62, HapticEvent.ParryPerfect(3)),
                (0.68, HapticEvent.ParryPerfect(4)),
                (0.74, HapticEvent.ParryPerfect(5)));

            var bursts = rig.RumbleBursts();
            Assert.Equal(5, bursts.Count);
            for (int i = 0; i < 5; i++)
            {
                ParryKit.StartsRightAfter(0.5 + i * 0.06, bursts[i], frame);
                ParryKit.Lasts(0.045, bursts[i], frame);
            }
            ParryKit.SilentFrom(rig, bursts[4].End);
        }

        [Fact]
        public void ConsecutivePerfectParries_60msApart_DoNotDependOnWhereTheTicksFall()
        {
            // 60 fps, ticks at k/60 s. The first pulse ends (45 ms) at 0.5505, just after the tick at 0.5500;
            // the second parry arrives at 0.5655, just before the tick at 0.5667. Same spacing as in
            // ConsecutivePerfectParries_GiveOneDistinctPulseEach (60 ms), only the phase of the ticks differs.
            var rig = new TestRig();
            ParryKit.PlayOnGrid(rig, 1.0 / 60.0, 2.0,
                (0.5055, HapticEvent.ParryPerfect(1)),
                (0.5655, HapticEvent.ParryPerfect(2)));

            Assert.Equal(new[] { "ok", "ok" }, ParryKit.Statuses(rig, HapticEventKind.ParryPerfect));
            Assert.Equal(2, rig.RumbleBursts().Count);
        }

        [Fact]
        public void ConsecutiveImpreciseParries_150msApart_RestartAfterTheRetriggerGap()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryImprecise(1));
            ParryKit.SendAt(rig, 0.65, HapticEvent.ParryImprecise(2));
            ParryKit.SendAt(rig, 0.80, HapticEvent.ParryImprecise(3));
            rig.Run(1.5);

            double gap = rig.Settings.RetriggerGapMs / 1000.0;
            var bursts = rig.RumbleBursts();
            Assert.Equal(3, bursts.Count);

            // The first two are cut by the next parry, then comes the silence, then a whole new vibration.
            ParryKit.StartsRightAfter(0.50, bursts[0]);
            Assert.InRange(bursts[0].End, 0.65, 0.65 + Frame + Slack);
            ParryKit.About(gap, bursts[1].Start - bursts[0].End);
            ParryKit.StartsRightAfter(0.65 + gap, bursts[1]);
            Assert.InRange(bursts[1].End, 0.80, 0.80 + Frame + Slack);
            ParryKit.About(gap, bursts[2].Start - bursts[1].End);
            ParryKit.StartsRightAfter(0.80 + gap, bursts[2]);
            ParryKit.Lasts(0.230, bursts[2]);

            Assert.All(bursts, b => Assert.True(b.End - b.Start <= 0.230 + Frame + Slack, "a merged, longer vibration was produced"));
            // Each restart begins at the full level again.
            foreach (var b in bursts)
            {
                ParryKit.Level(0.60f, 0.20f, rig.Rumble.First(c => Math.Abs(c.Time - b.Start) < Slack));
            }
            Assert.Equal(
                new[] { "start", "replaced by ParryImprecise", "start", "replaced by ParryImprecise", "start", "end: finished" },
                ParryKit.Texts(rig, EffectKind.ParryImprecise));
            ParryKit.SilentFrom(rig, bursts[2].End);
        }

        [Fact]
        public void ConsecutiveImpreciseParries_400msApart_AreThreeWholeVibrations()
        {
            var rig = new TestRig();
            for (int i = 0; i < 3; i++)
            {
                ParryKit.SendAt(rig, 0.5 + i * 0.4, HapticEvent.ParryImprecise(10 + i));
            }
            rig.Run(1.5);

            var bursts = rig.RumbleBursts();
            Assert.Equal(3, bursts.Count);
            for (int i = 0; i < 3; i++)
            {
                ParryKit.StartsRightAfter(0.5 + i * 0.4, bursts[i]);
                ParryKit.Lasts(0.230, bursts[i]);
                if (i > 0) ParryKit.About(0.4 - 0.230, bursts[i].Start - bursts[i - 1].End);
            }
        }

        [Fact]
        public void ConsecutiveImpreciseParries_60msApart_CoalesceInsideTheWindow_AndNeverMerge()
        {
            var rig = new TestRig();
            for (int i = 0; i < 5; i++)
            {
                ParryKit.SendAt(rig, 0.5 + i * 0.06, HapticEvent.ParryImprecise(10 + i));
            }
            rig.Run(1.5);

            // The window (80 ms) counts from the vibration that is playing: 0 starts, 60 is absorbed,
            // 120 restarts, 180 is absorbed, 240 restarts.
            Assert.Equal(new[] { "ok", Coalesced, "ok", Coalesced, "ok" }, ParryKit.Statuses(rig, HapticEventKind.ParryImprecise));

            double gap = rig.Settings.RetriggerGapMs / 1000.0;
            var bursts = rig.RumbleBursts();
            Assert.Equal(3, bursts.Count);
            ParryKit.StartsRightAfter(0.50, bursts[0]);
            ParryKit.StartsRightAfter(0.62 + gap, bursts[1]);
            ParryKit.StartsRightAfter(0.74 + gap, bursts[2]);
            ParryKit.About(gap, bursts[1].Start - bursts[0].End);
            ParryKit.About(gap, bursts[2].Start - bursts[1].End);
            ParryKit.Lasts(0.230, bursts[2]);
            Assert.All(bursts, b => Assert.True(b.End - b.Start <= 0.230 + Frame + Slack, "a merged, longer vibration was produced"));
        }

        [Theory]
        [InlineData(25)]
        [InlineData(50)]
        [InlineData(100)]
        public void RetriggerGap_IsTheSilenceBetweenAnInterruptedParryAndTheNextOne(int gapMs)
        {
            var rig = new TestRig();
            rig.Settings.RetriggerGapMs = gapMs;
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryImprecise(1));
            ParryKit.SendAt(rig, 0.6, HapticEvent.ParryPerfect(2));
            rig.Run(1.5);

            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            Assert.InRange(bursts[0].End, 0.6, 0.6 + Frame + Slack);
            ParryKit.About(gapMs / 1000.0, bursts[1].Start - bursts[0].End);
            ParryKit.StartsRightAfter(0.6 + gapMs / 1000.0, bursts[1]);
            ParryKit.Lasts(0.045, bursts[1]);
        }

        [Fact]
        public void RetriggerGap_Zero_InsertsNoSilence()
        {
            var rig = new TestRig();
            rig.Settings.RetriggerGapMs = 0;
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryImprecise(1));
            ParryKit.SendAt(rig, 0.6, HapticEvent.ParryPerfect(2));
            rig.Run(1.5);

            // Documented meaning of 0: the new effect takes over at once.
            var burst = Assert.Single(rig.RumbleBursts());
            Assert.InRange(burst.End, 0.6 + 0.045 - Slack, 0.6 + 0.045 + Frame + Slack);
            ParryKit.Level(0.30f, 0.90f, ParryKit.On(rig, 0.6, 0.6 + Frame).Single());
        }

        [Theory]
        [InlineData(HapticEventKind.ParryPerfect, HapticEventKind.ParryPerfect, 45)]
        [InlineData(HapticEventKind.ParryImprecise, HapticEventKind.ParryImprecise, 230)]
        [InlineData(HapticEventKind.ParryPerfect, HapticEventKind.ParryImprecise, 45)]
        [InlineData(HapticEventKind.ParryImprecise, HapticEventKind.ParryPerfect, 230)]
        public void SameContactReportedTwice_InsideTheDuplicateWindow_IsOnePulse(HapticEventKind first, HapticEventKind second, int expectedMs)
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.50, new HapticEvent { Kind = first, ContactId = 7 });
            ParryKit.SendAt(rig, 0.52, new HapticEvent { Kind = second, ContactId = 7 });
            rig.Run(1.5);

            // Only the first report plays, with its own length: not restarted, not extended, not replaced.
            var burst = Assert.Single(rig.RumbleBursts());
            ParryKit.StartsRightAfter(0.50, burst);
            ParryKit.Lasts(expectedMs / 1000.0, burst);
            string[] statuses = rig.Log.Records
                .Where(r => r.Type == HapticLogRecord.TypeEvent && r.Contact == 7)
                .Select(r => r.Status ?? "").ToArray();
            Assert.Equal(new[] { "ok", "duplicate" }, statuses);
            Assert.Equal(1, ParryKit.Starts(rig, EffectKind.ParryPerfect) + ParryKit.Starts(rig, EffectKind.ParryImprecise));
        }

        [Theory]
        [InlineData(10, true)]
        [InlineData(25, true)]
        [InlineData(40, false)]
        [InlineData(60, false)]
        public void SameContactJudgedDifferently_IsADuplicateOnlyInsideTheDuplicateWindow(int delayMs, bool duplicate)
        {
            // Perfect, then the same contact as imprecise: only the duplicate window (30 ms) can make the second
            // report disappear, because parries of different kinds are never coalesced.
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryPerfect(7));
            ParryKit.SendAt(rig, 0.50 + delayMs / 1000.0, HapticEvent.ParryImprecise(7));
            rig.Run(1.5);

            Assert.Equal(new[] { duplicate ? "duplicate" : "ok" }, ParryKit.Statuses(rig, HapticEventKind.ParryImprecise));
            Assert.Equal(duplicate ? 0 : 1, ParryKit.Starts(rig, EffectKind.ParryImprecise));
            var bursts = rig.RumbleBursts();
            if (duplicate)
            {
                ParryKit.Lasts(0.045, Assert.Single(bursts));
            }
            else
            {
                Assert.Equal(2, bursts.Count);
                ParryKit.Lasts(0.230, bursts[1]);
            }
        }

        [Fact]
        public void TwoContactsEachReportedTwice_Interleaved_PlayOnceEach()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.500, HapticEvent.ParryPerfect(1));
            ParryKit.SendAt(rig, 0.510, HapticEvent.ParryImprecise(2));
            ParryKit.SendAt(rig, 0.515, HapticEvent.ParryPerfect(1));
            ParryKit.SendAt(rig, 0.520, HapticEvent.ParryImprecise(2));
            rig.Run(1.5);

            string[] statuses = rig.Log.Records
                .Where(r => r.Type == HapticLogRecord.TypeEvent && (r.Name == "ParryPerfect" || r.Name == "ParryImprecise"))
                .Select(r => r.Status ?? "").ToArray();
            Assert.Equal(new[] { "ok", "ok", "duplicate", "duplicate" }, statuses);
            Assert.Equal(1, ParryKit.Starts(rig, EffectKind.ParryPerfect));
            Assert.Equal(1, ParryKit.Starts(rig, EffectKind.ParryImprecise));

            // The perfect pulse cut by the imprecise parry, the silence, then one whole imprecise vibration.
            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            ParryKit.StartsRightAfter(0.500, bursts[0]);
            ParryKit.About(rig.Settings.RetriggerGapMs / 1000.0, bursts[1].Start - bursts[0].End);
            ParryKit.Lasts(0.230, bursts[1]);
            ParryKit.SilentFrom(rig, bursts[1].End);
        }

        [Fact]
        public void TwoContactsOfTheSameKind_EachReportedTwice_Interleaved_AreOnePulse()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.500, HapticEvent.ParryPerfect(1));
            ParryKit.SendAt(rig, 0.505, HapticEvent.ParryPerfect(2));
            ParryKit.SendAt(rig, 0.510, HapticEvent.ParryPerfect(1));
            ParryKit.SendAt(rig, 0.515, HapticEvent.ParryPerfect(2));
            rig.Run(1.5);

            // A starts the pulse, B joins it (same kind, inside the coalesce window), and neither repeat counts.
            Assert.Equal(new[] { "ok", Coalesced, "duplicate", "duplicate" }, ParryKit.Statuses(rig, HapticEventKind.ParryPerfect));
            Assert.Equal(1, ParryKit.Starts(rig, EffectKind.ParryPerfect));
            var burst = Assert.Single(rig.RumbleBursts());
            ParryKit.StartsRightAfter(0.500, burst);
            ParryKit.Lasts(0.045, burst);
            ParryKit.Level(0.30f, 0.90f, Assert.Single(ParryKit.On(rig)));
        }

        [Fact]
        public void EightContactsReportedTwice_PlayOnceEach()
        {
            // Eight hits in the same few milliseconds, perfect and imprecise in turn, and then every one of
            // them reported once more: the second round must not start anything.
            var rig = new TestRig();
            for (int round = 0; round < 2; round++)
            {
                for (int k = 0; k < 8; k++)
                {
                    HapticEventKind kind = k % 2 == 0 ? HapticEventKind.ParryPerfect : HapticEventKind.ParryImprecise;
                    ParryKit.SendAt(rig, 0.5 + (round * 8 + k) * 0.001, new HapticEvent { Kind = kind, ContactId = 10 + k });
                }
            }
            rig.Run(1.5);

            string[] statuses = rig.Log.Records
                .Where(r => r.Type == HapticLogRecord.TypeEvent && (r.Name == "ParryPerfect" || r.Name == "ParryImprecise"))
                .Select(r => r.Status ?? "").ToArray();
            Assert.Equal(16, statuses.Length);
            Assert.All(statuses.Take(8), s => Assert.Equal("ok", s));
            Assert.All(statuses.Skip(8), s => Assert.Equal("duplicate", s));
            Assert.Equal(4, ParryKit.Starts(rig, EffectKind.ParryPerfect));
            Assert.Equal(4, ParryKit.Starts(rig, EffectKind.ParryImprecise));

            // What is left to feel is the last one of the first round, whole: one imprecise vibration.
            var last = rig.RumbleBursts().Last();
            ParryKit.Lasts(0.230, last);
            Assert.True(last.End <= 0.507 + rig.Settings.RetriggerGapMs / 1000.0 + 0.230 + Frame + Slack, "restarted by a repeated report");
            ParryKit.SilentFrom(rig, last.End);
        }

        [Fact]
        public void SameContactReportedAgain_LongAfterTheDuplicateWindow_IsANewPulse()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryPerfect(7));
            ParryKit.SendAt(rig, 0.7, HapticEvent.ParryPerfect(7));
            rig.Run(1.5);

            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            ParryKit.Lasts(0.045, bursts[0]);
            ParryKit.Lasts(0.045, bursts[1]);
            ParryKit.StartsRightAfter(0.7, bursts[1]);
        }

        [Fact]
        public void UnknownContactReportedTwice_InsideTheDuplicateWindow_IsOnePulse()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryPerfect());
            ParryKit.SendAt(rig, 0.52, HapticEvent.ParryPerfect());
            rig.Run(1.5);

            ParryKit.Lasts(0.045, Assert.Single(rig.RumbleBursts()));
            Assert.Equal(new[] { "ok", "duplicate" }, ParryKit.Statuses(rig, HapticEventKind.ParryPerfect));
        }

        [Fact]
        public void DuplicateWindow_CanBeWidenedWhileRunning()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryPerfect(7));
            ParryKit.SendAt(rig, 0.7, HapticEvent.ParryPerfect(7));
            ParryKit.RunTo(rig, 1.5);
            Assert.Equal(2, rig.RumbleBursts().Count);

            rig.Settings.DuplicateWindowMs = 300;
            ParryKit.SendAt(rig, 2.0, HapticEvent.ParryPerfect(8));
            ParryKit.SendAt(rig, 2.2, HapticEvent.ParryPerfect(8));
            ParryKit.SendAt(rig, 2.25, HapticEvent.ParryPerfect(9));
            rig.Run(1.5);

            // Contact 8 twice inside 300 ms is one pulse; another contact is still a pulse of its own.
            var bursts = rig.RumbleBursts();
            Assert.Equal(4, bursts.Count);
            ParryKit.StartsRightAfter(2.0, bursts[2]);
            ParryKit.StartsRightAfter(2.25, bursts[3]);
            Assert.Equal(new[] { "ok", "ok", "ok", "duplicate", "ok" }, ParryKit.Statuses(rig, HapticEventKind.ParryPerfect));
        }

        [Theory]
        [InlineData(HapticEventKind.ParryPerfect, 25, 45)]
        [InlineData(HapticEventKind.ParryPerfect, 40, 45)]
        [InlineData(HapticEventKind.ParryImprecise, 40, 230)]
        [InlineData(HapticEventKind.ParryImprecise, 70, 230)]
        public void SameKindWithAnotherContact_InsideTheCoalesceWindow_DoesNotRestartThePulse(HapticEventKind kind, int delayMs, int expectedMs)
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, new HapticEvent { Kind = kind, ContactId = 1 });
            ParryKit.SendAt(rig, 0.5 + delayMs / 1000.0, new HapticEvent { Kind = kind, ContactId = 2 });
            rig.Run(1.5);

            Assert.Equal(new[] { "ok", Coalesced }, ParryKit.Statuses(rig, kind));
            var burst = Assert.Single(rig.RumbleBursts());
            ParryKit.StartsRightAfter(0.5, burst);
            // Its length is still counted from the first parry.
            ParryKit.Lasts(expectedMs / 1000.0, burst);
        }

        [Fact]
        public void CoalesceWindow_Zero_EverySameKindParryRestarts()
        {
            var rig = new TestRig();
            rig.Settings.CoalesceWindowMs = 0;
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryImprecise(1));
            ParryKit.SendAt(rig, 0.54, HapticEvent.ParryImprecise(2));
            rig.Run(1.5);

            Assert.Equal(new[] { "ok", "ok" }, ParryKit.Statuses(rig, HapticEventKind.ParryImprecise));
            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            ParryKit.About(rig.Settings.RetriggerGapMs / 1000.0, bursts[1].Start - bursts[0].End);
            ParryKit.Lasts(0.230, bursts[1]);
        }

        [Fact]
        public void CoalesceWindow_Widened_AbsorbsALaterSameKindParry()
        {
            var rig = new TestRig();
            rig.Settings.CoalesceWindowMs = 300;
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryImprecise(1));
            ParryKit.SendAt(rig, 0.65, HapticEvent.ParryImprecise(2));
            rig.Run(1.5);

            Assert.Equal(new[] { "ok", Coalesced }, ParryKit.Statuses(rig, HapticEventKind.ParryImprecise));
            var burst = Assert.Single(rig.RumbleBursts());
            ParryKit.StartsRightAfter(0.5, burst);
            ParryKit.Lasts(0.230, burst);
        }

        [Fact]
        public void PerfectThenImprecise_WhileThePulsePlays_AreTwoSeparateEffects_NeverSummed()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryPerfect(1));
            ParryKit.SendAt(rig, 0.52, HapticEvent.ParryImprecise(2));
            rig.Run(1.5);

            double gap = rig.Settings.RetriggerGapMs / 1000.0;
            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);

            // The dry pulse is cut short, never stretched.
            ParryKit.StartsRightAfter(0.50, bursts[0]);
            Assert.InRange(bursts[0].End, 0.52, 0.52 + Frame + Slack);
            Assert.All(ParryKit.On(rig, 0.0, bursts[0].End - 2 * Slack), c => ParryKit.Level(0.30f, 0.90f, c));

            // Silence, then the whole imprecise vibration with its own texture.
            ParryKit.About(gap, bursts[1].Start - bursts[0].End);
            ParryKit.StartsRightAfter(0.52 + gap, bursts[1]);
            ParryKit.Lasts(0.230, bursts[1]);
            List<OutputCall> second = ParryKit.On(rig, bursts[1].Start - 2 * Slack, 10.0);
            ParryKit.Level(0.60f, 0.20f, second[0]);
            ParryKit.Level(0.18f, 0.06f, second[1]);
            Assert.All(second, c =>
            {
                Assert.True(c.A <= 0.60f + ParryKit.LevelTolerance);
                Assert.True(c.B <= 0.20f + ParryKit.LevelTolerance, "the perfect pulse leaked into the imprecise vibration: " + c);
            });

            Assert.Equal(new[] { "start", "replaced by ParryImprecise" }, ParryKit.Texts(rig, EffectKind.ParryPerfect));
            Assert.Equal(new[] { "start", "end: finished" }, ParryKit.Texts(rig, EffectKind.ParryImprecise));
            ParryKit.SilentFrom(rig, bursts[1].End);
        }

        [Fact]
        public void PerfectThenImprecise_AfterThePulseEnded_AreTwoWholeEffects()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryPerfect(1));
            ParryKit.SendAt(rig, 0.6, HapticEvent.ParryImprecise(2));
            rig.Run(1.5);

            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            ParryKit.Lasts(0.045, bursts[0]);
            ParryKit.StartsRightAfter(0.6, bursts[1]);
            ParryKit.Lasts(0.230, bursts[1]);
            ParryKit.About(0.1 - 0.045, bursts[1].Start - bursts[0].End);
        }

        [Fact]
        public void ImpreciseThenPerfect_CutsTheVibration_PlaysOneDryPulse_AndTheTailDoesNotComeBack()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryImprecise(1));
            ParryKit.SendAt(rig, 0.6, HapticEvent.ParryPerfect(2));
            rig.Run(1.5);

            double gap = rig.Settings.RetriggerGapMs / 1000.0;
            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            ParryKit.StartsRightAfter(0.5, bursts[0]);
            Assert.InRange(bursts[0].End, 0.6, 0.6 + Frame + Slack);
            ParryKit.About(gap, bursts[1].Start - bursts[0].End);
            ParryKit.StartsRightAfter(0.6 + gap, bursts[1]);
            ParryKit.Lasts(0.045, bursts[1]);

            // One flat level for the pulse, and the interrupted vibration (it would have lasted until 0.73) stays off.
            ParryKit.Level(0.30f, 0.90f, ParryKit.On(rig, bursts[1].Start - 2 * Slack, 10.0).Single());
            ParryKit.SilentFrom(rig, bursts[1].End);
            Assert.Equal(new[] { "start", "replaced by ParryPerfect" }, ParryKit.Texts(rig, EffectKind.ParryImprecise));
        }

        [Fact]
        public void ImpreciseRightAfterThePerfectPulseEnds_ButBeforeTheNextTick_IsStillASeparateEffect()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryPerfect(1));
            ParryKit.RunTo(rig, 0.5 + 5 * Frame);
            Assert.True(rig.Output.IsRumbling, "the pulse is still on the motors at the last tick (41.7 ms)");

            // 47 ms: the 45 ms pulse is over by the engine's clock, but no Tick has switched the motors off yet.
            rig.Clock.Set(0.547);
            rig.Send(HapticEvent.ParryImprecise(2));
            rig.Run(1.5);

            Assert.Equal(2, rig.RumbleBursts().Count);
        }
    }

    // ====================================================================== state and settings

    public class ParryStateTests
    {
        private const double Frame = ParryKit.Frame;
        private const double Slack = ParryKit.Slack;

        private static HapticEvent Parry(HapticEventKind kind, long contact)
        {
            return new HapticEvent { Kind = kind, ContactId = contact };
        }

        [Theory]
        [InlineData(HapticEventKind.ParryPerfect)]
        [InlineData(HapticEventKind.ParryImprecise)]
        public void Parry_WhileDead_IsIgnored(HapticEventKind kind)
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, HapticEvent.Death());
            ParryKit.RunTo(rig, 2.0);
            Assert.False(rig.Output.IsRumbling);

            rig.Send(Parry(kind, 1));
            rig.Run(1.0);

            Assert.Equal(new[] { "dead" }, ParryKit.Statuses(rig, kind));
            ParryKit.SilentFrom(rig, 2.0);
            Assert.Empty(rig.Effects(kind.ToString()));
        }

        [Theory]
        [InlineData(HapticEventKind.ParryPerfect)]
        [InlineData(HapticEventKind.ParryImprecise)]
        public void Parry_DuringTheDeathVibration_DoesNotChangeIt(HapticEventKind kind)
        {
            var control = new TestRig();
            ParryKit.SendAt(control, 0.5, HapticEvent.Death());
            ParryKit.RunTo(control, 0.6);
            control.Run(2.0);

            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, HapticEvent.Death());
            ParryKit.SendAt(rig, 0.6, Parry(kind, 1));
            rig.Run(2.0);

            ParryKit.SameRumble(control, rig);
            Assert.Equal(new[] { "dead" }, ParryKit.Statuses(rig, kind));
            // The death vibration only ever goes down.
            List<OutputCall> on = ParryKit.On(rig);
            for (int i = 1; i < on.Count; i++) Assert.True(on[i].A <= on[i - 1].A);
        }

        [Fact]
        public void Parry_AfterRevive_WorksAgain()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, HapticEvent.Death());
            ParryKit.SendAt(rig, 1.0, HapticEvent.ParryPerfect(1));
            ParryKit.SendAt(rig, 2.0, HapticEvent.Revive(100f, 100f));
            ParryKit.SendAt(rig, 2.5, HapticEvent.ParryPerfect(2));
            rig.Run(1.0);

            Assert.Equal(new[] { "dead", "ok" }, ParryKit.Statuses(rig, HapticEventKind.ParryPerfect));
            var after = rig.RumbleBursts().Where(b => b.Start > 2.0).ToList();
            var burst = Assert.Single(after);
            ParryKit.StartsRightAfter(2.5, burst);
            ParryKit.Lasts(0.045, burst);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Perfect_OverlappingADamageImpact_HasTheMotorsToItself_NeverSummed(bool damageFirst)
        {
            // 10% of the health: 0.50 / 0.275 for 180 ms. Perfect parry: 0.30 / 0.90 for 45 ms.
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100f, 100f));
            HapticEvent damage = HapticEvent.Damage(10f, 90f, 100f, 9);
            HapticEvent parry = HapticEvent.ParryPerfect(3);
            double parryAt = damageFirst ? 0.56 : 0.50;
            ParryKit.SendAt(rig, 0.50, damageFirst ? damage : parry);
            ParryKit.SendAt(rig, damageFirst ? 0.56 : 0.51, damageFirst ? parry : damage);
            rig.Run(1.5);

            // While the pulse lasts the controller gets its level and nothing else.
            List<OutputCall> during = rig.Rumble.Where(c => c.Time > parryAt + Slack && c.Time < parryAt + 0.045 - Slack).ToList();
            ParryKit.Level(0.30f, 0.90f, Assert.Single(during));
            Assert.InRange(during[0].Time, parryAt, parryAt + Frame + Slack);
            OutputCall next = rig.Rumble.First(c => c.Time > during[0].Time + Slack);
            ParryKit.About(0.045, next.Time - during[0].Time);
            Assert.True(next.B < 0.5f, "after the pulse the light motor must drop: " + next);

            // One emitter, the stronger effect wins: no command is the sum of both.
            Assert.All(rig.Rumble, c =>
            {
                Assert.True(c.A <= 0.50f + ParryKit.LevelTolerance, "low motor above any single effect: " + c);
                Assert.True(c.B <= 0.90f + ParryKit.LevelTolerance, "high motor above any single effect: " + c);
                // The heavy motor of the damage together with the light motor of the parry would be a sum.
                Assert.False(c.A > 0.40f && c.B > 0.50f, "summed: " + c);
            });
            Assert.False(rig.Output.IsRumbling);
            // Everything ends when the longer effect (the damage, 180 ms) ends.
            double damageAt = damageFirst ? 0.50 : 0.51;
            ParryKit.SilentFrom(rig, damageAt + 0.180 + Frame);
        }

        [Fact]
        public void Perfect_Disabled_IsSilent_WhileImpreciseStillPlays()
        {
            var rig = new TestRig();
            rig.Settings.ParryPerfect.Enabled = false;
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryPerfect(1));
            ParryKit.RunTo(rig, 1.0);
            Assert.Empty(rig.RumbleBursts());
            Assert.Equal(new[] { "disabled" }, ParryKit.Statuses(rig, HapticEventKind.ParryPerfect));
            Assert.Empty(rig.Effects("ParryPerfect"));

            rig.Send(HapticEvent.ParryImprecise(2));
            rig.Run(1.0);
            ParryKit.Lasts(0.230, Assert.Single(rig.RumbleBursts()));
        }

        [Fact]
        public void Imprecise_Disabled_IsSilent_WhilePerfectStillPlays()
        {
            var rig = new TestRig();
            rig.Settings.ParryImprecise.Enabled = false;
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryImprecise(1));
            ParryKit.RunTo(rig, 1.0);
            Assert.Empty(rig.RumbleBursts());
            Assert.Equal(new[] { "disabled" }, ParryKit.Statuses(rig, HapticEventKind.ParryImprecise));

            rig.Send(HapticEvent.ParryPerfect(2));
            rig.Run(1.0);
            ParryKit.Lasts(0.045, Assert.Single(rig.RumbleBursts()));
        }

        [Fact]
        public void Parry_CanBeDisabledAndEnabledAgainWhileRunning()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryPerfect(1));
            ParryKit.RunTo(rig, 1.0);
            rig.Settings.ParryPerfect.Enabled = false;
            rig.Send(HapticEvent.ParryPerfect(2));
            ParryKit.RunTo(rig, 1.5);
            rig.Settings.ParryPerfect.Enabled = true;
            rig.Send(HapticEvent.ParryPerfect(3));
            rig.Run(1.0);

            Assert.Equal(new[] { "ok", "disabled", "ok" }, ParryKit.Statuses(rig, HapticEventKind.ParryPerfect));
            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            ParryKit.StartsRightAfter(0.5, bursts[0]);
            ParryKit.StartsRightAfter(1.5, bursts[1]);
        }

        [Fact]
        public void IntensityAndDuration_CanBeTunedBetweenTwoParries_WithoutANewEngine()
        {
            var rig = new TestRig();
            HapticEngine engine = rig.Engine;
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryPerfect(1));
            ParryKit.RunTo(rig, 1.0);

            rig.Settings.ParryPerfect.Low = 0.10f;
            rig.Settings.ParryPerfect.High = 0.50f;
            rig.Settings.ParryPerfect.DurationMs = 120;
            rig.Settings.Sanitize();
            rig.Send(HapticEvent.ParryPerfect(2));
            rig.Run(1.0);

            Assert.Same(engine, rig.Engine);
            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            ParryKit.Lasts(0.045, bursts[0]);
            ParryKit.Lasts(0.120, bursts[1]);
            List<OutputCall> on = ParryKit.On(rig);
            Assert.Equal(2, on.Count);
            ParryKit.Level(0.30f, 0.90f, on[0]);
            ParryKit.Level(0.10f, 0.50f, on[1]);
        }

        [Fact]
        public void MasterIntensity_ChangedWhileAParryPlays_AppliesFromTheNextFrame()
        {
            var rig = new TestRig();
            rig.Settings.ParryImprecise.TextureHz = 0f;
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryImprecise(1));
            ParryKit.RunTo(rig, 0.55);
            ParryKit.Near(0.60f, rig.Output.Low);
            ParryKit.Near(0.20f, rig.Output.High);

            rig.Settings.MasterIntensity = 0.5f;
            rig.Run(Frame);
            ParryKit.Near(0.30f, rig.Output.Low);
            ParryKit.Near(0.10f, rig.Output.High);

            rig.Run(1.0);
            // Its length does not change: still one vibration of the configured duration.
            var burst = Assert.Single(rig.RumbleBursts());
            Assert.InRange(burst.End - burst.Start, 0.230 - 2 * Frame - Slack, 0.230 + Frame + Slack);
        }

        [Fact]
        public void AssigningNewSettings_TakesEffectOnTheNextParry()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryPerfect(1));
            ParryKit.RunTo(rig, 1.0);

            var tuned = new HapticSettings { MasterIntensity = 0.5f };
            tuned.ParryPerfect.DurationMs = 90;
            rig.Engine.Settings = tuned;
            Assert.Same(tuned, rig.Engine.Settings);
            rig.Send(HapticEvent.ParryPerfect(2));
            rig.Run(1.0);

            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            ParryKit.Lasts(0.090, bursts[1]);
            List<OutputCall> on = ParryKit.On(rig);
            ParryKit.Level(0.30f, 0.90f, on[0]);
            ParryKit.Level(0.15f, 0.50f, on[1]);
        }

        [Theory]
        [InlineData(HapticEventKind.ParryPerfect)]
        [InlineData(HapticEventKind.ParryImprecise)]
        public void Parry_EditedOutOfRangeWithoutSanitize_IsStillLimitedInLevelAndLength(HapticEventKind kind)
        {
            var rig = new TestRig();
            foreach (ParrySettings p in new[] { rig.Settings.ParryPerfect, rig.Settings.ParryImprecise })
            {
                p.Low = 5f;
                p.High = 5f;
                p.DurationMs = 60000;
                p.TextureHz = 0f;
            }
            ParryKit.SendAt(rig, 0.5, Parry(kind, 1));
            rig.Run(4.0);

            var burst = Assert.Single(rig.RumbleBursts());
            Assert.True(burst.End - burst.Start <= rig.Settings.MaxEffectMs / 1000.0 + Frame + Slack, "longer than MaxEffectMs");
            Assert.True(burst.End - burst.Start >= rig.Settings.MaxEffectMs / 1000.0 - 2 * Frame - Slack);
            Assert.All(rig.Rumble, c =>
            {
                Assert.True(c.A <= rig.Settings.MaxRumble + ParryKit.LevelTolerance);
                Assert.True(c.B <= rig.Settings.MaxRumble + ParryKit.LevelTolerance);
            });
            ParryKit.SilentFrom(rig, burst.End);
        }

        [Fact]
        public void Parry_WhileSuspended_IsIgnored_AndNotPlayedOnResume()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, HapticEvent.Suspend(SuspendReason.Paused));
            ParryKit.SendAt(rig, 0.6, HapticEvent.ParryPerfect(1));
            ParryKit.SendAt(rig, 0.62, HapticEvent.ParryImprecise(2));
            ParryKit.SendAt(rig, 0.7, HapticEvent.Resume());
            rig.Run(1.0);

            Assert.Empty(ParryKit.On(rig));
            Assert.Equal(new[] { "suspended" }, ParryKit.Statuses(rig, HapticEventKind.ParryPerfect));
            Assert.Equal(new[] { "suspended" }, ParryKit.Statuses(rig, HapticEventKind.ParryImprecise));

            // And the engine is alive again after the resume.
            rig.Send(HapticEvent.ParryPerfect(3));
            rig.Run(1.0);
            ParryKit.Lasts(0.045, Assert.Single(rig.RumbleBursts()));
        }

        [Fact]
        public void Death_CutsAPlayingParry_AndOnlyTheDeathVibrationFollows()
        {
            var control = new TestRig();
            ParryKit.RunTo(control, 0.50);
            ParryKit.SendAt(control, 0.55, HapticEvent.Death());
            control.Run(2.0);

            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryImprecise(1));
            ParryKit.SendAt(rig, 0.55, HapticEvent.Death());
            rig.Run(2.0);

            // From the death on, the controller gets exactly the death vibration: nothing of the parry is mixed in.
            ParryKit.SameRumbleAfter(control, rig, 0.55);
            Assert.Equal(new[] { "start", "end: death" }, ParryKit.Texts(rig, EffectKind.ParryImprecise));
            Assert.False(rig.Output.IsRumbling);
        }

        [Theory]
        [InlineData(EffectKind.ParryPerfect, 0.02)]
        [InlineData(EffectKind.ParryImprecise, 0.05)]
        [InlineData(EffectKind.ParryLate, 0.02)]   // inside the first pulse
        [InlineData(EffectKind.ParryLate, 0.07)]   // inside the silence: the second pulse is still to come
        public void Revive_EndsAPlayingParryEffectAtOnce(EffectKind kind, double after)
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, ParryKit.EventFor(kind, 1));
            ParryKit.RunTo(rig, 0.5 + after);

            rig.Send(HapticEvent.Revive(100f, 100f));
            Assert.False(rig.Output.IsRumbling);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            rig.Run(2.0);

            ParryKit.SilentFrom(rig, 0.5 + after + Slack);
            var burst = Assert.Single(rig.RumbleBursts());
            Assert.True(burst.End <= 0.5 + after + Slack, "the effect went on after the revive");
            Assert.Equal(new[] { "start", "end: revive" }, ParryKit.Texts(rig, kind));
        }

        [Fact]
        public void Shutdown_CutsAParryEffect_AndLaterParriesAreIgnored()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryLate(1));
            // 0.57: inside the silence, the second pulse is still to come.
            ParryKit.RunTo(rig, 0.57);
            rig.Engine.Shutdown(SuspendReason.Quit);
            Assert.True(rig.Engine.IsDisposed);
            Assert.False(rig.Output.IsRumbling);

            rig.Send(HapticEvent.ParryPerfect(2));
            rig.Send(HapticEvent.ParryImprecise(3));
            rig.Send(HapticEvent.ParryLate(4));
            rig.Run(2.0);

            var burst = Assert.Single(rig.RumbleBursts());
            ParryKit.Lasts(0.040, burst);
            ParryKit.SilentFrom(rig, burst.End);
            Assert.Empty(rig.Events("ParryPerfect"));
            Assert.Empty(rig.Events("ParryImprecise"));
            Assert.Single(rig.Events("ParryLate"));
        }

        [Theory]
        [InlineData(SuspendReason.Paused)]
        [InlineData(SuspendReason.FocusLost)]
        [InlineData(SuspendReason.SceneChange)]
        [InlineData(SuspendReason.Disconnected)]
        public void Parry_CutBySuspend_StopsAtOnce_AndIsNotReplayedOnResume(SuspendReason reason)
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryImprecise(1));
            ParryKit.RunTo(rig, 0.55);
            Assert.True(rig.Output.IsRumbling);

            rig.Send(HapticEvent.Suspend(reason));
            Assert.False(rig.Output.IsRumbling);
            ParryKit.SendAt(rig, 0.60, HapticEvent.Resume());
            rig.Run(1.0);

            // The vibration would have lasted until 0.73: nothing of it comes back.
            var burst = Assert.Single(rig.RumbleBursts());
            Assert.Equal(0.55, burst.End, 6);
            ParryKit.SilentFrom(rig, 0.55);
        }
    }

    // ====================================================================== late parry: the heuristic

    public class ParryLateHeuristicTests
    {
        private const double Frame = ParryKit.Frame;
        private const double Slack = ParryKit.Slack;
        private const ImpactFlags Clean = ParryKit.Clean;
        private const string NoCandidate = "no candidate";
        private const string HeuristicOff = "late heuristic disabled";

        private static (double T, HapticEvent E) At(double t, HapticEvent e)
        {
            return (t, e);
        }

        private static HapticEvent Impact(long contact, ImpactFlags flags = Clean)
        {
            return HapticEvent.ParryableImpact(contact, flags);
        }

        private static HapticEvent Press()
        {
            return HapticEvent.ParryPressed();
        }

        /// <summary>
        /// Plays a script at 120 fps. With <paramref name="heuristicInputs"/> false the same game is played
        /// without the two inputs of the heuristic (impact and press): the control run.
        /// With <paramref name="hitsDealDamage"/> every impact also takes 10% of the health, as a real hit does.
        /// </summary>
        private static TestRig Play(Action<HapticSettings>? tune, bool heuristicInputs, bool hitsDealDamage, params (double T, HapticEvent E)[] script)
        {
            var rig = new TestRig();
            if (tune != null)
            {
                tune(rig.Settings);
                rig.Settings.Sanitize();
            }
            float health = 1000f;
            rig.Send(HapticEvent.Health(health, 1000f));
            foreach ((double T, HapticEvent E) step in script)
            {
                ParryKit.RunTo(rig, step.T);
                bool input = step.E.Kind == HapticEventKind.ParryableImpact || step.E.Kind == HapticEventKind.ParryPressed;
                if (heuristicInputs || !input) rig.Send(step.E);
                if (hitsDealDamage && step.E.Kind == HapticEventKind.ParryableImpact)
                {
                    health -= 100f;
                    rig.Send(HapticEvent.Damage(100f, health, 1000f, step.E.ContactId));
                }
            }
            rig.Run(2.5);
            return rig;
        }

        /// <summary>
        /// The script must not produce the double pulse, neither on its own nor when every impact also deals
        /// damage: no ParryLate effect is chosen and the rumble sent is exactly that of the control run.
        /// Returns the run without damage, for assertions on the logged decisions.
        /// </summary>
        private static TestRig AssertNeverLate(Action<HapticSettings>? tune, params (double T, HapticEvent E)[] script)
        {
            TestRig? plain = null;
            foreach (bool damage in new[] { false, true })
            {
                TestRig rig = Play(tune, true, damage, script);
                TestRig control = Play(tune, false, damage, script);
                Assert.Empty(rig.Effects(EffectKind.ParryLate.ToString()));
                ParryKit.SameRumble(control, rig);
                ParryKit.NoErrors(rig);
                if (damage)
                {
                    // The ordinary impact was neither cut nor replaced by anything.
                    Assert.DoesNotContain(rig.Effects(EffectKind.Damage.ToString()), r => (r.Text ?? "").Contains("ParryLate"));
                }
                else
                {
                    plain = rig;
                }
            }
            return plain!;
        }

        private static void AssertDoublePulse(TestRig rig, double startedBy, int pulseMs = 40, int gapMs = 80)
        {
            var bursts = rig.RumbleBursts().Where(b => b.Start >= startedBy - Slack).ToList();
            Assert.True(bursts.Count >= 2, "expected two pulses after " + startedBy + ":\n" + ParryKit.Dump(rig));
            ParryKit.StartsRightAfter(startedBy, bursts[0]);
            ParryKit.Lasts(pulseMs / 1000.0, bursts[0]);
            ParryKit.About(gapMs / 1000.0, bursts[1].Start - bursts[0].End);
            ParryKit.Lasts(pulseMs / 1000.0, bursts[1]);
        }

        // ------------------------------------------------------------ positive cases

        [Fact]
        public void ImpactThenPress_InsideTheWindow_GivesExactlyTwoShortPulsesSeparatedBySilence()
        {
            TestRig rig = Play(null, true, false, At(0.50, Impact(9)), At(0.58, Press()));

            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            AssertDoublePulse(rig, 0.58);

            LateParrySettings late = rig.Settings.ParryLate;
            List<OutputCall> on = ParryKit.On(rig);
            Assert.Equal(2, on.Count);
            Assert.All(on, c => ParryKit.Level(late.Low, late.High, c));
            // Nothing is felt between the impact and the press: the engine cannot know yet.
            Assert.Empty(ParryKit.On(rig, 0.0, 0.58));
            ParryKit.SilentFrom(rig, bursts[1].End);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            ParryKit.NoErrors(rig);
        }

        [Theory]
        [InlineData(10)]
        [InlineData(50)]
        [InlineData(120)]
        [InlineData(170)]
        public void PressAnywhereInsideTheWindow_IsLate(int delayMs)
        {
            double press = 0.5 + delayMs / 1000.0;
            TestRig rig = Play(null, true, false, At(0.50, Impact(9)), At(press, Press()));

            Assert.Equal(2, rig.RumbleBursts().Count);
            AssertDoublePulse(rig, press);
            Assert.Equal(new[] { "ok" }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Late_ReplacesTheDamageImpactOfTheSameHit_NeverSummed_NoTail(bool damageReportedFirst)
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100f, 100f));
            ParryKit.RunTo(rig, 0.5);
            HapticEvent impact = Impact(9);
            HapticEvent damage = HapticEvent.Damage(10f, 90f, 100f, 9);
            if (damageReportedFirst)
            {
                rig.Send(damage);
                rig.Send(impact);
            }
            else
            {
                rig.Send(impact);
                rig.Send(damage);
            }
            ParryKit.SendAt(rig, 0.58, Press());
            rig.Run(2.5);

            LateParrySettings late = rig.Settings.ParryLate;
            // 10% of the health: intensity 0.5 for 180 ms when left alone.
            const float damageLow = 0.5f;
            const float damageHigh = 0.275f;

            // Until the press only the ordinary impact is felt.
            List<OutputCall> before = ParryKit.On(rig, 0.5, 0.58);
            Assert.NotEmpty(before);
            ParryKit.Level(damageLow, damageHigh, before[0]);
            Assert.All(before, c => Assert.InRange(c.A, 0.3f, damageLow + ParryKit.LevelTolerance));

            // From the press on the motors belong to the double pulse alone: on, off, on, off.
            List<OutputCall> after = rig.Rumble.Where(c => c.Time > 0.58 + Slack).ToList();
            Assert.True(after.Count >= 4, ParryKit.Dump(rig));
            ParryKit.Level(late.Low, late.High, after[0]);
            ParryKit.Off(after[1]);
            ParryKit.Level(late.Low, late.High, after[2]);
            ParryKit.Off(after[3]);
            Assert.All(after.Skip(4), ParryKit.Off);
            Assert.InRange(after[0].Time, 0.58, 0.58 + Frame + Slack);
            ParryKit.About(0.040, after[1].Time - after[0].Time);
            ParryKit.About(0.080, after[2].Time - after[1].Time);
            ParryKit.About(0.040, after[3].Time - after[2].Time);

            // Never the sum of both, never more than one effect alone would give.
            Assert.All(rig.Rumble, c =>
            {
                // The heavy motor of the damage together with the light motor of the double pulse would be a sum.
                Assert.False(c.A > 0.30f && c.B > 0.50f, "summed: " + c);
                Assert.True(c.A <= damageLow + ParryKit.LevelTolerance, "low motor above any single effect: " + c);
                Assert.True(c.B <= late.High + ParryKit.LevelTolerance, "high motor above any single effect: " + c);
            });

            // The damage impact was ended for good: its tail (it had 100 ms left) does not come back.
            Assert.Equal(new[] { "start", "end: replaced by ParryLate" }, ParryKit.Texts(rig, EffectKind.Damage));
            Assert.Equal(2, rig.RumbleBursts().Count);
            ParryKit.SilentFrom(rig, after[3].Time);
            ParryKit.NoErrors(rig);
        }

        [Fact]
        public void Late_IsWrittenToTheLog_WithTheDecisionAndTheEffect()
        {
            TestRig rig = Play(null, true, true, At(0.50, Impact(9)), At(0.58, Press()));

            HapticLogRecord impact = Assert.Single(rig.Events("ParryableImpact"));
            Assert.Equal("ok", impact.Status);
            Assert.Equal(9L, impact.Contact);
            Assert.Equal((int)Clean, impact.Arg);
            Assert.Equal(0.50, impact.T, 6);

            HapticLogRecord press = Assert.Single(rig.Events("ParryPressed"));
            Assert.Equal("ok", press.Status);
            Assert.Equal(0.58, press.T, 6);

            List<HapticLogRecord> fx = rig.Effects("ParryLate").ToList();
            Assert.Equal(new[] { "start", "end: finished" }, fx.Select(r => r.Text ?? "").ToArray());
            Assert.Equal(0.58, fx[0].T, 6);
            Assert.Equal(0.160f, fx[0].A, 4);
            Assert.InRange(fx[1].T, 0.58 + 0.160 - Slack, 0.58 + 0.160 + Frame + Slack);

            HapticLogRecord replaced = Assert.Single(rig.Effects("Damage"), r => r.Text == "end: replaced by ParryLate");
            Assert.Equal(0.58, replaced.T, 6);
        }

        [Fact]
        public void TwoLateAttempts_FarApart_EachGetTheirOwnDoublePulse()
        {
            TestRig rig = Play(null, true, false,
                At(0.50, Impact(1)), At(0.58, Press()),
                At(1.50, Impact(2)), At(1.58, Press()));

            Assert.Equal(new[] { "ok", "ok" }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
            Assert.Equal(4, rig.RumbleBursts().Count);
            AssertDoublePulse(rig, 0.58);
            AssertDoublePulse(rig, 1.58);
        }

        [Fact]
        public void AfterAnAmbiguousPair_ALaterCleanImpactStillWorks()
        {
            TestRig rig = Play(null, true, false,
                At(0.50, Impact(1)), At(0.60, Impact(2)), At(0.65, Press()),
                At(1.50, Impact(3)), At(1.58, Press()));

            Assert.Equal(new[] { NoCandidate, "ok" }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
            Assert.Equal(2, rig.RumbleBursts().Count);
            AssertDoublePulse(rig, 1.58);
            Assert.Empty(ParryKit.On(rig, 0.0, 1.58));
        }

        [Fact]
        public void PressLongBeforeTheImpact_DoesNotBlockTheSignal()
        {
            // 460 ms before the impact: outside PrePressGuardMs (450).
            TestRig rig = Play(null, true, false, At(0.04, Press()), At(0.50, Impact(9)), At(0.58, Press()));

            Assert.Equal(new[] { NoCandidate, "ok" }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
            Assert.Equal(2, rig.RumbleBursts().Count);
            AssertDoublePulse(rig, 0.58);
        }

        [Theory]
        [InlineData(400, 300, true)]
        [InlineData(400, 450, false)]
        [InlineData(60, 40, true)]
        [InlineData(60, 80, false)]
        public void Window_FollowsTheSettings(int windowMs, int delayMs, bool expectLate)
        {
            Action<HapticSettings> tune = s => s.ParryLate.WindowMs = windowMs;
            (double T, HapticEvent E)[] script = { At(0.50, Impact(9)), At(0.5 + delayMs / 1000.0, Press()) };

            if (expectLate)
            {
                TestRig rig = Play(tune, true, false, script);
                Assert.Equal(2, rig.RumbleBursts().Count);
                AssertDoublePulse(rig, 0.5 + delayMs / 1000.0);
            }
            else
            {
                AssertNeverLate(tune, script);
            }
        }

        // ------------------------------------------------------------ negative cases

        [Fact]
        public void PressBeforeTheImpact_IsNotLate()
        {
            TestRig rig = AssertNeverLate(null, At(0.40, Press()), At(0.50, Impact(9)));

            Assert.Equal(new[] { NoCandidate }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
            Assert.Equal(new[] { "discarded: parry was pressed before the impact" }, ParryKit.Statuses(rig, HapticEventKind.ParryableImpact));
        }

        [Fact]
        public void ImpactWithoutAnyPress_IsNotLate()
        {
            TestRig rig = AssertNeverLate(null, At(0.50, Impact(9)));

            Assert.Equal(new[] { "ok" }, ParryKit.Statuses(rig, HapticEventKind.ParryableImpact));
        }

        [Theory]
        [InlineData(190)]
        [InlineData(250)]
        [InlineData(600)]
        [InlineData(1500)]
        public void PressAfterTheWindow_IsNotLate(int delayMs)
        {
            TestRig rig = AssertNeverLate(null, At(0.50, Impact(9)), At(0.5 + delayMs / 1000.0, Press()));

            Assert.Equal(new[] { NoCandidate }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
        }

        [Fact]
        public void PressAfterTheWindow_WithNoFrameInBetween_IsNotLate()
        {
            // One long frame: the candidate cannot have been expired by a Tick, the press itself must reject it.
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, Impact(9));
            rig.Clock.Set(0.75);
            rig.Send(Press());
            rig.Run(2.0);

            Assert.Equal(new[] { "discarded: press too long after the impact" }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
            Assert.Empty(ParryKit.On(rig));
            Assert.Empty(rig.Effects("ParryLate"));
        }

        [Fact]
        public void PressAtTheSameInstantAsTheImpact_IsNotLate()
        {
            TestRig rig = AssertNeverLate(null, At(0.50, Impact(9)), At(0.50, Press()), At(0.56, Press()));

            // The first press uses the candidate up; a second press cannot turn it into a late signal.
            Assert.Equal(
                new[] { "discarded: press and impact at the same instant", NoCandidate },
                ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
        }

        [Fact]
        public void PressEarlierThanMinDelay_IsNotLate()
        {
            TestRig rig = AssertNeverLate(s => s.ParryLate.MinDelayMs = 50, At(0.50, Impact(9)), At(0.53, Press()), At(0.60, Press()));

            Assert.Equal(
                new[] { "discarded: press and impact at the same instant", NoCandidate },
                ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
        }

        [Fact]
        public void PressRightAfterMinDelay_IsLate()
        {
            TestRig rig = Play(s => s.ParryLate.MinDelayMs = 50, true, false, At(0.50, Impact(9)), At(0.56, Press()));

            Assert.Equal(2, rig.RumbleBursts().Count);
            AssertDoublePulse(rig, 0.56);
        }

        [Theory]
        [InlineData(ImpactFlags.None, "discarded: attack not parryable")]
        [InlineData(ImpactFlags.FacingOk, "discarded: attack not parryable")]
        [InlineData(ImpactFlags.Chained, "discarded: attack not parryable")]
        [InlineData(ImpactFlags.FacingOk | ImpactFlags.Chained, "discarded: attack not parryable")]
        [InlineData(ImpactFlags.Parryable, "discarded: wrong facing")]
        [InlineData(ImpactFlags.Parryable | ImpactFlags.Chained, "discarded: wrong facing")]
        [InlineData(ImpactFlags.Parryable | ImpactFlags.FacingOk | ImpactFlags.Chained, "discarded: chained hit without reliable identity")]
        public void ImpactWithoutEnoughEvidence_IsNotLate(ImpactFlags flags, string expectedDecision)
        {
            TestRig rig = AssertNeverLate(null, At(0.50, Impact(9, flags)), At(0.58, Press()));

            Assert.Equal(new[] { expectedDecision }, ParryKit.Statuses(rig, HapticEventKind.ParryableImpact));
            Assert.Equal(new[] { NoCandidate }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
        }

        [Theory]
        [InlineData(20)]
        [InlineData(100)]
        [InlineData(240)]
        public void TwoImpactsInsideTheAmbiguityWindow_AreNotLate(int secondAfterMs)
        {
            double second = 0.5 + secondAfterMs / 1000.0;
            TestRig rig = AssertNeverLate(null, At(0.50, Impact(1)), At(second, Impact(2)), At(second + 0.05, Press()));

            Assert.Equal(
                new[] { "ok", "discarded: impacts too close together" },
                ParryKit.Statuses(rig, HapticEventKind.ParryableImpact));
            Assert.Equal(new[] { NoCandidate }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
        }

        [Fact]
        public void AnUnparryableHitRightBeforeACleanOne_MakesItAmbiguous()
        {
            TestRig rig = AssertNeverLate(null, At(0.40, Impact(1, ImpactFlags.None)), At(0.50, Impact(2)), At(0.58, Press()));

            Assert.Equal(
                new[] { "discarded: attack not parryable", "discarded: impacts too close together" },
                ParryKit.Statuses(rig, HapticEventKind.ParryableImpact));
        }

        [Theory]
        [InlineData(5)]
        [InlineData(100)]
        [InlineData(300)]
        [InlineData(440)]
        public void PressAlreadyBufferedBeforeTheImpact_IsNotLate_EvenIfPressedAgain(int pressedBeforeMs)
        {
            TestRig rig = AssertNeverLate(null,
                At(1.0 - pressedBeforeMs / 1000.0, Press()), At(1.0, Impact(9)), At(1.08, Press()));

            Assert.Equal(new[] { "discarded: parry was pressed before the impact" }, ParryKit.Statuses(rig, HapticEventKind.ParryableImpact));
            Assert.Equal(new[] { NoCandidate, NoCandidate }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
        }

        [Theory]
        [InlineData(HapticEventKind.ParryPerfect)]
        [InlineData(HapticEventKind.ParryImprecise)]
        public void SuccessfulParryBetweenImpactAndPress_IsNotLate(HapticEventKind parry)
        {
            TestRig rig = AssertNeverLate(null,
                At(0.50, Impact(9)), At(0.54, new HapticEvent { Kind = parry, ContactId = 77 }), At(0.58, Press()));

            Assert.Equal(new[] { NoCandidate }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
            // Only the parry itself is felt.
            Assert.Single(rig.RumbleBursts());
            Assert.Equal(1, ParryKit.Starts(rig, parry == HapticEventKind.ParryPerfect ? EffectKind.ParryPerfect : EffectKind.ParryImprecise));
        }

        [Fact]
        public void SuccessfulParry_CancelsTheCandidate_EvenWhenItsOwnPulseIsDisabled()
        {
            TestRig rig = AssertNeverLate(s => s.ParryPerfect.Enabled = false,
                At(0.50, Impact(9)), At(0.54, HapticEvent.ParryPerfect(77)), At(0.58, Press()));

            Assert.Equal(new[] { "disabled" }, ParryKit.Statuses(rig, HapticEventKind.ParryPerfect));
            Assert.Equal(new[] { NoCandidate }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
            Assert.Empty(ParryKit.On(rig));
        }

        [Fact]
        public void Cooldown_ASecondLateAttemptTooSoon_GivesNoSecondDoublePulse()
        {
            // Default cooldown (400 ms) is shorter than the pre-press guard (450 ms); the guard is switched off
            // here so that the cooldown is the only thing that can reject the second attempt.
            Action<HapticSettings> tune = s => s.ParryLate.PrePressGuardMs = 0;
            TestRig rig = Play(tune, true, false,
                At(0.50, Impact(1)), At(0.58, Press()),
                At(0.80, Impact(2)), At(0.88, Press()),
                At(1.30, Impact(3)), At(1.38, Press()));

            Assert.Equal(new[] { "ok", "ok", "ok" }, ParryKit.Statuses(rig, HapticEventKind.ParryableImpact));
            Assert.Equal(new[] { "ok", "discarded: cooldown", "ok" }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
            Assert.Equal(2, ParryKit.Starts(rig, EffectKind.ParryLate));
            Assert.Equal(4, rig.RumbleBursts().Count);
            AssertDoublePulse(rig, 0.58);
            AssertDoublePulse(rig, 1.38);
            Assert.Empty(ParryKit.On(rig, 0.58 + 0.160 + Frame, 1.38));
        }

        [Fact]
        public void Cooldown_FollowsTheSettings()
        {
            Action<HapticSettings> tune = s => s.ParryLate.CooldownMs = 2000;
            TestRig rig = Play(tune, true, true,
                At(0.50, Impact(1)), At(0.58, Press()),
                At(1.50, Impact(2)), At(1.58, Press()));

            Assert.Equal(new[] { "ok", "discarded: cooldown" }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
            Assert.Equal(1, ParryKit.Starts(rig, EffectKind.ParryLate));
            // The second hit keeps its ordinary damage impact, whole.
            Assert.Equal(
                new[] { "start", "end: replaced by ParryLate", "start", "end: finished" },
                ParryKit.Texts(rig, EffectKind.Damage));
            var second = Assert.Single(rig.RumbleBursts(), b => b.Start > 1.0);
            ParryKit.StartsRightAfter(1.50, second);
            ParryKit.Lasts(0.180, second);
        }

        [Fact]
        public void HeuristicDisabled_IsNeverLate_ButAnExplicitLateEventStillPlays()
        {
            Action<HapticSettings> tune = s => s.ParryLate.HeuristicEnabled = false;
            TestRig rig = AssertNeverLate(tune, At(0.50, Impact(9)), At(0.58, Press()));
            Assert.Equal(new[] { HeuristicOff }, ParryKit.Statuses(rig, HapticEventKind.ParryableImpact));
            Assert.Equal(new[] { HeuristicOff }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));

            TestRig direct = Play(tune, true, false, At(0.50, Impact(9)), At(0.58, Press()), At(1.00, HapticEvent.ParryLate(9)));
            Assert.Equal(2, direct.RumbleBursts().Count);
            AssertDoublePulse(direct, 1.00);
        }

        [Fact]
        public void EffectDisabled_IsNeverLate()
        {
            TestRig rig = AssertNeverLate(s => s.ParryLate.Enabled = false, At(0.50, Impact(9)), At(0.58, Press()));

            Assert.Equal(new[] { HeuristicOff }, ParryKit.Statuses(rig, HapticEventKind.ParryableImpact));
            Assert.Equal(new[] { HeuristicOff }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void HeuristicSwitchedOffWhileRunning_BetweenImpactAndPress_IsNotLate(bool wholeEffect)
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.50, Impact(9));
            ParryKit.RunTo(rig, 0.54);
            if (wholeEffect) rig.Settings.ParryLate.Enabled = false;
            else rig.Settings.ParryLate.HeuristicEnabled = false;
            ParryKit.SendAt(rig, 0.58, Press());
            rig.Run(2.0);

            Assert.Equal(new[] { HeuristicOff }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
            Assert.Empty(ParryKit.On(rig));
            Assert.Empty(rig.Effects("ParryLate"));
        }

        [Fact]
        public void DamageAlone_IsNeverLate()
        {
            (double T, HapticEvent E)[] script =
            {
                At(0.50, HapticEvent.Damage(100f, 900f, 1000f, 9)),
                At(0.58, Press()),
            };
            TestRig rig = Play(null, true, false, script);
            TestRig control = Play(null, false, false, script);

            Assert.Equal(new[] { NoCandidate }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
            Assert.Empty(rig.Effects("ParryLate"));
            ParryKit.SameRumble(control, rig);
            // The hit is felt as the ordinary impact, whole: one burst of the damage length.
            var burst = Assert.Single(rig.RumbleBursts());
            ParryKit.StartsRightAfter(0.50, burst);
            ParryKit.Lasts(0.180, burst);
            Assert.Equal(new[] { "start", "end: finished" }, ParryKit.Texts(rig, EffectKind.Damage));
        }

        [Fact]
        public void RepeatedDamageAndPresses_WithoutAnyParryableImpact_AreNeverLate()
        {
            var script = new List<(double T, HapticEvent E)>();
            float health = 1000f;
            for (int i = 0; i < 6; i++)
            {
                double t = 0.5 + i * 0.7;
                health -= 50f;
                script.Add(At(t, HapticEvent.Damage(50f, health, 1000f, 100 + i)));
                script.Add(At(t + 0.02 + i * 0.03, Press()));
            }
            TestRig rig = Play(null, true, false, script.ToArray());
            TestRig control = Play(null, false, false, script.ToArray());

            Assert.All(ParryKit.Statuses(rig, HapticEventKind.ParryPressed), s => Assert.Equal(NoCandidate, s));
            Assert.Empty(rig.Effects("ParryLate"));
            ParryKit.SameRumble(control, rig);
            Assert.Equal(6, rig.RumbleBursts().Count);
        }

        [Theory]
        [InlineData(SuspendReason.Paused)]
        [InlineData(SuspendReason.FocusLost)]
        [InlineData(SuspendReason.SceneChange)]
        [InlineData(SuspendReason.Disconnected)]
        public void SuspendAndResumeBetweenImpactAndPress_IsNotLate(SuspendReason reason)
        {
            TestRig rig = AssertNeverLate(null,
                At(0.50, Impact(9)), At(0.52, HapticEvent.Suspend(reason)), At(0.55, HapticEvent.Resume()), At(0.60, Press()));

            Assert.Equal(new[] { NoCandidate }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
        }

        [Fact]
        public void ImpactSeenWhileSuspended_IsForgotten()
        {
            TestRig rig = AssertNeverLate(null,
                At(0.40, HapticEvent.Suspend(SuspendReason.Paused)), At(0.50, Impact(9)),
                At(0.52, HapticEvent.Resume()), At(0.58, Press()));

            Assert.Equal(new[] { "suspended" }, ParryKit.Statuses(rig, HapticEventKind.ParryableImpact));
            Assert.Equal(new[] { NoCandidate }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
        }

        [Fact]
        public void PressWhileSuspended_IsNotLate()
        {
            TestRig rig = AssertNeverLate(null,
                At(0.50, Impact(9)), At(0.52, HapticEvent.Suspend(SuspendReason.FocusLost)), At(0.58, Press()),
                At(1.00, HapticEvent.Resume()));

            Assert.Equal(new[] { "suspended" }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
        }

        [Fact]
        public void DeathBetweenImpactAndPress_IsNotLate()
        {
            TestRig rig = AssertNeverLate(null, At(0.50, Impact(9)), At(0.53, HapticEvent.Death()), At(0.58, Press()));

            Assert.Equal(new[] { NoCandidate }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
            // What is felt is the death vibration and nothing else.
            Assert.Equal(1, ParryKit.Starts(rig, EffectKind.Death));
            Assert.Single(rig.RumbleBursts());
        }

        [Fact]
        public void ReviveBetweenImpactAndPress_IsNotLate()
        {
            TestRig rig = AssertNeverLate(null,
                At(0.20, HapticEvent.Death()), At(1.50, Impact(9)), At(1.53, HapticEvent.Revive(1000f, 1000f)), At(1.58, Press()));

            Assert.Equal(new[] { NoCandidate }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
        }

        [Fact]
        public void ImpactAndPressWhileDead_AreNotLate()
        {
            TestRig rig = AssertNeverLate(null, At(0.20, HapticEvent.Death()), At(1.50, Impact(9)), At(1.58, Press()));

            Assert.Equal(new[] { "dead" }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
            ParryKit.SilentFrom(rig, 1.50);
        }

        [Fact]
        public void StaleCandidate_Expires_AndALaterWeakImpactCannotReviveIt()
        {
            TestRig rig = AssertNeverLate(null,
                At(0.50, Impact(1)),
                At(2.00, Impact(2, ImpactFlags.Parryable)),
                At(2.08, Press()));

            Assert.Equal(new[] { "ok", "discarded: wrong facing" }, ParryKit.Statuses(rig, HapticEventKind.ParryableImpact));
            Assert.Equal(new[] { NoCandidate }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
        }

        [Fact]
        public void SecondPressAfterTheSignal_DoesNotRestartIt()
        {
            TestRig rig = Play(null, true, false, At(0.50, Impact(9)), At(0.58, Press()), At(0.63, Press()), At(0.70, Press()));

            Assert.Equal(new[] { "ok", NoCandidate, NoCandidate }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            AssertDoublePulse(rig, 0.58);
            Assert.True(bursts[1].End <= 0.58 + 0.160 + Frame + Slack);
        }

        [Fact]
        public void Late_DamageOfTheSameHitReportedAfterThePress_IsStillNotFelt()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100f, 100f));
            ParryKit.SendAt(rig, 0.50, Impact(9));
            ParryKit.SendAt(rig, 0.53, Press());
            // The game applies the damage of that same hit a moment later (30% of the health: 320 ms when left alone).
            ParryKit.SendAt(rig, 0.55, HapticEvent.Damage(30f, 70f, 100f, 9));
            rig.Run(2.5);

            Assert.Equal(new[] { "ok" }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
            Assert.True(rig.RumbleBursts().Count == 2, "expected the two short pulses and nothing else:\n" + ParryKit.Dump(rig));
            AssertDoublePulse(rig, 0.53);
            ParryKit.SilentFrom(rig, 0.53 + 0.160 + Frame);
            // Only light-motor pulses: the heavy thump of the damage impact is never sent.
            Assert.All(ParryKit.On(rig), c => ParryKit.Level(0.15f, 0.85f, c));
        }

        [Fact]
        public void SameImpactReportedTwice_IsStillOneImpact()
        {
            // Parries, damage and late events reported twice for one contact count once (DuplicateWindowMs);
            // the same impact reported twice is not two attacks either.
            TestRig rig = Play(null, true, false, At(0.50, Impact(9)), At(0.50, Impact(9)), At(0.58, Press()));

            Assert.Equal(new[] { "ok" }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
            Assert.Equal(2, rig.RumbleBursts().Count);
            AssertDoublePulse(rig, 0.58);
        }

        [Fact]
        public void HeuristicAndExplicitEventForTheSameContact_PlayTheDoublePulseOnce()
        {
            TestRig rig = Play(null, true, false, At(0.50, Impact(9)), At(0.58, Press()), At(0.60, HapticEvent.ParryLate(9)));

            Assert.Equal(new[] { "duplicate" }, ParryKit.Statuses(rig, HapticEventKind.ParryLate));
            Assert.Equal(1, ParryKit.Starts(rig, EffectKind.ParryLate));
            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            AssertDoublePulse(rig, 0.58);
            Assert.True(bursts[1].End <= 0.58 + 0.160 + Frame + Slack);
        }
    }

    // ====================================================================== late parry: the adapter is sure

    public class ParryLateEventTests
    {
        private const double Frame = ParryKit.Frame;
        private const double Slack = ParryKit.Slack;

        [Fact]
        public void ExplicitLate_PlaysTwoShortPulsesSeparatedBySilence()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryLate(5));
            rig.Run(2.0);

            LateParrySettings late = rig.Settings.ParryLate;
            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            ParryKit.StartsRightAfter(0.5, bursts[0]);
            ParryKit.Lasts(late.PulseMs / 1000.0, bursts[0]);
            ParryKit.About(late.GapMs / 1000.0, bursts[1].Start - bursts[0].End);
            ParryKit.Lasts(late.PulseMs / 1000.0, bursts[1]);
            Assert.True(bursts[1].End <= 0.5 + (2 * late.PulseMs + late.GapMs) / 1000.0 + Frame + Slack);

            List<OutputCall> on = ParryKit.On(rig);
            Assert.Equal(2, on.Count);
            Assert.All(on, c => ParryKit.Level(0.15f, 0.85f, c));
            ParryKit.SilentFrom(rig, bursts[1].End);
            Assert.Equal(new[] { "ok" }, ParryKit.Statuses(rig, HapticEventKind.ParryLate));
            Assert.Equal(new[] { "start", "end: finished" }, ParryKit.Texts(rig, EffectKind.ParryLate));
            ParryKit.NoErrors(rig);
        }

        [Fact]
        public void ExplicitLate_IsDifferentFromBothParries()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryLate(5));
            rig.Run(2.0);

            // Two bursts where a perfect or an imprecise parry is one, and both shorter than the perfect pulse plus a frame.
            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            Assert.All(bursts, b => Assert.True(b.End - b.Start <= 0.045 + Frame + Slack));
            Assert.True(bursts[1].Start - bursts[0].End >= 0.060, "the silence between the pulses must be clear");
        }

        [Fact]
        public void ExplicitLate_PulseGapAndLevelFollowTheSettings()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryLate(1));
            ParryKit.RunTo(rig, 1.5);

            rig.Settings.ParryLate.PulseMs = 70;
            rig.Settings.ParryLate.GapMs = 150;
            rig.Settings.ParryLate.Low = 0.40f;
            rig.Settings.ParryLate.High = 0.50f;
            rig.Settings.Sanitize();
            rig.Send(HapticEvent.ParryLate(2));
            rig.Run(2.0);

            var bursts = rig.RumbleBursts();
            Assert.Equal(4, bursts.Count);
            ParryKit.Lasts(0.040, bursts[0]);
            ParryKit.About(0.080, bursts[1].Start - bursts[0].End);
            ParryKit.Lasts(0.040, bursts[1]);
            ParryKit.StartsRightAfter(1.5, bursts[2]);
            ParryKit.Lasts(0.070, bursts[2]);
            ParryKit.About(0.150, bursts[3].Start - bursts[2].End);
            ParryKit.Lasts(0.070, bursts[3]);
            Assert.All(ParryKit.On(rig, 1.5, 10.0), c => ParryKit.Level(0.40f, 0.50f, c));
        }

        [Theory]
        [InlineData(1.0f, 0.9f, 0.15f, 0.85f)]
        [InlineData(0.5f, 0.9f, 0.075f, 0.425f)]
        [InlineData(2.0f, 0.9f, 0.30f, 0.90f)]
        [InlineData(1.0f, 0.5f, 0.15f, 0.50f)]
        public void ExplicitLate_PeakFollowsMasterIntensity_AndIsCappedByMaxRumble(float master, float maxRumble, float expectedLow, float expectedHigh)
        {
            var rig = new TestRig();
            rig.Settings.MasterIntensity = master;
            rig.Settings.MaxRumble = maxRumble;
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryLate(5));
            rig.Run(2.0);

            List<OutputCall> on = ParryKit.On(rig);
            Assert.Equal(2, on.Count);
            Assert.All(on, c => ParryKit.Level(expectedLow, expectedHigh, c));
        }

        [Fact]
        public void ExplicitLate_ReplacesTheDamageThatIsPlaying_NoSum_NoTail()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100f, 100f));
            ParryKit.SendAt(rig, 0.50, HapticEvent.Damage(30f, 70f, 100f, 5));
            ParryKit.SendAt(rig, 0.56, HapticEvent.ParryLate(5));
            rig.Run(2.5);

            // 30% of the health: the strongest impact, 320 ms when left alone. It is cut at 0.56.
            List<OutputCall> after = rig.Rumble.Where(c => c.Time > 0.56 + Slack).ToList();
            Assert.True(after.Count >= 4, ParryKit.Dump(rig));
            ParryKit.Level(0.15f, 0.85f, after[0]);
            ParryKit.Off(after[1]);
            ParryKit.Level(0.15f, 0.85f, after[2]);
            ParryKit.Off(after[3]);
            Assert.All(after.Skip(4), ParryKit.Off);
            ParryKit.About(0.040, after[1].Time - after[0].Time);
            ParryKit.About(0.080, after[2].Time - after[1].Time);
            ParryKit.About(0.040, after[3].Time - after[2].Time);

            Assert.Equal(new[] { "start", "end: replaced by ParryLate" }, ParryKit.Texts(rig, EffectKind.Damage));
            Assert.Equal(2, rig.RumbleBursts().Count);
            ParryKit.SilentFrom(rig, after[3].Time);
        }

        [Fact]
        public void ExplicitLate_KeepsItsSilence_WhenANewHitLandsBetweenThePulses()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(1000f, 1000f));
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryLate(5));
            ParryKit.SendAt(rig, 0.56, HapticEvent.Damage(100f, 900f, 1000f, 6));
            rig.Run(2.5);

            // While the double pulse lasts (0.50 to 0.66) the motors only do what it says: on, off, on.
            // The damage that started in its silence is not heard there and is not added to the second pulse.
            List<OutputCall> during = rig.Rumble.Where(c => c.Time > 0.50 + Slack && c.Time < 0.66 - Slack).ToList();
            Assert.Equal(3, during.Count);
            ParryKit.Level(0.15f, 0.85f, during[0]);
            ParryKit.Off(during[1]);
            ParryKit.Level(0.15f, 0.85f, during[2]);
            ParryKit.About(0.040, during[1].Time - during[0].Time);
            ParryKit.About(0.080, during[2].Time - during[1].Time);

            // One emitter: no command ever carries more than the stronger of the two effects on each motor.
            Assert.All(rig.Rumble, c =>
            {
                Assert.True(c.A <= 0.5f + ParryKit.LevelTolerance, "low motor above any single effect: " + c);
                Assert.True(c.B <= 0.85f + ParryKit.LevelTolerance, "high motor above any single effect: " + c);
                // The heavy motor of the damage together with the light motor of the double pulse would be a sum.
                Assert.False(c.A > 0.30f && c.B > 0.50f, "summed: " + c);
            });
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void ExplicitLate_WhileAParryVibrates_CutsIt_WaitsTheRetriggerGap_ThenPlaysTheTwoPulses()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryImprecise(1));
            ParryKit.SendAt(rig, 0.6, HapticEvent.ParryLate(2));
            rig.Run(2.0);

            double gap = rig.Settings.RetriggerGapMs / 1000.0;
            var bursts = rig.RumbleBursts();
            Assert.Equal(3, bursts.Count);
            Assert.InRange(bursts[0].End, 0.6, 0.6 + Frame + Slack);
            ParryKit.About(gap, bursts[1].Start - bursts[0].End);
            ParryKit.StartsRightAfter(0.6 + gap, bursts[1]);
            ParryKit.Lasts(0.040, bursts[1]);
            ParryKit.About(0.080, bursts[2].Start - bursts[1].End);
            ParryKit.Lasts(0.040, bursts[2]);
            ParryKit.SilentFrom(rig, bursts[2].End);
            Assert.Equal(new[] { "start", "replaced by ParryLate" }, ParryKit.Texts(rig, EffectKind.ParryImprecise));
        }

        [Theory]
        [InlineData(60, 0.500)]
        [InlineData(60, 0.507)]
        [InlineData(60, 0.514)]
        [InlineData(30, 0.500)]
        [InlineData(30, 0.510)]
        [InlineData(30, 0.525)]
        public void ExplicitLate_StaysTwoSeparatePulses_AtLowerFrameRates(int fps, double lateAt)
        {
            double frame = 1.0 / fps;
            var rig = new TestRig();
            ParryKit.PlayOnGrid(rig, frame, 2.0, (lateAt, HapticEvent.ParryLate(5)));

            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            ParryKit.StartsRightAfter(lateAt, bursts[0], frame);
            ParryKit.Lasts(0.040, bursts[0], frame);
            ParryKit.Lasts(0.040, bursts[1], frame);
            // The silence may lose or gain a frame, but it is always there.
            ParryKit.About(0.080, bursts[1].Start - bursts[0].End, frame);
            Assert.True(bursts[1].Start - bursts[0].End >= frame - Slack, "the two pulses merged");
            Assert.True(bursts[1].End <= lateAt + 0.160 + frame + Slack, "longer than the configured double pulse");
            Assert.All(ParryKit.On(rig), c => ParryKit.Level(0.15f, 0.85f, c));
            ParryKit.SilentFrom(rig, bursts[1].End);
        }

        [Fact]
        public void ExplicitLate_OwnsTheMotorsForItsWholeLength_IncludingTheSilence()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryLate(5));
            Assert.Equal(EffectKind.ParryLate, rig.Engine.CurrentEffect);

            ParryKit.RunTo(rig, 0.52);
            Assert.Equal(EffectKind.ParryLate, rig.Engine.CurrentEffect);
            Assert.True(rig.Output.IsRumbling);

            // In the silence nothing vibrates, and the motors still belong to the double pulse.
            ParryKit.RunTo(rig, 0.58);
            Assert.Equal(EffectKind.ParryLate, rig.Engine.CurrentEffect);
            Assert.False(rig.Output.IsRumbling);

            ParryKit.RunTo(rig, 0.64);
            Assert.Equal(EffectKind.ParryLate, rig.Engine.CurrentEffect);
            Assert.True(rig.Output.IsRumbling);

            ParryKit.RunTo(rig, 0.70);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.False(rig.Output.IsRumbling);
        }

        [Theory]
        [InlineData(HapticEventKind.ParryPerfect, 45)]
        [InlineData(HapticEventKind.ParryImprecise, 230)]
        public void ParrySuccessInTheSilenceOfTheLateSignal_TakesOver_AndTheSecondLatePulseIsDropped(HapticEventKind parry, int parryMs)
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryLate(1));
            ParryKit.SendAt(rig, 0.57, new HapticEvent { Kind = parry, ContactId = 2 });
            rig.Run(2.0);

            double gap = rig.Settings.RetriggerGapMs / 1000.0;
            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            // The first pulse of the late signal was already felt, whole.
            ParryKit.StartsRightAfter(0.50, bursts[0]);
            ParryKit.Lasts(0.040, bursts[0]);
            // Then the parry, a whole effect of its own, after at least the usual silence.
            ParryKit.StartsRightAfter(0.57 + gap, bursts[1]);
            ParryKit.Lasts(parryMs / 1000.0, bursts[1]);
            Assert.True(bursts[1].Start - bursts[0].End >= gap - Slack, "the two effects are not separated");
            // No command after the takeover carries the level of the late pulse: its second pulse never plays.
            Assert.DoesNotContain(ParryKit.After(rig, 0.57), c => ParryKit.IsLevel(c, 0.15f, 0.85f));
            ParryKit.SilentFrom(rig, bursts[1].End);
            Assert.Equal(new[] { "start", "replaced by " + parry }, ParryKit.Texts(rig, EffectKind.ParryLate));
        }

        [Fact]
        public void ExplicitLate_AndDamageOfTheSameContact_AtTheSameInstant_DoNotDependOnTheirOrder()
        {
            var runs = new List<TestRig>();
            foreach (bool damageFirst in new[] { true, false })
            {
                var rig = new TestRig();
                rig.Send(HapticEvent.Health(100f, 100f));
                ParryKit.RunTo(rig, 0.5);
                // 30% of the health: the strongest impact, 320 ms when left alone.
                HapticEvent damage = HapticEvent.Damage(30f, 70f, 100f, 5);
                HapticEvent late = HapticEvent.ParryLate(5);
                rig.Send(damageFirst ? damage : late);
                rig.Send(damageFirst ? late : damage);
                rig.Run(2.5);
                runs.Add(rig);

                // Two short pulses and nothing else, whichever of the two events the adapter happened to send first.
                var bursts = rig.RumbleBursts();
                Assert.True(bursts.Count == 2, (damageFirst ? "damage first" : "late first") + ":\n" + ParryKit.Dump(rig));
                ParryKit.Lasts(0.040, bursts[0]);
                ParryKit.Lasts(0.040, bursts[1]);
                ParryKit.SilentFrom(rig, 0.5 + 0.160 + Frame);
            }
            ParryKit.SameRumble(runs[0], runs[1]);
        }

        [Fact]
        public void ExplicitLate_SameContactReportedTwice_IsOneDoublePulse()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryLate(5));
            ParryKit.SendAt(rig, 0.52, HapticEvent.ParryLate(5));
            rig.Run(2.0);

            Assert.Equal(new[] { "ok", "duplicate" }, ParryKit.Statuses(rig, HapticEventKind.ParryLate));
            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            ParryKit.StartsRightAfter(0.50, bursts[0]);
            ParryKit.Lasts(0.040, bursts[0]);
            ParryKit.About(0.080, bursts[1].Start - bursts[0].End);
            Assert.True(bursts[1].End <= 0.50 + 0.160 + Frame + Slack, "the pattern was restarted by the duplicate");
        }

        [Fact]
        public void ExplicitLate_Disabled_IsSilent_AndLeavesTheDamageAlone()
        {
            var control = new TestRig();
            control.Send(HapticEvent.Health(100f, 100f));
            ParryKit.SendAt(control, 0.50, HapticEvent.Damage(10f, 90f, 100f, 5));
            ParryKit.RunTo(control, 0.56);
            control.Run(2.0);

            var rig = new TestRig();
            rig.Settings.ParryLate.Enabled = false;
            rig.Send(HapticEvent.Health(100f, 100f));
            ParryKit.SendAt(rig, 0.50, HapticEvent.Damage(10f, 90f, 100f, 5));
            ParryKit.SendAt(rig, 0.56, HapticEvent.ParryLate(5));
            rig.Run(2.0);

            Assert.Equal(new[] { "disabled" }, ParryKit.Statuses(rig, HapticEventKind.ParryLate));
            Assert.Empty(rig.Effects("ParryLate"));
            ParryKit.SameRumble(control, rig);
            Assert.Equal(new[] { "start", "end: finished" }, ParryKit.Texts(rig, EffectKind.Damage));
        }

        [Fact]
        public void ExplicitLate_WhileDead_IsIgnored()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.2, HapticEvent.Death());
            ParryKit.SendAt(rig, 1.5, HapticEvent.ParryLate(5));
            rig.Run(2.0);

            Assert.Equal(new[] { "dead" }, ParryKit.Statuses(rig, HapticEventKind.ParryLate));
            Assert.Empty(rig.Effects("ParryLate"));
            ParryKit.SilentFrom(rig, 1.5);
        }

        [Fact]
        public void ExplicitLate_CutBySuspend_StopsAtOnce_AndTheSecondPulseIsNotPlayedOnResume()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryLate(5));
            // 0.57: inside the silence, the second pulse is still to come.
            ParryKit.SendAt(rig, 0.57, HapticEvent.Suspend(SuspendReason.Paused));
            ParryKit.SendAt(rig, 0.60, HapticEvent.Resume());
            rig.Run(2.0);

            var burst = Assert.Single(rig.RumbleBursts());
            ParryKit.Lasts(0.040, burst);
            ParryKit.SilentFrom(rig, burst.End);
        }

        [Fact]
        public void ExplicitLate_IsLimitedByMaxEffectMs_AndIsStillTwoPulses()
        {
            var rig = new TestRig();
            // Edited while running, without Sanitize: 40 + 80 + 40 ms no longer fits.
            rig.Settings.MaxEffectMs = 100;
            ParryKit.SendAt(rig, 0.5, HapticEvent.ParryLate(5));
            rig.Run(2.0);

            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            ParryKit.Lasts(0.040, bursts[0]);
            ParryKit.Lasts(0.040, bursts[1]);
            // The silence is what shrinks (to 20 ms), never the pulses; the whole thing ends inside the limit.
            ParryKit.About(0.020, bursts[1].Start - bursts[0].End);
            Assert.True(bursts[1].Start - bursts[0].End >= Frame - Slack, "the two pulses merged");
            Assert.True(bursts[1].End <= 0.5 + 0.100 + Frame + Slack, "longer than MaxEffectMs");
            ParryKit.SilentFrom(rig, bursts[1].End);
        }
    }

    // ====================================================================== LateParryDetector on its own

    public class ParryLateDetectorTests
    {
        private const ImpactFlags Clean = ParryKit.Clean;

        private static bool Press(LateParryDetector d, double now, LateParrySettings s)
        {
            long contact;
            double impactTime;
            return d.OnPress(now, s, out contact, out impactTime);
        }

        [Fact]
        public void NewDetector_HasNoCandidate_AndAPressAloneIsNotLate()
        {
            var d = new LateParryDetector();
            var s = new LateParrySettings();

            Assert.False(d.HasCandidate);
            Assert.False(d.OnPress(1.0, s, out long contact, out double impactTime));
            Assert.Equal(0L, contact);
            Assert.Equal(0.0, impactTime);
            Assert.Equal("no candidate", d.LastDecision);
        }

        [Fact]
        public void CleanImpact_ThenPressInsideTheWindow_IsLate_AndReportsTheImpact()
        {
            var d = new LateParryDetector();
            var s = new LateParrySettings();

            d.OnImpact(10.0, 42, Clean, s);
            Assert.True(d.HasCandidate);
            Assert.Equal("candidate", d.LastDecision);

            Assert.True(d.OnPress(10.08, s, out long contact, out double impactTime));
            Assert.Equal(42L, contact);
            Assert.Equal(10.0, impactTime);
            Assert.Equal("late", d.LastDecision);
            Assert.False(d.HasCandidate);
        }

        [Fact]
        public void OneImpact_GivesAtMostOneSignal()
        {
            var d = new LateParryDetector();
            var s = new LateParrySettings();

            d.OnImpact(10.0, 42, Clean, s);
            Assert.True(Press(d, 10.05, s));
            Assert.False(Press(d, 10.10, s));
            Assert.Equal("no candidate", d.LastDecision);
            Assert.False(Press(d, 10.15, s));
        }

        [Theory]
        [InlineData(0.0005, false)]   // inside MinDelayMs (1 ms)
        [InlineData(0.002, true)]
        [InlineData(0.090, true)]
        [InlineData(0.18, true)]      // exactly WindowMs: "a press this long after the impact still counts"
        [InlineData(0.1801, false)]
        [InlineData(0.5, false)]
        [InlineData(30.0, false)]
        public void Press_IsLateOnlyInsideTheWindow(double delay, bool expected)
        {
            var d = new LateParryDetector();
            var s = new LateParrySettings();

            // Impact at time zero, so that the delay is exact.
            d.OnImpact(0.0, 1, Clean, s);
            Assert.Equal(expected, Press(d, delay, s));
            // Whatever the answer, the press used the candidate up.
            Assert.False(d.HasCandidate);
            if (!expected) Assert.StartsWith("discarded:", d.LastDecision);
        }

        [Fact]
        public void Press_TooLate_SaysSo()
        {
            var d = new LateParryDetector();
            var s = new LateParrySettings();

            d.OnImpact(5.0, 1, Clean, s);
            Assert.False(Press(d, 5.3, s));
            Assert.Equal("discarded: press too long after the impact", d.LastDecision);
        }

        [Fact]
        public void Press_AtTheSameInstantAsTheImpact_IsAmbiguous_WhateverMinDelayIs()
        {
            foreach (int minDelay in new[] { 0, 1, 20 })
            {
                var d = new LateParryDetector();
                var s = new LateParrySettings { MinDelayMs = minDelay };

                d.OnImpact(5.0, 1, Clean, s);
                Assert.False(Press(d, 5.0, s));
                Assert.Equal("discarded: press and impact at the same instant", d.LastDecision);
                Assert.False(d.HasCandidate);
            }
        }

        [Theory]
        [InlineData(0.049, false)]
        [InlineData(0.05, true)]      // exactly MinDelayMs: "at least this long after the impact"
        [InlineData(0.06, true)]
        public void Press_MustComeAtLeastMinDelayAfterTheImpact(double delay, bool expected)
        {
            var d = new LateParryDetector();
            var s = new LateParrySettings { MinDelayMs = 50 };

            d.OnImpact(0.0, 1, Clean, s);
            Assert.Equal(expected, Press(d, delay, s));
        }

        [Theory]
        [InlineData(ImpactFlags.None, "discarded: attack not parryable")]
        [InlineData(ImpactFlags.FacingOk, "discarded: attack not parryable")]
        [InlineData(ImpactFlags.FacingOk | ImpactFlags.Chained, "discarded: attack not parryable")]
        [InlineData(ImpactFlags.Parryable, "discarded: wrong facing")]
        [InlineData(ImpactFlags.Parryable | ImpactFlags.Chained, "discarded: wrong facing")]
        [InlineData(ImpactFlags.Parryable | ImpactFlags.FacingOk | ImpactFlags.Chained, "discarded: chained hit without reliable identity")]
        public void Impact_WithoutEnoughEvidence_IsDiscarded(ImpactFlags flags, string decision)
        {
            var d = new LateParryDetector();
            var s = new LateParrySettings();

            d.OnImpact(10.0, 1, flags, s);
            Assert.False(d.HasCandidate);
            Assert.Equal(decision, d.LastDecision);
            Assert.False(Press(d, 10.08, s));
        }

        [Fact]
        public void WeakImpact_AlsoDropsAnEarlierCandidate()
        {
            var d = new LateParryDetector();
            var s = new LateParrySettings { AmbiguityWindowMs = 0 };

            d.OnImpact(10.0, 1, Clean, s);
            d.OnImpact(10.05, 2, ImpactFlags.FacingOk, s);
            Assert.False(d.HasCandidate);
            Assert.False(Press(d, 10.10, s));
        }

        [Theory]
        [InlineData(0.0, false)]
        [InlineData(0.1, false)]
        [InlineData(0.2499, false)]
        [InlineData(0.25, true)]      // exactly AmbiguityWindowMs: not "closer than"
        [InlineData(0.4, true)]
        public void SecondImpact_CloserThanTheAmbiguityWindow_DiscardsBoth(double secondAt, bool candidate)
        {
            var d = new LateParryDetector();
            var s = new LateParrySettings();

            d.OnImpact(0.0, 1, Clean, s);
            d.OnImpact(secondAt, 2, Clean, s);
            Assert.Equal(candidate, d.HasCandidate);
            if (!candidate) Assert.Equal("discarded: impacts too close together", d.LastDecision);

            bool late = d.OnPress(secondAt + 0.05, s, out long contact, out double impactTime);
            Assert.Equal(candidate, late);
            if (candidate)
            {
                // The signal is about the newer impact.
                Assert.Equal(2L, contact);
                Assert.Equal(secondAt, impactTime);
            }
        }

        [Fact]
        public void AStringOfCloseImpacts_StaysAmbiguous_UntilThereIsAClearPause()
        {
            var d = new LateParryDetector();
            var s = new LateParrySettings();

            d.OnImpact(1.0, 1, Clean, s);
            d.OnImpact(1.2, 2, Clean, s);
            Assert.False(d.HasCandidate);
            d.OnImpact(1.4, 3, Clean, s);
            Assert.False(d.HasCandidate);
            d.OnImpact(1.6, 4, Clean, s);
            Assert.False(d.HasCandidate);

            d.OnImpact(2.0, 5, Clean, s);
            Assert.True(d.HasCandidate);
            Assert.True(d.OnPress(2.05, s, out long contact, out double impactTime));
            Assert.Equal(5L, contact);
            Assert.Equal(2.0, impactTime);
        }

        [Fact]
        public void AmbiguityWindow_Zero_NeverDiscards()
        {
            var d = new LateParryDetector();
            var s = new LateParrySettings { AmbiguityWindowMs = 0 };

            d.OnImpact(1.0, 1, Clean, s);
            d.OnImpact(1.0, 2, Clean, s);
            Assert.True(d.HasCandidate);
        }

        [Theory]
        [InlineData(0.0, false)]
        [InlineData(0.2, false)]
        [InlineData(0.45, false)]     // exactly PrePressGuardMs
        [InlineData(0.4501, true)]
        [InlineData(2.0, true)]
        public void PressBeforeTheImpact_InsideTheGuard_DiscardsTheImpact(double impactAfter, bool candidate)
        {
            var d = new LateParryDetector();
            var s = new LateParrySettings();

            Assert.False(Press(d, 0.0, s));
            d.OnImpact(impactAfter, 1, Clean, s);
            Assert.Equal(candidate, d.HasCandidate);
            if (!candidate) Assert.Equal("discarded: parry was pressed before the impact", d.LastDecision);
            Assert.Equal(candidate, Press(d, impactAfter + 0.05, s));
        }

        [Fact]
        public void EveryPress_CountsForTheGuard_EvenOneThatGaveASignal()
        {
            var d = new LateParryDetector();
            var s = new LateParrySettings { CooldownMs = 0 };

            d.OnImpact(1.0, 1, Clean, s);
            Assert.True(Press(d, 1.05, s));
            // 300 ms after that press: still inside the guard.
            d.OnImpact(1.35, 2, Clean, s);
            Assert.False(d.HasCandidate);
            Assert.Equal("discarded: parry was pressed before the impact", d.LastDecision);
        }

        [Fact]
        public void Cooldown_RejectsASecondSignalTooSoon_AndThenLetsOneThrough()
        {
            var d = new LateParryDetector();
            var s = new LateParrySettings { PrePressGuardMs = 0, AmbiguityWindowMs = 0 };

            d.OnImpact(1.0, 1, Clean, s);
            Assert.True(Press(d, 1.05, s));

            d.OnImpact(1.10, 2, Clean, s);
            Assert.True(d.HasCandidate);
            Assert.False(Press(d, 1.15, s));
            Assert.Equal("discarded: cooldown", d.LastDecision);
            Assert.False(d.HasCandidate);

            // 500 ms after the signal that was given (the rejected press does not restart the cooldown).
            d.OnImpact(1.50, 3, Clean, s);
            Assert.True(d.OnPress(1.55, s, out long contact, out double impactTime));
            Assert.Equal(3L, contact);
            Assert.Equal(1.50, impactTime);
        }

        [Theory]
        [InlineData(1.6, false)]
        [InlineData(1.625, true)]     // exactly CooldownMs (500 ms) after the signal at 1.125
        public void Cooldown_IsTheMinimumTimeBetweenTwoSignals(double secondPress, bool expected)
        {
            var d = new LateParryDetector();
            var s = new LateParrySettings { PrePressGuardMs = 0, AmbiguityWindowMs = 0, CooldownMs = 500 };

            d.OnImpact(1.0, 1, Clean, s);
            Assert.True(Press(d, 1.125, s));
            d.OnImpact(1.5, 2, Clean, s);
            Assert.Equal(expected, Press(d, secondPress, s));
        }

        [Fact]
        public void ParrySuccess_DropsTheCandidate()
        {
            var d = new LateParryDetector();
            var s = new LateParrySettings();

            d.OnImpact(10.0, 1, Clean, s);
            d.OnParrySuccess();
            Assert.False(d.HasCandidate);
            Assert.Equal("discarded: a parry succeeded", d.LastDecision);
            Assert.False(Press(d, 10.08, s));
            Assert.Equal("no candidate", d.LastDecision);
        }

        [Fact]
        public void ParrySuccess_WithoutCandidate_ChangesNothing()
        {
            var d = new LateParryDetector();
            var s = new LateParrySettings();

            d.OnImpact(10.0, 1, ImpactFlags.Parryable, s);
            string before = d.LastDecision;
            d.OnParrySuccess();
            Assert.Equal(before, d.LastDecision);
            Assert.False(d.HasCandidate);

            // A parry is not a press: it does not arm the pre-press guard.
            d.OnImpact(10.5, 2, Clean, s);
            Assert.True(d.HasCandidate);
        }

        [Fact]
        public void Expire_DropsTheCandidateOnlyAfterTheWindow()
        {
            var d = new LateParryDetector();
            var s = new LateParrySettings();

            d.Expire(1.0, s);
            Assert.False(d.HasCandidate);

            d.OnImpact(10.0, 1, Clean, s);
            d.Expire(10.10, s);
            Assert.True(d.HasCandidate);
            Assert.Equal("candidate", d.LastDecision);
            d.Expire(10.17, s);
            Assert.True(d.HasCandidate);

            d.Expire(10.19, s);
            Assert.False(d.HasCandidate);
            Assert.Equal("expired", d.LastDecision);
            Assert.False(Press(d, 10.20, s));
            Assert.Equal("no candidate", d.LastDecision);
        }

        [Fact]
        public void Reset_ForgetsTheCandidate_ThePressesAndTheImpacts()
        {
            var s = new LateParrySettings();

            var d = new LateParryDetector();
            d.OnImpact(10.0, 1, Clean, s);
            d.Reset();
            Assert.False(d.HasCandidate);
            Assert.Equal("reset", d.LastDecision);
            Assert.False(Press(d, 10.05, s));

            // A press before the reset no longer guards, an impact before it no longer makes the next one ambiguous.
            d = new LateParryDetector();
            Assert.False(Press(d, 10.0, s));
            d.OnImpact(10.05, 1, Clean, s);
            Assert.False(d.HasCandidate);
            d.Reset();
            d.OnImpact(10.10, 2, Clean, s);
            Assert.True(d.HasCandidate);
            Assert.True(d.OnPress(10.15, s, out long contact, out double impactTime));
            Assert.Equal(2L, contact);
            Assert.Equal(10.10, impactTime);
        }

        [Fact]
        public void Settings_AreReadOnEveryCall()
        {
            var d = new LateParryDetector();
            var s = new LateParrySettings();

            d.OnImpact(10.0, 1, Clean, s);
            s.WindowMs = 500;
            Assert.True(Press(d, 10.4, s));

            s.WindowMs = 50;
            s.CooldownMs = 0;
            d.OnImpact(11.0, 2, Clean, s);
            Assert.False(Press(d, 11.08, s));
            Assert.Equal("discarded: press too long after the impact", d.LastDecision);
        }
    }

    // ====================================================================== the game's own rumble around a parry

    public class ParryNativeRumbleTests
    {
        private const double Frame = ParryKit.Frame;
        private const double Slack = ParryKit.Slack;
        private const ImpactFlags Clean = ParryKit.Clean;

        // The game's own rumble in these tests is almost only on the heavy motor, the parry effects mostly on
        // the light one: if the two were ever added up, both motors would be high in the same command.
        private const float NativeLow = 0.50f;
        private const float NativeHigh = 0.05f;

        private static HapticEvent Native(float seconds)
        {
            return HapticEvent.NativeRumble(NativeLow, NativeHigh, seconds);
        }

        [Fact]
        public void Native_Alone_IsPassedThroughUntouched()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.5, Native(0.3f));
            rig.Run(2.0);

            var burst = Assert.Single(rig.RumbleBursts());
            ParryKit.StartsRightAfter(0.5, burst);
            ParryKit.Lasts(0.3, burst);
            ParryKit.Level(NativeLow, NativeHigh, Assert.Single(ParryKit.On(rig)));
            Assert.Equal(new[] { "start", "end: finished" }, ParryKit.Texts(rig, EffectKind.Native));
        }

        [Theory]
        [InlineData(EffectKind.ParryPerfect)]
        [InlineData(EffectKind.ParryImprecise)]
        [InlineData(EffectKind.ParryLate)]
        public void Native_StartedJustBeforeAParryEffect_IsReplacedByIt_AndDoesNotComeBack(EffectKind kind)
        {
            var control = new TestRig();
            ParryKit.RunTo(control, 0.50);
            ParryKit.SendAt(control, 0.55, ParryKit.EventFor(kind, 1));
            control.Run(2.5);

            var rig = new TestRig();
            // The game asks for a whole second of its own rumble, 50 ms before the mod's effect for the same event.
            ParryKit.SendAt(rig, 0.50, Native(1.0f));
            ParryKit.SendAt(rig, 0.55, ParryKit.EventFor(kind, 1));
            rig.Run(2.5);

            // Until the parry the game's rumble is passed through as it is.
            List<OutputCall> before = rig.Rumble.Where(c => c.Time > 0.50 + Slack && c.Time <= 0.55 + Slack).ToList();
            ParryKit.Level(NativeLow, NativeHigh, Assert.Single(before));
            Assert.InRange(before[0].Time, 0.50, 0.50 + Frame + Slack);

            // From the parry on the controller gets exactly what it gets without any game rumble:
            // nothing is added to the effect and nothing of the game's second comes back after it.
            ParryKit.SameRumbleAfter(control, rig, 0.55);
            Assert.Equal(new[] { "start", "end: replaced by " + kind }, ParryKit.Texts(rig, EffectKind.Native));
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void Native_OlderThanTheReplaceWindow_GivesWayToThePerfectPulse_ThenResumes()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.30, Native(1.0f));
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryPerfect(1));
            rig.Run(2.5);

            // Game rumble, the dry pulse alone, game rumble again: three levels, never a mix of two.
            List<OutputCall> on = ParryKit.On(rig);
            Assert.Equal(3, on.Count);
            ParryKit.Level(NativeLow, NativeHigh, on[0]);
            ParryKit.Level(0.30f, 0.90f, on[1]);
            ParryKit.Level(NativeLow, NativeHigh, on[2]);
            Assert.InRange(on[0].Time, 0.30, 0.30 + Frame + Slack);
            Assert.InRange(on[1].Time, 0.50, 0.50 + Frame + Slack);
            ParryKit.About(0.045, on[2].Time - on[1].Time);

            // The game's rumble then runs to its own end (1.30) and no further.
            var burst = Assert.Single(rig.RumbleBursts());
            Assert.InRange(burst.End, 1.30 - Slack, 1.30 + Frame + Slack);
            Assert.Equal(new[] { "start", "end: finished" }, ParryKit.Texts(rig, EffectKind.Native));
            Assert.Equal(new[] { "start", "end: finished" }, ParryKit.Texts(rig, EffectKind.ParryPerfect));
        }

        [Fact]
        public void Native_OlderThanTheReplaceWindow_GivesWayToTheImpreciseVibration_AndIsNeverMixedIn()
        {
            var control = new TestRig();
            ParryKit.RunTo(control, 0.30);
            ParryKit.SendAt(control, 0.50, HapticEvent.ParryImprecise(1));
            control.Run(2.5);

            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.30, Native(1.0f));
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryImprecise(1));
            rig.Run(2.5);

            // While the parry lasts (230 ms) the commands are those of the parry alone, texture and fade included.
            List<OutputCall> expected = control.Rumble.Where(c => c.Time > 0.50 + Slack && c.Time < 0.73 - Slack).ToList();
            List<OutputCall> actual = rig.Rumble.Where(c => c.Time > 0.50 + Slack && c.Time < 0.73 - Slack).ToList();
            Assert.True(expected.Count >= 5);
            Assert.Equal(
                string.Join("\n", expected.Select(c => c.ToString())),
                string.Join("\n", actual.Select(c => c.ToString())));

            // Then the game's rumble is back, alone, until its own end.
            OutputCall back = rig.Rumble.First(c => c.Time >= 0.73 - Slack);
            ParryKit.Level(NativeLow, NativeHigh, back);
            Assert.InRange(back.Time, 0.73 - Slack, 0.73 + Frame + Slack);
            OutputCall stop = rig.Rumble.First(c => c.Time > back.Time + Slack);
            ParryKit.Off(stop);
            Assert.InRange(stop.Time, 1.30 - Slack, 1.30 + Frame + Slack);
            ParryKit.SilentFrom(rig, stop.Time);
        }

        [Fact]
        public void Native_OlderThanTheReplaceWindow_IsSilencedForTheWholeLateSignal_IncludingItsSilence()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.20, Native(1.0f));
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryLate(1));
            rig.Run(2.5);

            List<OutputCall> after = ParryKit.After(rig, 0.50);
            Assert.True(after.Count >= 5, ParryKit.Dump(rig));
            ParryKit.Level(0.15f, 0.85f, after[0]);
            // The silence between the two pulses stays silent: the game's rumble does not fill it.
            ParryKit.Off(after[1]);
            ParryKit.Level(0.15f, 0.85f, after[2]);
            // Only when the double pulse is over does the game's rumble come back, until its own end (1.20).
            ParryKit.Level(NativeLow, NativeHigh, after[3]);
            ParryKit.Off(after[4]);
            Assert.All(after.Skip(5), ParryKit.Off);
            Assert.InRange(after[0].Time, 0.50, 0.50 + Frame + Slack);
            ParryKit.About(0.040, after[1].Time - after[0].Time);
            ParryKit.About(0.080, after[2].Time - after[1].Time);
            ParryKit.About(0.040, after[3].Time - after[2].Time);
            Assert.InRange(after[4].Time, 1.20 - Slack, 1.20 + Frame + Slack);
        }

        [Theory]
        [InlineData(EffectKind.ParryPerfect, 20)]
        [InlineData(EffectKind.ParryImprecise, 20)]
        [InlineData(EffectKind.ParryImprecise, 200)]
        [InlineData(EffectKind.ParryLate, 20)]    // during the first pulse
        [InlineData(EffectKind.ParryLate, 70)]    // during the silence between the pulses
        [InlineData(EffectKind.ParryLate, 140)]   // during the second pulse
        public void Native_ArrivingWhileAParryEffectPlays_IsDropped(EffectKind kind, int afterMs)
        {
            double at = 0.5 + afterMs / 1000.0;
            var control = new TestRig();
            ParryKit.SendAt(control, 0.50, ParryKit.EventFor(kind, 1));
            ParryKit.RunTo(control, at);
            control.Run(2.5);

            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.50, ParryKit.EventFor(kind, 1));
            ParryKit.SendAt(rig, at, Native(1.0f));
            rig.Run(2.5);

            // Not added, not queued for later: the effect plays as if the game had asked for nothing.
            ParryKit.SameRumble(control, rig);
            Assert.Equal(new[] { "replaced by " + kind }, ParryKit.Statuses(rig, HapticEventKind.NativeRumble));
            Assert.Empty(rig.Effects(EffectKind.Native.ToString()));
        }

        [Theory]
        [InlineData(EffectKind.ParryPerfect)]
        [InlineData(EffectKind.ParryImprecise)]
        [InlineData(EffectKind.ParryLate)]
        public void Native_RightAfterAParryEffect_IsSuppressed(EffectKind kind)
        {
            // 50 ms after the end of the effect: inside Native.SuppressAfterMs (150).
            double at = 0.5 + ParryKit.LengthOf(kind) + 0.05;
            var control = new TestRig();
            ParryKit.SendAt(control, 0.50, ParryKit.EventFor(kind, 1));
            ParryKit.RunTo(control, at);
            control.Run(2.5);

            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.50, ParryKit.EventFor(kind, 1));
            ParryKit.SendAt(rig, at, Native(1.0f));
            rig.Run(2.5);

            ParryKit.SameRumble(control, rig);
            Assert.Equal(new[] { "suppressed after a mod effect" }, ParryKit.Statuses(rig, HapticEventKind.NativeRumble));
            Assert.Empty(rig.Effects(EffectKind.Native.ToString()));
        }

        [Theory]
        [InlineData(EffectKind.ParryPerfect, 1)]
        [InlineData(EffectKind.ParryImprecise, 1)]
        [InlineData(EffectKind.ParryLate, 2)]
        public void Native_WellAfterAParryEffect_IsPassedThroughAgain_AsABurstOfItsOwn(EffectKind kind, int effectBursts)
        {
            double at = 0.5 + ParryKit.LengthOf(kind) + 0.30;
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.50, ParryKit.EventFor(kind, 1));
            ParryKit.SendAt(rig, at, Native(0.3f));
            rig.Run(2.5);

            Assert.Equal(new[] { "ok" }, ParryKit.Statuses(rig, HapticEventKind.NativeRumble));
            var bursts = rig.RumbleBursts();
            Assert.Equal(effectBursts + 1, bursts.Count);
            var last = bursts[bursts.Count - 1];
            ParryKit.StartsRightAfter(at, last);
            ParryKit.Lasts(0.3, last);
            ParryKit.Level(NativeLow, NativeHigh, Assert.Single(ParryKit.On(rig, at, 10.0)));
            ParryKit.SilentFrom(rig, last.End);
        }

        [Fact]
        public void PassThroughDisabled_NoGameRumbleAroundAParry_AtAll()
        {
            var control = new TestRig();
            ParryKit.RunTo(control, 0.30);
            ParryKit.SendAt(control, 0.50, HapticEvent.ParryPerfect(1));
            ParryKit.RunTo(control, 1.00);
            control.Run(2.5);

            var rig = new TestRig();
            rig.Settings.Native.PassThrough = false;
            ParryKit.SendAt(rig, 0.30, Native(1.0f));
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryPerfect(1));
            ParryKit.SendAt(rig, 1.00, Native(1.0f));
            rig.Run(2.5);

            ParryKit.SameRumble(control, rig);
            Assert.Equal(new[] { "pass-through disabled", "pass-through disabled" }, ParryKit.Statuses(rig, HapticEventKind.NativeRumble));
        }

        [Fact]
        public void HitWithTheGamesOwnRumbleAndDamage_ThenALatePress_OnlyTheDoublePulseIsFeltAfterThePress()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100f, 100f));
            ParryKit.RunTo(rig, 0.5);
            // One hit, as a game reports it: its own rumble, the contact, the health lost (10%).
            rig.Send(HapticEvent.NativeRumble(0.6f, 0.6f, 0.4f));
            rig.Send(HapticEvent.ParryableImpact(9, Clean));
            rig.Send(HapticEvent.Damage(10f, 90f, 100f, 9));
            ParryKit.SendAt(rig, 0.58, HapticEvent.ParryPressed());
            rig.Run(2.5);

            // The game's rumble for the hit was replaced by the mod's damage impact at once (0.50 / 0.275, fading)...
            Assert.Equal(new[] { "start", "end: replaced by Damage" }, ParryKit.Texts(rig, EffectKind.Native));
            List<OutputCall> before = ParryKit.On(rig, 0.5, 0.58);
            Assert.NotEmpty(before);
            Assert.All(before, c =>
            {
                Assert.True(c.A <= 0.50f + ParryKit.LevelTolerance, "above the damage impact: " + c);
                Assert.True(c.B <= 0.275f + ParryKit.LevelTolerance, "the game's rumble leaked into the damage impact: " + c);
            });

            // ...and the damage impact by the double pulse: on, off, on, off, and nothing more.
            List<OutputCall> after = ParryKit.After(rig, 0.58);
            Assert.True(after.Count >= 4, ParryKit.Dump(rig));
            ParryKit.Level(0.15f, 0.85f, after[0]);
            ParryKit.Off(after[1]);
            ParryKit.Level(0.15f, 0.85f, after[2]);
            ParryKit.Off(after[3]);
            Assert.All(after.Skip(4), ParryKit.Off);
            ParryKit.About(0.040, after[1].Time - after[0].Time);
            ParryKit.About(0.080, after[2].Time - after[1].Time);
            ParryKit.About(0.040, after[3].Time - after[2].Time);
            Assert.Equal(new[] { "start", "end: replaced by ParryLate" }, ParryKit.Texts(rig, EffectKind.Damage));
        }

        [Theory]
        [InlineData(80, false)]    // press inside Native.ReplaceWindowMs (120): the game's rumble belongs to the same event and goes
        [InlineData(150, true)]    // later press: the game's rumble only gives way while the double pulse lasts
        public void HitWithTheGamesOwnRumbleOnly_ThenALatePress_TheDoublePulseIsNeverMixedWithIt(int pressAfterMs, bool gameRumbleResumes)
        {
            const float gameLevel = 0.6f;
            double press = 0.5 + pressAfterMs / 1000.0;
            var rig = new TestRig();
            ParryKit.RunTo(rig, 0.5);
            rig.Send(HapticEvent.NativeRumble(gameLevel, gameLevel, 0.4f));
            rig.Send(HapticEvent.ParryableImpact(9, Clean));
            ParryKit.SendAt(rig, press, HapticEvent.ParryPressed());
            rig.Run(2.5);

            Assert.Equal(new[] { "ok" }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
            List<OutputCall> after = ParryKit.After(rig, press);
            Assert.True(after.Count >= 4, ParryKit.Dump(rig));
            ParryKit.Level(0.15f, 0.85f, after[0]);
            ParryKit.Off(after[1]);
            ParryKit.Level(0.15f, 0.85f, after[2]);
            Assert.InRange(after[0].Time, press, press + Frame + Slack);
            ParryKit.About(0.040, after[1].Time - after[0].Time);
            ParryKit.About(0.080, after[2].Time - after[1].Time);
            ParryKit.About(0.040, after[3].Time - after[2].Time);
            if (gameRumbleResumes)
            {
                // What is left of the game's 400 ms comes back after the second pulse and ends on its own time (0.90).
                ParryKit.Level(gameLevel, gameLevel, after[3]);
                ParryKit.Off(after[4]);
                Assert.InRange(after[4].Time, 0.90 - Slack, 0.90 + Frame + Slack);
                Assert.All(after.Skip(5), ParryKit.Off);
                Assert.Equal(new[] { "start", "end: finished" }, ParryKit.Texts(rig, EffectKind.Native));
            }
            else
            {
                Assert.All(after.Skip(3), ParryKit.Off);
                Assert.Equal(new[] { "start", "end: replaced by ParryLate" }, ParryKit.Texts(rig, EffectKind.Native));
            }

            // One emitter: every command is the game's level or the pulse's level, never the two together.
            Assert.All(ParryKit.On(rig), c => Assert.True(
                ParryKit.IsLevel(c, gameLevel, gameLevel) || ParryKit.IsLevel(c, 0.15f, 0.85f),
                "neither the game's rumble nor the late pulse: " + c));
            Assert.False(rig.Output.IsRumbling);
        }
    }

    // ====================================================================== parries in the demonstration

    public class ParryDemoTests
    {
        private const double Frame = ParryKit.Frame;
        private const double Slack = ParryKit.Slack;
        private const ImpactFlags Clean = ParryKit.Clean;

        /// <summary>Plays one step of the demonstration on its own, from its start to one second after its end.</summary>
        private static TestRig PlayStep(string id, out DemoStep step)
        {
            var rig = new TestRig();
            var demo = new HapticDemo(rig.Engine, rig.Clock);
            int index = -1;
            for (int i = 0; i < demo.Steps.Count; i++)
            {
                if (demo.Steps[i].Id == id) index = i;
            }
            Assert.True(index >= 0, "the demonstration has no step called " + id);
            step = demo.Steps[index];

            Assert.True(demo.StartSingle(index));
            Assert.True(rig.Engine.IsDemoActive);
            rig.EveryFrame = _ => demo.Tick();
            rig.Run(step.LeadSeconds + step.PlaySeconds + 1.0);
            rig.EveryFrame = null;

            Assert.False(demo.IsRunning);
            Assert.False(rig.Engine.IsDemoActive);
            Assert.True(rig.Output.IsNeutral);
            ParryKit.NoErrors(rig);
            return rig;
        }

        [Fact]
        public void DemoStep_PerfectParry_IsThreeShortDryPulses()
        {
            TestRig rig = PlayStep("parry-perfect", out DemoStep step);

            var bursts = rig.RumbleBursts();
            Assert.Equal(3, bursts.Count);
            // Nothing is felt while the name of the step is on screen.
            Assert.InRange(bursts[0].Start, step.LeadSeconds - Slack, step.LeadSeconds + 2 * Frame + Slack);
            for (int i = 0; i < 3; i++)
            {
                ParryKit.Lasts(0.045, bursts[i]);
                if (i > 0) Assert.True(bursts[i].Start - bursts[i - 1].End >= 0.5, "the three pulses should be shown well apart");
            }
            List<OutputCall> on = ParryKit.On(rig);
            Assert.Equal(3, on.Count);
            Assert.All(on, c => ParryKit.Level(0.30f, 0.90f, c));
            Assert.Equal(3, ParryKit.Starts(rig, EffectKind.ParryPerfect));
            Assert.All(rig.Effects("ParryPerfect"), r => Assert.True(r.Sim, "a demo effect must be marked as simulated in the log"));
        }

        [Fact]
        public void DemoStep_ImpreciseParry_IsThreeLongTexturedVibrations()
        {
            TestRig rig = PlayStep("parry-imprecise", out DemoStep step);

            var bursts = rig.RumbleBursts();
            Assert.Equal(3, bursts.Count);
            Assert.InRange(bursts[0].Start, step.LeadSeconds - Slack, step.LeadSeconds + 2 * Frame + Slack);
            for (int i = 0; i < 3; i++)
            {
                ParryKit.Lasts(0.230, bursts[i]);
                if (i > 0) Assert.True(bursts[i].Start - bursts[i - 1].End >= 0.5, "the three vibrations should be shown well apart");
                List<OutputCall> on = ParryKit.On(rig, bursts[i].Start - 2 * Slack, bursts[i].End);
                Assert.True(on.Count >= 5, "expected the texture to be visible in vibration " + i);
                ParryKit.Level(0.60f, 0.20f, on[0]);
                ParryKit.Level(0.18f, 0.06f, on[1]);
                ParryKit.Level(0.60f, 0.20f, on[2]);
            }
            Assert.All(rig.Effects("ParryImprecise"), r => Assert.True(r.Sim));
        }

        [Fact]
        public void DemoStep_LateAttempt_IsTwoDoublePulses()
        {
            TestRig rig = PlayStep("parry-late", out DemoStep step);

            var bursts = rig.RumbleBursts();
            Assert.Equal(4, bursts.Count);
            Assert.True(bursts[0].Start >= step.LeadSeconds - Slack, "felt during the lead");
            Assert.All(bursts, b => ParryKit.Lasts(0.040, b));
            ParryKit.About(0.080, bursts[1].Start - bursts[0].End);
            ParryKit.About(0.080, bursts[3].Start - bursts[2].End);
            Assert.True(bursts[2].Start - bursts[1].End >= 0.5, "the two attempts should be shown well apart");
            List<OutputCall> on = ParryKit.On(rig);
            Assert.Equal(4, on.Count);
            Assert.All(on, c => ParryKit.Level(0.15f, 0.85f, c));
            Assert.Equal(2, ParryKit.Starts(rig, EffectKind.ParryLate));
            Assert.All(rig.Effects("ParryLate"), r => Assert.True(r.Sim));
            // The simulated health of the step never became real: no lightbar, no damage.
            Assert.DoesNotContain(rig.Output.Calls, c => c.Kind != OutputCallKind.Rumble);
        }

        [Theory]
        [InlineData("parry-perfect")]
        [InlineData("parry-imprecise")]
        [InlineData("parry-late")]
        public void DemoStep_PlaysExactlyWhatTheSameRealEventsWouldPlay(string id)
        {
            TestRig demo = PlayStep(id, out DemoStep step);
            List<HapticLogRecord> recorded = demo.Log.Records
                .Where(r => r.Type == HapticLogRecord.TypeEvent && r.Name != "DemoBegin" && r.Name != "DemoEnd")
                .ToList();
            Assert.NotEmpty(recorded);
            Assert.All(recorded, r => Assert.True(r.Sim));
            Assert.All(recorded, r => Assert.Equal("ok", r.Status));

            // The same events, at the same simulated times, sent as real game events to another engine.
            var real = new TestRig();
            int next = 0;
            real.EveryFrame = now =>
            {
                while (next < recorded.Count && recorded[next].T <= now)
                {
                    Assert.True(HapticReplay.TryToEvent(recorded[next], out HapticEvent e));
                    e.Simulated = false;
                    real.Send(e);
                    next++;
                }
            };
            real.Run(step.LeadSeconds + step.PlaySeconds + 1.0);
            Assert.Equal(recorded.Count, next);

            // Same generators, same output path: command for command the same rumble.
            Assert.NotEmpty(ParryKit.On(demo));
            ParryKit.SameRumble(real, demo);
        }

        [Fact]
        public void SimulatedParryEvents_WithoutADemoRunning_AreIgnored()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryPerfect(1).AsSimulated());
            ParryKit.SendAt(rig, 0.60, HapticEvent.ParryImprecise(2).AsSimulated());
            ParryKit.SendAt(rig, 0.70, HapticEvent.ParryLate(3).AsSimulated());
            ParryKit.SendAt(rig, 0.80, HapticEvent.ParryableImpact(4, Clean).AsSimulated());
            ParryKit.SendAt(rig, 0.88, HapticEvent.ParryPressed().AsSimulated());
            // A simulated impact is no evidence for a real press either.
            ParryKit.SendAt(rig, 0.90, HapticEvent.ParryPressed());
            rig.Run(1.5);

            Assert.Empty(ParryKit.On(rig));
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeEffect);
            string[] statuses = rig.Log.Records.Where(r => r.Type == HapticLogRecord.TypeEvent).Select(r => r.Status ?? "").ToArray();
            Assert.Equal(
                new[] { "no demo running", "no demo running", "no demo running", "no demo running", "no demo running", "no candidate" },
                statuses);
        }

        [Fact]
        public void RealParryEvents_WhileADemoRuns_AreIgnored()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.DemoBegin());
            Assert.True(rig.Engine.IsDemoActive);
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryPerfect(1));
            ParryKit.SendAt(rig, 0.60, HapticEvent.ParryImprecise(2));
            ParryKit.SendAt(rig, 0.70, HapticEvent.ParryLate(3));
            ParryKit.SendAt(rig, 0.80, HapticEvent.ParryableImpact(4, Clean));
            ParryKit.SendAt(rig, 0.88, HapticEvent.ParryPressed());
            rig.Run(1.5);

            Assert.Empty(ParryKit.On(rig));
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeEffect);
            string[] statuses = rig.Log.Records
                .Where(r => r.Type == HapticLogRecord.TypeEvent && r.Name != "DemoBegin")
                .Select(r => r.Status ?? "").ToArray();
            Assert.Equal(5, statuses.Length);
            Assert.All(statuses, s => Assert.Equal("demo running", s));
        }

        [Theory]
        [InlineData(true)]     // the impact is a real one, seen while the demo runs
        [InlineData(false)]    // the impact is a simulated one of the demo itself
        public void ImpactSeenDuringADemo_IsNoEvidenceForARealPressAfterIt(bool realImpact)
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.40, HapticEvent.DemoBegin());
            HapticEvent impact = HapticEvent.ParryableImpact(9, Clean);
            ParryKit.SendAt(rig, 0.50, realImpact ? impact : impact.AsSimulated());
            ParryKit.SendAt(rig, 0.52, HapticEvent.DemoEnd());
            ParryKit.SendAt(rig, 0.58, HapticEvent.ParryPressed());
            rig.Run(1.5);

            Assert.Equal(new[] { realImpact ? "demo running" : "ok" }, ParryKit.Statuses(rig, HapticEventKind.ParryableImpact));
            Assert.Equal(new[] { "no candidate" }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
            Assert.Empty(ParryKit.On(rig));
            Assert.Empty(rig.Effects("ParryLate"));
        }

        [Theory]
        [InlineData(false)]    // the press is a real one, right after the demo
        [InlineData(true)]     // the press is a simulated one, inside the demo
        public void RealImpactBeforeADemo_IsForgottenByIt(bool pressInsideTheDemo)
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryableImpact(9, Clean));
            ParryKit.SendAt(rig, 0.52, HapticEvent.DemoBegin());
            if (pressInsideTheDemo)
            {
                ParryKit.SendAt(rig, 0.58, HapticEvent.ParryPressed().AsSimulated());
                ParryKit.SendAt(rig, 0.80, HapticEvent.DemoEnd());
            }
            else
            {
                ParryKit.SendAt(rig, 0.55, HapticEvent.DemoEnd());
                ParryKit.SendAt(rig, 0.60, HapticEvent.ParryPressed());
            }
            rig.Run(1.5);

            Assert.Equal(new[] { "ok" }, ParryKit.Statuses(rig, HapticEventKind.ParryableImpact));
            Assert.Equal(new[] { "no candidate" }, ParryKit.Statuses(rig, HapticEventKind.ParryPressed));
            Assert.Empty(ParryKit.On(rig));
            Assert.Empty(rig.Effects("ParryLate"));
        }

        [Fact]
        public void SimulatedImpactAndPress_InsideADemo_GiveTheSameDoublePulse()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.40, HapticEvent.DemoBegin());
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryableImpact(9, Clean).AsSimulated());
            ParryKit.SendAt(rig, 0.58, HapticEvent.ParryPressed().AsSimulated());
            ParryKit.SendAt(rig, 1.00, HapticEvent.DemoEnd());
            rig.Run(1.5);

            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            ParryKit.StartsRightAfter(0.58, bursts[0]);
            ParryKit.Lasts(0.040, bursts[0]);
            ParryKit.About(0.080, bursts[1].Start - bursts[0].End);
            ParryKit.Lasts(0.040, bursts[1]);
            Assert.All(ParryKit.On(rig), c => ParryKit.Level(0.15f, 0.85f, c));
            Assert.Equal(new[] { "start", "end: finished" }, ParryKit.Texts(rig, EffectKind.ParryLate));
            Assert.All(rig.Effects("ParryLate"), r => Assert.True(r.Sim));
            Assert.False(rig.Engine.IsDemoActive);
        }

        [Fact]
        public void EndingTheDemo_CutsAParryEffectAtOnce()
        {
            var rig = new TestRig();
            ParryKit.SendAt(rig, 0.40, HapticEvent.DemoBegin());
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryImprecise(1).AsSimulated());
            ParryKit.RunTo(rig, 0.55);
            Assert.True(rig.Output.IsRumbling);

            rig.Send(HapticEvent.DemoEnd());
            Assert.False(rig.Output.IsRumbling);
            rig.Run(1.5);

            var burst = Assert.Single(rig.RumbleBursts());
            Assert.Equal(0.55, burst.End, 6);
            ParryKit.SilentFrom(rig, 0.55 + Slack);
        }
    }

    // ====================================================================== parries from a recorded log

    public class ParryReplayTests
    {
        private const double Frame = ParryKit.Frame;
        private const double Slack = ParryKit.Slack;

        /// <summary>
        /// A short session: both parries, a late attempt found by the heuristic (with the damage of that hit),
        /// a hit that is no evidence followed by a press, and a late attempt the adapter reported itself.
        /// </summary>
        private static TestRig Record()
        {
            var rig = new TestRig();
            rig.Engine.WriteSessionHeader("parry-tests", "0.0.0");
            rig.Send(HapticEvent.Health(1000f, 1000f));
            ParryKit.SendAt(rig, 0.50, HapticEvent.ParryPerfect(1));
            ParryKit.SendAt(rig, 1.00, HapticEvent.ParryImprecise(2));
            ParryKit.SendAt(rig, 1.50, HapticEvent.ParryableImpact(3, ParryKit.Clean));
            rig.Send(HapticEvent.Damage(100f, 900f, 1000f, 3));
            ParryKit.SendAt(rig, 1.58, HapticEvent.ParryPressed());
            ParryKit.SendAt(rig, 2.50, HapticEvent.ParryableImpact(4, ImpactFlags.Parryable));
            rig.Send(HapticEvent.Damage(100f, 800f, 1000f, 4));
            ParryKit.SendAt(rig, 2.58, HapticEvent.ParryPressed());
            ParryKit.SendAt(rig, 3.50, HapticEvent.ParryLate(5));
            rig.Run(1.5);
            return rig;
        }

        private static List<string> Lines(TestRig rig)
        {
            return rig.Log.Records.Select(r => r.ToJson()).ToList();
        }

        /// <summary>What the engine decided about each event.</summary>
        private static string[] Decisions(IEnumerable<HapticLogRecord> log)
        {
            return log.Where(r => r.Type == HapticLogRecord.TypeEvent).Select(r => r.Name + ": " + r.Status).ToArray();
        }

        /// <summary>The effects the engine chose, started and ended.</summary>
        private static string[] Chosen(IEnumerable<HapticLogRecord> log)
        {
            return log.Where(r => r.Type == HapticLogRecord.TypeEffect).Select(r => r.Name + ": " + r.Text).ToArray();
        }

        [Fact]
        public void RecordedParrySession_HasTheExpectedDecisions()
        {
            TestRig live = Record();

            Assert.Equal(
                new[]
                {
                    "Health: ok",
                    "ParryPerfect: ok",
                    "ParryImprecise: ok",
                    "ParryableImpact: ok",
                    "Damage: ok",
                    "ParryPressed: ok",
                    "ParryableImpact: discarded: wrong facing",
                    "Damage: ok",
                    "ParryPressed: no candidate",
                    "ParryLate: ok",
                },
                Decisions(live.Log.Records));
            Assert.Equal(
                new[]
                {
                    "ParryPerfect: start", "ParryPerfect: end: finished",
                    "ParryImprecise: start", "ParryImprecise: end: finished",
                    "Damage: start", "Damage: end: replaced by ParryLate",
                    "ParryLate: start", "ParryLate: end: finished",
                    "Damage: start", "Damage: end: finished",
                    "ParryLate: start", "ParryLate: end: finished",
                },
                Chosen(live.Log.Records));
            // Perfect, imprecise, damage running into the first late pulse, second late pulse, damage, two late pulses.
            Assert.Equal(7, live.RumbleBursts().Count);
            ParryKit.NoErrors(live);
        }

        [Fact]
        public void RecordedParrySession_ReplaysToTheSameDecisionsEffectsAndPulses()
        {
            TestRig live = Record();
            ReplayResult replay = HapticReplay.Run(Lines(live));

            Assert.Equal(10, replay.EventsReplayed);
            Assert.Equal(0, replay.LinesIgnored);
            Assert.True(replay.EndedNeutral);
            Assert.DoesNotContain(replay.Log, r => r.Type == HapticLogRecord.TypeError);
            Assert.Equal(Decisions(live.Log.Records), Decisions(replay.Log));
            Assert.Equal(Chosen(live.Log.Records), Chosen(replay.Log));

            // The same pulses, give or take one frame (the replay runs on its own 120 fps grid).
            var expected = live.RumbleBursts();
            var actual = ParryKit.Bursts(replay.Calls);
            Assert.Equal(expected.Count, actual.Count);
            for (int i = 0; i < expected.Count; i++)
            {
                Assert.InRange(actual[i].Start, expected[i].Start - Frame - Slack, expected[i].Start + Frame + Slack);
                Assert.InRange(actual[i].End, expected[i].End - Frame - Slack, expected[i].End + Frame + Slack);
            }
            // And never more than the strongest single effect of the session on either motor.
            Assert.All(replay.Calls, c =>
            {
                Assert.Equal(OutputCallKind.Rumble, c.Kind);
                Assert.True(c.A <= 0.60f + ParryKit.LevelTolerance, "low motor above any single effect: " + c);
                Assert.True(c.B <= 0.90f + ParryKit.LevelTolerance, "high motor above any single effect: " + c);
            });
        }

        [Fact]
        public void RecordedParrySession_ReplayedWithOtherSettings_FollowsTheNewSettings()
        {
            TestRig live = Record();
            var tuned = new HapticSettings();
            tuned.ParryLate.HeuristicEnabled = false;
            tuned.ParryPerfect.DurationMs = 100;
            ReplayResult replay = HapticReplay.Run(Lines(live), tuned);

            Assert.Equal(10, replay.EventsReplayed);
            string[] decisions = Decisions(replay.Log);
            Assert.Equal(2, decisions.Count(d => d == "ParryableImpact: late heuristic disabled"));
            Assert.Equal(2, decisions.Count(d => d == "ParryPressed: late heuristic disabled"));

            // Only the late attempt the adapter reported itself is left, and both hits keep their ordinary impact, whole.
            string[] chosen = Chosen(replay.Log);
            Assert.Equal(1, chosen.Count(c => c == "ParryLate: start"));
            Assert.Equal(2, chosen.Count(c => c == "Damage: end: finished"));
            Assert.DoesNotContain("Damage: end: replaced by ParryLate", chosen);

            var bursts = ParryKit.Bursts(replay.Calls);
            Assert.Equal(6, bursts.Count);
            ParryKit.Lasts(0.100, bursts[0]);    // the perfect pulse, retuned
            ParryKit.Lasts(0.230, bursts[1]);
            ParryKit.Lasts(0.180, bursts[2]);    // 10% of the health
            ParryKit.Lasts(0.180, bursts[3]);
            ParryKit.Lasts(0.040, bursts[4]);
            ParryKit.Lasts(0.040, bursts[5]);
            Assert.True(replay.EndedNeutral);
        }

        [Fact]
        public void Replay_OfTheSameLog_IsDeterministic()
        {
            List<string> first = Lines(Record());
            List<string> second = Lines(Record());
            Assert.Equal(first, second);

            ReplayResult a = HapticReplay.Run(first);
            ReplayResult b = HapticReplay.Run(first);
            Assert.NotEmpty(a.Calls);
            Assert.Equal(
                string.Join("\n", a.Calls.Select(c => c.ToString())),
                string.Join("\n", b.Calls.Select(c => c.ToString())));
        }
    }
}
