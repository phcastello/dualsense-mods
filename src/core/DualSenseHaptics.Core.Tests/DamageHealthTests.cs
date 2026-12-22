using System;
using System.Collections.Generic;
using System.Linq;
using DualSenseHaptics.Core;
using Xunit;
using static DualSenseHaptics.Core.Tests.DamageHealthRig;

namespace DualSenseHaptics.Core.Tests
{
    /// <summary>
    /// Helpers shared by the damage / health / low-health tests of this file only (imported with "using static").
    /// Deliberately plain static methods, not extension methods on TestRig: same-named extensions in another
    /// test file of this namespace would make every call ambiguous.
    /// </summary>
    internal static class DamageHealthRig
    {
        public const double Frame = TestRig.Frame;

        /// <summary>The engine rounds rumble to hundredths: half a step of tolerance on expected levels.</summary>
        public const double Level = 0.0051;

        private const OutputCapabilities Everything = OutputCapabilities.Rumble | OutputCapabilities.Lightbar | OutputCapabilities.Triggers;

        /// <summary>A rig whose player is known to be at full health.</summary>
        public static TestRig Healthy(OutputCapabilities caps = Everything)
        {
            var rig = new TestRig(caps);
            rig.Send(HapticEvent.Health(100f, 100f));
            rig.Run(0.1);
            return rig;
        }

        /// <summary>Full health first, then a snapshot at <paramref name="current"/> of 100. No frame has run since.</summary>
        public static TestRig Low(float current = 20f, OutputCapabilities caps = Everything)
        {
            TestRig rig = Healthy(caps);
            rig.Send(HapticEvent.Health(current, 100f));
            return rig;
        }

        public static List<OutputCall> Lightbar(TestRig rig)
        {
            return rig.Output.CallsOf(OutputCallKind.Lightbar);
        }

        public static List<OutputCall> Restores(TestRig rig)
        {
            return rig.Output.CallsOf(OutputCallKind.LightbarRestore);
        }

        public static bool EverRumbled(TestRig rig)
        {
            return rig.Rumble.Any(c => c.A > 0f || c.B > 0f);
        }

        /// <summary>Every rumble call as (time, low, high): two rigs that felt the same have equal traces.</summary>
        public static List<(double Time, float Low, float High)> RumbleTrace(TestRig rig)
        {
            return rig.Rumble.Select(c => (c.Time, c.A, c.B)).ToList();
        }

        /// <summary>Exactly <paramref name="frames"/> frames at 120 fps.</summary>
        public static void RunFrames(TestRig rig, int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                rig.Clock.Advance(Frame);
                rig.Engine.Tick();
            }
        }

        /// <summary>One frame of an arbitrary length.</summary>
        public static void Step(TestRig rig, double seconds)
        {
            rig.Clock.Advance(seconds);
            rig.Engine.Tick();
        }

        /// <summary>The outcome the engine logged for each event of that name, in order.</summary>
        public static List<string> Statuses(TestRig rig, string eventName)
        {
            return rig.Events(eventName).Select(r => r.Status ?? "").ToList();
        }

        public static int EffectCount(TestRig rig, string effect, string text)
        {
            return rig.Effects(effect).Count(r => r.Text == text);
        }

        public static List<HapticLogRecord> Outputs(TestRig rig, string name)
        {
            return rig.Log.Records.Where(r => r.Type == HapticLogRecord.TypeOutput && r.Name == name).ToList();
        }

        public static List<HapticLogRecord> States(TestRig rig, string name)
        {
            return rig.Log.Records.Where(r => r.Type == HapticLogRecord.TypeState && r.Name == name).ToList();
        }

        public static void Near(double expected, double actual, double tolerance)
        {
            Assert.InRange(actual, expected - tolerance, expected + tolerance);
        }

        /// <summary>Durations are measured on a 120 fps grid: allow one frame.</summary>
        public static void WithinOneFrame(double expectedSeconds, double actualSeconds)
        {
            Assert.InRange(actualSeconds, expectedSeconds - Frame - 1e-6, expectedSeconds + Frame + 1e-6);
        }
    }

    // =====================================================================================
    //  EffectPatterns.Damage / DamageScale / settings limits (no engine involved)
    // =====================================================================================

    public class DamageHealthPatternTests
    {
        private static HapticSettings Defaults()
        {
            var s = Reference.Settings();
            s.Sanitize();
            return s;
        }

        [Theory]
        [InlineData(3f, 100f, 0.1f)]
        [InlineData(15f, 100f, 0.5f)]
        [InlineData(30f, 100f, 1f)]
        [InlineData(60f, 100f, 1f)]
        [InlineData(100f, 100f, 1f)]
        [InlineData(500f, 100f, 1f)]
        [InlineData(150f, 1000f, 0.5f)]
        [InlineData(0.3f, 2f, 0.5f)]
        public void DamageScale_FollowsTheFractionOfMaxHealthLost_AndSaturatesAtFullScale(float lost, float max, float expected)
        {
            DamageHealthRig.Near(expected, EffectPatterns.DamageScale(Defaults(), lost, max), 1e-4);
        }

        [Theory]
        [InlineData(0f, 100f)]
        [InlineData(-1f, 100f)]
        [InlineData(float.NaN, 100f)]
        [InlineData(float.NegativeInfinity, 100f)]
        [InlineData(10f, 0f)]
        [InlineData(10f, -5f)]
        [InlineData(10f, float.NaN)]
        [InlineData(float.NaN, float.NaN)]
        public void DamageScale_WithoutARealLossOrAKnownMax_IsZero(float lost, float max)
        {
            Assert.Equal(0f, EffectPatterns.DamageScale(Defaults(), lost, max));
        }

        [Theory]
        [InlineData(0.001f, 0.30f, 110)]   // MinIntensity / MinMs
        [InlineData(3f, 0.36f, 131)]
        [InlineData(6f, 0.42f, 152)]
        [InlineData(15f, 0.60f, 215)]
        [InlineData(24f, 0.78f, 278)]
        [InlineData(30f, 0.90f, 320)]      // MaxIntensity / MaxMs at FullScaleFraction
        [InlineData(90f, 0.90f, 320)]
        public void DamagePattern_StrengthAndLength_GrowFromTheMinimumToTheMaximum(float lost, float expectedLow, int expectedMs)
        {
            HapticSettings s = Defaults();
            RumblePattern p = EffectPatterns.Damage(s, lost, 100f);
            DamageHealthRig.Near(expectedMs / 1000.0, p.TotalSeconds, 1e-9);
            float low, high;
            Assert.True(p.Evaluate(0.0, out low, out high));
            DamageHealthRig.Near(expectedLow, low, 1e-4);
            DamageHealthRig.Near(expectedLow * s.Damage.HighRatio, high, 1e-4);
        }

        [Fact]
        public void DamagePattern_HoldsThenFadesLinearlyToZero_AndEnds()
        {
            RumblePattern p = EffectPatterns.Damage(Defaults(), 30f, 100f);
            Assert.Equal(0.320, p.TotalSeconds, 9);
            float low, high;

            // Hold: 40 % of the length at full strength.
            Assert.True(p.Evaluate(0.0, out low, out high));
            DamageHealthRig.Near(0.90, low, 1e-4);
            DamageHealthRig.Near(0.495, high, 1e-4);
            Assert.True(p.Evaluate(0.127, out low, out high));
            DamageHealthRig.Near(0.90, low, 1e-4);

            // Fade: linear from the end of the hold (128 ms) to the end (320 ms).
            Assert.True(p.Evaluate(0.128 + 0.096, out low, out high));
            DamageHealthRig.Near(0.45, low, 1e-3);
            DamageHealthRig.Near(0.2475, high, 1e-3);
            Assert.True(p.Evaluate(0.3199, out low, out high));
            Assert.InRange(low, 0f, 0.005f);

            // Never rises again.
            float previous = float.MaxValue;
            for (int ms = 0; ms < 320; ms++)
            {
                Assert.True(p.Evaluate(ms / 1000.0, out low, out high));
                Assert.True(low <= previous + 1e-6f, "the impact must never get stronger again at " + ms + " ms");
                Assert.True(high <= low + 1e-6f);
                previous = low;
            }

            // Guaranteed end.
            Assert.False(p.Evaluate(0.320, out low, out high));
            Assert.Equal(0f, low);
            Assert.Equal(0f, high);
            Assert.False(p.Evaluate(5.0, out low, out high));
            Assert.Equal(0f, low);
            Assert.Equal(0f, high);
        }

        [Fact]
        public void DamagePattern_BeyondFullScale_IsIdenticalToFullScale()
        {
            HapticSettings s = Defaults();
            RumblePattern full = EffectPatterns.Damage(s, 30f, 100f);
            RumblePattern huge = EffectPatterns.Damage(s, 95f, 100f);
            Assert.Equal(full.TotalSeconds, huge.TotalSeconds);
            for (int ms = 0; ms <= 330; ms += 5)
            {
                float l1, h1, l2, h2;
                bool a = full.Evaluate(ms / 1000.0, out l1, out h1);
                bool b = huge.Evaluate(ms / 1000.0, out l2, out h2);
                Assert.Equal(a, b);
                Assert.Equal(l1, l2);
                Assert.Equal(h1, h2);
            }
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(0.25f)]
        [InlineData(1f)]
        public void DamagePattern_HighMotor_IsTheLowMotorTimesHighRatio(float ratio)
        {
            HapticSettings s = Defaults();
            s.Damage.HighRatio = ratio;
            s.Sanitize();
            RumblePattern p = EffectPatterns.Damage(s, 20f, 100f);
            foreach (double t in new[] { 0.0, 0.05, 0.12, 0.2 })
            {
                float low, high;
                Assert.True(p.Evaluate(t, out low, out high));
                Assert.True(low > 0f);
                DamageHealthRig.Near(low * ratio, high, 1e-5);
            }
        }

        [Fact]
        public void DamagePattern_FollowsCustomScaleAndLimits()
        {
            HapticSettings s = Defaults();
            s.Damage.FullScaleFraction = 0.5f;
            s.Damage.MinIntensity = 0.10f;
            s.Damage.MaxIntensity = 0.50f;
            s.Damage.MinMs = 50;
            s.Damage.MaxMs = 100;
            s.Sanitize();
            float low, high;

            // Half of the (now 50 %) full scale.
            DamageHealthRig.Near(0.5, EffectPatterns.DamageScale(s, 25f, 100f), 1e-5);
            RumblePattern half = EffectPatterns.Damage(s, 25f, 100f);
            Assert.Equal(0.075, half.TotalSeconds, 9);
            Assert.True(half.Evaluate(0.0, out low, out high));
            DamageHealthRig.Near(0.30, low, 1e-4);

            // 30 % used to be the strongest hit; it no longer is.
            Assert.True(EffectPatterns.DamageScale(s, 30f, 100f) < 1f);

            RumblePattern smallest = EffectPatterns.Damage(s, 0.0001f, 100f);
            Assert.Equal(0.050, smallest.TotalSeconds, 9);
            Assert.True(smallest.Evaluate(0.0, out low, out high));
            DamageHealthRig.Near(0.10, low, 1e-4);

            RumblePattern strongest = EffectPatterns.Damage(s, 1000f, 100f);
            Assert.Equal(0.100, strongest.TotalSeconds, 9);
            Assert.True(strongest.Evaluate(0.0, out low, out high));
            DamageHealthRig.Near(0.50, low, 1e-4);
        }

        [Fact]
        public void DamagePattern_IsNeverLongerThanMaxEffectMs()
        {
            // Sanitized: the damage limit itself is pulled down.
            HapticSettings s = Defaults();
            s.MaxEffectMs = 200;
            s.Sanitize();
            Assert.Equal(200, s.Damage.MaxMs);
            Assert.Equal(0.200, EffectPatterns.Damage(s, 100f, 100f).TotalSeconds, 9);

            // Not sanitized yet (fields edited live): the pattern is still capped.
            HapticSettings raw = Defaults();
            raw.MaxEffectMs = 200;
            Assert.Equal(320, raw.Damage.MaxMs);
            Assert.Equal(0.200, EffectPatterns.Damage(raw, 100f, 100f).TotalSeconds, 9);
        }

        [Fact]
        public void DamageSettings_Sanitize_ClampsEveryValueIntoASafeRange()
        {
            var s = Reference.Settings();
            s.Damage.MinIntensity = -1f;
            s.Damage.MaxIntensity = 5f;
            s.Damage.MinMs = 1;
            s.Damage.MaxMs = 999999;
            s.Damage.FullScaleFraction = 0f;
            s.Damage.HighRatio = 3f;
            s.Damage.CombineWindowMs = -5;
            s.Sanitize();
            Assert.Equal(0f, s.Damage.MinIntensity);
            Assert.Equal(1f, s.Damage.MaxIntensity);
            Assert.Equal(20, s.Damage.MinMs);
            Assert.Equal(s.MaxEffectMs, s.Damage.MaxMs);
            Assert.Equal(0.01f, s.Damage.FullScaleFraction);
            Assert.Equal(1f, s.Damage.HighRatio);
            Assert.Equal(0, s.Damage.CombineWindowMs);

            // Inverted ranges: the maximum is never below the minimum.
            s.Damage.MinIntensity = 0.8f;
            s.Damage.MaxIntensity = 0.2f;
            s.Damage.MinMs = 300;
            s.Damage.MaxMs = 100;
            s.Damage.FullScaleFraction = 7f;
            s.Damage.CombineWindowMs = 999999;
            s.Sanitize();
            Assert.Equal(0.8f, s.Damage.MinIntensity);
            Assert.Equal(0.8f, s.Damage.MaxIntensity);
            Assert.Equal(300, s.Damage.MinMs);
            Assert.Equal(300, s.Damage.MaxMs);
            Assert.Equal(1f, s.Damage.FullScaleFraction);
            Assert.Equal(1000, s.Damage.CombineWindowMs);

            // NaN never survives.
            s.Damage.MinIntensity = float.NaN;
            s.Damage.MaxIntensity = float.NaN;
            s.Damage.FullScaleFraction = float.NaN;
            s.Damage.HighRatio = float.NaN;
            s.Sanitize();
            Assert.False(float.IsNaN(s.Damage.MinIntensity));
            Assert.False(float.IsNaN(s.Damage.MaxIntensity));
            Assert.False(float.IsNaN(s.Damage.HighRatio));
            Assert.True(s.Damage.FullScaleFraction > 0f);
            Assert.True(s.Damage.MaxIntensity >= s.Damage.MinIntensity);
        }

        [Fact]
        public void LowHealthSettings_Sanitize_ClampsEveryValueIntoASafeRange()
        {
            var s = Reference.Settings();
            Assert.Equal(0.25f, s.LowHealth.EnterFraction);
            Assert.Equal(0.30f, s.LowHealth.ExitFraction);
            Assert.True(s.LowHealth.Enabled);
            Assert.Equal(255, s.LowHealth.Red);
            Assert.Equal(0, s.LowHealth.Green);
            Assert.Equal(0, s.LowHealth.Blue);

            s.LowHealth.EnterFraction = 0f;
            s.LowHealth.ExitFraction = -3f;
            s.LowHealth.BeatsPerMinute = 5f;
            s.LowHealth.Red = 999;
            s.LowHealth.Green = -4;
            s.LowHealth.Blue = 256;
            s.LowHealth.FloorBrightness = 5f;
            s.LowHealth.UpdateHz = 0;
            s.Sanitize();
            Assert.Equal(0.01f, s.LowHealth.EnterFraction);
            Assert.Equal(0.01f, s.LowHealth.ExitFraction);   // never below the enter fraction
            Assert.Equal(30f, s.LowHealth.BeatsPerMinute);
            Assert.Equal(255, s.LowHealth.Red);
            Assert.Equal(0, s.LowHealth.Green);
            Assert.Equal(255, s.LowHealth.Blue);
            Assert.Equal(0.9f, s.LowHealth.FloorBrightness);
            Assert.Equal(5, s.LowHealth.UpdateHz);

            s.LowHealth.EnterFraction = 2f;
            s.LowHealth.ExitFraction = 9f;
            s.LowHealth.BeatsPerMinute = 999f;
            s.LowHealth.FloorBrightness = -1f;
            s.LowHealth.UpdateHz = 1000;
            s.Sanitize();
            Assert.Equal(0.95f, s.LowHealth.EnterFraction);
            Assert.Equal(1f, s.LowHealth.ExitFraction);
            Assert.Equal(180f, s.LowHealth.BeatsPerMinute);
            Assert.Equal(0f, s.LowHealth.FloorBrightness);
            Assert.Equal(60, s.LowHealth.UpdateHz);

            s.LowHealth.EnterFraction = float.NaN;
            s.LowHealth.ExitFraction = float.NaN;
            s.LowHealth.BeatsPerMinute = float.NaN;
            s.LowHealth.FloorBrightness = float.NaN;
            s.Sanitize();
            Assert.InRange(s.LowHealth.EnterFraction, 0.01f, 0.95f);
            Assert.InRange(s.LowHealth.ExitFraction, s.LowHealth.EnterFraction, 1f);
            Assert.InRange(s.LowHealth.BeatsPerMinute, 30f, 180f);
            Assert.InRange(s.LowHealth.FloorBrightness, 0f, 0.9f);
        }
    }

    // =====================================================================================
    //  Heartbeat.Evaluate (brightness envelope of the low-health lightbar)
    // =====================================================================================

    public class DamageHealthHeartbeatTests
    {
        private const float Floor = 0.04f;

        [Fact]
        public void Heartbeat_StartsAtTheFloor_AndReachesFullBrightnessQuickly()
        {
            DamageHealthRig.Near(Floor, Heartbeat.Evaluate(0.0, 75f, Floor), 1e-6);

            float peak = 0f;
            double peakAt = 0.0;
            for (int i = 0; i <= 200; i++)
            {
                double t = i * 0.0005;
                float v = Heartbeat.Evaluate(t, 75f, Floor);
                if (v > peak) { peak = v; peakAt = t; }
            }
            DamageHealthRig.Near(1.0, peak, 1e-4);
            Assert.InRange(peakAt, 0.01, 0.08);
        }

        [Theory]
        [InlineData(75f)]
        [InlineData(60f)]
        [InlineData(40f)]
        [InlineData(120f)]
        [InlineData(180f)]
        public void Heartbeat_HasTwoBeatsPerPeriod_TheSecondWeaker_ThenRest(float bpm)
        {
            double period = 60.0 / bpm;
            const double dt = 0.00025;
            int n = (int)Math.Floor((period - 0.001) / dt);
            var v = new float[n];
            for (int i = 0; i < n; i++) v[i] = Heartbeat.Evaluate(i * dt, bpm, Floor);

            // Local maxima: places where the brightness stops rising.
            var peaks = new List<int>();
            for (int i = 1; i < n - 1; i++)
            {
                if (v[i] > v[i - 1] && v[i] >= v[i + 1]) peaks.Add(i);
            }
            Assert.Equal(2, peaks.Count);

            float first = v[peaks[0]];
            float second = v[peaks[1]];
            Assert.InRange(first, 0.97f, 1f);
            Assert.True(second < first - 0.15f, "the second beat must be clearly weaker than the first");
            Assert.True(second > Floor + 0.3f, "the second beat must still be clearly visible");

            // Both beats sit in the first half of the period; the rest is the pause.
            Assert.True(peaks[1] * dt < period * 0.5);

            // Between the beats the light dips well below both.
            float dip = float.MaxValue;
            for (int i = peaks[0]; i <= peaks[1]; i++) dip = Math.Min(dip, v[i]);
            Assert.True(dip < second - 0.2f);

            // The last 30 % of the period is close to the floor.
            for (int i = (int)(0.7 * period / dt); i < n; i++)
            {
                Assert.InRange(v[i], Floor - 1e-6f, Floor + 0.1f);
            }
        }

        [Theory]
        [InlineData(75f)]
        [InlineData(60f)]
        [InlineData(100f)]
        [InlineData(150f)]
        public void Heartbeat_RepeatsExactlyWithTheBpmPeriod(float bpm)
        {
            double period = 60.0 / bpm;
            for (int i = 0; i < 40; i++)
            {
                double t = 0.0131 + i * 0.0177;
                float reference = Heartbeat.Evaluate(t, bpm, Floor);
                foreach (int beats in new[] { 1, 2, 7, 50 })
                {
                    DamageHealthRig.Near(reference, Heartbeat.Evaluate(t + beats * period, bpm, Floor), 2e-3);
                }
            }

            // ...and with no shorter one: half a period later the picture is different.
            bool differs = false;
            for (int i = 0; i < 40 && !differs; i++)
            {
                double t = 0.0131 + i * 0.0177;
                differs = Math.Abs(Heartbeat.Evaluate(t, bpm, Floor) - Heartbeat.Evaluate(t + period / 2, bpm, Floor)) > 0.2f;
            }
            Assert.True(differs);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(0.04f)]
        [InlineData(0.5f)]
        [InlineData(0.9f)]
        public void Heartbeat_StaysBetweenTheFloorAndFullBrightness(float floor)
        {
            foreach (float bpm in new[] { 30f, 75f, 180f })
            {
                float min = float.MaxValue, max = float.MinValue;
                for (int i = 0; i < 6000; i++)
                {
                    float v = Heartbeat.Evaluate(i * 0.001, bpm, floor);
                    Assert.False(float.IsNaN(v));
                    Assert.InRange(v, floor - 1e-6f, 1f);
                    min = Math.Min(min, v);
                    max = Math.Max(max, v);
                }
                DamageHealthRig.Near(floor, min, 0.02);     // it really comes back down to the floor
                Assert.True(max > 0.95f, "it really reaches (almost) full brightness");
            }
        }

        [Fact]
        public void Heartbeat_DegenerateInputs_AreHandled()
        {
            // Time before the start counts as the start.
            Assert.Equal(Heartbeat.Evaluate(0.0, 75f, Floor), Heartbeat.Evaluate(-3.0, 75f, Floor));

            // A nonsensical BPM never divides by zero.
            foreach (float bpm in new[] { 0f, -40f, 0.5f })
            {
                for (int i = 0; i < 200; i++)
                {
                    float v = Heartbeat.Evaluate(i * 0.37, bpm, Floor);
                    Assert.False(float.IsNaN(v) || float.IsInfinity(v));
                    Assert.InRange(v, Floor - 1e-6f, 1f);
                }
            }

            // The floor itself is clamped to 0..1.
            Assert.Equal(1f, Heartbeat.Evaluate(0.3, 75f, 2f));
            Assert.Equal(0f, Heartbeat.Evaluate(0.0, 75f, -1f));
            float nanFloor = Heartbeat.Evaluate(0.3, 75f, float.NaN);
            Assert.False(float.IsNaN(nanFloor));
            Assert.InRange(nanFloor, 0f, 1f);
        }
    }

    // =====================================================================================
    //  LowHealthMonitor (hysteresis)
    // =====================================================================================

    public class DamageHealthMonitorTests
    {
        private const float Enter = 0.25f;
        private const float Exit = 0.30f;

        [Fact]
        public void Monitor_StartsInactive()
        {
            Assert.False(new LowHealthMonitor().Active);
        }

        [Theory]
        [InlineData(25f, 100f, true)]
        [InlineData(24.99f, 100f, true)]
        [InlineData(25.01f, 100f, false)]
        [InlineData(26f, 100f, false)]
        [InlineData(30f, 100f, false)]
        [InlineData(100f, 100f, false)]
        [InlineData(0f, 100f, true)]
        [InlineData(1f, 4f, true)]
        [InlineData(250f, 1000f, true)]
        [InlineData(251f, 1000f, false)]
        [InlineData(0.2f, 1f, true)]
        public void Monitor_TurnsOn_AtOrBelowTheEnterFraction(float current, float max, bool expected)
        {
            var m = new LowHealthMonitor();
            bool changed = m.Update(current, max, Enter, Exit);
            Assert.Equal(expected, m.Active);
            Assert.Equal(expected, changed);
        }

        [Theory]
        [InlineData(25f, true)]
        [InlineData(27f, true)]
        [InlineData(29.99f, true)]
        [InlineData(30f, true)]
        [InlineData(30.01f, false)]
        [InlineData(31f, false)]
        [InlineData(100f, false)]
        public void Monitor_OnceOn_TurnsOffOnlyAboveTheExitFraction(float current, bool stillOn)
        {
            var m = new LowHealthMonitor();
            Assert.True(m.Update(10f, 100f, Enter, Exit));
            bool changed = m.Update(current, 100f, Enter, Exit);
            Assert.Equal(stillOn, m.Active);
            Assert.Equal(!stillOn, changed);
        }

        [Fact]
        public void Monitor_ReportsAChange_OnlyWhenTheStateFlips()
        {
            var m = new LowHealthMonitor();
            Assert.False(m.Update(80f, 100f, Enter, Exit));
            Assert.False(m.Update(27f, 100f, Enter, Exit));   // in the band, coming down: still off
            Assert.False(m.Active);
            Assert.True(m.Update(25f, 100f, Enter, Exit));
            Assert.False(m.Update(5f, 100f, Enter, Exit));
            Assert.False(m.Update(27f, 100f, Enter, Exit));   // in the band, going up: still on
            Assert.True(m.Active);
            Assert.True(m.Update(60f, 100f, Enter, Exit));
            Assert.False(m.Update(27f, 100f, Enter, Exit));   // back in the band from above: off again
            Assert.False(m.Active);
        }

        [Theory]
        [InlineData(float.NaN, 100f)]
        [InlineData(50f, float.NaN)]
        [InlineData(float.NaN, float.NaN)]
        [InlineData(50f, 0f)]
        [InlineData(5f, 0f)]
        [InlineData(50f, -100f)]
        [InlineData(5f, -100f)]
        public void Monitor_UnknownHealth_KeepsTheStateItHad(float current, float max)
        {
            var off = new LowHealthMonitor();
            Assert.False(off.Update(current, max, Enter, Exit));
            Assert.False(off.Active);

            var on = new LowHealthMonitor();
            on.Update(10f, 100f, Enter, Exit);
            Assert.False(on.Update(current, max, Enter, Exit));
            Assert.True(on.Active);
        }

        [Fact]
        public void Monitor_ExitBelowEnter_BehavesAsIfBothWereTheEnterFraction()
        {
            var m = new LowHealthMonitor();
            Assert.True(m.Update(25f, 100f, 0.25f, 0.10f));
            Assert.False(m.Update(20f, 100f, 0.25f, 0.10f));   // above the bogus exit, but still low
            Assert.True(m.Active);
            Assert.False(m.Update(25f, 100f, 0.25f, 0.10f));
            Assert.True(m.Active);
            Assert.True(m.Update(25.5f, 100f, 0.25f, 0.10f));
            Assert.False(m.Active);
        }

        [Fact]
        public void Monitor_UsesTheThresholdsOfEachCall()
        {
            var m = new LowHealthMonitor();
            Assert.False(m.Update(40f, 100f, 0.25f, 0.30f));
            Assert.True(m.Update(40f, 100f, 0.50f, 0.60f));
            Assert.False(m.Update(55f, 100f, 0.50f, 0.60f));
            Assert.True(m.Active);
            Assert.True(m.Update(55f, 100f, 0.25f, 0.30f));
            Assert.False(m.Active);
        }

        [Fact]
        public void Monitor_Reset_TurnsItOff_AndForgetsTheHysteresis()
        {
            var m = new LowHealthMonitor();
            m.Update(10f, 100f, Enter, Exit);
            Assert.True(m.Active);
            m.Reset();
            Assert.False(m.Active);
            // 27 % kept the alert on before the reset; from scratch it does not start one.
            Assert.False(m.Update(27f, 100f, Enter, Exit));
            Assert.False(m.Active);
        }
    }

    // =====================================================================================
    //  Damage impact through the engine
    // =====================================================================================

    public class DamageHealthImpactTests
    {
        private const double Frame = TestRig.Frame;

        /// <summary>Rumble trace of a healthy player receiving these events in one frame.</summary>
        private static List<(double Time, float Low, float High)> TraceOf(params HapticEvent[] sameFrame)
        {
            TestRig rig = DamageHealthRig.Healthy();
            foreach (HapticEvent e in sameFrame) rig.Send(e);
            rig.Run(1.0);
            Assert.False(rig.Output.IsRumbling);
            return RumbleTrace(rig);
        }

        [Theory]
        [InlineData(3f, 0.36f, 131)]
        [InlineData(6f, 0.42f, 152)]
        [InlineData(15f, 0.60f, 215)]
        [InlineData(24f, 0.78f, 278)]
        [InlineData(30f, 0.90f, 320)]
        public void Impact_StrengthAndLength_FollowTheHealthReallyLost(float lost, float expectedLow, int expectedMs)
        {
            TestRig rig = DamageHealthRig.Healthy();
            double t0 = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(lost, 100f - lost, 100f, 1));
            Assert.Equal(EffectKind.Damage, rig.Engine.CurrentEffect);
            rig.Run(1.0);

            var bursts = rig.RumbleBursts();
            Assert.Single(bursts);
            Assert.InRange(bursts[0].Start - t0, 0.0, Frame + 1e-9);   // felt on the very next frame
            DamageHealthRig.WithinOneFrame(expectedMs / 1000.0, bursts[0].End - t0);
            DamageHealthRig.Near(expectedLow, rig.PeakLow(t0, t0 + 1.0), DamageHealthRig.Level);
            DamageHealthRig.Near(expectedLow * 0.55, rig.PeakHigh(t0, t0 + 1.0), 0.0101);
            Assert.All(rig.Rumble, c => Assert.True(c.B <= c.A + 1e-6f));
            Assert.False(rig.Output.IsRumbling);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
        }

        [Fact]
        public void Impact_ScalesWithTheFractionOfMaxHealth_NotWithAbsoluteNumbers()
        {
            // 150 of 1000 and 0.3 of 2 are both 15 % of max health: the same impact as 15 of 100.
            var reference = TraceOf(HapticEvent.Damage(15f, 50f, 100f, 1));
            Assert.Equal(reference, TraceOf(HapticEvent.Damage(150f, 500f, 1000f, 1)));
            Assert.Equal(reference, TraceOf(HapticEvent.Damage(0.3f, 1f, 2f, 1)));
        }

        [Theory]
        [InlineData(31f)]
        [InlineData(45f)]
        [InlineData(100f)]
        [InlineData(250f)]
        public void Impact_Saturates_AtFullScaleFraction(float lost)
        {
            var fullScale = TraceOf(HapticEvent.Damage(30f, 50f, 100f, 1));
            var beyond = TraceOf(HapticEvent.Damage(lost, 50f, 100f, 1));
            Assert.Equal(fullScale, beyond);
            Assert.True(beyond.Max(c => c.Low) <= 0.90f + 1e-6f);
        }

        [Theory]
        [InlineData(0.01f)]
        [InlineData(0.0001f)]
        [InlineData(1e-30f)]
        public void TinyLoss_StillGivesTheMinimumImpact(float lost)
        {
            TestRig rig = DamageHealthRig.Healthy();
            double t0 = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(lost, 99f, 100f, 1));
            rig.Run(1.0);

            var bursts = rig.RumbleBursts();
            Assert.Single(bursts);
            DamageHealthRig.WithinOneFrame(0.110, bursts[0].End - t0);
            DamageHealthRig.Near(0.30, rig.PeakLow(t0, t0 + 1.0), DamageHealthRig.Level);
            DamageHealthRig.Near(0.165, rig.PeakHigh(t0, t0 + 1.0), 0.0101);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-5f)]
        [InlineData(float.NaN)]
        [InlineData(float.NegativeInfinity)]
        public void ZeroNegativeOrInvalidLoss_GivesNothing(float lost)
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Send(HapticEvent.Damage(lost, 90f, 100f, 1));
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            rig.Run(1.0);

            Assert.False(EverRumbled(rig));
            Assert.Empty(rig.Effects("Damage"));
            Assert.Equal(new[] { "no health lost" }, Statuses(rig, "Damage"));
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-1f)]
        [InlineData(float.NaN)]
        public void UnknownMaxHealth_GivesNothing(float max)
        {
            var rig = new TestRig();   // no health snapshot was ever seen
            rig.Send(HapticEvent.Damage(10f, 50f, max, 1));
            rig.Run(1.0);

            Assert.False(EverRumbled(rig));
            Assert.Empty(rig.Effects("Damage"));
            Assert.Equal(new[] { "max health unknown" }, Statuses(rig, "Damage"));
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.Empty(Lightbar(rig));
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(-1f)]
        [InlineData(float.NaN)]
        public void MaxHealthFromAnEarlierSnapshot_IsUsed_WhenTheHitDoesNotCarryIt(float maxInEvent)
        {
            TestRig rig = DamageHealthRig.Healthy();   // 100 / 100 known
            double t0 = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(15f, 85f, maxInEvent, 1));
            rig.Run(1.0);

            var bursts = rig.RumbleBursts();
            Assert.Single(bursts);
            DamageHealthRig.Near(0.60, rig.PeakLow(t0, t0 + 1.0), DamageHealthRig.Level);
            DamageHealthRig.WithinOneFrame(0.215, bursts[0].End - t0);
        }

        [Fact]
        public void Impact_UsesTheReportedLoss_NotTheDropBetweenSnapshots()
        {
            // The snapshot says 100 -> 40, the hit itself says 3 were lost: the hit is what is felt.
            TestRig rig = DamageHealthRig.Healthy();
            double t0 = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(3f, 40f, 100f, 1));
            rig.Run(1.0);
            DamageHealthRig.Near(0.36, rig.PeakLow(t0, t0 + 1.0), DamageHealthRig.Level);
            Assert.Single(rig.RumbleBursts());
        }

        [Fact]
        public void HealthSnapshotsAlone_NeverProduceAnImpact()
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Send(HapticEvent.Health(60f, 100f));
            rig.Run(0.3);
            rig.Send(HapticEvent.Health(5f, 100f));
            rig.Run(0.3);
            rig.Send(HapticEvent.Health(90f, 100f));
            rig.Run(0.3);

            Assert.False(EverRumbled(rig));
            Assert.Empty(rig.Log.OfType(HapticLogRecord.TypeEffect));
        }

        [Fact]
        public void Impact_HoldsFullStrength_ThenOnlyFades_AndEnds()
        {
            TestRig rig = DamageHealthRig.Healthy();
            double t0 = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(30f, 70f, 100f, 1));
            rig.Run(1.0);

            var on = rig.Rumble.Where(c => c.Time > t0 && (c.A > 0f || c.B > 0f)).ToList();
            Assert.True(on.Count >= 10, "the fade must be gradual");
            DamageHealthRig.Near(0.90, on[0].A, DamageHealthRig.Level);
            // Nothing changes during the hold (40 % of 320 ms): the second call is the start of the fade.
            DamageHealthRig.WithinOneFrame(0.128, on[1].Time - t0);
            for (int i = 1; i < on.Count; i++)
            {
                Assert.True(on[i].A <= on[i - 1].A, "low motor must never rise during the fade");
                Assert.True(on[i].B <= on[i - 1].B, "high motor must never rise during the fade");
            }
            Assert.True(on[on.Count - 1].A <= 0.10f, "the fade must reach (almost) zero instead of being cut");

            // Guaranteed end, confirmed to the controller.
            var after = rig.Rumble.Where(c => c.Time > on[on.Count - 1].Time).ToList();
            Assert.NotEmpty(after);
            Assert.All(after, c => { Assert.Equal(0f, c.A); Assert.Equal(0f, c.B); });
            Assert.False(rig.Output.IsRumbling);
        }

        [Theory]
        [InlineData(1.0f, 0.90f, 0.90f, 0.90f)]
        [InlineData(2.0f, 0.90f, 0.90f, 0.90f)]   // master gain cannot push past MaxRumble
        [InlineData(1.0f, 1.00f, 0.50f, 0.50f)]   // MaxRumble is a hard ceiling
        [InlineData(1.0f, 0.60f, 0.90f, 0.60f)]   // MaxIntensity limits the damage impact itself
        [InlineData(0.5f, 0.90f, 0.90f, 0.45f)]
        [InlineData(2.0f, 1.00f, 1.00f, 1.00f)]
        [InlineData(0.0f, 0.90f, 0.90f, 0.00f)]
        public void Impact_NeverExceeds_TheConfiguredLimits(float master, float maxIntensity, float maxRumble, float expectedPeak)
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Settings.MasterIntensity = master;
            rig.Settings.MaxRumble = maxRumble;
            rig.Settings.Damage.MaxIntensity = maxIntensity;
            rig.Settings.Sanitize();
            double t0 = rig.Clock.Now;

            // Three devastating hits at once: far beyond full scale.
            rig.Send(HapticEvent.Damage(80f, 20f, 100f, 1));
            rig.Send(HapticEvent.Damage(80f, 0f, 100f, 2));
            rig.Send(HapticEvent.Damage(80f, 0f, 100f, 3));
            rig.Run(1.0);

            DamageHealthRig.Near(expectedPeak, rig.PeakLow(t0, t0 + 1.0), DamageHealthRig.Level);
            Assert.All(rig.Rumble, c =>
            {
                Assert.InRange(c.A, 0f, expectedPeak + (float)DamageHealthRig.Level);
                Assert.InRange(c.B, 0f, expectedPeak + (float)DamageHealthRig.Level);
            });
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void Impact_Length_IsCappedByMaxEffectMs()
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Settings.MaxEffectMs = 200;
            rig.Settings.Sanitize();
            double t0 = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(90f, 10f, 100f, 1));
            rig.Run(1.0);

            var bursts = rig.RumbleBursts();
            Assert.Single(bursts);
            DamageHealthRig.WithinOneFrame(0.200, bursts[0].End - t0);
        }

        /// <summary>Runs frames until the engine tries to stop the motors; returns when that happened.</summary>
        private static double RunUntilStopAttempt(TestRig rig, double since)
        {
            for (int i = 0; i < 240; i++)
            {
                RunFrames(rig, 1);
                List<OutputCall> rumble = rig.Rumble;
                OutputCall last = rumble[rumble.Count - 1];
                if (last.Time > since && last.A == 0f && last.B == 0f) return last.Time;
            }
            Assert.Fail("the impact never tried to stop the motors");
            return 0.0;
        }

        [Fact]
        public void Impact_Ends_EvenWhenTheStopCommandIsLostOnce()
        {
            TestRig rig = DamageHealthRig.Healthy();
            double t0 = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(3f, 97f, 100f, 1));
            RunFrames(rig, 3);
            Assert.True(rig.Output.IsRumbling);

            // The controller stops answering until the stop command has been attempted (and lost).
            rig.Output.ForcedStatus = OutputStatus.Failed;
            double lost = RunUntilStopAttempt(rig, t0);
            Assert.True(rig.Output.IsRumbling);   // the motors never got it
            rig.Output.ForcedStatus = null;
            rig.Run(0.5);

            Assert.False(rig.Output.IsRumbling);
            OutputCall confirm = rig.Rumble.First(c => c.Time > lost);
            Assert.Equal(0f, confirm.A);
            Assert.Equal(0f, confirm.B);
            Assert.Equal(OutputStatus.Sent, confirm.Status);
            Assert.InRange(confirm.Time - lost, 0.0, 0.25);   // repeated shortly after, not left for the next effect
        }

        [Fact]
        public void Impact_Ends_EvenWhenTheStopCommandKeepsFailingForAWhile()
        {
            // Today: HapticEngine.SendRumble remembers (0, 0) as sent whatever SetRumble answered, and repeats it
            // only once (ZeroConfirmMs later). If both attempts fail, no stop is ever sent again: the controller
            // keeps the last level it accepted (0.36 / 0.20 here) until some later effect changes the value.
            // Lightbar restore and trigger clear are retried on failure; the rumble stop is not.
            TestRig rig = DamageHealthRig.Healthy();
            double t0 = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(3f, 97f, 100f, 1));
            RunFrames(rig, 3);
            Assert.True(rig.Output.IsRumbling);

            // Half a second of failed writes (a Bluetooth stall) that starts during the impact and covers its end.
            rig.Output.ForcedStatus = OutputStatus.Failed;
            RunUntilStopAttempt(rig, t0);
            rig.Run(0.5);
            Assert.True(rig.Output.IsRumbling);   // the motors never got a stop

            // The controller answers again: the motors must not be left running until some later effect.
            rig.Output.ForcedStatus = null;
            rig.Run(5.0);
            Assert.False(rig.Output.IsRumbling);
        }

        // ------------------------------------------------------------- simultaneous hits

        [Fact]
        public void TwoHitsInTheSameFrame_FeelLikeOneHitOfTheSummedLoss()
        {
            TestRig rig = DamageHealthRig.Healthy();
            double t0 = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(6f, 94f, 100f, 1));
            rig.Send(HapticEvent.Damage(9f, 85f, 100f, 2));
            rig.Run(1.0);

            // Exactly what one hit of 15 would have produced.
            Assert.Equal(TraceOf(HapticEvent.Damage(15f, 85f, 100f, 3)), RumbleTrace(rig));

            var bursts = rig.RumbleBursts();
            Assert.Single(bursts);                                                 // not played twice
            DamageHealthRig.WithinOneFrame(0.215, bursts[0].End - t0);
            // Alone the hits would be 0.42 and 0.48. The sum of the LOSSES gives 0.60; the sum of the amplitudes would be 0.90.
            DamageHealthRig.Near(0.60, rig.PeakLow(t0, t0 + 1.0), DamageHealthRig.Level);
            Assert.Equal(1, EffectCount(rig, "Damage", "start"));
            var combined = rig.Effects("Damage").Where(r => r.Text == "combined").ToList();
            Assert.Single(combined);
            DamageHealthRig.Near(15.0, combined[0].A, 1e-4);
            Assert.Equal(new[] { "ok", "ok" }, Statuses(rig, "Damage"));
        }

        [Fact]
        public void ThreeHitsInTheSameFrame_FeelLikeOneHitOfTheSummedLoss()
        {
            var three = TraceOf(
                HapticEvent.Damage(5f, 95f, 100f, 1),
                HapticEvent.Damage(5f, 90f, 100f, 2),
                HapticEvent.Damage(5f, 85f, 100f, 3));
            var one = TraceOf(HapticEvent.Damage(15f, 85f, 100f, 4));
            Assert.Equal(one, three);
            DamageHealthRig.Near(0.60, three.Max(c => c.Low), DamageHealthRig.Level);
        }

        [Fact]
        public void SimultaneousHeavyHits_SaturateTogether_InsteadOfAddingUp()
        {
            // Each hit alone is 0.70; together they are a full-scale hit (0.90), never 3 x 0.70.
            var three = TraceOf(
                HapticEvent.Damage(20f, 80f, 100f, 1),
                HapticEvent.Damage(20f, 60f, 100f, 2),
                HapticEvent.Damage(20f, 40f, 100f, 3));
            var fullScale = TraceOf(HapticEvent.Damage(60f, 40f, 100f, 4));
            Assert.Equal(fullScale, three);
            DamageHealthRig.Near(0.90, three.Max(c => c.Low), DamageHealthRig.Level);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(5)]
        [InlineData(9)]   // 75 ms: still inside the default 80 ms window
        public void HitsWithinTheCombineWindow_AreOneImpact_ScaledByTheSum(int framesApart)
        {
            TestRig rig = DamageHealthRig.Healthy();
            double t0 = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(6f, 94f, 100f, 1));
            RunFrames(rig, framesApart);
            double t1 = rig.Clock.Now;
            Assert.True(t1 - t0 < 0.080);
            rig.Send(HapticEvent.Damage(9f, 85f, 100f, 2));
            rig.Run(1.0);

            var bursts = rig.RumbleBursts();
            Assert.Single(bursts);                                                   // one impact, no restart
            DamageHealthRig.WithinOneFrame(0.215, bursts[0].End - t0);               // as long as ONE hit of 15, from the first hit
            DamageHealthRig.Near(0.42, rig.PeakLow(t0, t1), DamageHealthRig.Level);  // the first hit alone until the second lands
            DamageHealthRig.Near(0.60, rig.PeakLow(t1, t1 + 1.0), DamageHealthRig.Level);   // then the sum of the losses (not 0.42 + 0.48)
            Assert.Equal(1, EffectCount(rig, "Damage", "start"));
            Assert.Equal(1, EffectCount(rig, "Damage", "combined"));
        }

        [Fact]
        public void HitJustOutsideTheCombineWindow_IsItsOwnImpact_NotASum()
        {
            TestRig rig = DamageHealthRig.Healthy();
            double t0 = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(6f, 94f, 100f, 1));
            RunFrames(rig, 10);   // 83 ms > 80 ms
            double t1 = rig.Clock.Now;
            Assert.True(t1 - t0 > 0.080);
            rig.Send(HapticEvent.Damage(9f, 85f, 100f, 2));
            rig.Run(1.0);

            Assert.Equal(2, EffectCount(rig, "Damage", "start"));
            Assert.Equal(0, EffectCount(rig, "Damage", "combined"));
            // The second hit plays at its own strength (9 % -> 0.48), not at the strength of 15 % (0.60).
            DamageHealthRig.Near(0.48, rig.PeakLow(t1 + Frame / 2, t1 + 1.0), DamageHealthRig.Level);
            Assert.All(rig.Rumble, c => Assert.True(c.A <= 0.48f + (float)DamageHealthRig.Level));
            var bursts = rig.RumbleBursts();
            DamageHealthRig.WithinOneFrame(0.173, bursts[bursts.Count - 1].End - t1);
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void HitsFarApart_AreSeparateImpacts_EachWithItsOwnStrength()
        {
            TestRig rig = DamageHealthRig.Healthy();
            double t0 = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(6f, 94f, 100f, 1));
            rig.Run(0.2);
            double t1 = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(24f, 70f, 100f, 2));
            rig.Run(1.0);

            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            DamageHealthRig.WithinOneFrame(0.152, bursts[0].End - t0);
            DamageHealthRig.WithinOneFrame(0.278, bursts[1].End - t1);
            Assert.True(bursts[1].Start - bursts[0].End > 0.03, "there must be silence between the two impacts");
            DamageHealthRig.Near(0.42, rig.PeakLow(bursts[0].Start, bursts[0].End), DamageHealthRig.Level);
            DamageHealthRig.Near(0.78, rig.PeakLow(bursts[1].Start, bursts[1].End), DamageHealthRig.Level);
            Assert.Equal(2, EffectCount(rig, "Damage", "start"));
            Assert.Equal(0, EffectCount(rig, "Damage", "combined"));
        }

        [Fact]
        public void NewHitWhileAnEarlierImpactStillPlays_ReplacesIt_NeverAddsToIt()
        {
            TestRig rig = DamageHealthRig.Healthy();
            double t0 = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(30f, 70f, 100f, 1));   // 0.90 for 320 ms
            RunFrames(rig, 12);                                  // 100 ms later, outside the combine window
            double t1 = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(15f, 55f, 100f, 2));   // 0.60 for 215 ms
            rig.Run(1.0);

            Assert.Equal(2, EffectCount(rig, "Damage", "start"));
            Assert.Equal(1, EffectCount(rig, "Damage", "replaced by Damage"));
            // One emitter: never more than the stronger of the two, and from the second hit on never more than that hit.
            Assert.All(rig.Rumble, c => Assert.True(c.A <= 0.90f + 1e-6f));
            DamageHealthRig.Near(0.60, rig.PeakLow(t1 + Frame / 2, t1 + 1.0), DamageHealthRig.Level);
            var bursts = rig.RumbleBursts();
            DamageHealthRig.WithinOneFrame(0.215, bursts[bursts.Count - 1].End - t1);
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void CombineWindow_IsConfigurable()
        {
            // Wider window: a hit 150 ms later still joins the impact that is playing.
            TestRig wide = DamageHealthRig.Healthy();
            wide.Settings.Damage.CombineWindowMs = 200;
            wide.Settings.Sanitize();
            double t0 = wide.Clock.Now;
            wide.Send(HapticEvent.Damage(15f, 85f, 100f, 1));
            RunFrames(wide, 18);   // 150 ms
            wide.Send(HapticEvent.Damage(6f, 79f, 100f, 2));
            wide.Run(1.0);
            Assert.Equal(1, EffectCount(wide, "Damage", "start"));
            Assert.Equal(1, EffectCount(wide, "Damage", "combined"));
            var bursts = wide.RumbleBursts();
            Assert.Single(bursts);
            DamageHealthRig.WithinOneFrame(0.257, bursts[0].End - t0);   // length of one hit of 21, from the first hit

            // Window of zero: only hits at the very same instant are combined.
            TestRig none = DamageHealthRig.Healthy();
            none.Settings.Damage.CombineWindowMs = 0;
            none.Settings.Sanitize();
            none.Send(HapticEvent.Damage(6f, 94f, 100f, 1));
            none.Send(HapticEvent.Damage(6f, 88f, 100f, 2));
            RunFrames(none, 1);
            none.Send(HapticEvent.Damage(6f, 82f, 100f, 3));
            none.Run(1.0);
            Assert.Equal(2, EffectCount(none, "Damage", "start"));
            Assert.Equal(1, EffectCount(none, "Damage", "combined"));
        }

        // ------------------------------------------------------------- duplicates

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(3)]   // 25 ms: inside the default 30 ms duplicate window
        public void SameContactReportedTwice_CountsOnce(int framesApart)
        {
            TestRig twice = DamageHealthRig.Healthy();
            twice.Send(HapticEvent.Damage(6f, 94f, 100f, 7));
            RunFrames(twice, framesApart);
            twice.Send(HapticEvent.Damage(6f, 94f, 100f, 7));
            twice.Run(1.0);

            TestRig once = DamageHealthRig.Healthy();
            once.Send(HapticEvent.Damage(6f, 94f, 100f, 7));
            RunFrames(once, framesApart);
            once.Run(1.0);

            Assert.Equal(RumbleTrace(once), RumbleTrace(twice));
            Assert.Equal(new[] { "ok", "duplicate" }, Statuses(twice, "Damage"));
            Assert.Equal(1, EffectCount(twice, "Damage", "start"));
            Assert.Equal(0, EffectCount(twice, "Damage", "combined"));
            DamageHealthRig.Near(0.42, RumbleTrace(twice).Max(c => c.Low), DamageHealthRig.Level);
        }

        [Fact]
        public void DuplicateReportsOfTwoSimultaneousHits_CountEachHitOnce()
        {
            // Two hooks firing for each hit: A, A, B, B.
            var doubled = TraceOf(
                HapticEvent.Damage(6f, 94f, 100f, 1),
                HapticEvent.Damage(6f, 94f, 100f, 1),
                HapticEvent.Damage(9f, 85f, 100f, 2),
                HapticEvent.Damage(9f, 85f, 100f, 2));
            Assert.Equal(TraceOf(HapticEvent.Damage(15f, 85f, 100f, 3)), doubled);
        }

        [Fact]
        public void InterleavedDuplicateReports_CountEachHitOnce()
        {
            // The same two hits reported twice, batch after batch: A, B, A, B.
            // Today: HapticEngine.IsDuplicate remembers one contact id per effect family, so the second A is compared
            // with B and accepted; all four reports are combined (6 + 9 + 6 + 9 = 30 -> 0.90 for 320 ms instead of
            // 15 -> 0.60 for 215 ms) and every one of them is logged as "ok".
            var doubled = TraceOf(
                HapticEvent.Damage(6f, 94f, 100f, 1),
                HapticEvent.Damage(9f, 85f, 100f, 2),
                HapticEvent.Damage(6f, 94f, 100f, 1),
                HapticEvent.Damage(9f, 85f, 100f, 2));
            Assert.Equal(TraceOf(HapticEvent.Damage(15f, 85f, 100f, 3)), doubled);
        }

        [Fact]
        public void SameContact_AfterTheDuplicateWindow_IsANewHit()
        {
            // 42 ms later: no longer a duplicate, but still inside the combine window -> one impact of 12.
            TestRig rig = DamageHealthRig.Healthy();
            double t0 = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(6f, 94f, 100f, 7));
            RunFrames(rig, 5);
            double t1 = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(6f, 88f, 100f, 7));
            rig.Run(1.0);

            Assert.Equal(new[] { "ok", "ok" }, Statuses(rig, "Damage"));
            Assert.Single(rig.RumbleBursts());
            DamageHealthRig.Near(0.54, rig.PeakLow(t1, t1 + 1.0), DamageHealthRig.Level);
            DamageHealthRig.WithinOneFrame(0.194, rig.RumbleBursts()[0].End - t0);

            // Much later: a separate impact.
            rig.Send(HapticEvent.Damage(6f, 82f, 100f, 7));
            rig.Run(1.0);
            Assert.Equal(new[] { "ok", "ok", "ok" }, Statuses(rig, "Damage"));
            Assert.Equal(2, rig.RumbleBursts().Count);
        }

        [Fact]
        public void HitsWithoutAContactId_AreNeverTreatedAsDuplicates()
        {
            var unknown = TraceOf(HapticEvent.Damage(6f, 94f, 100f), HapticEvent.Damage(6f, 88f, 100f));
            Assert.Equal(TraceOf(HapticEvent.Damage(12f, 88f, 100f)), unknown);
            DamageHealthRig.Near(0.54, unknown.Max(c => c.Low), DamageHealthRig.Level);
        }

        // ------------------------------------------------------------- death, disabling, suspension

        [Fact]
        public void DamageWhileDead_IsIgnored()
        {
            Func<bool, TestRig> build = hitWhileDead =>
            {
                TestRig rig = DamageHealthRig.Healthy();
                rig.Send(HapticEvent.Death());
                rig.Run(0.1);
                if (hitWhileDead) rig.Send(HapticEvent.Damage(30f, 0f, 100f, 5));   // during the death vibration
                rig.Run(1.0);
                if (hitWhileDead) rig.Send(HapticEvent.Damage(30f, 0f, 100f, 6));   // and once it is over
                rig.Run(1.0);
                return rig;
            };
            TestRig hit = build(true);
            TestRig quiet = build(false);

            Assert.True(EverRumbled(quiet));   // the death vibration itself
            Assert.Equal(RumbleTrace(quiet), RumbleTrace(hit));
            Assert.Equal(new[] { "dead", "dead" }, Statuses(hit, "Damage"));
            Assert.Empty(hit.Effects("Damage"));
            Assert.False(hit.Output.IsRumbling);
        }

        [Fact]
        public void AfterRevive_DamageIsFeltAgain()
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Send(HapticEvent.Death());
            rig.Run(1.0);
            rig.Send(HapticEvent.Damage(15f, 0f, 100f, 1));
            rig.Run(0.5);
            Assert.Empty(rig.Effects("Damage"));

            rig.Send(HapticEvent.Revive(100f, 100f));
            rig.Run(0.2);
            double t0 = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(15f, 85f, 100f, 2));
            rig.Run(1.0);
            DamageHealthRig.Near(0.60, rig.PeakLow(t0, t0 + 1.0), DamageHealthRig.Level);
            Assert.Equal(1, EffectCount(rig, "Damage", "start"));
        }

        [Fact]
        public void DamageDisabled_GivesNoImpact_ButHealthIsStillTracked()
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Settings.Damage.Enabled = false;
            rig.Send(HapticEvent.Damage(80f, 20f, 100f, 1));
            rig.Run(1.0);

            Assert.False(EverRumbled(rig));
            Assert.Equal(new[] { "disabled" }, Statuses(rig, "Damage"));
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            Assert.True(rig.Output.LightbarOverridden);

            // Re-enabled while the game runs.
            rig.Settings.Damage.Enabled = true;
            rig.Send(HapticEvent.Damage(5f, 15f, 100f, 2));
            rig.Run(1.0);
            Assert.Single(rig.RumbleBursts());
        }

        [Fact]
        public void Impact_IsCutBySuspend_AndNothingIsReplayedOnResume()
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Send(HapticEvent.Damage(30f, 70f, 100f, 1));
            rig.Run(0.05);
            Assert.True(rig.Output.IsRumbling);

            double cut = rig.Clock.Now;
            rig.Send(HapticEvent.Suspend(SuspendReason.Disconnected));
            Assert.False(rig.Output.IsRumbling);   // immediately, without waiting for a frame

            rig.Send(HapticEvent.Damage(30f, 20f, 100f, 2));   // a hit that lands while the controller is gone
            rig.Run(0.5);
            rig.Send(HapticEvent.Resume());
            rig.Run(1.0);

            Assert.DoesNotContain(rig.Rumble, c => c.Time > cut && (c.A > 0f || c.B > 0f));
            Assert.Equal(new[] { "ok", "suspended" }, Statuses(rig, "Damage"));
            // The hit was not felt, but its health is known: the alert reflects it on return.
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            Assert.True(rig.Output.LightbarOverridden);
        }

        // ------------------------------------------------------------- health tracking, log

        [Theory]
        [InlineData(74f, 26f, false)]
        [InlineData(75f, 25f, true)]
        [InlineData(90f, 10f, true)]
        public void Damage_UpdatesHealth_ForTheLowHealthAlert(float lost, float current, bool alert)
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Send(HapticEvent.Damage(lost, current, 100f, 1));
            Assert.Equal(alert, rig.Engine.IsLowHealthAlertActive);
            rig.Run(1.5);

            Assert.Equal(alert, rig.Output.LightbarOverridden);
            Assert.Equal(alert, Lightbar(rig).Count > 0);
            Assert.Single(rig.RumbleBursts());   // the impact is the only rumble, alert or not
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void HealthCarriedByDamage_FollowsTheSameHysteresisAsSnapshots()
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Send(HapticEvent.Damage(73f, 27f, 100f, 1));    // in the band, coming down: not yet
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            rig.Run(0.5);
            rig.Send(HapticEvent.Damage(7f, 20f, 100f, 2));
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            rig.Run(0.5);

            // A hit reported after some healing (28 % now): in the band, going up -> still on.
            rig.Send(HapticEvent.Damage(1f, 28f, 100f, 3));
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            rig.Run(0.5);
            Assert.Empty(Restores(rig));

            // A hit reported well above the exit fraction turns it off, like a snapshot would.
            rig.Send(HapticEvent.Damage(1f, 60f, 100f, 4));
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.Single(Restores(rig));
            Assert.False(rig.Output.LightbarOverridden);
        }

        [Fact]
        public void Damage_WhileTheAlertIsOn_FeelsExactlyLikeDamageWithoutIt()
        {
            TestRig low = DamageHealthRig.Low(30f);     // one more hit and the alert starts
            low.Run(0.2);
            low.Send(HapticEvent.Damage(10f, 20f, 100f, 1));
            low.Run(1.5);
            low.Send(HapticEvent.Damage(10f, 10f, 100f, 2));   // a hit while the lightbar is already pulsing
            low.Run(1.5);

            TestRig fine = DamageHealthRig.Low(90f);
            fine.Run(0.2);
            fine.Send(HapticEvent.Damage(10f, 80f, 100f, 1));
            fine.Run(1.5);
            fine.Send(HapticEvent.Damage(10f, 70f, 100f, 2));
            fine.Run(1.5);

            Assert.True(low.Engine.IsLowHealthAlertActive);
            Assert.False(fine.Engine.IsLowHealthAlertActive);
            Assert.NotEmpty(Lightbar(low));
            Assert.Empty(Lightbar(fine));
            Assert.Equal(RumbleTrace(fine), RumbleTrace(low));   // low health adds no rumble of its own
            Assert.Equal(2, low.RumbleBursts().Count);
        }

        [Fact]
        public void Log_RecordsTheHit_TheChosenEffect_AndTheOutput()
        {
            TestRig rig = DamageHealthRig.Healthy();
            double t0 = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(15f, 85f, 100f, 42));
            rig.Run(1.0);

            HapticLogRecord ev = Assert.Single(rig.Events("Damage"));
            Assert.Equal("ok", ev.Status);
            Assert.Equal(t0, ev.T, 9);
            Assert.Equal(15f, ev.A);
            Assert.Equal(85f, ev.B);
            Assert.Equal(100f, ev.C);
            Assert.Equal(42L, ev.Contact);
            Assert.False(ev.Sim);

            var effects = rig.Effects("Damage").ToList();
            Assert.Equal(new[] { "start", "end: finished" }, effects.Select(r => r.Text ?? ""));
            Assert.Equal(t0, effects[0].T, 9);
            DamageHealthRig.Near(0.215, effects[0].A, 1e-4);                 // planned length in seconds
            DamageHealthRig.WithinOneFrame(0.215, effects[1].T - t0);

            var rumble = Outputs(rig, "rumble").Where(r => r.T > t0).ToList();
            Assert.NotEmpty(rumble);
            Assert.All(rumble, r => { Assert.Equal("Sent", r.Status); Assert.Equal("recording", r.Text); });
            DamageHealthRig.Near(0.60, rumble.Max(r => r.A), DamageHealthRig.Level);
            Assert.Equal(rig.Rumble.Count(c => c.Time > t0), rumble.Count);   // every call that reached the controller is logged
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeError);
        }
    }

    // =====================================================================================
    //  Low-health lightbar alert through the engine
    // =====================================================================================

    public class DamageHealthAlertTests
    {
        private const double Frame = TestRig.Frame;

        // ------------------------------------------------------------- thresholds

        [Theory]
        [InlineData(25f, 100f, true)]
        [InlineData(24.99f, 100f, true)]
        [InlineData(25.01f, 100f, false)]
        [InlineData(26f, 100f, false)]
        [InlineData(0f, 100f, true)]
        [InlineData(250f, 1000f, true)]
        [InlineData(251f, 1000f, false)]
        [InlineData(1f, 4f, true)]
        [InlineData(0.26f, 1f, false)]
        public void Alert_TurnsOn_AtOrBelowTheEnterFraction(float current, float max, bool expected)
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(max, max));
            rig.Run(0.1);
            rig.Send(HapticEvent.Health(current, max));
            Assert.Equal(expected, rig.Engine.IsLowHealthAlertActive);
            rig.Run(0.5);

            Assert.Equal(expected, rig.Engine.IsLowHealthAlertActive);
            Assert.Equal(expected, rig.Output.LightbarOverridden);
            Assert.Equal(expected, Lightbar(rig).Count > 0);
            Assert.Empty(Restores(rig));
        }

        [Fact]
        public void Alert_TurnsOn_WhenTheVeryFirstSnapshotIsLow()
        {
            var rig = new TestRig();
            rig.Run(0.5);
            Assert.False(rig.Engine.IsLowHealthAlertActive);   // unknown health is not low health
            Assert.Empty(Lightbar(rig));

            rig.Send(HapticEvent.Health(10f, 100f));
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            RunFrames(rig, 1);
            Assert.True(rig.Output.LightbarOverridden);   // shown on the very next frame
        }

        [Theory]
        [InlineData(26f, true)]
        [InlineData(29.99f, true)]
        [InlineData(30f, true)]
        [InlineData(30.01f, false)]
        [InlineData(31f, false)]
        [InlineData(100f, false)]
        public void Alert_OnceOn_TurnsOffOnlyAboveTheExitFraction(float current, bool stillOn)
        {
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(0.5);
            Assert.True(rig.Output.LightbarOverridden);

            rig.Send(HapticEvent.Health(current, 100f));
            Assert.Equal(stillOn, rig.Engine.IsLowHealthAlertActive);
            rig.Run(0.5);

            Assert.Equal(stillOn, rig.Engine.IsLowHealthAlertActive);
            Assert.Equal(stillOn, rig.Output.LightbarOverridden);
            Assert.Equal(stillOn ? 0 : 1, Restores(rig).Count);
        }

        [Fact]
        public void Alert_BetweenEnterAndExit_KeepsTheStateItHad()
        {
            TestRig rig = DamageHealthRig.Healthy();

            rig.Send(HapticEvent.Health(27f, 100f));    // coming down through the band: not yet
            rig.Run(0.3);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.Empty(Lightbar(rig));

            rig.Send(HapticEvent.Health(25f, 100f));
            rig.Run(0.3);
            Assert.True(rig.Engine.IsLowHealthAlertActive);

            rig.Send(HapticEvent.Health(27f, 100f));    // going up through the band: still on
            rig.Run(0.3);
            rig.Send(HapticEvent.Health(29.5f, 100f));
            rig.Run(0.3);
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            Assert.True(rig.Output.LightbarOverridden);
            Assert.Empty(Restores(rig));

            rig.Send(HapticEvent.Health(31f, 100f));
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            int calls = Lightbar(rig).Count;

            rig.Send(HapticEvent.Health(27f, 100f));    // back in the band from above: stays off
            rig.Run(0.3);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.Equal(calls, Lightbar(rig).Count);
            Assert.Single(Restores(rig));
            Assert.False(rig.Output.LightbarOverridden);
        }

        [Fact]
        public void Alert_DoesNotFlicker_WhenHealthJittersAroundAThreshold()
        {
            // Jitter around the enter fraction: on at the first low reading, then steadily on.
            TestRig enter = DamageHealthRig.Healthy();
            for (int i = 0; i < 120; i++)
            {
                enter.Send(HapticEvent.Health(i % 2 == 0 ? 25.1f : 24.9f, 100f));
                RunFrames(enter, 1);
                Assert.Equal(i >= 1, enter.Engine.IsLowHealthAlertActive);
            }
            Assert.Empty(Restores(enter));
            Assert.True(enter.Output.LightbarOverridden);
            Assert.Single(States(enter, "low-health"));

            // Jitter around the exit fraction: off at the first reading above it, then steadily off.
            TestRig exit = DamageHealthRig.Low(20f);
            exit.Run(0.3);
            for (int i = 0; i < 120; i++)
            {
                exit.Send(HapticEvent.Health(i % 2 == 0 ? 29.9f : 30.1f, 100f));
                RunFrames(exit, 1);
                Assert.Equal(i < 1, exit.Engine.IsLowHealthAlertActive);
            }
            Assert.Single(Restores(exit));
            Assert.False(exit.Output.LightbarOverridden);
            Assert.Equal(new[] { "on", "off" }, States(exit, "low-health").Select(r => r.Text ?? ""));
        }

        [Fact]
        public void Thresholds_CanBeChangedWhileTheGameRuns()
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Send(HapticEvent.Health(40f, 100f));
            rig.Run(0.2);
            Assert.False(rig.Engine.IsLowHealthAlertActive);

            rig.Settings.LowHealth.EnterFraction = 0.50f;
            rig.Settings.LowHealth.ExitFraction = 0.60f;
            rig.Settings.Sanitize();
            rig.Send(HapticEvent.Health(40f, 100f));    // same health, new limits
            rig.Run(0.2);
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            Assert.True(rig.Output.LightbarOverridden);

            rig.Send(HapticEvent.Health(55f, 100f));    // inside the new band
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            rig.Send(HapticEvent.Health(60f, 100f));    // exactly the new exit: not above it
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            rig.Send(HapticEvent.Health(61f, 100f));
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.False(rig.Output.LightbarOverridden);

            // Back to tighter limits: 20 % is no longer low when the alert starts at 10 %.
            rig.Settings.LowHealth.EnterFraction = 0.10f;
            rig.Settings.LowHealth.ExitFraction = 0.15f;
            rig.Settings.Sanitize();
            rig.Send(HapticEvent.Health(20f, 100f));
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            rig.Send(HapticEvent.Health(10f, 100f));
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            rig.Send(HapticEvent.Health(15.5f, 100f));
            Assert.False(rig.Engine.IsLowHealthAlertActive);
        }

        [Fact]
        public void Thresholds_FromANewSettingsObject_AreUsed()
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Engine.Settings = new HapticSettings
            {
                LowHealth = new LowHealthSettings { EnterFraction = 0.50f, ExitFraction = 0.60f },
            };
            rig.Send(HapticEvent.Health(45f, 100f));
            rig.Run(0.2);
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            Assert.True(rig.Output.LightbarOverridden);

            rig.Send(HapticEvent.Health(65f, 100f));
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.False(rig.Output.LightbarOverridden);
        }

        [Fact]
        public void Thresholds_WithoutHysteresis_SwitchAtTheSameValue()
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Settings.LowHealth.EnterFraction = 0.25f;
            rig.Settings.LowHealth.ExitFraction = 0.10f;   // below enter: sanitized up to it
            rig.Settings.Sanitize();
            Assert.Equal(0.25f, rig.Settings.LowHealth.ExitFraction);

            rig.Send(HapticEvent.Health(25f, 100f));
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            rig.Send(HapticEvent.Health(20f, 100f));
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            rig.Send(HapticEvent.Health(25.5f, 100f));
            Assert.False(rig.Engine.IsLowHealthAlertActive);
        }

        // ------------------------------------------------------------- what is driven

        [Fact]
        public void Alert_DrivesOnlyTheLightbar_NoRumble_NoTriggers()
        {
            TestRig rig = DamageHealthRig.Low(10f);
            rig.Run(4.0);

            Assert.True(Lightbar(rig).Count > 20);
            Assert.False(EverRumbled(rig));
            Assert.All(rig.Output.Calls, c => Assert.True(
                c.Kind == OutputCallKind.Lightbar || (c.Kind == OutputCallKind.Rumble && c.A == 0f && c.B == 0f),
                "unexpected call while only low health is active: " + c));
            Assert.Equal(0f, rig.Output.LeftTriggerStrength);
            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.Empty(rig.Log.OfType(HapticLogRecord.TypeEffect));
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeError);
        }

        [Fact]
        public void Healthy_NeverTouchesTheLightbar()
        {
            TestRig rig = DamageHealthRig.Healthy();
            foreach (float h in new[] { 90f, 60f, 35f, 26f, 80f })
            {
                rig.Send(HapticEvent.Health(h, 100f));
                rig.Run(0.3);
            }
            Assert.Empty(Lightbar(rig));
            Assert.Empty(Restores(rig));   // nothing was taken, nothing to give back
            Assert.False(rig.Output.LightbarOverridden);
        }

        [Fact]
        public void LowAndBackWithinOneFrame_NeverTouchesTheLightbar()
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Send(HapticEvent.Health(10f, 100f));
            rig.Send(HapticEvent.Health(90f, 100f));
            rig.Run(0.5);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.Empty(Lightbar(rig));
            Assert.Empty(Restores(rig));
        }

        // ------------------------------------------------------------- colour and rhythm

        [Fact]
        public void Lightbar_Colour_IsTheConfiguredColourScaledByTheHeartbeat()
        {
            TestRig rig = DamageHealthRig.Healthy();
            LowHealthSettings s = rig.Settings.LowHealth;
            s.Red = 200;
            s.Green = 40;
            s.Blue = 10;
            rig.Settings.Sanitize();
            double on = rig.Clock.Now;
            rig.Send(HapticEvent.Health(20f, 100f));
            rig.Run(2.4);   // three beats at 75 bpm

            var calls = Lightbar(rig);
            Assert.True(calls.Count >= 20);
            foreach (OutputCall c in calls)
            {
                // The beat starts when the alert starts, and every channel gets the same brightness.
                float brightness = Heartbeat.Evaluate(c.Time - on, s.BeatsPerMinute, s.FloorBrightness);
                Assert.Equal((float)(byte)Math.Round(200 * brightness), c.A);
                Assert.Equal((float)(byte)Math.Round(40 * brightness), c.B);
                Assert.Equal((float)(byte)Math.Round(10 * brightness), c.C);
                // Never brighter than the configured colour, never darker than the floor.
                Assert.InRange(c.A, 200f * 0.04f, 200f);
                Assert.InRange(c.B, 40f * 0.04f - 0.5f, 40f);
                Assert.InRange(c.C, 0f, 10f);
                Assert.Equal(OutputStatus.Sent, c.Status);
            }
            Assert.True(rig.Output.LightbarOverridden);
        }

        [Fact]
        public void Lightbar_Colour_CanBeChangedWhileTheAlertIsOn()
        {
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(0.8);
            Assert.All(Lightbar(rig), c => { Assert.True(c.A > 0f); Assert.Equal(0f, c.B); Assert.Equal(0f, c.C); });

            double changed = rig.Clock.Now;
            rig.Settings.LowHealth.Red = 0;
            rig.Settings.LowHealth.Green = 100;
            rig.Settings.LowHealth.Blue = 255;
            rig.Settings.Sanitize();
            rig.Run(0.8);

            var after = Lightbar(rig).Where(c => c.Time > changed).ToList();
            Assert.True(after.Count >= 10);
            Assert.All(after, c =>
            {
                Assert.Equal(0f, c.A);
                Assert.InRange(c.B, 1f, 100f);
                Assert.InRange(c.C, 1f, 255f);
                Assert.True(c.B <= c.C);
            });
            Assert.Empty(Restores(rig));   // changing the colour is not a recovery
        }

        [Fact]
        public void Lightbar_DefaultColour_IsPureRed_AndPulses()
        {
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(2.4);

            var calls = Lightbar(rig);
            Assert.All(calls, c => { Assert.Equal(0f, c.B); Assert.Equal(0f, c.C); Assert.InRange(c.A, 1f, 255f); });
            Assert.True(calls.Max(c => c.A) >= 200f, "a beat must be clearly bright");
            Assert.True(calls.Min(c => c.A) <= 30f, "between beats the bar must be clearly dim");
            Assert.True(calls.Min(c => c.A) >= 10f, "but never below the floor brightness (4 % of 255)");
            Assert.True(calls.Select(c => c.A).Distinct().Count() >= 10, "the brightness must vary smoothly");

            // It goes up and down several times: two beats per period, three periods.
            int rises = 0;
            for (int i = 1; i < calls.Count; i++)
            {
                if (calls[i].A > calls[i - 1].A && (i < 2 || calls[i - 1].A <= calls[i - 2].A)) rises++;
            }
            Assert.InRange(rises, 5, 7);
        }

        [Theory]
        [InlineData(0f, 0, 5)]
        [InlineData(0.04f, 10, 14)]
        [InlineData(0.5f, 127, 133)]
        [InlineData(0.9f, 229, 232)]
        public void Lightbar_NeverGoesBelowTheFloorBrightness(float floor, int lowestAllowed, int restAtMost)
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Settings.LowHealth.FloorBrightness = floor;
            rig.Settings.Sanitize();
            rig.Send(HapticEvent.Health(20f, 100f));
            rig.Run(2.4);

            var calls = Lightbar(rig);
            Assert.NotEmpty(calls);
            Assert.All(calls, c => Assert.InRange(c.A, (float)lowestAllowed, 255f));
            Assert.True(calls.Min(c => c.A) <= restAtMost, "between beats the bar must come back to the floor");
            Assert.True(calls.Max(c => c.A) >= 240f, "the beat itself must stay bright");
        }

        [Theory]
        [InlineData(75f, 16)]    // 0.8 s per beat = 16 steps of 50 ms
        [InlineData(60f, 20)]
        [InlineData(150f, 8)]
        public void Lightbar_Repeats_WithTheBpmPeriod(float bpm, int stepsPerBeat)
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Settings.LowHealth.BeatsPerMinute = bpm;
            rig.Settings.Sanitize();
            rig.Send(HapticEvent.Health(20f, 100f));

            // 50 ms frames (slower than the update limit, so every frame may write the lightbar),
            // offset so that no frame falls exactly on the start of a beat.
            var reds = new List<byte>();
            Step(rig, 0.013);
            reds.Add(rig.Output.Red);
            for (int i = 0; i < stepsPerBeat * 4; i++)
            {
                Step(rig, 0.05);
                reds.Add(rig.Output.Red);
            }

            for (int i = 0; i + stepsPerBeat < reds.Count; i++)
            {
                Assert.Equal(reds[i], reds[i + stepsPerBeat]);
            }
            Assert.True(reds.Distinct().Count() >= 4, "the brightness must change during a beat");
            // No shorter period: half a beat later the brightness is different somewhere.
            Assert.Contains(Enumerable.Range(0, stepsPerBeat), i => Math.Abs(reds[i] - reds[i + stepsPerBeat / 2]) > 20);
        }

        [Theory]
        [InlineData(10)]
        [InlineData(30)]
        [InlineData(60)]
        public void Lightbar_UpdateRate_IsLimitedByUpdateHz(int hz)
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Settings.LowHealth.UpdateHz = hz;
            rig.Settings.Sanitize();
            double on = rig.Clock.Now;
            rig.Send(HapticEvent.Health(20f, 100f));
            rig.Run(3.2);   // four beats, 384 frames

            var calls = Lightbar(rig);
            for (int i = 1; i < calls.Count; i++)
            {
                Assert.True(calls[i].Time - calls[i - 1].Time >= 1.0 / hz - 1e-9,
                    "two lightbar writes closer than 1/" + hz + " s");
            }
            Assert.True(calls.Count <= 3.2 * hz + 1, "more lightbar writes than UpdateHz allows");
            Assert.True(calls.Count >= hz, "the lightbar must keep being updated while the alert is on");
            Assert.InRange(calls[0].Time - on, 0.0, Frame + 1e-9);   // the first write is not delayed
        }

        [Fact]
        public void Lightbar_UnchangedColour_IsNotSentAgain()
        {
            // Floor 0.9 and a slow beat: long stretches where the rounded colour does not change.
            TestRig rig = DamageHealthRig.Healthy();
            rig.Settings.LowHealth.BeatsPerMinute = 30f;
            rig.Settings.LowHealth.FloorBrightness = 0.9f;
            rig.Settings.Sanitize();
            rig.Send(HapticEvent.Health(20f, 100f));
            rig.Run(4.0);

            var calls = Lightbar(rig);
            for (int i = 1; i < calls.Count; i++)
            {
                Assert.False(calls[i].A == calls[i - 1].A && calls[i].B == calls[i - 1].B && calls[i].C == calls[i - 1].C,
                    "the same colour was written twice in a row");
            }
            // Far fewer writes than the 30 per second the limit would allow (120 in four seconds), but the beats are still drawn.
            Assert.InRange(calls.Count, 10, 60);
            Assert.All(calls, c => Assert.InRange(c.A, 229f, 255f));
        }

        // ------------------------------------------------------------- giving the colour back

        [Fact]
        public void Recovery_RestoresTheUsersColour_ExactlyOnce_AndStopsWriting()
        {
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(1.0);
            Assert.True(rig.Output.LightbarOverridden);
            Assert.Empty(Restores(rig));

            double recovered = rig.Clock.Now;
            rig.Send(HapticEvent.Health(50f, 100f));
            // Immediately, not on the next frame.
            Assert.False(rig.Output.LightbarOverridden);
            OutputCall restore = Assert.Single(Restores(rig));
            Assert.Equal(recovered, restore.Time);
            Assert.Equal(OutputStatus.Sent, restore.Status);

            rig.Run(3.0);
            Assert.Single(Restores(rig));
            Assert.DoesNotContain(Lightbar(rig), c => c.Time >= recovered);
            Assert.Equal(OutputCallKind.LightbarRestore, rig.Output.Calls.Last(c => c.Kind != OutputCallKind.Rumble).Kind);
            Assert.False(rig.Output.LightbarOverridden);
            Assert.True(rig.Output.IsNeutral);
        }

        [Fact]
        public void EveryRecovery_RestoresOnce()
        {
            TestRig rig = DamageHealthRig.Healthy();
            for (int cycle = 1; cycle <= 3; cycle++)
            {
                rig.Send(HapticEvent.Health(15f, 100f));
                rig.Run(0.7);
                Assert.True(rig.Output.LightbarOverridden);
                Assert.Equal(cycle - 1, Restores(rig).Count);

                double recovered = rig.Clock.Now;
                rig.Send(HapticEvent.Health(80f, 100f));
                rig.Run(0.7);
                Assert.False(rig.Output.LightbarOverridden);
                Assert.Equal(cycle, Restores(rig).Count);
                Assert.DoesNotContain(Lightbar(rig), c => c.Time >= recovered);
            }
            Assert.False(EverRumbled(rig));
        }

        [Fact]
        public void RepeatedHealthySnapshots_DoNotRestoreAgain()
        {
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(0.5);
            rig.Send(HapticEvent.Health(50f, 100f));
            for (int i = 0; i < 20; i++)
            {
                rig.Send(HapticEvent.Health(50f + i, 100f));
                RunFrames(rig, 3);
            }
            Assert.Single(Restores(rig));
            Assert.False(rig.Output.LightbarOverridden);
        }

        [Fact]
        public void RepeatedLowSnapshots_DoNotRestartTheBeat()
        {
            // A game that reports health every frame must give the same lightbar as one that reports it once.
            TestRig once = DamageHealthRig.Low(20f);
            once.Run(2.0);

            TestRig everyFrame = DamageHealthRig.Low(20f);
            everyFrame.EveryFrame = _ => everyFrame.Send(HapticEvent.Health(20f, 100f));
            everyFrame.Run(2.0);

            Assert.Equal(
                Lightbar(once).Select(c => (c.Time, c.A, c.B, c.C)).ToList(),
                Lightbar(everyFrame).Select(c => (c.Time, c.A, c.B, c.C)).ToList());
            Assert.Empty(Restores(everyFrame));
        }

        // ------------------------------------------------------------- disabling

        [Fact]
        public void AlertDisabledInSettings_RestoresTheColour_AndStaysOff()
        {
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(0.5);
            Assert.True(rig.Output.LightbarOverridden);

            double disabled = rig.Clock.Now;
            rig.Settings.LowHealth.Enabled = false;
            RunFrames(rig, 1);   // picked up on the next frame, without any new game event
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.False(rig.Output.LightbarOverridden);
            Assert.Single(Restores(rig));

            rig.Send(HapticEvent.Health(5f, 100f));
            rig.Run(1.0);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.Single(Restores(rig));
            Assert.DoesNotContain(Lightbar(rig), c => c.Time > disabled);

            // Enabled again: the next snapshot brings the alert back.
            rig.Settings.LowHealth.Enabled = true;
            rig.Send(HapticEvent.Health(5f, 100f));
            rig.Run(0.2);
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            Assert.True(rig.Output.LightbarOverridden);
        }

        [Fact]
        public void AlertDisabledFromTheStart_NeverTouchesTheLightbar()
        {
            var rig = new TestRig();
            rig.Settings.LowHealth.Enabled = false;
            rig.Send(HapticEvent.Health(100f, 100f));
            rig.Run(0.1);
            rig.Send(HapticEvent.Health(5f, 100f));
            rig.Send(HapticEvent.Damage(4f, 1f, 100f, 1));
            rig.Run(1.5);

            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.Empty(Lightbar(rig));
            Assert.Empty(Restores(rig));
            Assert.Single(rig.RumbleBursts());   // damage itself is unaffected
        }

        // ------------------------------------------------------------- death and revive

        [Fact]
        public void Death_TurnsTheAlertOff_AndRestoresTheColour()
        {
            TestRig rig = DamageHealthRig.Low(10f);
            rig.Run(0.5);
            Assert.True(rig.Output.LightbarOverridden);

            double died = rig.Clock.Now;
            rig.Send(HapticEvent.Death());
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.False(rig.Output.LightbarOverridden);
            OutputCall restore = Assert.Single(Restores(rig));
            Assert.Equal(died, restore.Time);

            // Zero health reported while dead does not bring it back.
            rig.Send(HapticEvent.Health(0f, 100f));
            rig.Run(0.5);
            rig.Send(HapticEvent.Damage(5f, 0f, 100f, 9));
            rig.Run(1.0);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.DoesNotContain(Lightbar(rig), c => c.Time >= died);
            Assert.Single(Restores(rig));
            Assert.False(rig.Output.IsRumbling);   // the death vibration is over too
            Assert.True(rig.Output.IsNeutral);
        }

        [Fact]
        public void Revive_StillLow_TurnsTheAlertOnAgain()
        {
            TestRig rig = DamageHealthRig.Low(10f);
            rig.Run(0.5);
            rig.Send(HapticEvent.Death());
            rig.Run(1.0);
            Assert.False(rig.Output.LightbarOverridden);

            double revived = rig.Clock.Now;
            rig.Send(HapticEvent.Revive(20f, 100f));
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            rig.Run(0.5);
            Assert.True(rig.Output.LightbarOverridden);
            var after = Lightbar(rig).Where(c => c.Time > revived).ToList();
            Assert.NotEmpty(after);
            // A fresh beat: it starts from the revive, not from where the old one was.
            float brightness = Heartbeat.Evaluate(after[0].Time - revived, 75f, 0.04f);
            Assert.Equal((float)(byte)Math.Round(255 * brightness), after[0].A);
            Assert.Single(Restores(rig));
        }

        [Fact]
        public void Revive_Healthy_KeepsTheAlertOff()
        {
            TestRig rig = DamageHealthRig.Low(10f);
            rig.Run(0.5);
            rig.Send(HapticEvent.Death());
            rig.Run(1.0);

            double revived = rig.Clock.Now;
            rig.Send(HapticEvent.Revive(100f, 100f));
            rig.Run(1.0);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.False(rig.Output.LightbarOverridden);
            Assert.DoesNotContain(Lightbar(rig), c => c.Time >= revived);
            Assert.True(rig.Output.IsNeutral);

            // The health given at the revive is the new baseline for the hysteresis.
            rig.Send(HapticEvent.Health(27f, 100f));
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            rig.Send(HapticEvent.Health(25f, 100f));
            Assert.True(rig.Engine.IsLowHealthAlertActive);
        }

        [Fact]
        public void Revive_ReEvaluatesFromScratch_TheOldHysteresisIsForgotten()
        {
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(0.3);
            rig.Send(HapticEvent.Health(28f, 100f));   // in the band, alert kept on
            rig.Run(0.3);
            Assert.True(rig.Engine.IsLowHealthAlertActive);

            rig.Send(HapticEvent.Death());
            rig.Run(1.0);
            rig.Send(HapticEvent.Revive(28f, 100f));   // 28 % judged afresh is not low
            rig.Run(0.5);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.False(rig.Output.LightbarOverridden);
        }

        [Fact]
        public void HealthSnapshotLongAfterDeath_CountsAsRevive_AndIsReEvaluated()
        {
            TestRig rig = DamageHealthRig.Low(10f);
            rig.Run(0.3);
            rig.Send(HapticEvent.Death());
            Assert.False(rig.Engine.IsLowHealthAlertActive);

            rig.Run(0.5);
            rig.Send(HapticEvent.Health(15f, 100f));   // too soon after the death: still dead
            rig.Run(0.2);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.False(rig.Output.LightbarOverridden);

            rig.Run(1.5);   // 2.2 s after the death (default limit: 2 s)
            rig.Send(HapticEvent.Health(15f, 100f));
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            rig.Run(0.2);
            Assert.True(rig.Output.LightbarOverridden);

            // With the implicit revive switched off only a real Revive does it.
            TestRig strict = DamageHealthRig.Low(10f);
            strict.Settings.Death.ImplicitReviveMs = 0;
            strict.Run(0.3);
            strict.Send(HapticEvent.Death());
            strict.Run(3.0);
            strict.Send(HapticEvent.Health(15f, 100f));
            strict.Run(0.2);
            Assert.False(strict.Engine.IsLowHealthAlertActive);
            strict.Send(HapticEvent.Revive(15f, 100f));
            Assert.True(strict.Engine.IsLowHealthAlertActive);
        }

        // ------------------------------------------------------------- garbage

        [Theory]
        [InlineData(float.NaN, 100f)]
        [InlineData(50f, float.NaN)]
        [InlineData(float.NaN, float.NaN)]
        [InlineData(50f, 0f)]
        [InlineData(0f, 0f)]
        [InlineData(50f, -100f)]
        [InlineData(-1f, -1f)]
        [InlineData(-5f, 100f)]
        [InlineData(90f, -1f)]
        public void GarbageHealth_IsIgnored_WhileTheAlertIsOn(float current, float max)
        {
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(0.5);
            double garbage = rig.Clock.Now;
            rig.Send(HapticEvent.Health(current, max));
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            rig.Run(1.0);

            Assert.True(rig.Engine.IsLowHealthAlertActive);
            Assert.True(rig.Output.LightbarOverridden);
            Assert.Empty(Restores(rig));
            Assert.Contains(Lightbar(rig), c => c.Time > garbage);   // still pulsing
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeError);
        }

        [Theory]
        [InlineData(float.NaN, 100f)]
        [InlineData(5f, float.NaN)]
        [InlineData(float.NaN, float.NaN)]
        [InlineData(5f, 0f)]
        [InlineData(0f, 0f)]
        [InlineData(5f, -100f)]
        [InlineData(-1f, -1f)]
        [InlineData(-5f, 100f)]
        [InlineData(-5f, -100f)]
        public void GarbageHealth_IsIgnored_WhileHealthy(float current, float max)
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Send(HapticEvent.Health(current, max));
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            rig.Run(1.0);

            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.Empty(Lightbar(rig));
            Assert.Empty(Restores(rig));

            // The good value from before is still what the engine believes: a hit without its own max still scales by 100.
            double t0 = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(15f, float.NaN, float.NaN, 1));
            rig.Run(0.5);
            DamageHealthRig.Near(0.60, rig.PeakLow(t0, t0 + 0.5), DamageHealthRig.Level);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
        }

        [Theory]
        [InlineData(float.NaN, 100f)]
        [InlineData(5f, 0f)]
        [InlineData(5f, -100f)]
        [InlineData(-5f, 100f)]
        public void GarbageHealth_AsTheOnlyInformation_NeverStartsTheAlert(float current, float max)
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(current, max));
            rig.Send(HapticEvent.Damage(0f, current, max, 1));
            rig.Send(HapticEvent.Resume(current, max));
            rig.Send(HapticEvent.Revive(current, max));
            rig.Run(1.0);

            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.Empty(Lightbar(rig));
            Assert.Empty(Restores(rig));
        }

        [Fact]
        public void InfiniteMaxHealth_IsGarbage_AndDoesNotStartTheAlert()
        {
            // Today: HapticEngine.StoreHealth rejects NaN, max <= 0 and negative current, but not infinity.
            // 50 / +Infinity is a fraction of 0, so a healthy player gets the red heartbeat.
            TestRig rig = DamageHealthRig.Healthy();
            rig.Send(HapticEvent.Health(50f, float.PositiveInfinity));
            rig.Run(0.5);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.Empty(Lightbar(rig));
        }

        // ------------------------------------------------------------- health no longer known (level left)

        [Fact]
        public void HealthUnknown_EndsTheAlert_RestoresTheColour_AndForgetsTheHealth()
        {
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(0.5);
            Assert.True(rig.Output.LightbarOverridden);

            double left = rig.Clock.Now;
            rig.Send(HapticEvent.HealthUnknown());
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.False(rig.Output.LightbarOverridden);   // immediately
            OutputCall restore = Assert.Single(Restores(rig));
            Assert.Equal(left, restore.Time);
            Assert.Equal(new[] { "ok" }, Statuses(rig, "HealthUnknown"));
            Assert.Equal(new[] { "on", "off" }, States(rig, "low-health").Select(r => r.Text ?? ""));

            // Nothing that re-evaluates health can bring the alert back from the forgotten value...
            rig.Send(HapticEvent.Resume());
            rig.Send(HapticEvent.Death());
            rig.Run(1.0);
            rig.Send(HapticEvent.Revive());
            rig.Run(1.0);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.DoesNotContain(Lightbar(rig), c => c.Time >= left);
            Assert.Single(Restores(rig));

            // ...and a hit that does not carry its own max has nothing to scale by any more.
            rig.Send(HapticEvent.Damage(15f, float.NaN, float.NaN, 1));
            rig.Run(0.5);
            Assert.Equal(new[] { "max health unknown" }, Statuses(rig, "Damage"));
            Assert.Empty(rig.Effects("Damage"));

            // A real snapshot starts over.
            rig.Send(HapticEvent.Health(10f, 100f));
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            RunFrames(rig, 1);
            Assert.True(rig.Output.LightbarOverridden);
        }

        [Fact]
        public void HealthUnknown_WhileHealthy_TouchesNothing_AndRepeatingItIsHarmless()
        {
            TestRig healthy = DamageHealthRig.Healthy();
            for (int i = 0; i < 30; i++)
            {
                healthy.Send(HapticEvent.HealthUnknown());
                RunFrames(healthy, 1);
            }
            Assert.False(healthy.Engine.IsLowHealthAlertActive);
            Assert.Empty(Lightbar(healthy));
            Assert.Empty(Restores(healthy));
            Assert.False(EverRumbled(healthy));

            // Sent every frame after the alert was on (a title screen): one restore, not one per frame.
            TestRig low = DamageHealthRig.Low(20f);
            low.Run(0.5);
            for (int i = 0; i < 30; i++)
            {
                low.Send(HapticEvent.HealthUnknown());
                RunFrames(low, 1);
            }
            Assert.Single(Restores(low));
            Assert.False(low.Output.LightbarOverridden);
            Assert.False(EverRumbled(low));
        }

        [Fact]
        public void HealthUnknown_ForgetsTheHysteresis()
        {
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(0.3);
            rig.Send(HapticEvent.Health(28f, 100f));   // in the band: the alert stays on
            Assert.True(rig.Engine.IsLowHealthAlertActive);

            rig.Send(HapticEvent.HealthUnknown());
            rig.Send(HapticEvent.Health(28f, 100f));   // the same value in a new level is judged afresh
            rig.Run(0.5);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.False(rig.Output.LightbarOverridden);
            rig.Send(HapticEvent.Health(25f, 100f));
            Assert.True(rig.Engine.IsLowHealthAlertActive);
        }

        [Fact]
        public void HealthUnknown_WhileSuspended_KeepsTheBarDarkAfterResume()
        {
            // Leaving the match at low health: scene change, health gone, then the next scene starts.
            TestRig rig = DamageHealthRig.Low(10f);
            rig.Run(0.5);
            double left = rig.Clock.Now;
            rig.Send(HapticEvent.Suspend(SuspendReason.SceneChange));
            rig.Send(HapticEvent.HealthUnknown());
            rig.Run(1.0);
            rig.Send(HapticEvent.Resume());   // no health yet in the new scene
            rig.Run(1.0);

            Assert.Equal(new[] { "suspended" }, Statuses(rig, "HealthUnknown"));
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.DoesNotContain(Lightbar(rig), c => c.Time >= left);
            Assert.Single(Restores(rig));
            Assert.True(rig.Output.IsNeutral);
        }

        [Fact]
        public void HealthUnknown_AfterDeath_MeansAReviveWithoutHealthDoesNotAlert()
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Send(HapticEvent.Health(0f, 100f));
            rig.Send(HapticEvent.Death());
            rig.Send(HapticEvent.HealthUnknown());
            rig.Run(1.0);
            rig.Send(HapticEvent.Revive());   // the game does not say how much health the player came back with
            rig.Run(1.0);

            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.Empty(Lightbar(rig));
            Assert.Empty(Restores(rig));
        }

        [Fact]
        public void HealthUnknown_InADemo_OnlyAffectsTheSideItBelongsTo()
        {
            // A simulated one clears simulated health only.
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(0.3);
            rig.Send(HapticEvent.DemoBegin());
            rig.Send(HapticEvent.Health(10f, 100f).AsSimulated());
            rig.Run(0.3);
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            rig.Send(HapticEvent.HealthUnknown().AsSimulated());
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.False(rig.Output.LightbarOverridden);
            rig.Send(HapticEvent.DemoEnd());
            Assert.True(rig.Engine.IsLowHealthAlertActive);   // the real player is still at 20 %

            // A real one during a demo leaves the demo's alert alone and is believed afterwards.
            rig.Send(HapticEvent.DemoBegin());
            rig.Send(HapticEvent.Health(10f, 100f).AsSimulated());
            rig.Run(0.3);
            rig.Send(HapticEvent.HealthUnknown());
            Assert.Equal("demo running", Statuses(rig, "HealthUnknown").Last());
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            rig.Run(0.3);
            Assert.True(rig.Output.LightbarOverridden);
            rig.Send(HapticEvent.DemoEnd());
            rig.Run(0.5);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.False(rig.Output.LightbarOverridden);

            // A simulated one outside a demo is ignored.
            TestRig real = DamageHealthRig.Low(20f);
            real.Run(0.3);
            real.Send(HapticEvent.HealthUnknown().AsSimulated());
            real.Run(0.3);
            Assert.Equal(new[] { "no demo running" }, Statuses(real, "HealthUnknown"));
            Assert.True(real.Engine.IsLowHealthAlertActive);
            Assert.True(real.Output.LightbarOverridden);
            Assert.Empty(Restores(real));
        }

        [Fact]
        public void HealthUnknown_IsLogged_AndSurvivesAReplay()
        {
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(0.5);
            rig.Send(HapticEvent.HealthUnknown());
            rig.Run(0.2);

            List<string> lines = rig.Log.Records.Select(r => r.ToJson()).ToList();
            ReplayResult replay = HapticReplay.Run(lines, Reference.Settings());
            Assert.Equal(0, replay.LinesIgnored);
            Assert.Equal(3, replay.EventsReplayed);   // Health, Health, HealthUnknown
            Assert.Contains(replay.Calls, c => c.Kind == OutputCallKind.Lightbar);
            Assert.Single(replay.Calls, c => c.Kind == OutputCallKind.LightbarRestore);
            Assert.True(replay.EndedNeutral);

            // Without that line the replayed alert would simply go on.
            ReplayResult without = HapticReplay.Run(lines.Where(l => !l.Contains("HealthUnknown")), Reference.Settings());
            Assert.Equal(2, without.EventsReplayed);
            Assert.False(without.EndedNeutral);
            Assert.DoesNotContain(without.Calls, c => c.Kind == OutputCallKind.LightbarRestore);
        }

        // ------------------------------------------------------------- suspension

        [Fact]
        public void LowHealthReachedWhileSuspended_LightsTheBarOnlyAfterResume()
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Send(HapticEvent.Suspend(SuspendReason.Paused));
            rig.Send(HapticEvent.Health(10f, 100f));
            rig.Run(1.0);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.Empty(Lightbar(rig));
            Assert.Empty(Restores(rig));
            Assert.Equal("suspended", Statuses(rig, "Health").Last());

            double resumed = rig.Clock.Now;
            rig.Send(HapticEvent.Resume());   // the game gives no health on return: the tracked one is used
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            RunFrames(rig, 1);
            Assert.True(rig.Output.LightbarOverridden);
            Assert.All(Lightbar(rig), c => Assert.True(c.Time > resumed));
            Assert.False(EverRumbled(rig));
        }

        [Fact]
        public void Resume_ReEvaluates_FromTheHealthItIsGiven()
        {
            // Low while suspended, healthy again at the moment of return: nothing lights up.
            TestRig recovered = DamageHealthRig.Healthy();
            recovered.Send(HapticEvent.Suspend(SuspendReason.FocusLost));
            recovered.Send(HapticEvent.Health(10f, 100f));
            recovered.Run(0.5);
            recovered.Send(HapticEvent.Resume(90f, 100f));
            recovered.Run(0.5);
            Assert.False(recovered.Engine.IsLowHealthAlertActive);
            Assert.Empty(Lightbar(recovered));

            // Healthy before, low at the moment of return: the alert starts.
            TestRig worse = DamageHealthRig.Healthy();
            worse.Send(HapticEvent.Suspend(SuspendReason.FocusLost));
            worse.Run(0.5);
            worse.Send(HapticEvent.Resume(10f, 100f));
            Assert.True(worse.Engine.IsLowHealthAlertActive);
            worse.Run(0.5);
            Assert.True(worse.Output.LightbarOverridden);
        }

        [Theory]
        [InlineData(SuspendReason.Paused)]
        [InlineData(SuspendReason.FocusLost)]
        [InlineData(SuspendReason.SceneChange)]    // leaving the match
        [InlineData(SuspendReason.Disconnected)]
        [InlineData(SuspendReason.Disabled)]
        public void Suspend_RestoresTheColourAtOnce_AndResumeLightsItAgainWhileStillLow(SuspendReason reason)
        {
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(0.5);
            Assert.True(rig.Output.LightbarOverridden);

            double suspended = rig.Clock.Now;
            rig.Send(HapticEvent.Suspend(reason));
            Assert.False(rig.Output.LightbarOverridden);   // without waiting for a frame
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            OutputCall restore = Assert.Single(Restores(rig));
            Assert.Equal(suspended, restore.Time);

            rig.Send(HapticEvent.Health(15f, 100f));       // still low while away
            rig.Run(1.0);
            Assert.DoesNotContain(Lightbar(rig), c => c.Time >= suspended);
            Assert.Single(Restores(rig));
            Assert.True(rig.Output.IsNeutral);

            double resumed = rig.Clock.Now;
            rig.Send(HapticEvent.Resume());
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            RunFrames(rig, 1);
            Assert.True(rig.Output.LightbarOverridden);    // written again at once: the controller may be a new one
            Assert.Contains(Lightbar(rig), c => c.Time > resumed);

            rig.Send(HapticEvent.Health(100f, 100f));
            rig.Run(0.5);
            Assert.Equal(2, Restores(rig).Count);
            Assert.False(rig.Output.LightbarOverridden);
        }

        [Fact]
        public void LeavingTheMatch_ThenANewMatchAtFullHealth_LeavesTheLightbarAlone()
        {
            TestRig rig = DamageHealthRig.Low(5f);
            rig.Run(0.5);
            double left = rig.Clock.Now;
            rig.Send(HapticEvent.Suspend(SuspendReason.SceneChange));
            rig.Run(2.0);
            rig.Send(HapticEvent.Resume(100f, 100f));
            rig.Run(2.0);

            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.Single(Restores(rig));
            Assert.DoesNotContain(Lightbar(rig), c => c.Time >= left);
            Assert.True(rig.Output.IsNeutral);
        }

        // ------------------------------------------------------------- output problems

        [Fact]
        public void OutputWithoutLightbar_GetsNoLightbarCalls_AndOneUnsupportedLogRecord()
        {
            TestRig rig = DamageHealthRig.Low(10f, OutputCapabilities.Rumble | OutputCapabilities.Triggers);
            rig.Run(2.0);
            rig.Send(HapticEvent.Health(90f, 100f));
            rig.Run(0.5);
            rig.Send(HapticEvent.Health(10f, 100f));   // low a second time
            rig.Run(2.0);
            rig.Send(HapticEvent.Death());
            rig.Run(1.0);
            rig.Engine.Shutdown();

            Assert.Empty(Lightbar(rig));
            Assert.Empty(Restores(rig));
            HapticLogRecord unsupported = Assert.Single(Outputs(rig, "lightbar"));
            Assert.Equal("Unsupported", unsupported.Status);
            Assert.Empty(Outputs(rig, "lightbar-restore"));
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeError);
            // And low health still causes no rumble as a substitute (only the death vibration was played).
            Assert.Single(rig.RumbleBursts());
            Assert.Single(rig.Effects("Death"), r => r.Text == "start");
        }

        [Fact]
        public void LightbarCapabilityAppearingLater_IsUsedFromThenOn()
        {
            TestRig rig = DamageHealthRig.Low(10f, OutputCapabilities.Rumble);
            rig.Run(1.0);
            Assert.Empty(Lightbar(rig));

            rig.Output.Capabilities = OutputCapabilities.Rumble | OutputCapabilities.Lightbar;   // a DualSense was plugged in
            RunFrames(rig, 1);
            Assert.True(rig.Output.LightbarOverridden);

            rig.Send(HapticEvent.Health(100f, 100f));
            Assert.False(rig.Output.LightbarOverridden);
            Assert.Single(Restores(rig));
        }

        [Theory]
        [InlineData(OutputStatus.Failed)]
        [InlineData(OutputStatus.Unavailable)]
        public void LightbarThatCannotBeWritten_IsRetried_AndShownOnceTheControllerAnswers(OutputStatus failure)
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Output.ForcedStatus = failure;
            rig.Send(HapticEvent.Health(10f, 100f));
            rig.Run(1.0);

            Assert.True(rig.Engine.IsLowHealthAlertActive);
            Assert.False(rig.Output.LightbarOverridden);
            var attempts = Lightbar(rig);
            Assert.True(attempts.Count >= 5, "the engine must keep trying");
            Assert.All(attempts, c => Assert.Equal(failure, c.Status));
            for (int i = 1; i < attempts.Count; i++)
            {
                Assert.True(attempts[i].Time - attempts[i - 1].Time >= 1.0 / 30 - 1e-9, "retries must respect UpdateHz");
            }

            rig.Output.ForcedStatus = null;
            rig.Run(0.1);
            Assert.True(rig.Output.LightbarOverridden);

            // The log shows the first attempt and the change of outcome, not one line per attempt.
            Assert.Equal(new[] { failure.ToString(), "Sent" }, Outputs(rig, "lightbar").Select(r => r.Status ?? ""));
        }

        [Theory]
        [InlineData(OutputStatus.Failed)]
        [InlineData(OutputStatus.Unavailable)]
        public void RestoreThatFails_IsRetriedUntilItSucceeds(OutputStatus failure)
        {
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(0.5);
            Assert.True(rig.Output.LightbarOverridden);

            rig.Output.ForcedStatus = failure;
            double recovered = rig.Clock.Now;
            rig.Send(HapticEvent.Health(100f, 100f));
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            rig.Run(1.1);

            var failed = Restores(rig);
            Assert.InRange(failed.Count, 3, 12);            // the first attempt plus paced retries
            Assert.All(failed, c => Assert.Equal(failure, c.Status));
            Assert.Equal(recovered, failed[0].Time);
            Assert.True(rig.Output.LightbarOverridden);     // the user's colour is not back yet

            rig.Output.ForcedStatus = null;
            rig.Run(0.5);
            var all = Restores(rig);
            Assert.Equal(failed.Count + 1, all.Count);
            Assert.Equal(OutputStatus.Sent, all[all.Count - 1].Status);
            Assert.False(rig.Output.LightbarOverridden);

            rig.Run(3.0);
            Assert.Equal(failed.Count + 1, Restores(rig).Count);   // nothing more once it worked
            Assert.DoesNotContain(Lightbar(rig), c => c.Time >= recovered);
            for (int i = 1; i < all.Count; i++)
            {
                Assert.True(all[i].Time - all[i - 1].Time >= 0.1, "retries must be paced, not sent every frame");
            }

            var logged = Outputs(rig, "lightbar-restore");
            Assert.Equal(all.Count, logged.Count);
            Assert.Equal("Sent", logged[logged.Count - 1].Status);
            Assert.All(logged.Take(logged.Count - 1), r => Assert.Equal(failure.ToString(), r.Status));
        }

        [Fact]
        public void RestoreThatNeverSucceeds_StopsBeingRetried_AndShutdownStillTries()
        {
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(0.5);
            rig.Output.ForcedStatus = OutputStatus.Failed;
            rig.Send(HapticEvent.Health(100f, 100f));
            rig.Run(20.0);

            int attempts = Restores(rig).Count;
            Assert.InRange(attempts, 10, 200);
            rig.Run(10.0);
            Assert.Equal(attempts, Restores(rig).Count);   // bounded: it gave up

            // The controller answers again later: quitting still gives the colour back.
            rig.Output.ForcedStatus = null;
            rig.Engine.Shutdown(SuspendReason.Quit);
            Assert.False(rig.Output.LightbarOverridden);
            Assert.True(Restores(rig).Count > attempts);
            Assert.Equal(OutputStatus.Sent, Restores(rig).Last().Status);
        }

        [Fact]
        public void RestoreThatFailedAtSuspend_IsRetriedWhileSuspended()
        {
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(0.5);
            rig.Output.ForcedStatus = OutputStatus.Unavailable;   // the controller dropped out
            double suspended = rig.Clock.Now;
            rig.Send(HapticEvent.Suspend(SuspendReason.Disconnected));
            rig.Run(0.6);
            Assert.True(Restores(rig).Count >= 2);
            Assert.True(rig.Output.LightbarOverridden);

            rig.Output.ForcedStatus = null;                        // and came back
            rig.Run(0.5);
            Assert.False(rig.Output.LightbarOverridden);
            Assert.Equal(OutputStatus.Sent, Restores(rig).Last().Status);
            int count = Restores(rig).Count;
            rig.Run(2.0);
            Assert.Equal(count, Restores(rig).Count);
            Assert.DoesNotContain(Lightbar(rig), c => c.Time >= suspended);   // nothing was written while away
        }

        [Fact]
        public void RestoreStillPendingAtResume_KeepsBeingRetriedAfterIt()
        {
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(0.5);
            rig.Output.ForcedStatus = OutputStatus.Unavailable;
            rig.Send(HapticEvent.Suspend(SuspendReason.Disconnected));
            rig.Run(0.4);
            rig.Send(HapticEvent.Resume(100f, 100f));   // the game goes on, healthy, before the controller answers
            rig.Run(0.4);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.True(rig.Output.LightbarOverridden);

            rig.Output.ForcedStatus = null;
            rig.Run(0.5);
            Assert.False(rig.Output.LightbarOverridden);
            Assert.Equal(OutputStatus.Sent, Restores(rig).Last().Status);
            Assert.True(rig.Output.IsNeutral);
        }

        [Fact]
        public void AfterTheRestoreRetriesRanOut_TheNextRecoveryRestoresNormally()
        {
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(0.5);
            rig.Output.ForcedStatus = OutputStatus.Failed;
            rig.Send(HapticEvent.Health(100f, 100f));
            rig.Run(20.0);
            int attempts = Restores(rig).Count;
            rig.Run(5.0);
            Assert.Equal(attempts, Restores(rig).Count);   // it has given up
            rig.Output.ForcedStatus = null;

            // The alert still works afterwards, and its recovery gives the colour back as usual.
            rig.Send(HapticEvent.Health(10f, 100f));
            rig.Run(0.5);
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            Assert.True(rig.Output.LightbarOverridden);
            rig.Send(HapticEvent.Health(100f, 100f));
            Assert.False(rig.Output.LightbarOverridden);
            Assert.Equal(attempts + 1, Restores(rig).Count);
            Assert.Equal(OutputStatus.Sent, Restores(rig).Last().Status);
            rig.Run(2.0);
            Assert.Equal(attempts + 1, Restores(rig).Count);
        }

        [Fact]
        public void LowAgainWhileARestoreIsPending_ShowsTheAlert_AndTheNextRecoveryRestores()
        {
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(0.5);
            rig.Output.ForcedStatus = OutputStatus.Failed;
            rig.Send(HapticEvent.Health(100f, 100f));   // restore fails, stays pending
            rig.Run(0.1);
            rig.Output.ForcedStatus = null;

            rig.Send(HapticEvent.Health(10f, 100f));    // low again before the retry
            rig.Run(1.0);
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            Assert.True(rig.Output.LightbarOverridden);
            int restoresWhileLow = Restores(rig).Count;
            Assert.Equal(1, restoresWhileLow);          // no restore may fire while the alert owns the lightbar

            rig.Send(HapticEvent.Health(100f, 100f));
            rig.Run(1.0);
            Assert.False(rig.Output.LightbarOverridden);
            Assert.Equal(2, Restores(rig).Count);
        }

        // ------------------------------------------------------------- shutdown

        [Theory]
        [InlineData(SuspendReason.Disabled)]
        [InlineData(SuspendReason.Quit)]
        public void Shutdown_WhileTheAlertIsOn_RestoresTheColour_AndTheEngineIsInert(SuspendReason reason)
        {
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(0.5);
            Assert.True(rig.Output.LightbarOverridden);

            double end = rig.Clock.Now;
            rig.Engine.Shutdown(reason);
            Assert.True(rig.Engine.IsDisposed);
            Assert.False(rig.Output.LightbarOverridden);
            Assert.True(rig.Output.IsNeutral);
            Assert.NotEmpty(Restores(rig));
            Assert.All(Restores(rig), c => { Assert.Equal(end, c.Time); Assert.Equal(OutputStatus.Sent, c.Status); });
            Assert.Equal(OutputCallKind.LightbarRestore, rig.Output.Calls.Last(c => c.Kind == OutputCallKind.Lightbar || c.Kind == OutputCallKind.LightbarRestore).Kind);

            int calls = rig.Output.Calls.Count;
            rig.Send(HapticEvent.Health(5f, 100f));
            rig.Send(HapticEvent.Damage(50f, 5f, 100f, 1));
            rig.Send(HapticEvent.Resume(5f, 100f));
            rig.Run(1.0);
            Assert.Equal(calls, rig.Output.Calls.Count);
            Assert.True(rig.Output.IsNeutral);
        }

        [Fact]
        public void Shutdown_AfterTheAlertWasShownEarlier_RestoresOnceMore()
        {
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(0.5);
            rig.Send(HapticEvent.Health(100f, 100f));
            rig.Run(0.5);
            Assert.Single(Restores(rig));

            double end = rig.Clock.Now;
            rig.Engine.Shutdown();
            var restores = Restores(rig);
            Assert.True(restores.Count >= 2, "a lightbar the mod has touched is always given back at shutdown");
            Assert.Equal(end, restores[restores.Count - 1].Time);
            Assert.False(rig.Output.LightbarOverridden);
        }

        [Fact]
        public void Shutdown_WhenTheLightbarWasNeverTouched_LeavesItAlone()
        {
            TestRig healthy = DamageHealthRig.Healthy();
            healthy.Send(HapticEvent.Damage(10f, 90f, 100f, 1));
            healthy.Run(0.5);
            healthy.Engine.Shutdown();
            Assert.Empty(Lightbar(healthy));
            Assert.Empty(Restores(healthy));

            // Low, but shut down before a single frame could write the lightbar.
            TestRig low = DamageHealthRig.Low(10f);
            low.Engine.Shutdown();
            Assert.Empty(Lightbar(low));
            Assert.Empty(Restores(low));
        }

        // ------------------------------------------------------------- log

        [Fact]
        public void Log_RecordsTheAlertTransitions_AndTheLightbarOutput()
        {
            TestRig rig = DamageHealthRig.Healthy();
            double on = rig.Clock.Now;
            rig.Send(HapticEvent.Health(20f, 100f));
            rig.Run(1.0);
            double off = rig.Clock.Now;
            rig.Send(HapticEvent.Health(80f, 100f));
            rig.Run(0.2);

            var states = States(rig, "low-health");
            Assert.Equal(new[] { "on", "off" }, states.Select(r => r.Text ?? ""));
            Assert.Equal(on, states[0].T, 9);
            Assert.Equal(off, states[1].T, 9);

            // The lightbar is written many times per second: one line for the first write, not one per write.
            HapticLogRecord set = Assert.Single(Outputs(rig, "lightbar"));
            Assert.Equal("Sent", set.Status);
            Assert.Equal("recording", set.Text);
            OutputCall first = Lightbar(rig)[0];
            Assert.Equal(first.Time, set.T, 9);
            Assert.Equal(first.A, set.A);
            Assert.Equal(first.B, set.B);
            Assert.Equal(first.C, set.C);

            HapticLogRecord restore = Assert.Single(Outputs(rig, "lightbar-restore"));
            Assert.Equal("Sent", restore.Status);
            Assert.Equal(off, restore.T, 9);

            var health = rig.Events("Health").ToList();
            Assert.Equal(3, health.Count);
            Assert.All(health, r => { Assert.Equal("ok", r.Status); Assert.Equal(100f, r.C); Assert.False(r.Sim); });
            Assert.Equal(new[] { 100f, 20f, 80f }, health.Select(r => r.B));
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeError);
        }

        // ------------------------------------------------------------- demo: simulated health

        [Fact]
        public void SimulatedLowHealth_LightsTheBarInTheDemo_AndLeavesRealHealthAlone()
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Send(HapticEvent.DemoBegin());
            Assert.True(rig.Engine.IsDemoActive);
            rig.Send(HapticEvent.Health(10f, 100f).AsSimulated());
            Assert.True(rig.Engine.IsLowHealthAlertActive);
            rig.Run(0.5);
            Assert.True(rig.Output.LightbarOverridden);

            double ended = rig.Clock.Now;
            rig.Send(HapticEvent.DemoEnd());
            Assert.False(rig.Engine.IsLowHealthAlertActive);   // the real player is at full health
            Assert.False(rig.Output.LightbarOverridden);
            Assert.Single(Restores(rig));
            rig.Run(1.0);
            Assert.DoesNotContain(Lightbar(rig), c => c.Time >= ended);

            // Real health is still 100 / 100: a real hit without its own max scales by it.
            double t0 = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(15f, float.NaN, float.NaN, 1));
            rig.Run(0.5);
            DamageHealthRig.Near(0.60, rig.PeakLow(t0, t0 + 0.5), DamageHealthRig.Level);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
        }

        [Fact]
        public void RealAlert_StepsAsideForTheDemo_AndComesBackAfterIt()
        {
            TestRig rig = DamageHealthRig.Low(20f);
            rig.Run(0.5);
            Assert.True(rig.Output.LightbarOverridden);

            double began = rig.Clock.Now;
            rig.Send(HapticEvent.DemoBegin());
            Assert.False(rig.Engine.IsLowHealthAlertActive);   // the demo starts from a clean state
            Assert.False(rig.Output.LightbarOverridden);
            rig.Run(0.5);
            Assert.DoesNotContain(Lightbar(rig), c => c.Time >= began);

            double ended = rig.Clock.Now;
            rig.Send(HapticEvent.DemoEnd());
            Assert.True(rig.Engine.IsLowHealthAlertActive);    // real health is still 20 %
            RunFrames(rig, 1);
            Assert.True(rig.Output.LightbarOverridden);
            Assert.Contains(Lightbar(rig), c => c.Time > ended);
        }

        [Fact]
        public void RealHealthAndDamageDuringTheDemo_AreTracked_ButNotFelt()
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Send(HapticEvent.DemoBegin());
            rig.Send(HapticEvent.Damage(80f, 20f, 100f, 1));   // a real hit while the demo plays
            rig.Run(0.5);
            Assert.False(EverRumbled(rig));
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.Empty(Lightbar(rig));
            Assert.Equal(new[] { "demo running" }, Statuses(rig, "Damage"));

            rig.Send(HapticEvent.DemoEnd());
            Assert.True(rig.Engine.IsLowHealthAlertActive);    // the real player is at 20 %
            rig.Run(0.5);
            Assert.True(rig.Output.LightbarOverridden);
            Assert.False(EverRumbled(rig));                   // the old hit is not replayed

            // And the other way round: real recovery during a demo is believed afterwards.
            rig.Send(HapticEvent.DemoBegin());
            rig.Send(HapticEvent.Health(90f, 100f));
            rig.Send(HapticEvent.DemoEnd());
            rig.Run(0.5);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.False(rig.Output.LightbarOverridden);
        }

        [Fact]
        public void SimulatedEventsWithoutADemo_NeverTouchRealHealth()
        {
            TestRig rig = DamageHealthRig.Healthy();
            rig.Send(HapticEvent.Health(5f, 100f).AsSimulated());
            rig.Send(HapticEvent.Damage(90f, 5f, 100f, 1).AsSimulated());
            rig.Run(1.0);

            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.Empty(Lightbar(rig));
            Assert.False(EverRumbled(rig));
            Assert.Equal("no demo running", Statuses(rig, "Health").Last());
            Assert.Equal(new[] { "no demo running" }, Statuses(rig, "Damage"));
        }
    }
}
