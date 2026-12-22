using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DualSenseHaptics.Core;
using Xunit;

namespace DualSenseHaptics.Core.Tests
{
    /// <summary>
    /// Shared helpers for the charged-attack (adaptive trigger) and talisman tests.
    /// Everything runs on the simulated clock of <see cref="TestRig"/> at 120 fps.
    /// </summary>
    public abstract class ChargeTalismanTestBase
    {
        protected const double Frame = TestRig.Frame;
        protected const double Eps = 1e-6;

        /// <summary>Rumble reaches the output in steps of 0.01: half a step plus float slack.</summary>
        protected const double Tol = 0.0075;

        /// <summary>What the motors were doing right after one engine tick.</summary>
        protected readonly struct Sample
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
        }

        /// <summary>Same loop as <see cref="TestRig.Run"/>, but remembers the motor state after every tick.</summary>
        protected static List<Sample> RunSampled(TestRig rig, double seconds)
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

        protected static void Feed(TestRig rig, Func<double, HapticEvent> make)
        {
            rig.EveryFrame = now => rig.Send(make(now));
        }

        protected static void StopFeeding(TestRig rig)
        {
            rig.EveryFrame = null;
        }

        protected static void FeedCharge(TestRig rig, TriggerSide? side, float progress)
        {
            Feed(rig, _ => HapticEvent.ChargeProgress(side, progress));
        }

        protected static void FeedCharge(TestRig rig, TriggerSide? side, Func<double, float> progress)
        {
            Feed(rig, now => HapticEvent.ChargeProgress(side, progress(now)));
        }

        protected static void FeedPrepare(TestRig rig, float progress = -1f)
        {
            Feed(rig, _ => HapticEvent.TalismanPrepare(progress));
        }

        protected static List<OutputCall> Sets(TestRig rig)
        {
            return rig.Output.CallsOf(OutputCallKind.Trigger);
        }

        protected static List<OutputCall> Clears(TestRig rig)
        {
            return rig.Output.CallsOf(OutputCallKind.TriggerClear);
        }

        protected static float Strength(TestRig rig, TriggerSide side)
        {
            return side == TriggerSide.Left ? rig.Output.LeftTriggerStrength : rig.Output.RightTriggerStrength;
        }

        protected static TriggerSide Other(TriggerSide side)
        {
            return side == TriggerSide.Left ? TriggerSide.Right : TriggerSide.Left;
        }

        /// <summary>
        /// The trigger was released at <paramref name="time"/> (in the Submit itself, no tick needed), and nothing
        /// was released before that. Returns the number of clear commands so far, to check that no more follow.
        /// </summary>
        protected static int AssertReleasedAt(TestRig rig, TriggerSide side, double time)
        {
            List<OutputCall> clears = Clears(rig);
            Assert.Contains(clears, c => c.Side == side && c.Status == OutputStatus.Sent && Math.Abs(c.Time - time) < 1e-9);
            Assert.All(clears, c => Near(time, c.Time, 1e-9, "time of a trigger clear"));
            Assert.Equal(0f, Strength(rig, side));
            return clears.Count;
        }

        /// <summary>Resistance the requirements ask for at a given charge progress (0..1).</summary>
        protected static float ExpectedStrength(HapticSettings s, float progress)
        {
            return s.Charge.MinStrength + (s.Charge.MaxStrength - s.Charge.MinStrength) * progress;
        }

        /// <summary>Preparation level a given ramp position (0..1) must produce, after master and ceiling.</summary>
        protected static void PrepareLevel(HapticSettings s, double k, out double low, out double high)
        {
            TalismanSettings t = s.Talisman;
            if (k < 0.0) k = 0.0;
            if (k > 1.0) k = 1.0;
            double raw = t.PrepareStartIntensity + (t.PrepareEndIntensity - t.PrepareStartIntensity) * k;
            low = Math.Min(raw * s.MasterIntensity, s.MaxRumble);
            high = Math.Min(raw * t.PrepareHighRatio * s.MasterIntensity, s.MaxRumble);
        }

        /// <summary>Preparation level when the game gives no progress: the ramp follows time.</summary>
        protected static void PrepareLevelByTime(HapticSettings s, double secondsSinceStart, out double low, out double high)
        {
            PrepareLevel(s, secondsSinceStart / (s.Talisman.PrepareRampMs / 1000.0), out low, out high);
        }

        protected static List<HapticLogRecord> States(TestRig rig, string name)
        {
            return rig.Log.Records.Where(r => r.Type == HapticLogRecord.TypeState && r.Name == name).ToList();
        }

        protected static List<HapticLogRecord> OutputRecords(TestRig rig, string name)
        {
            return rig.Log.Records.Where(r => r.Type == HapticLogRecord.TypeOutput && r.Name == name).ToList();
        }

        protected static bool EverRumbled(TestRig rig)
        {
            return rig.Rumble.Any(c => c.A > 0f || c.B > 0f);
        }

        protected static double Frac(double v)
        {
            return v - Math.Floor(v);
        }

        /// <summary>Never the machine's culture (pt-BR uses a decimal comma).</summary>
        protected static string Inv(double v)
        {
            return v.ToString("0.######", CultureInfo.InvariantCulture);
        }

        protected static void Near(double expected, double actual, double tolerance, string what)
        {
            Assert.True(Math.Abs(expected - actual) <= tolerance,
                what + ": expected " + Inv(expected) + " +/- " + Inv(tolerance) + " but was " + Inv(actual));
        }

        protected static void Between(double actual, double min, double max, string what)
        {
            Assert.True(actual >= min && actual <= max,
                what + ": expected " + Inv(min) + " .. " + Inv(max) + " but was " + Inv(actual));
        }
    }

    // =====================================================================================
    // Charged attack -> progressive resistance on the trigger the attack is bound to.
    // =====================================================================================

    public class ChargeTalismanChargeTests : ChargeTalismanTestBase
    {
        // ------------------------------------------------------------ which trigger, how strong

        [Theory]
        [InlineData(TriggerSide.Left)]
        [InlineData(TriggerSide.Right)]
        public void Charge_OnATrigger_SetsResistanceOnThatTriggerOnly(TriggerSide side)
        {
            var rig = new TestRig();
            FeedCharge(rig, side, 0.5f);
            rig.Run(0.5);

            List<OutputCall> sets = Sets(rig);
            Assert.NotEmpty(sets);
            Assert.All(sets, c =>
            {
                Assert.Equal(side, c.Side);
                Assert.Equal(OutputStatus.Sent, c.Status);
            });
            Assert.True(sets[0].Time <= Frame + Eps, "the resistance must start on the first frame that reports a charge");
            Assert.Empty(Clears(rig));
            Near(ExpectedStrength(rig.Settings, 0.5f), Strength(rig, side), 1e-4, "strength on the charged trigger");
            Assert.Equal(0f, Strength(rig, Other(side)));
            Assert.True(rig.Engine.IsCharging);
        }

        [Theory]
        [InlineData(0f, 0.15f)]
        [InlineData(0.25f, 0.325f)]
        [InlineData(0.5f, 0.5f)]
        [InlineData(0.75f, 0.675f)]
        [InlineData(1f, 0.85f)]
        public void Charge_Strength_IsLinearFromMinStrengthToMaxStrength(float progress, float expectedStrength)
        {
            var rig = new TestRig();
            FeedCharge(rig, TriggerSide.Right, progress);
            rig.Run(0.5);

            // A steady progress value is one command, not one per frame.
            OutputCall call = Assert.Single(Sets(rig));
            Near(expectedStrength, call.B, 1e-4, "strength");
            Near(0.10, call.A, 1e-6, "start position (default)");
            Assert.Equal(TriggerSide.Right, call.Side);
        }

        [Fact]
        public void Charge_StrengthGrowsMonotonically_FollowingTheRealProgress()
        {
            var rig = new TestRig();
            const double chargeSeconds = 2.0;
            Func<double, float> progress = now => (float)Math.Min(1.0, now / chargeSeconds);
            FeedCharge(rig, TriggerSide.Right, progress);
            rig.Run(2.5);

            ChargeSettings c = rig.Settings.Charge;
            List<OutputCall> sets = Sets(rig);
            Assert.True(sets.Count >= 10, "a two second charge must be felt as a progression, not as a couple of steps");
            Between(sets[0].B, c.MinStrength - 1e-4, c.MinStrength + 0.01, "first strength");
            for (int i = 0; i < sets.Count; i++)
            {
                Assert.Equal(TriggerSide.Right, sets[i].Side);
                Near(ExpectedStrength(rig.Settings, progress(sets[i].Time)), sets[i].B, 1e-4, "strength at " + Inv(sets[i].Time) + " s");
                Between(sets[i].B, c.MinStrength - 1e-4, c.MaxStrength + 1e-4, "strength range");
                if (i > 0) Assert.True(sets[i].B > sets[i - 1].B, "the resistance must never drop while the charge grows");
            }
            Between(sets[sets.Count - 1].B, c.MaxStrength - 0.04, c.MaxStrength + 1e-4, "strength at full charge");
            Between(rig.Output.RightTriggerStrength, c.MaxStrength - 0.04, c.MaxStrength + 1e-4, "controller state at full charge");
            Assert.Equal(0f, rig.Output.LeftTriggerStrength);
            Assert.Empty(Clears(rig));
        }

        [Fact]
        public void Charge_StrengthFollowsProgressDown_WhenTheChargeDrops()
        {
            var rig = new TestRig();
            FeedCharge(rig, TriggerSide.Right, 0.9f);
            rig.Run(0.3);
            FeedCharge(rig, TriggerSide.Right, 0.2f);
            rig.Run(0.3);

            List<OutputCall> sets = Sets(rig);
            Assert.Equal(2, sets.Count);
            Near(ExpectedStrength(rig.Settings, 0.9f), sets[0].B, 1e-4, "strength at 90%");
            Near(ExpectedStrength(rig.Settings, 0.2f), sets[1].B, 1e-4, "strength back at 20%");
            Near(ExpectedStrength(rig.Settings, 0.2f), rig.Output.RightTriggerStrength, 1e-4, "controller state");
            Assert.Empty(Clears(rig));
        }

        [Fact]
        public void Charge_UsesConfiguredStartPositionAndStrengthRange()
        {
            var rig = new TestRig();
            rig.Settings.Charge.StartPosition = 0.3f;
            rig.Settings.Charge.MinStrength = 0.2f;
            rig.Settings.Charge.MaxStrength = 0.6f;
            rig.Settings.Sanitize();

            FeedCharge(rig, TriggerSide.Left, 0f);
            rig.Run(0.2);
            FeedCharge(rig, TriggerSide.Left, 1f);
            rig.Run(0.2);

            List<OutputCall> sets = Sets(rig);
            Assert.Equal(2, sets.Count);
            Assert.All(sets, c =>
            {
                Assert.Equal(0.3f, c.A);
                Assert.Equal(TriggerSide.Left, c.Side);
            });
            Near(0.2, sets[0].B, 1e-4, "strength with no charge yet");
            Near(0.6, sets[1].B, 1e-4, "strength at full charge");
        }

        [Theory]
        [InlineData(-0.5f, 0.15f)]
        [InlineData(1.7f, 0.85f)]
        [InlineData(float.NaN, 0.15f)]
        [InlineData(float.NegativeInfinity, 0.15f)]
        [InlineData(float.PositiveInfinity, 0.85f)]
        public void Charge_ProgressOutOfRange_IsClamped(float progress, float expectedStrength)
        {
            var rig = new TestRig();
            FeedCharge(rig, TriggerSide.Right, progress);
            rig.Run(0.4);

            OutputCall call = Assert.Single(Sets(rig));
            Near(expectedStrength, call.B, 1e-4, "clamped strength");
            Between(call.A, 0.0, 1.0, "start position");
            Assert.Equal(OutputStatus.Sent, call.Status);
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeError);
        }

        // ------------------------------------------------------------ rate limit, tiny changes

        [Theory]
        [InlineData(5)]
        [InlineData(20)]
        [InlineData(60)]
        public void Charge_Updates_AreRateLimitedByUpdateHz(int updateHz)
        {
            var rig = new TestRig();
            rig.Settings.Charge.UpdateHz = updateHz;
            rig.Settings.Sanitize();

            // A progress value that changes a lot on every frame, so only the rate limit can hold updates back.
            FeedCharge(rig, TriggerSide.Right, now => (float)Frac(now * 3.7));
            const double seconds = 2.0;
            rig.Run(seconds);

            List<OutputCall> sets = Sets(rig);
            double minGap = 1.0 / updateHz;
            for (int i = 1; i < sets.Count; i++)
            {
                double gap = sets[i].Time - sets[i - 1].Time;
                Assert.True(gap >= minGap - Eps, "two trigger commands only " + Inv(gap) + " s apart at " + updateHz.ToString(CultureInfo.InvariantCulture) + " Hz");
            }
            Assert.True(sets.Count <= (int)(seconds * updateHz) + 1, "more commands than the rate allows: " + sets.Count.ToString(CultureInfo.InvariantCulture));
            Assert.True(sets.Count >= updateHz, "the resistance must keep following the charge: only " + sets.Count.ToString(CultureInfo.InvariantCulture) + " commands in two seconds");
        }

        [Fact]
        public void Charge_SkipsTinyChanges_AndSendsRealOnes()
        {
            var rig = new TestRig();
            FeedCharge(rig, TriggerSide.Right, 0.50f);
            rig.Run(1.0);
            Assert.Single(Sets(rig));

            FeedCharge(rig, TriggerSide.Right, 0.52f); // +0.014 of strength: not worth a command
            rig.Run(0.5);
            Assert.Single(Sets(rig));

            FeedCharge(rig, TriggerSide.Right, 0.60f); // +0.07 of strength
            rig.Run(0.5);
            List<OutputCall> sets = Sets(rig);
            Assert.Equal(2, sets.Count);
            Near(ExpectedStrength(rig.Settings, 0.60f), sets[1].B, 1e-4, "updated strength");
            Near(ExpectedStrength(rig.Settings, 0.60f), rig.Output.RightTriggerStrength, 1e-4, "controller state");
            Assert.Empty(Clears(rig));
        }

        // ------------------------------------------------------------ attack not on a trigger

        [Fact]
        public void Charge_NotOnATrigger_MakesNoTriggerCall_AndLogsTheReason()
        {
            var rig = new TestRig();
            FeedCharge(rig, null, now => (float)Math.Min(1.0, now));
            rig.Run(1.0);
            // The raw form an adapter may build by hand.
            rig.Send(new HapticEvent { Kind = HapticEventKind.ChargeProgress, A = 0.9f, Arg = -1 });
            rig.Run(0.2);

            Assert.Empty(Sets(rig));
            Assert.Empty(Clears(rig));
            Assert.False(rig.Engine.IsCharging);
            Assert.Equal(0f, rig.Output.LeftTriggerStrength);
            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            Assert.False(EverRumbled(rig));

            List<HapticLogRecord> events = rig.Events("ChargeProgress").ToList();
            Assert.NotEmpty(events);
            Assert.All(events, r =>
            {
                Assert.Equal("attack is not on a trigger", r.Status);
                Assert.Equal(-1, r.Arg);
            });
            string json = events[0].ToJson();
            Assert.Contains("\"status\":\"attack is not on a trigger\"", json);
            Assert.Contains("\"arg\":-1", json);
            Assert.Empty(OutputRecords(rig, "trigger"));
            Assert.Empty(OutputRecords(rig, "trigger-clear"));
            Assert.Empty(States(rig, "charge"));
        }

        [Fact]
        public void Charge_MovingOffTheTrigger_ClearsItOnce_AndStaysInactive()
        {
            var rig = new TestRig();
            FeedCharge(rig, TriggerSide.Right, 0.7f);
            rig.Run(0.3);
            Assert.True(rig.Output.RightTriggerStrength > 0f);

            // The same attack is now reported as bound to a regular button.
            FeedCharge(rig, null, 0.7f);
            rig.Run(1.0);

            OutputCall clear = Assert.Single(Clears(rig));
            Assert.Equal(TriggerSide.Right, clear.Side);
            Assert.Equal(OutputStatus.Sent, clear.Status);
            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            Assert.False(rig.Engine.IsCharging);
            Assert.DoesNotContain(Sets(rig), c => c.Time > clear.Time - Eps);
            Assert.Contains(States(rig, "charge"), r => r.Text == "end: attack is not on a trigger");
            Assert.Equal("attack is not on a trigger", rig.Events("ChargeProgress").Last().Status);
        }

        // ------------------------------------------------------------ end of the charge

        [Fact]
        public void ChargeEnded_ClearsTheTrigger_ExactlyOnce()
        {
            var rig = new TestRig();
            FeedCharge(rig, TriggerSide.Right, 0.7f);
            rig.Run(0.3);
            StopFeeding(rig);
            Assert.True(rig.Output.RightTriggerStrength > 0f);

            double ended = rig.Clock.Now;
            rig.Send(HapticEvent.ChargeEnded());

            // Released at once, without waiting for the next frame.
            OutputCall clear = Assert.Single(Clears(rig));
            Assert.Equal(TriggerSide.Right, clear.Side);
            Assert.Equal(OutputStatus.Sent, clear.Status);
            Near(ended, clear.Time, 1e-9, "time of the clear");
            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            Assert.False(rig.Engine.IsCharging);

            rig.Send(HapticEvent.ChargeEnded());
            rig.Run(1.0);
            rig.Send(HapticEvent.ChargeEnded());
            rig.Run(0.2);

            Assert.Single(Clears(rig));
            Assert.DoesNotContain(Sets(rig), c => c.Time > ended);
            Assert.True(rig.Output.IsNeutral);
        }

        [Fact]
        public void ChargeEnded_WithoutACharge_TouchesNothing()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.ChargeEnded());
            rig.Run(0.5);

            Assert.Empty(Sets(rig));
            Assert.Empty(Clears(rig));
            Assert.False(rig.Engine.IsCharging);
            Assert.True(rig.Output.IsNeutral);
        }

        [Fact]
        public void ChargeEnded_InTheSameFrameAsTheFirstProgress_NeverAppliesResistance()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.ChargeProgress(TriggerSide.Right, 0.9f));
            rig.Send(HapticEvent.ChargeEnded());
            rig.Run(0.5);

            Assert.Empty(Sets(rig));
            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            Assert.False(rig.Engine.IsCharging);
        }

        [Theory]
        [InlineData(150)]
        [InlineData(350)]
        [InlineData(1000)]
        public void Charge_WhenProgressStopsArriving_ClearsTheTriggerAfterStaleMs(int staleMs)
        {
            var rig = new TestRig();
            rig.Settings.Charge.StaleMs = staleMs;
            rig.Settings.Sanitize();
            double stale = staleMs / 1000.0;

            FeedCharge(rig, TriggerSide.Right, 0.6f);
            rig.Run(0.3);
            double lastFeed = rig.Clock.Now;
            StopFeeding(rig); // interrupted: the game neither reports progress nor an end

            rig.Run(stale * 0.8);
            Assert.Empty(Clears(rig));
            Assert.True(rig.Output.RightTriggerStrength > 0f, "the resistance is kept while the report is only slightly late");

            rig.Run(stale + 0.5);
            OutputCall clear = Assert.Single(Clears(rig));
            Assert.Equal(TriggerSide.Right, clear.Side);
            Between(clear.Time - lastFeed, stale - Eps, stale + Frame + Eps, "delay between the last report and the clear");
            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            Assert.False(rig.Engine.IsCharging);
            Assert.DoesNotContain(Sets(rig), c => c.Time > lastFeed + Eps);
            Assert.Contains(States(rig, "charge"), r => r.Text == "end: interrupted (no longer reported)");
        }

        // ------------------------------------------------------------ side change

        [Theory]
        [InlineData(TriggerSide.Left, TriggerSide.Right)]
        [InlineData(TriggerSide.Right, TriggerSide.Left)]
        public void Charge_SideChange_ClearsTheOldSideBeforeTheNewOneStarts(TriggerSide from, TriggerSide to)
        {
            var rig = new TestRig();
            FeedCharge(rig, from, 0.5f);
            rig.Run(0.3);
            Assert.True(Strength(rig, from) > 0f);

            FeedCharge(rig, to, 0.5f);
            rig.Run(0.3);

            List<OutputCall> trigger = rig.Output.Calls
                .Where(c => c.Kind == OutputCallKind.Trigger || c.Kind == OutputCallKind.TriggerClear)
                .ToList();
            int clearOld = trigger.FindIndex(c => c.Kind == OutputCallKind.TriggerClear && c.Side == from);
            int firstNew = trigger.FindIndex(c => c.Kind == OutputCallKind.Trigger && c.Side == to);
            Assert.True(clearOld >= 0, "the old trigger was never cleared");
            Assert.True(firstNew > clearOld, "the new trigger got resistance before the old one was cleared");

            // Replaying the calls: both triggers are never resisting at the same time.
            float left = 0f, right = 0f;
            foreach (OutputCall c in trigger)
            {
                if (c.Status != OutputStatus.Sent) continue;
                float value = c.Kind == OutputCallKind.Trigger ? c.B : 0f;
                if (c.Side == TriggerSide.Left) left = value; else right = value;
                Assert.False(left > 0f && right > 0f, "both triggers resisting at " + Inv(c.Time) + " s");
            }

            Assert.Single(Clears(rig), c => c.Side == from);
            Assert.DoesNotContain(Clears(rig), c => c.Side == to);
            Assert.Equal(0f, Strength(rig, from));
            Near(ExpectedStrength(rig.Settings, 0.5f), Strength(rig, to), 1e-4, "strength on the new side");
            Assert.True(rig.Engine.IsCharging);
        }

        // ------------------------------------------------------------ death / revive

        [Fact]
        public void Charge_WhileDead_IsIgnored()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Death());
            rig.Run(1.0); // the death vibration is over

            FeedCharge(rig, TriggerSide.Right, 0.8f);
            rig.Run(0.5);

            Assert.Empty(Sets(rig));
            Assert.Empty(Clears(rig));
            Assert.False(rig.Engine.IsCharging);
            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            List<HapticLogRecord> events = rig.Events("ChargeProgress").ToList();
            Assert.NotEmpty(events);
            Assert.All(events, r => Assert.Equal("dead", r.Status));
        }

        [Fact]
        public void Death_ClearsTheResistance_AndReviveLetsItComeBack()
        {
            var rig = new TestRig();
            FeedCharge(rig, TriggerSide.Right, 0.8f);
            rig.Run(0.3);
            Assert.True(rig.Output.RightTriggerStrength > 0f);

            double died = rig.Clock.Now;
            rig.Send(HapticEvent.Death());

            int clears = AssertReleasedAt(rig, TriggerSide.Right, died);
            Assert.False(rig.Engine.IsCharging);

            int setsBefore = Sets(rig).Count;
            rig.Run(1.0); // the game keeps reporting the charge of a dead character
            Assert.Equal(setsBefore, Sets(rig).Count);
            Assert.Equal(clears, Clears(rig).Count);
            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            Assert.False(rig.Engine.IsCharging);

            rig.Send(HapticEvent.Revive(100f, 100f));
            rig.Run(0.2);
            Assert.True(Sets(rig).Count > setsBefore, "after reviving, a charge that is still reported must be felt again");
            Near(ExpectedStrength(rig.Settings, 0.8f), rig.Output.RightTriggerStrength, 1e-4, "strength after revive");
            Assert.Equal(clears, Clears(rig).Count);
        }

        [Fact]
        public void Revive_EndsAChargeThatWasStillActive()
        {
            var rig = new TestRig();
            FeedCharge(rig, TriggerSide.Right, 0.8f);
            rig.Run(0.3);
            StopFeeding(rig);
            Assert.True(rig.Output.RightTriggerStrength > 0f);

            // A respawn without a death report: whatever was still active ends now, not after StaleMs.
            double revived = rig.Clock.Now;
            rig.Send(HapticEvent.Revive(100f, 100f));

            int clears = AssertReleasedAt(rig, TriggerSide.Right, revived);
            Assert.False(rig.Engine.IsCharging);

            rig.Run(1.0);
            Assert.Equal(clears, Clears(rig).Count);
            Assert.DoesNotContain(Sets(rig), c => c.Time > revived);
        }

        // ------------------------------------------------------------ suspend / resume / demo / shutdown

        [Theory]
        [InlineData(SuspendReason.Unknown)]
        [InlineData(SuspendReason.Paused)]
        [InlineData(SuspendReason.FocusLost)]
        [InlineData(SuspendReason.SceneChange)]
        [InlineData(SuspendReason.Disconnected)]
        [InlineData(SuspendReason.Disabled)]
        [InlineData(SuspendReason.Quit)]
        public void Suspend_ForAnyReason_ClearsTheResistanceImmediately(SuspendReason reason)
        {
            var rig = new TestRig();
            FeedCharge(rig, TriggerSide.Right, 0.8f);
            rig.Run(0.3);
            Assert.True(rig.Output.RightTriggerStrength > 0f);

            double suspended = rig.Clock.Now;
            rig.Send(HapticEvent.Suspend(reason));

            // No tick needed.
            int clears = AssertReleasedAt(rig, TriggerSide.Right, suspended);
            Assert.True(rig.Output.IsNeutral);
            Assert.False(rig.Engine.IsCharging);
            Assert.True(rig.Engine.IsSuspended);
            Assert.Equal(reason, rig.Engine.SuspendedBecause);

            int setsBefore = Sets(rig).Count;
            rig.Run(1.0); // the game keeps reporting the charge while suspended
            Assert.Equal(setsBefore, Sets(rig).Count);
            Assert.Equal(clears, Clears(rig).Count);
            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            Assert.False(rig.Engine.IsCharging);
            Assert.True(rig.Output.IsNeutral);
        }

        [Fact]
        public void Resume_DoesNotBringOldResistanceBack_OnlyANewReportDoes()
        {
            var rig = new TestRig();
            FeedCharge(rig, TriggerSide.Right, 0.3f);
            rig.Run(0.3);
            rig.Send(HapticEvent.Suspend(SuspendReason.FocusLost));
            StopFeeding(rig);
            rig.Run(0.5);

            int setsBefore = Sets(rig).Count;
            rig.Send(HapticEvent.Resume());
            rig.Run(1.0);
            Assert.Equal(setsBefore, Sets(rig).Count);
            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            Assert.False(rig.Engine.IsCharging);

            // State is recomputed from what the game says now, not from what it said before the pause.
            FeedCharge(rig, TriggerSide.Right, 0.9f);
            rig.Run(0.2);
            List<OutputCall> sets = Sets(rig);
            Assert.Equal(setsBefore + 1, sets.Count);
            Near(ExpectedStrength(rig.Settings, 0.9f), sets[sets.Count - 1].B, 1e-4, "strength after resume");
            Near(ExpectedStrength(rig.Settings, 0.9f), rig.Output.RightTriggerStrength, 1e-4, "controller state after resume");
        }

        [Fact]
        public void DemoBegin_ClearsTheRealCharge_AndRealProgressIsIgnoredDuringTheDemo()
        {
            var rig = new TestRig();
            FeedCharge(rig, TriggerSide.Right, 0.8f);
            rig.Run(0.3);
            Assert.True(rig.Output.RightTriggerStrength > 0f);

            double began = rig.Clock.Now;
            rig.Send(HapticEvent.DemoBegin());

            Assert.True(rig.Engine.IsDemoActive);
            int clears = AssertReleasedAt(rig, TriggerSide.Right, began);
            Assert.False(rig.Engine.IsCharging);

            int setsBefore = Sets(rig).Count;
            rig.Run(0.5); // real progress keeps arriving behind the demo
            Assert.Equal(setsBefore, Sets(rig).Count);
            Assert.Equal(clears, Clears(rig).Count);
            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            Assert.False(rig.Engine.IsCharging);
            Assert.Equal("demo running", rig.Events("ChargeProgress").Last().Status);

            rig.Send(HapticEvent.DemoEnd());
            rig.Run(0.2); // back in the real game, the real charge counts again
            Assert.True(rig.Engine.IsCharging);
            Near(ExpectedStrength(rig.Settings, 0.8f), rig.Output.RightTriggerStrength, 1e-4, "strength after the demo");
        }

        [Fact]
        public void Demo_SimulatedCharge_UsesTheTrigger_AndDemoEndClearsIt()
        {
            var rig = new TestRig();

            // Simulated events outside a demo never reach the controller.
            Feed(rig, _ => HapticEvent.ChargeProgress(TriggerSide.Left, 0.5f).AsSimulated());
            rig.Run(0.3);
            Assert.Empty(Sets(rig));
            Assert.False(rig.Engine.IsCharging);
            Assert.Equal("no demo running", rig.Events("ChargeProgress").Last().Status);

            rig.Send(HapticEvent.DemoBegin());
            rig.Run(0.3);
            Assert.True(rig.Engine.IsCharging);
            Near(ExpectedStrength(rig.Settings, 0.5f), rig.Output.LeftTriggerStrength, 1e-4, "simulated charge on the left trigger");
            Assert.Equal(0f, rig.Output.RightTriggerStrength);

            StopFeeding(rig);
            double ended = rig.Clock.Now;
            rig.Send(HapticEvent.DemoEnd());

            int clears = AssertReleasedAt(rig, TriggerSide.Left, ended);
            Assert.False(rig.Engine.IsCharging);
            Assert.False(rig.Engine.IsDemoActive);
            Assert.True(rig.Output.IsNeutral);

            rig.Run(1.0);
            Assert.Equal(clears, Clears(rig).Count);
            Assert.DoesNotContain(Sets(rig), c => c.Time > ended);
        }

        [Theory]
        [InlineData(SuspendReason.Disabled)]
        [InlineData(SuspendReason.Quit)]
        public void Shutdown_ClearsTheResistance_AndTheEngineStaysInert(SuspendReason reason)
        {
            var rig = new TestRig();
            FeedCharge(rig, TriggerSide.Right, 0.8f);
            rig.Run(0.3);
            Assert.True(rig.Output.RightTriggerStrength > 0f);

            double shut = rig.Clock.Now;
            rig.Engine.Shutdown(reason);

            Assert.True(rig.Engine.IsDisposed);
            Assert.Contains(Clears(rig), c => c.Side == TriggerSide.Right && c.Status == OutputStatus.Sent && Math.Abs(c.Time - shut) < 1e-9);
            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            Assert.Equal(0f, rig.Output.LeftTriggerStrength);
            Assert.True(rig.Output.IsNeutral);

            int callsBefore = rig.Output.Calls.Count;
            rig.Run(1.0); // the game keeps reporting the charge after the mod was turned off
            rig.Send(HapticEvent.ChargeEnded());
            Assert.Equal(callsBefore, rig.Output.Calls.Count);
            Assert.True(rig.Output.IsNeutral);
        }

        // ------------------------------------------------------------ capabilities

        [Fact]
        public void OutputWithoutTriggers_GetsNoTriggerCall_AndOneUnsupportedRecord()
        {
            var rig = new TestRig(OutputCapabilities.Rumble | OutputCapabilities.Lightbar);

            FeedCharge(rig, TriggerSide.Right, now => (float)Math.Min(1.0, now));
            rig.Run(1.0);
            Assert.True(rig.Engine.IsCharging);
            StopFeeding(rig);
            rig.Send(HapticEvent.ChargeEnded());
            rig.Run(0.2);

            FeedCharge(rig, TriggerSide.Left, 0.5f);
            rig.Run(0.5);
            rig.Send(HapticEvent.Suspend(SuspendReason.Paused));
            rig.Send(HapticEvent.Resume());
            rig.Run(0.5);
            StopFeeding(rig);
            rig.Run(1.0); // goes stale
            rig.Engine.Shutdown();

            Assert.Empty(Sets(rig));
            Assert.Empty(Clears(rig));
            Assert.Equal(0f, rig.Output.LeftTriggerStrength);
            Assert.Equal(0f, rig.Output.RightTriggerStrength);

            HapticLogRecord unsupported = Assert.Single(rig.Log.Records, r => r.Type == HapticLogRecord.TypeOutput && r.Status == "Unsupported");
            Assert.Equal("trigger", unsupported.Name);
            Assert.Empty(OutputRecords(rig, "trigger-clear"));
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeError);
        }

        [Fact]
        public void TriggerCapability_AppearingMidCharge_StartsTheResistance()
        {
            var rig = new TestRig(OutputCapabilities.Rumble | OutputCapabilities.Lightbar);
            FeedCharge(rig, TriggerSide.Right, 0.5f);
            rig.Run(0.3);
            Assert.Empty(Sets(rig));

            // A controller with adaptive triggers took over.
            rig.Output.Capabilities |= OutputCapabilities.Triggers;
            rig.Run(0.2);

            OutputCall call = Assert.Single(Sets(rig));
            Assert.Equal(OutputStatus.Sent, call.Status);
            Assert.Equal(TriggerSide.Right, call.Side);
            Near(ExpectedStrength(rig.Settings, 0.5f), rig.Output.RightTriggerStrength, 1e-4, "strength once triggers are available");
        }

        [Fact]
        public void TriggerCapability_LostMidCharge_EndsWithoutEndlessRetries()
        {
            var rig = new TestRig();
            FeedCharge(rig, TriggerSide.Right, 0.5f);
            rig.Run(0.3);
            Assert.Single(Sets(rig));

            // The controller was swapped for one without adaptive triggers.
            rig.Output.Capabilities = OutputCapabilities.Rumble | OutputCapabilities.Lightbar;
            FeedCharge(rig, TriggerSide.Right, 0.9f);
            rig.Run(0.3);
            Assert.Single(Sets(rig));

            StopFeeding(rig);
            rig.Send(HapticEvent.ChargeEnded());
            rig.Run(3.0);

            Assert.True(Clears(rig).Count <= 1, "an output that cannot do triggers must not be asked again and again");
            Assert.False(rig.Engine.IsCharging);
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeError);
        }

        [Fact]
        public void Lifecycle_WithoutAnyCharge_NeverCallsTheTriggers()
        {
            // The triggers belong to the game until a charge on a trigger is reported: pause, death, demo and
            // shutdown must not send trigger commands for something the engine never set.
            var rig = new TestRig();
            rig.Send(HapticEvent.ParryPerfect(1));
            rig.Run(0.3);
            rig.Send(HapticEvent.Suspend(SuspendReason.Paused));
            rig.Run(0.3);
            rig.Send(HapticEvent.Resume());
            rig.Send(HapticEvent.Death());
            rig.Run(1.0);
            rig.Send(HapticEvent.Revive(100f, 100f));
            rig.Send(HapticEvent.DemoBegin());
            rig.Run(0.2);
            rig.Send(HapticEvent.DemoEnd());
            rig.Run(0.2);
            rig.Engine.Shutdown(SuspendReason.Quit);

            Assert.Empty(Sets(rig));
            Assert.Empty(Clears(rig));
            Assert.Empty(OutputRecords(rig, "trigger"));
            Assert.Empty(OutputRecords(rig, "trigger-clear"));
        }

        // ------------------------------------------------------------ independence from rumble

        [Fact]
        public void Charge_NeverProducesRumbleOrLight()
        {
            var rig = new TestRig();
            FeedCharge(rig, TriggerSide.Right, now => (float)Math.Min(1.0, now));
            rig.Run(1.2);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            StopFeeding(rig);
            rig.Send(HapticEvent.ChargeEnded());
            rig.Run(0.2);
            FeedCharge(rig, TriggerSide.Left, 1f);
            rig.Run(0.3);
            StopFeeding(rig);
            rig.Run(1.0); // interrupted

            Assert.NotEmpty(Sets(rig));
            Assert.False(EverRumbled(rig));
            Assert.Empty(rig.Output.CallsOf(OutputCallKind.Lightbar));
            Assert.Empty(rig.Output.CallsOf(OutputCallKind.LightbarRestore));
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeEffect);
            Assert.True(rig.Output.IsNeutral);
        }

        [Fact]
        public void RumbleEffects_DuringACharge_DoNotTouchTheTrigger()
        {
            var rig = new TestRig();
            FeedCharge(rig, TriggerSide.Right, 0.5f);
            rig.Run(0.2);
            rig.Send(HapticEvent.ParryPerfect(1));
            rig.Run(0.3);
            rig.Send(HapticEvent.Damage(10f, 90f, 100f, 2));
            rig.Run(0.6);

            Assert.Single(Sets(rig));
            Assert.Empty(Clears(rig));
            Near(ExpectedStrength(rig.Settings, 0.5f), rig.Output.RightTriggerStrength, 1e-4, "strength while rumble effects play");
            Assert.True(rig.Engine.IsCharging);
            Assert.Equal(2, rig.RumbleBursts().Count);
            Assert.False(rig.Output.IsRumbling);
        }

        // ------------------------------------------------------------ settings

        [Fact]
        public void Charge_Disabled_MakesNoTriggerCall()
        {
            var rig = new TestRig();
            rig.Settings.Charge.Enabled = false;
            FeedCharge(rig, TriggerSide.Right, now => (float)Math.Min(1.0, now));
            rig.Run(1.0);
            StopFeeding(rig);
            rig.Send(HapticEvent.ChargeEnded());
            rig.Run(0.5);

            Assert.Empty(Sets(rig));
            Assert.Empty(Clears(rig));
            Assert.False(rig.Engine.IsCharging);
            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            Assert.All(rig.Events("ChargeProgress"), r => Assert.Equal("disabled", r.Status));
            Assert.Empty(OutputRecords(rig, "trigger"));
        }

        [Fact]
        public void Charge_DisabledWhileCharging_ReleasesTheTriggerWithinStaleMs()
        {
            var rig = new TestRig();
            FeedCharge(rig, TriggerSide.Right, 0.8f);
            rig.Run(0.3);
            Assert.True(rig.Output.RightTriggerStrength > 0f);

            double disabled = rig.Clock.Now;
            rig.Settings.Charge.Enabled = false;
            rig.Run(1.0); // the game keeps reporting the charge

            OutputCall clear = Assert.Single(Clears(rig));
            Assert.Equal(TriggerSide.Right, clear.Side);
            Assert.True(clear.Time - disabled <= rig.Settings.Charge.StaleMs / 1000.0 + Frame + Eps,
                "trigger still resisting " + Inv(clear.Time - disabled) + " s after the option was turned off");
            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            Assert.DoesNotContain(Sets(rig), c => c.Time > disabled + Eps);
        }

        // ------------------------------------------------------------ log

        [Fact]
        public void Charge_Log_HasStartEndAndEveryTriggerCommand_WithoutOneEventPerFrame()
        {
            var rig = new TestRig();
            FeedCharge(rig, TriggerSide.Right, now => (float)Math.Min(1.0, now));
            rig.Run(1.0);
            StopFeeding(rig);
            rig.Send(HapticEvent.ChargeEnded());

            Assert.Equal(new[] { "start right", "end: ended" }, States(rig, "charge").Select(r => r.Text ?? "").ToArray());

            // 120 reports were submitted in that second; the log keeps about ten of them.
            List<HapticLogRecord> events = rig.Events("ChargeProgress").ToList();
            Between(events.Count, 5, 30, "ChargeProgress records for one second of per-frame reports");
            Assert.All(events, r =>
            {
                Assert.Equal("ok", r.Status);
                Assert.Equal(1, r.Arg);
            });
            Assert.Single(rig.Events("ChargeEnded"));

            List<OutputCall> sets = Sets(rig);
            List<HapticLogRecord> setRecords = OutputRecords(rig, "trigger");
            Assert.NotEmpty(sets);
            Assert.Equal(sets.Count, setRecords.Count);
            for (int i = 0; i < sets.Count; i++)
            {
                Near(sets[i].Time, setRecords[i].T, 1e-9, "relative time of trigger record " + i.ToString(CultureInfo.InvariantCulture));
                Near(sets[i].A, setRecords[i].A, 1e-6, "start position in the record");
                Near(sets[i].B, setRecords[i].B, 1e-6, "strength in the record");
                Assert.Equal(1, setRecords[i].Arg);
                Assert.Equal("Sent", setRecords[i].Status);
                Assert.Equal("recording", setRecords[i].Text);
            }

            HapticLogRecord clearRecord = Assert.Single(OutputRecords(rig, "trigger-clear"));
            Assert.Equal(1, clearRecord.Arg);
            Assert.Equal("Sent", clearRecord.Status);
            Near(Clears(rig)[0].Time, clearRecord.T, 1e-9, "relative time of the clear record");
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeError);
        }

        [Fact]
        public void Charge_Log_NamesTheSide()
        {
            var rig = new TestRig();
            FeedCharge(rig, TriggerSide.Left, 0.4f);
            rig.Run(0.2);
            StopFeeding(rig);
            rig.Send(HapticEvent.ChargeEnded());

            Assert.Equal(new[] { "start left", "end: ended" }, States(rig, "charge").Select(r => r.Text ?? "").ToArray());
            HapticLogRecord set = Assert.Single(OutputRecords(rig, "trigger"));
            Assert.Equal(0, set.Arg);
            Assert.All(rig.Events("ChargeProgress"), r => Assert.Equal(0, r.Arg));
        }
    }

    // =====================================================================================
    // Adaptive trigger when the controller does not answer: nothing may be left resisting.
    // =====================================================================================

    public class ChargeTalismanTriggerRecoveryTests : ChargeTalismanTestBase
    {
        private static TestRig RigWithRightTriggerResisting()
        {
            var rig = new TestRig();
            FeedCharge(rig, TriggerSide.Right, 0.8f);
            rig.Run(0.3);
            StopFeeding(rig);
            Assert.True(rig.Output.RightTriggerStrength > 0f);
            return rig;
        }

        [Theory]
        [InlineData(OutputStatus.Unavailable)]
        [InlineData(OutputStatus.Failed)]
        public void SetResistance_NotAccepted_IsRetriedAtTheUpdateRate_AndAppliedWhenTheOutputReturns(OutputStatus status)
        {
            var rig = new TestRig();
            rig.Output.ForcedStatus = status;
            FeedCharge(rig, TriggerSide.Right, 0.5f);
            rig.Run(1.0);

            List<OutputCall> attempts = Sets(rig);
            Assert.True(attempts.Count >= 2, "the engine must keep trying while the charge lasts");
            Assert.All(attempts, c => Assert.Equal(status, c.Status));
            double minGap = 1.0 / rig.Settings.Charge.UpdateHz;
            for (int i = 1; i < attempts.Count; i++)
            {
                Assert.True(attempts[i].Time - attempts[i - 1].Time >= minGap - Eps, "retries must respect the update rate");
            }
            Assert.Equal(0f, rig.Output.RightTriggerStrength);

            rig.Output.ForcedStatus = null;
            rig.Run(0.2);
            OutputCall accepted = Assert.Single(Sets(rig), c => c.Status == OutputStatus.Sent);
            Near(ExpectedStrength(rig.Settings, 0.5f), accepted.B, 1e-4, "strength once the output answers");
            Near(ExpectedStrength(rig.Settings, 0.5f), rig.Output.RightTriggerStrength, 1e-4, "controller state");

            int count = Sets(rig).Count;
            rig.Run(0.5);
            Assert.Equal(count, Sets(rig).Count);

            StopFeeding(rig);
            rig.Send(HapticEvent.ChargeEnded());
            Assert.Single(Clears(rig));
            Assert.Equal(0f, rig.Output.RightTriggerStrength);
        }

        [Theory]
        [InlineData(OutputStatus.Failed)]
        [InlineData(OutputStatus.Unavailable)]
        public void ClearTrigger_Failing_IsRetriedUntilItSucceeds_ThenStops(OutputStatus status)
        {
            TestRig rig = RigWithRightTriggerResisting();
            rig.Output.ForcedStatus = status;
            rig.Send(HapticEvent.ChargeEnded());

            OutputCall first = Assert.Single(Clears(rig));
            Assert.Equal(status, first.Status);
            Assert.True(rig.Output.RightTriggerStrength > 0f, "the fake controller still resists: the clear did not go through");

            rig.Run(1.0);
            List<OutputCall> failing = Clears(rig);
            Assert.True(failing.Count >= 3, "a failed clear must be retried; only " + failing.Count.ToString(CultureInfo.InvariantCulture) + " attempts in one second");
            Assert.All(failing, c =>
            {
                Assert.Equal(status, c.Status);
                Assert.Equal(TriggerSide.Right, c.Side);
            });
            for (int i = 1; i < failing.Count; i++)
            {
                Assert.True(failing[i].Time - failing[i - 1].Time >= 0.1, "retries must not hammer the output every frame");
            }
            Assert.True(rig.Output.RightTriggerStrength > 0f);

            rig.Output.ForcedStatus = null;
            rig.Run(0.5);
            List<OutputCall> all = Clears(rig);
            Assert.Equal(OutputStatus.Sent, all[all.Count - 1].Status);
            Assert.Single(all, c => c.Status == OutputStatus.Sent);
            Assert.Equal(0f, rig.Output.RightTriggerStrength);

            rig.Run(2.0);
            Assert.Equal(all.Count, Clears(rig).Count);
            Assert.DoesNotContain(Sets(rig), c => c.Time > all[0].Time);
        }

        [Fact]
        public void ClearTrigger_FailingForever_IsRetriedABoundedNumberOfTimes()
        {
            TestRig rig = RigWithRightTriggerResisting();
            rig.Output.ForcedStatus = OutputStatus.Failed;
            double ended = rig.Clock.Now;
            rig.Send(HapticEvent.ChargeEnded());
            rig.Run(60.0);

            List<OutputCall> clears = Clears(rig);
            Between(clears.Count, 5, 100, "clear attempts in one minute of a dead output");
            Assert.True(clears[clears.Count - 1].Time - ended <= 30.0, "retries must stop at some point");
            Assert.DoesNotContain(clears, c => c.Side == TriggerSide.Left);
            Assert.DoesNotContain(Sets(rig), c => c.Time > ended);
        }

        [Fact]
        public void ClearTrigger_FailingAtSuspend_KeepsBeingRetriedWhileSuspended()
        {
            TestRig rig = RigWithRightTriggerResisting();
            rig.Output.ForcedStatus = OutputStatus.Unavailable; // the controller just went away
            double suspended = rig.Clock.Now;
            rig.Send(HapticEvent.Suspend(SuspendReason.Disconnected));
            Assert.True(rig.Engine.IsSuspended);
            Assert.NotEmpty(Clears(rig));
            Assert.All(Clears(rig), c => Assert.Equal(OutputStatus.Unavailable, c.Status));
            Assert.True(rig.Output.RightTriggerStrength > 0f, "the fake controller still resists: the clear did not go through");

            int before = Clears(rig).Count;
            rig.Run(0.6);
            Assert.True(Clears(rig).Count > before, "a suspended engine must still try to give the trigger back");

            rig.Output.ForcedStatus = null; // it is back
            rig.Run(0.5);
            Assert.True(rig.Engine.IsSuspended);
            Assert.Single(Clears(rig), c => c.Status == OutputStatus.Sent);
            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            Assert.True(rig.Output.IsNeutral);
            Assert.DoesNotContain(Sets(rig), c => c.Time > suspended);

            int settled = Clears(rig).Count;
            rig.Run(2.0);
            Assert.Equal(settled, Clears(rig).Count);
        }

        [Fact]
        public void ClearTrigger_FailedOnce_IsDoneAgainByShutdown()
        {
            TestRig rig = RigWithRightTriggerResisting();
            rig.Output.ForcedStatus = OutputStatus.Failed;
            rig.Send(HapticEvent.ChargeEnded());
            Assert.True(rig.Output.RightTriggerStrength > 0f);

            rig.Output.ForcedStatus = null;
            rig.Engine.Shutdown(SuspendReason.Quit);

            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            Assert.True(rig.Output.IsNeutral);
        }

        [Fact]
        public void ClearTrigger_FailedOnce_IsDoneAgainBySuspend()
        {
            TestRig rig = RigWithRightTriggerResisting();
            rig.Output.ForcedStatus = OutputStatus.Failed;
            rig.Send(HapticEvent.ChargeEnded());
            Assert.True(rig.Output.RightTriggerStrength > 0f);

            rig.Output.ForcedStatus = null;
            rig.Send(HapticEvent.Suspend(SuspendReason.Paused));

            // Without waiting for the retry timer.
            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            Assert.True(rig.Output.IsNeutral);
        }

        [Fact]
        public void SideChange_WhenClearingTheOldSideFails_OldSideIsStillReleasedWhileTheNewOneCharges()
        {
            var rig = new TestRig();
            FeedCharge(rig, TriggerSide.Left, 0.5f);
            rig.Run(0.3);
            Assert.True(rig.Output.LeftTriggerStrength > 0f);

            rig.Output.ForcedStatus = OutputStatus.Failed;
            FeedCharge(rig, TriggerSide.Right, 0.5f);
            rig.Run(Frame); // the attack moves to the other trigger while the output is failing
            Assert.Contains(Clears(rig), c => c.Side == TriggerSide.Left && c.Status == OutputStatus.Failed);
            Assert.True(rig.Output.LeftTriggerStrength > 0f);

            rig.Output.ForcedStatus = null;
            rig.Run(0.5); // the right trigger keeps charging meanwhile
            Assert.Equal(0f, rig.Output.LeftTriggerStrength);
            Near(ExpectedStrength(rig.Settings, 0.5f), rig.Output.RightTriggerStrength, 1e-4, "strength on the new side");
            Assert.True(rig.Engine.IsCharging);
            OutputCall accepted = Assert.Single(Clears(rig), c => c.Status == OutputStatus.Sent);
            Assert.Equal(TriggerSide.Left, accepted.Side);

            int settled = Clears(rig).Count;
            rig.Run(1.0);
            Assert.Equal(settled, Clears(rig).Count);
        }

        // HapticEngine.ClearTriggerNow: once the retry counter passes MaxRetries (41 failed attempts, about 10 s)
        // it sets _triggerOn[side] = false, i.e. the engine now believes the trigger is clear although the output
        // answered Failed every single time. From then on DoSuspend ("if (_triggerOn[side]) ClearTriggerNow") no
        // longer clears it; only Shutdown or a new charge on the same side does.
        [Fact]
        public void ClearTrigger_AfterRetriesRanOut_IsStillAttemptedOnTheNextSuspend()
        {
            TestRig rig = RigWithRightTriggerResisting();
            rig.Output.ForcedStatus = OutputStatus.Failed;
            rig.Send(HapticEvent.ChargeEnded());
            rig.Run(20.0); // long enough for the periodic retries to give up
            Assert.True(rig.Output.RightTriggerStrength > 0f, "the fake controller still resists: no clear ever went through");

            // The output works again, and the game pauses: trigger resistance must be cleared on pause.
            rig.Output.ForcedStatus = null;
            rig.Send(HapticEvent.Suspend(SuspendReason.Paused));

            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            Assert.True(rig.Output.IsNeutral);
        }
    }

    // =====================================================================================
    // A recorded charge / talisman session replayed in simulation.
    // =====================================================================================

    public class ChargeTalismanReplayTests : ChargeTalismanTestBase
    {
        private static List<(double Start, double End)> Bursts(IEnumerable<OutputCall> calls)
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

        [Fact]
        public void Replay_OfAChargeAndTalismanSession_KeepsBothAliveAndEndsThemAtTheRecordedTime()
        {
            var rig = new TestRig();
            rig.EveryFrame = now =>
            {
                rig.Send(HapticEvent.ChargeProgress(TriggerSide.Right, (float)Math.Min(1.0, now)));
                rig.Send(HapticEvent.TalismanPrepare());
            };
            rig.Run(1.0);
            StopFeeding(rig);
            double ended = rig.Clock.Now;
            rig.Send(HapticEvent.ChargeEnded());
            rig.Send(HapticEvent.TalismanDetonated());
            rig.Run(0.5);
            var recordedBurst = Assert.Single(rig.RumbleBursts());
            float recordedPeak = rig.PeakLow(0.0, 2.0);

            // The log holds only a fraction of the 120 per-frame reports per second: it must still be enough
            // for the replay not to see the charge or the preparation as interrupted.
            List<string> lines = rig.Log.Records.Select(r => r.ToJson()).ToList();
            ReplayResult replay = HapticReplay.Run(lines, Reference.Settings());

            Assert.Equal(0, replay.LinesIgnored);
            Assert.True(replay.EndedNeutral);
            Assert.DoesNotContain(replay.Log, r => r.Type == HapticLogRecord.TypeError);

            List<OutputCall> sets = replay.Calls.Where(c => c.Kind == OutputCallKind.Trigger).ToList();
            Assert.True(sets.Count >= 5, "the replayed charge must still be a progression");
            for (int i = 0; i < sets.Count; i++)
            {
                Assert.Equal(TriggerSide.Right, sets[i].Side);
                Assert.Equal(OutputStatus.Sent, sets[i].Status);
                if (i > 0) Assert.True(sets[i].B > sets[i - 1].B, "replayed resistance dropped at " + Inv(sets[i].Time) + " s");
            }
            OutputCall clear = Assert.Single(replay.Calls, c => c.Kind == OutputCallKind.TriggerClear);
            Assert.Equal(TriggerSide.Right, clear.Side);
            Between(clear.Time, ended - 2 * Frame, ended + 2 * Frame, "time of the clear in the replay");
            Assert.DoesNotContain(replay.Log, r => r.Type == HapticLogRecord.TypeState && r.Name == "charge" && r.Text != null && r.Text.Contains("interrupted"));

            Assert.Single(replay.Log, r => r.Type == HapticLogRecord.TypeEffect && r.Name == "TalismanPrepare" && r.Text == "start");
            Assert.Single(replay.Log, r => r.Type == HapticLogRecord.TypeEffect && r.Name == "TalismanPrepare" && r.Text == "replaced by TalismanDetonation");
            Assert.Single(replay.Log, r => r.Type == HapticLogRecord.TypeEffect && r.Name == "TalismanDetonation" && r.Text == "start");
            Assert.DoesNotContain(replay.Log, r => r.Type == HapticLogRecord.TypeEffect && r.Name == "TalismanPrepare" && r.Text != null && r.Text.StartsWith("end", StringComparison.Ordinal));

            var replayedBurst = Assert.Single(Bursts(replay.Calls));
            Near(recordedBurst.Start, replayedBurst.Start, 2 * Frame, "start of the vibration in the replay");
            Near(recordedBurst.End, replayedBurst.End, 2 * Frame, "end of the vibration in the replay");
            float replayedPeak = replay.Calls.Where(c => c.Kind == OutputCallKind.Rumble).Max(c => c.A);
            Near(recordedPeak, replayedPeak, 1e-4, "peak of the impact in the replay");
        }

        // Replay.cs, HapticReplay.Run: "events.Sort((x, y) => x.Key.CompareTo(y.Key))" is commented as a stable
        // sort, but List<T>.Sort is not stable. Events logged with the same timestamp (same frame) come out in
        // another order as soon as the log has more than a handful of events: ChargeEnded before its
        // ChargeProgress starts a charge that only ends when it goes stale, TalismanCancelled before its
        // TalismanPrepare starts a preparation that vibrates until it goes stale.
        [Fact]
        public void Replay_KeepsTheRecordedOrderOfEventsOfTheSameInstant()
        {
            var rig = new TestRig();
            const int taps = 40;
            for (int i = 0; i < taps; i++)
            {
                // The charge button and the talisman button are tapped and released within one frame.
                rig.Send(HapticEvent.ChargeProgress(TriggerSide.Right, 0.9f));
                rig.Send(HapticEvent.ChargeEnded());
                rig.Send(HapticEvent.TalismanPrepare());
                rig.Send(HapticEvent.TalismanCancelled());
                rig.Run(0.5);
            }
            // Recorded session: nothing ever reached the controller.
            Assert.Empty(Sets(rig));
            Assert.False(EverRumbled(rig));
            string[] recorded = rig.Log.Records.Where(r => r.Type == HapticLogRecord.TypeEvent).Select(r => r.Name).ToArray();
            Assert.Equal(taps * 4, recorded.Length);

            ReplayResult replay = HapticReplay.Run(rig.Log.Records.Select(r => r.ToJson()), Reference.Settings());

            Assert.Equal(taps * 4, replay.EventsReplayed);
            string[] replayed = replay.Log.Where(r => r.Type == HapticLogRecord.TypeEvent).Select(r => r.Name).ToArray();
            Assert.Equal(recorded, replayed);
            Assert.DoesNotContain(replay.Calls, c => c.Kind == OutputCallKind.Trigger);
            Assert.DoesNotContain(replay.Calls, c => c.Kind == OutputCallKind.Rumble && (c.A > 0f || c.B > 0f));
            Assert.True(replay.EndedNeutral);
        }
    }

    // =====================================================================================
    // Talisman: growing vibration while preparing, impact on detonation, silence if interrupted.
    // =====================================================================================

    public class ChargeTalismanTalismanTests : ChargeTalismanTestBase
    {
        private static float ImpactLow(HapticSettings s)
        {
            return Math.Min(s.Talisman.DetonationLow * s.MasterIntensity, s.MaxRumble);
        }

        private static float ImpactHigh(HapticSettings s)
        {
            return Math.Min(s.Talisman.DetonationHigh * s.MasterIntensity, s.MaxRumble);
        }

        private static void AssertNonDecreasing(List<Sample> s, string what)
        {
            for (int i = 1; i < s.Count; i++)
            {
                Assert.True(s[i].Low >= s[i - 1].Low && s[i].High >= s[i - 1].High,
                    what + ": the vibration dropped at " + Inv(s[i].T) + " s");
            }
        }

        /// <summary>The impact started at <paramref name="start"/>: it must be over one DetonationMs later, give or take a frame.</summary>
        private static double AssertImpactEndsOnTime(List<Sample> afterDetonation, double start, double seconds)
        {
            Sample firstOff = afterDetonation.First(x => !x.On);
            Between(firstOff.T - start, seconds - Frame, seconds + Frame + Eps, "length of the impact");
            Assert.All(afterDetonation.Where(x => x.T < firstOff.T), x => Assert.True(x.On, "hole in the impact at " + Inv(x.T) + " s"));
            Assert.All(afterDetonation.Where(x => x.T >= firstOff.T), x => Assert.False(x.On, "vibration after the impact at " + Inv(x.T) + " s"));
            return firstOff.T;
        }

        // ------------------------------------------------------------ preparation: growing vibration

        [Theory]
        [InlineData(300)]
        [InlineData(1200)]
        [InlineData(2400)]
        public void Prepare_WithoutProgress_GrowsFromStartToEndIntensityOverPrepareRampMs(int rampMs)
        {
            var rig = new TestRig();
            rig.Settings.Talisman.PrepareRampMs = rampMs;
            rig.Settings.Sanitize();
            TalismanSettings t = rig.Settings.Talisman;
            double ramp = rampMs / 1000.0;

            FeedPrepare(rig);
            List<Sample> s = RunSampled(rig, ramp + 0.5);
            double start = s[0].T;

            Near(t.PrepareStartIntensity, s[0].Low, Tol, "level on the first frame");
            foreach (Sample x in s)
            {
                double low, high;
                PrepareLevelByTime(rig.Settings, x.T - start, out low, out high);
                Near(low, x.Low, Tol, "low motor at " + Inv(x.T) + " s");
                Near(high, x.High, Tol, "high motor at " + Inv(x.T) + " s");
            }
            AssertNonDecreasing(s, "preparation");

            Sample middle = s.First(x => x.T - start >= ramp / 2);
            Assert.True(middle.Low > t.PrepareStartIntensity + 0.1f && middle.Low < t.PrepareEndIntensity - 0.1f, "half way up the ramp the level must be in between");
            Assert.All(s.Where(x => x.T - start >= ramp + Frame), x =>
            {
                Near(t.PrepareEndIntensity, x.Low, 0.001, "level after the ramp");
                Near(t.PrepareEndIntensity * t.PrepareHighRatio, x.High, 0.001, "high motor after the ramp");
            });
            Assert.Equal(EffectKind.TalismanPrepare, rig.Engine.CurrentEffect);
            Assert.Single(rig.RumbleBursts());
        }

        [Theory]
        [InlineData(-25f)]
        [InlineData(float.NaN)]
        public void Prepare_WithUnusableProgress_FallsBackToTheTimeRamp(float progress)
        {
            var rig = new TestRig();
            FeedPrepare(rig, progress);
            List<Sample> s = RunSampled(rig, 1.5);
            double start = s[0].T;

            foreach (Sample x in s)
            {
                double low, high;
                PrepareLevelByTime(rig.Settings, x.T - start, out low, out high);
                Near(low, x.Low, Tol, "low motor at " + Inv(x.T) + " s");
                Near(high, x.High, Tol, "high motor at " + Inv(x.T) + " s");
            }
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeError);
        }

        [Theory]
        [InlineData(0f, 0.06f)]
        [InlineData(0.25f, 0.17f)]
        [InlineData(0.5f, 0.28f)]
        [InlineData(1f, 0.50f)]
        [InlineData(1.8f, 0.50f)]
        public void Prepare_WithExplicitProgress_FollowsTheProgress_NotTheClock(float progress, float expectedLow)
        {
            var rig = new TestRig();
            FeedPrepare(rig, progress);
            List<Sample> s = RunSampled(rig, 1.6); // longer than PrepareRampMs: a time ramp would have reached the end

            Assert.All(s, x =>
            {
                Near(expectedLow, x.Low, Tol, "low motor at " + Inv(x.T) + " s");
                Near(expectedLow * rig.Settings.Talisman.PrepareHighRatio, x.High, Tol, "high motor at " + Inv(x.T) + " s");
            });
            Assert.Single(rig.RumbleBursts());
        }

        [Fact]
        public void Prepare_WithExplicitProgressRising_GrowsWithIt()
        {
            var rig = new TestRig();
            Func<double, float> progress = now => (float)Math.Min(1.0, now / 3.0);
            Feed(rig, now => HapticEvent.TalismanPrepare(progress(now)));
            List<Sample> s = RunSampled(rig, 3.4);

            foreach (Sample x in s)
            {
                double low, high;
                PrepareLevel(rig.Settings, progress(x.T), out low, out high);
                Near(low, x.Low, Tol, "low motor at " + Inv(x.T) + " s");
                Near(high, x.High, Tol, "high motor at " + Inv(x.T) + " s");
            }
            AssertNonDecreasing(s, "preparation with real progress");
            // The real progress is slower than the default time ramp: at 1.2 s it is only 40% of the way.
            Assert.True(s.First(x => x.T >= 1.2).Low < 0.30f);
            Near(rig.Settings.Talisman.PrepareEndIntensity, s[s.Count - 1].Low, 0.001, "level at full progress");
        }

        // ------------------------------------------------------------ preparation: must be fed

        [Theory]
        [InlineData(150)]
        [InlineData(350)]
        [InlineData(800)]
        public void Prepare_WhenTheFeedStops_IsCancelledAfterStaleMs(int staleMs)
        {
            var rig = new TestRig();
            rig.Settings.Talisman.StaleMs = staleMs;
            rig.Settings.Sanitize();
            double stale = staleMs / 1000.0;

            FeedPrepare(rig);
            rig.Run(0.5);
            double lastFeed = rig.Clock.Now;
            StopFeeding(rig); // interrupted: no cancel event, no detonation
            List<Sample> s = RunSampled(rig, stale + 0.6);

            Sample firstOff = s.First(x => !x.On);
            Between(firstOff.T - lastFeed, stale - Eps, stale + Frame + Eps, "delay between the last report and silence");
            Assert.All(s.Where(x => x.T < firstOff.T), x => Assert.True(x.On));
            Assert.All(s.Where(x => x.T >= firstOff.T), x => Assert.False(x.On));
            Assert.Single(rig.RumbleBursts());
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.Single(rig.Effects("TalismanPrepare"), r => r.Text == "end: interrupted (no longer reported)");
            Assert.Empty(rig.Effects("TalismanDetonation"));
        }

        [Fact]
        public void Prepare_ShortHoleInTheFeed_DoesNotInterruptIt()
        {
            var rig = new TestRig();
            FeedPrepare(rig);
            List<Sample> s = RunSampled(rig, 0.3);
            StopFeeding(rig);
            s.AddRange(RunSampled(rig, 0.25)); // shorter than StaleMs
            FeedPrepare(rig);
            s.AddRange(RunSampled(rig, 0.3));

            Assert.All(s, x => Assert.True(x.On, "silence at " + Inv(x.T) + " s"));
            AssertNonDecreasing(s, "preparation across a short hole");
            Assert.Single(rig.Effects("TalismanPrepare"), r => r.Text == "start");
            Assert.DoesNotContain(rig.Effects("TalismanPrepare"), r => r.Text != null && r.Text.StartsWith("end", StringComparison.Ordinal));
            Assert.Single(rig.RumbleBursts());
        }

        [Fact]
        public void Cancelled_SilencesThePreparationImmediately()
        {
            var rig = new TestRig();
            FeedPrepare(rig);
            rig.Run(0.6);
            Assert.True(rig.Output.IsRumbling);
            StopFeeding(rig);

            double cancelled = rig.Clock.Now;
            rig.Send(HapticEvent.TalismanCancelled());
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);

            rig.Run(Frame); // the very next frame
            Assert.False(rig.Output.IsRumbling);

            rig.Run(1.0);
            var burst = Assert.Single(rig.RumbleBursts());
            Assert.True(burst.End <= cancelled + Frame + Eps, "still vibrating " + Inv(burst.End - cancelled) + " s after the cancel");
            Assert.Single(rig.Effects("TalismanPrepare"), r => r.Text == "end: cancelled");
            Assert.Empty(rig.Effects("TalismanDetonation"));
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void Cancelled_WithoutAPreparation_DoesNothing()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.TalismanCancelled());
            rig.Run(0.5);

            Assert.False(EverRumbled(rig));
            HapticLogRecord e = Assert.Single(rig.Events("TalismanCancelled"));
            Assert.Equal("nothing to cancel", e.Status);
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeEffect);
        }

        [Fact]
        public void Cancelled_ThenPreparedAgain_StartsANewRampFromTheBeginning()
        {
            var rig = new TestRig();
            FeedPrepare(rig);
            rig.Run(0.8);
            StopFeeding(rig);
            rig.Send(HapticEvent.TalismanCancelled());
            rig.Run(0.2);
            Assert.False(rig.Output.IsRumbling);

            FeedPrepare(rig);
            List<Sample> s = RunSampled(rig, 0.3);

            Near(rig.Settings.Talisman.PrepareStartIntensity, s[0].Low, Tol, "level of the new preparation on its first frame");
            AssertNonDecreasing(s, "second preparation");
            Assert.Equal(2, rig.RumbleBursts().Count);
            Assert.Equal(2, rig.Effects("TalismanPrepare").Count(r => r.Text == "start"));
        }

        // ------------------------------------------------------------ detonation

        [Fact]
        public void Detonated_ReplacesThePreparation_WithOneImpact_ThenSilence()
        {
            var rig = new TestRig();
            TalismanSettings t = rig.Settings.Talisman;
            FeedPrepare(rig);
            List<Sample> prep = RunSampled(rig, 0.8);
            float prepLevel = prep[prep.Count - 1].Low;
            StopFeeding(rig);

            double detonated = rig.Clock.Now;
            rig.Send(HapticEvent.TalismanDetonated());
            Assert.Equal(EffectKind.TalismanDetonation, rig.Engine.CurrentEffect);
            List<Sample> s = RunSampled(rig, 1.0);

            // First half: full strength (0.95 asked, 0.90 is the ceiling), clearly above the preparation.
            List<Sample> hold = s.Where(x => x.T - detonated < t.DetonationMs / 2000.0 - Eps).ToList();
            Assert.NotEmpty(hold);
            Assert.All(hold, x =>
            {
                Near(ImpactLow(rig.Settings), x.Low, Tol, "impact low motor at " + Inv(x.T) + " s");
                Near(ImpactHigh(rig.Settings), x.High, Tol, "impact high motor at " + Inv(x.T) + " s");
            });
            Assert.True(hold[0].Low > prepLevel + 0.3f, "the impact must stand out from the preparation");

            // Then it fades, and ends by itself.
            List<Sample> on = s.Where(x => x.On).ToList();
            for (int i = 1; i < on.Count; i++)
            {
                Assert.True(on[i].Low <= on[i - 1].Low && on[i].High <= on[i - 1].High, "the impact must only fade, at " + Inv(on[i].T) + " s");
            }
            AssertImpactEndsOnTime(s, detonated, t.DetonationMs / 1000.0);

            // Preparation flows straight into the impact: one stretch of vibration, then nothing.
            Assert.Single(rig.RumbleBursts());
            Assert.False(rig.Output.IsRumbling);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.Single(rig.Effects("TalismanPrepare"), r => r.Text == "replaced by TalismanDetonation");
            Assert.Single(rig.Effects("TalismanDetonation"), r => r.Text == "start");
            Assert.Single(rig.Effects("TalismanDetonation"), r => r.Text == "end: finished");
        }

        [Theory]
        [InlineData(60)]
        [InlineData(160)]
        [InlineData(400)]
        public void Detonated_WithoutPreparation_StillGivesOneImpactOfDetonationMs(int detonationMs)
        {
            var rig = new TestRig();
            rig.Settings.Talisman.DetonationMs = detonationMs;
            rig.Settings.Sanitize();

            double detonated = rig.Clock.Now;
            rig.Send(HapticEvent.TalismanDetonated());
            List<Sample> s = RunSampled(rig, detonationMs / 1000.0 + 0.6);

            Assert.True(s[0].On, "the impact must start on the next frame");
            Near(ImpactLow(rig.Settings), s[0].Low, Tol, "impact low motor");
            Near(ImpactHigh(rig.Settings), s[0].High, Tol, "impact high motor");
            Near(ImpactLow(rig.Settings), s.Max(x => x.Low), Tol, "peak low motor");
            Near(ImpactHigh(rig.Settings), s.Max(x => x.High), Tol, "peak high motor");
            AssertImpactEndsOnTime(s, detonated, detonationMs / 1000.0);
            Assert.Single(rig.RumbleBursts());
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.Empty(rig.Effects("TalismanPrepare"));
        }

        [Fact]
        public void Detonated_ReportedTwiceInTheSameInstant_IsOneImpact()
        {
            var rig = new TestRig();
            double detonated = rig.Clock.Now;
            rig.Send(HapticEvent.TalismanDetonated());
            rig.Send(HapticEvent.TalismanDetonated());
            List<Sample> s = RunSampled(rig, 2 * Frame);
            rig.Send(HapticEvent.TalismanDetonated()); // 17 ms later: still the same explosion
            s.AddRange(RunSampled(rig, 0.8));

            // Not restarted, not extended.
            AssertImpactEndsOnTime(s, detonated, rig.Settings.Talisman.DetonationMs / 1000.0);
            Assert.Single(rig.RumbleBursts());
            Assert.Single(rig.Effects("TalismanDetonation"), r => r.Text == "start");
            Assert.Equal(new[] { "ok", "duplicate", "duplicate" }, rig.Events("TalismanDetonated").Select(r => r.Status ?? "").ToArray());
            Near(ImpactLow(rig.Settings), s.Max(x => x.Low), Tol, "peak is one impact, not two added up");
        }

        [Fact]
        public void Cancelled_AfterTheDetonation_DoesNotCutTheImpact()
        {
            var rig = new TestRig();
            FeedPrepare(rig);
            rig.Run(0.5);
            StopFeeding(rig);

            double detonated = rig.Clock.Now;
            rig.Send(HapticEvent.TalismanDetonated());
            List<Sample> s = RunSampled(rig, 2 * Frame);
            rig.Send(HapticEvent.TalismanCancelled()); // the game leaves the preparing state right after exploding
            s.AddRange(RunSampled(rig, 0.6));

            AssertImpactEndsOnTime(s, detonated, rig.Settings.Talisman.DetonationMs / 1000.0);
            Assert.Equal("nothing to cancel", rig.Events("TalismanCancelled").Single().Status);
        }

        [Fact]
        public void Prepare_WhileTheDetonationIsStillPlaying_DoesNotRestartTheRamp()
        {
            var rig = new TestRig();
            TalismanSettings t = rig.Settings.Talisman;
            FeedPrepare(rig);
            rig.Run(0.6);

            double detonated = rig.Clock.Now;
            rig.Send(HapticEvent.TalismanDetonated());
            List<Sample> s = RunSampled(rig, 0.1); // the game still says "preparing" for a few frames
            StopFeeding(rig);
            s.AddRange(RunSampled(rig, 0.8));

            // The impact plays as if nothing else was reported.
            Assert.All(s.Where(x => x.T - detonated < t.DetonationMs / 2000.0 - Eps), x =>
            {
                Near(ImpactLow(rig.Settings), x.Low, Tol, "impact low motor at " + Inv(x.T) + " s");
                Near(ImpactHigh(rig.Settings), x.High, Tol, "impact high motor at " + Inv(x.T) + " s");
            });
            AssertImpactEndsOnTime(s, detonated, t.DetonationMs / 1000.0);

            Assert.Single(rig.Effects("TalismanPrepare"), r => r.Text == "start");
            Assert.Single(rig.Effects("TalismanDetonation"), r => r.Text == "start");
            Assert.Contains(rig.Events("TalismanPrepare"), r => r.Status == "detonation still playing");
            Assert.Single(rig.RumbleBursts());
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
        }

        // ------------------------------------------------------------ time limit

        [Theory]
        [InlineData(1000)]
        [InlineData(8000)]
        public void Prepare_IsCappedByPrepareMaxMs_ThenStaysQuietWhileTheGameKeepsReporting(int maxMs)
        {
            var rig = new TestRig();
            rig.Settings.Talisman.PrepareMaxMs = maxMs;
            rig.Settings.Sanitize();
            double max = maxMs / 1000.0;

            FeedPrepare(rig);
            rig.Run(max + 5.0); // the game reports "preparing" for five more seconds

            var burst = Assert.Single(rig.RumbleBursts()); // no re-trigger loop
            Between(burst.End - burst.Start, max - Eps, max + Frame + Eps, "length of the preparation vibration");
            Assert.False(rig.Output.IsRumbling);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.Single(rig.Effects("TalismanPrepare"), r => r.Text == "start");
            Assert.Single(rig.Effects("TalismanPrepare"), r => r.Text == "end: time limit");
            Assert.Equal("preparation timed out", rig.Events("TalismanPrepare").Last().Status);
        }

        [Fact]
        public void Prepare_AfterTheTimeLimit_StartsAgainOnlyOnceTheGameStoppedReporting()
        {
            var rig = new TestRig();
            rig.Settings.Talisman.PrepareMaxMs = 1000;
            rig.Settings.Sanitize();

            FeedPrepare(rig);
            rig.Run(1.5);
            Assert.False(rig.Output.IsRumbling);

            // A hole shorter than StaleMs is not "stopped reporting".
            StopFeeding(rig);
            rig.Run(0.2);
            FeedPrepare(rig);
            rig.Run(0.5);
            Assert.False(rig.Output.IsRumbling);
            Assert.Single(rig.RumbleBursts());

            // Really stopped, then a new preparation.
            StopFeeding(rig);
            rig.Run(0.5);
            FeedPrepare(rig);
            List<Sample> s = RunSampled(rig, 0.3);

            Assert.True(rig.Output.IsRumbling);
            Near(rig.Settings.Talisman.PrepareStartIntensity, s[0].Low, Tol, "level of the new preparation on its first frame");
            Assert.Equal(2, rig.RumbleBursts().Count);
            Assert.Equal(EffectKind.TalismanPrepare, rig.Engine.CurrentEffect);
        }

        [Fact]
        public void Detonated_AfterThePreparationTimedOut_StillGivesTheImpact()
        {
            var rig = new TestRig();
            rig.Settings.Talisman.PrepareMaxMs = 1000;
            rig.Settings.Sanitize();

            FeedPrepare(rig);
            rig.Run(1.5);
            Assert.False(rig.Output.IsRumbling);
            StopFeeding(rig);

            double detonated = rig.Clock.Now;
            rig.Send(HapticEvent.TalismanDetonated());
            List<Sample> s = RunSampled(rig, 0.8);

            Near(ImpactLow(rig.Settings), s.Max(x => x.Low), Tol, "peak low motor");
            AssertImpactEndsOnTime(s, detonated, rig.Settings.Talisman.DetonationMs / 1000.0);
            Assert.Equal(2, rig.RumbleBursts().Count);
        }

        // ------------------------------------------------------------ priority: exclusive, never summed

        [Fact]
        public void ParryDuringPreparation_TakesOverTheMotors_ThenThePreparationContinues()
        {
            var rig = new TestRig();
            FeedPrepare(rig);
            List<Sample> before = RunSampled(rig, 0.9);
            double prepStart = before[0].T;
            float prepLevel = before[before.Count - 1].Low;
            Assert.True(prepLevel > 0.35f);

            double parried = rig.Clock.Now;
            rig.Send(HapticEvent.ParryPerfect(7));
            Assert.Equal(EffectKind.ParryPerfect, rig.Engine.CurrentEffect);
            List<Sample> s = RunSampled(rig, 0.5);

            double parryLength = rig.Settings.ParryPerfect.DurationMs / 1000.0;
            List<Sample> during = s.Where(x => x.T - parried < parryLength).ToList();
            List<Sample> after = s.Where(x => x.T - parried >= parryLength).ToList();
            Assert.NotEmpty(during);

            // Exactly the parry pulse: low 0.30 (below the preparation it replaced, so neither a sum nor a maximum).
            Assert.All(during, x =>
            {
                Near(rig.Settings.ParryPerfect.Low, x.Low, Tol, "low motor during the parry at " + Inv(x.T) + " s");
                Near(Math.Min(rig.Settings.ParryPerfect.High, rig.Settings.MaxRumble), x.High, Tol, "high motor during the parry at " + Inv(x.T) + " s");
            });

            // Then the preparation, where its ramp is by now.
            foreach (Sample x in after)
            {
                double low, high;
                PrepareLevelByTime(rig.Settings, x.T - prepStart, out low, out high);
                Near(low, x.Low, Tol, "low motor after the parry at " + Inv(x.T) + " s");
                Near(high, x.High, Tol, "high motor after the parry at " + Inv(x.T) + " s");
            }
            Assert.True(after[0].Low >= prepLevel);
            Assert.Equal(EffectKind.TalismanPrepare, rig.Engine.CurrentEffect);
            Assert.Single(rig.Effects("TalismanPrepare"), r => r.Text == "start");
            Assert.Single(rig.RumbleBursts());
        }

        [Fact]
        public void DamageDuringPreparation_TakesOverTheMotors_ThenThePreparationContinues()
        {
            var rig = new TestRig();
            FeedPrepare(rig);
            List<Sample> before = RunSampled(rig, 0.9);
            double prepStart = before[0].T;
            float prepLevel = before[before.Count - 1].Low;

            double hit = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(30f, 70f, 100f, 9)); // 30% of max health: the strongest impact
            Assert.Equal(EffectKind.Damage, rig.Engine.CurrentEffect);
            List<Sample> s = RunSampled(rig, 0.8);

            RumblePattern damage = EffectPatterns.Damage(rig.Settings, 30f, 100f);
            Near(0.320, damage.TotalSeconds, 1e-6, "length of the damage impact");
            List<Sample> during = s.Where(x => x.T - hit < damage.TotalSeconds).ToList();
            List<Sample> after = s.Where(x => x.T - hit >= damage.TotalSeconds).ToList();

            // The damage impact alone, sample by sample.
            foreach (Sample x in during)
            {
                float low, high;
                damage.Evaluate(x.T - hit, out low, out high);
                Near(Math.Min(low, rig.Settings.MaxRumble), x.Low, Tol, "low motor during the damage at " + Inv(x.T) + " s");
                Near(Math.Min(high, rig.Settings.MaxRumble), x.High, Tol, "high motor during the damage at " + Inv(x.T) + " s");
            }
            Near(rig.Settings.Damage.MaxIntensity, during[0].Low, Tol, "start of the damage impact");
            // While it fades it goes below the preparation level: the preparation is not mixed in.
            Assert.Contains(during, x => x.Low < prepLevel - 0.1f);

            foreach (Sample x in after)
            {
                double low, high;
                PrepareLevelByTime(rig.Settings, x.T - prepStart, out low, out high);
                Near(low, x.Low, Tol, "low motor after the damage at " + Inv(x.T) + " s");
                Near(high, x.High, Tol, "high motor after the damage at " + Inv(x.T) + " s");
            }
            Assert.Equal(EffectKind.TalismanPrepare, rig.Engine.CurrentEffect);
            Assert.Single(rig.Effects("TalismanPrepare"), r => r.Text == "start");
        }

        [Fact]
        public void Preparation_DoesNotComeBackAfterDamage_WhenItIsNoLongerFed()
        {
            var rig = new TestRig();
            FeedPrepare(rig);
            rig.Run(0.6);
            double lastFeed = rig.Clock.Now;
            StopFeeding(rig); // the hit interrupts the talisman: the game stops reporting it
            rig.Run(0.1);

            double hit = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(30f, 70f, 100f, 9));
            List<Sample> s = RunSampled(rig, 1.2);

            RumblePattern damage = EffectPatterns.Damage(rig.Settings, 30f, 100f);
            Sample firstOff = s.First(x => !x.On);
            Between(firstOff.T - hit, damage.TotalSeconds - Frame, damage.TotalSeconds + Frame + Eps, "end of the damage impact");
            Assert.All(s.Where(x => x.T >= firstOff.T), x => Assert.False(x.On, "vibration came back at " + Inv(x.T) + " s"));

            HapticLogRecord interrupted = Assert.Single(rig.Effects("TalismanPrepare"), r => r.Text == "end: interrupted (no longer reported)");
            double stale = rig.Settings.Talisman.StaleMs / 1000.0;
            Between(interrupted.T - lastFeed, stale - Eps, stale + Frame + Eps, "moment the preparation was dropped");
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.Single(rig.RumbleBursts());
        }

        [Fact]
        public void LateParryDuringPreparation_KeepsItsTwoPulsesSeparated()
        {
            var rig = new TestRig();
            LateParrySettings late = rig.Settings.ParryLate;
            FeedPrepare(rig);
            List<Sample> before = RunSampled(rig, 0.9);
            double prepStart = before[0].T;

            double signalled = rig.Clock.Now;
            rig.Send(HapticEvent.ParryLate(5));
            Assert.Equal(EffectKind.ParryLate, rig.Engine.CurrentEffect);
            List<Sample> s = RunSampled(rig, 0.6);

            double pulse = late.PulseMs / 1000.0;
            double gap = late.GapMs / 1000.0;
            int pulses = 0, silent = 0;
            foreach (Sample x in s)
            {
                double dt = x.T - signalled;
                if (dt < pulse || (dt >= pulse + gap && dt < 2 * pulse + gap))
                {
                    Near(late.Low, x.Low, Tol, "pulse low motor at " + Inv(x.T) + " s");
                    Near(late.High, x.High, Tol, "pulse high motor at " + Inv(x.T) + " s");
                    pulses++;
                }
                else if (dt < pulse + gap)
                {
                    // The preparation must not leak into the silence that separates the two pulses.
                    Assert.False(x.On, "vibration between the two pulses at " + Inv(x.T) + " s");
                    silent++;
                }
                else
                {
                    double low, high;
                    PrepareLevelByTime(rig.Settings, x.T - prepStart, out low, out high);
                    Near(low, x.Low, Tol, "low motor after the signal at " + Inv(x.T) + " s");
                    Near(high, x.High, Tol, "high motor after the signal at " + Inv(x.T) + " s");
                }
            }
            Assert.True(pulses >= 8, "both pulses must be there");
            Assert.True(silent >= 8, "the silence between the pulses must be there");
            Assert.Equal(EffectKind.TalismanPrepare, rig.Engine.CurrentEffect);
        }

        [Fact]
        public void GameRumble_AndPreparation_AreNeverSummed()
        {
            var rig = new TestRig();

            // The game's own rumble is playing, then the preparation starts: the game's rumble goes on, and each
            // motor gets the stronger of the two. The ramp grows past 0.3 on the low motor and past 0.2 on the high one.
            const double gameLow = 0.3, gameHigh = 0.2;
            rig.Send(HapticEvent.NativeRumble((float)gameLow, (float)gameHigh, 5f));
            rig.Run(0.5);
            Near(gameLow, rig.Output.Low, Tol, "game rumble alone, low motor");
            Near(gameHigh, rig.Output.High, Tol, "game rumble alone, high motor");

            FeedPrepare(rig);
            List<Sample> s = RunSampled(rig, 1.5);
            double prepStart = s[0].T;
            int gameWins = 0, rampWins = 0;
            foreach (Sample x in s)
            {
                double low, high;
                PrepareLevelByTime(rig.Settings, x.T - prepStart, out low, out high);
                Near(Math.Max(low, gameLow), x.Low, Tol, "low motor at " + Inv(x.T) + " s");
                Near(Math.Max(high, gameHigh), x.High, Tol, "high motor at " + Inv(x.T) + " s");
                Assert.True(x.Low < low + gameLow - Tol && x.High < high + gameHigh - Tol, "added up at " + Inv(x.T) + " s");
                if (low < gameLow && high < gameHigh) gameWins++;
                if (low > gameLow && high > gameHigh) rampWins++;
            }
            Assert.True(gameWins > 30 && rampWins > 30, "both halves of the rule must be exercised");
            Assert.Equal(EffectKind.TalismanPrepare, rig.Engine.CurrentEffect);

            // A new, short request from the game while preparing is felt over the ramp (now at its end level)...
            const double accent = 0.3;
            double rampLow = rig.Settings.Talisman.PrepareEndIntensity;
            double rampHigh = rampLow * rig.Settings.Talisman.PrepareHighRatio;
            double asked = rig.Clock.Now;
            rig.Send(HapticEvent.NativeRumble(0.8f, 0.1f, (float)accent));
            Assert.Equal("ok", rig.Events("NativeRumble").Last().Status);
            List<Sample> more = RunSampled(rig, 1.0);
            Sample back = more.First(x => x.Low < 0.7f);
            Between(back.T - asked, accent - Eps, accent + Frame + Eps, "end of the game's accent");
            foreach (Sample x in more)
            {
                // ...on the motor where it is the stronger one only, and when it ends the ramp alone is left:
                // no gap, no restart, and the five seconds the game replaced do not come back.
                Near(x.T < back.T ? 0.8 : rampLow, x.Low, Tol, "low motor at " + Inv(x.T) + " s");
                Near(rampHigh, x.High, Tol, "high motor at " + Inv(x.T) + " s");
            }
            Assert.Single(rig.Effects("TalismanPrepare"));
            Assert.Single(rig.RumbleBursts());
        }

        // ------------------------------------------------------------ death / revive

        [Fact]
        public void Death_CancelsThePreparation_AndNothingTalismanPlaysWhileDead()
        {
            var rig = new TestRig();
            FeedPrepare(rig);
            rig.Run(0.6);

            double died = rig.Clock.Now;
            rig.Send(HapticEvent.Death()); // the game keeps reporting "preparing" for a dead character
            Assert.Equal(EffectKind.Death, rig.Engine.CurrentEffect);
            List<Sample> s = RunSampled(rig, 2.0);

            double deathLength = rig.Settings.Death.DurationMs / 1000.0;
            List<Sample> dying = s.Where(x => x.On).ToList();
            Assert.True(dying[0].Low > 0.7f, "the death vibration starts strong");
            for (int i = 1; i < dying.Count; i++)
            {
                Assert.True(dying[i].Low <= dying[i - 1].Low, "the death vibration must only decrease (no preparation mixed in), at " + Inv(dying[i].T) + " s");
            }
            Sample firstOff = s.First(x => !x.On);
            Between(firstOff.T - died, deathLength - 2 * Frame, deathLength + Frame + Eps, "end of the death vibration");
            Assert.All(s.Where(x => x.T >= firstOff.T), x => Assert.False(x.On, "vibration while dead at " + Inv(x.T) + " s"));

            Assert.Single(rig.Effects("TalismanPrepare"), r => r.Text == "start");
            Assert.Single(rig.Effects("TalismanPrepare"), r => r.Text == "end: death");
            Assert.Equal("dead", rig.Events("TalismanPrepare").Last().Status);

            // A detonation reported for a dead character is not felt either.
            rig.Send(HapticEvent.TalismanDetonated());
            List<Sample> dead = RunSampled(rig, 0.5);
            Assert.All(dead, x => Assert.False(x.On));
            Assert.Equal("dead", rig.Events("TalismanDetonated").Last().Status);
            Assert.Empty(rig.Effects("TalismanDetonation"));
            Assert.Single(rig.RumbleBursts());
        }

        [Fact]
        public void Death_WithItsVibrationDisabled_SilencesThePreparationAtOnce()
        {
            var rig = new TestRig();
            rig.Settings.Death.Enabled = false;
            FeedPrepare(rig);
            rig.Run(0.6);
            Assert.True(rig.Output.IsRumbling);

            double died = rig.Clock.Now;
            rig.Send(HapticEvent.Death());
            rig.Run(1.0);

            var burst = Assert.Single(rig.RumbleBursts());
            Assert.True(burst.End <= died + Frame + Eps, "still vibrating " + Inv(burst.End - died) + " s after death");
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void Revive_LetsANewPreparationStartFromTheBeginning()
        {
            var rig = new TestRig();
            FeedPrepare(rig);
            rig.Run(0.6);
            rig.Send(HapticEvent.Death());
            rig.Run(1.5);
            Assert.False(rig.Output.IsRumbling);

            rig.Send(HapticEvent.Revive(100f, 100f));
            List<Sample> s = RunSampled(rig, 0.3);

            Assert.True(s[0].On);
            Near(rig.Settings.Talisman.PrepareStartIntensity, s[0].Low, Tol, "level of the new preparation on its first frame");
            AssertNonDecreasing(s, "preparation after revive");
            Assert.Equal(EffectKind.TalismanPrepare, rig.Engine.CurrentEffect);
        }

        // ------------------------------------------------------------ suspend

        [Fact]
        public void Suspend_SilencesThePreparationAtOnce_AndResumeDoesNotReplayIt()
        {
            var rig = new TestRig();
            FeedPrepare(rig);
            rig.Run(0.6);
            Assert.True(rig.Output.IsRumbling);

            double suspended = rig.Clock.Now;
            rig.Send(HapticEvent.Suspend(SuspendReason.Paused));

            // No tick needed.
            Assert.False(rig.Output.IsRumbling);
            OutputCall stop = rig.Rumble.Last();
            Near(suspended, stop.Time, 1e-9, "time of the stop command");
            Assert.Equal(0f, stop.A);
            Assert.Equal(0f, stop.B);

            List<Sample> paused = RunSampled(rig, 0.5); // the game keeps reporting while paused
            rig.Send(HapticEvent.TalismanDetonated());  // and even reports the explosion
            paused.AddRange(RunSampled(rig, 0.5));
            Assert.All(paused, x => Assert.False(x.On));
            Assert.Equal("suspended", rig.Events("TalismanDetonated").Single().Status);

            StopFeeding(rig);
            rig.Send(HapticEvent.Resume());
            List<Sample> resumed = RunSampled(rig, 1.0);
            Assert.All(resumed, x => Assert.False(x.On, "old preparation replayed at " + Inv(x.T) + " s"));
            Assert.Single(rig.RumbleBursts());

            // Only a preparation the game reports now is felt, from its beginning.
            FeedPrepare(rig);
            List<Sample> again = RunSampled(rig, 0.2);
            Near(rig.Settings.Talisman.PrepareStartIntensity, again[0].Low, Tol, "level of the new preparation on its first frame");
        }

        [Fact]
        public void Revive_EndsAPreparationThatWasStillActive()
        {
            var rig = new TestRig();
            FeedPrepare(rig);
            rig.Run(0.6);
            StopFeeding(rig);
            Assert.True(rig.Output.IsRumbling);

            // A respawn without a death report: the vibration ends now, not after StaleMs.
            double revived = rig.Clock.Now;
            rig.Send(HapticEvent.Revive(100f, 100f));
            rig.Run(Frame);
            Assert.False(rig.Output.IsRumbling);

            rig.Run(1.0);
            var burst = Assert.Single(rig.RumbleBursts());
            Assert.True(burst.End <= revived + Frame + Eps, "still vibrating " + Inv(burst.End - revived) + " s after the revive");
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
        }

        [Fact]
        public void Shutdown_SilencesThePreparation_AndTheEngineStaysInert()
        {
            var rig = new TestRig();
            FeedPrepare(rig);
            rig.Run(0.6);
            Assert.True(rig.Output.IsRumbling);

            double shut = rig.Clock.Now;
            rig.Engine.Shutdown(SuspendReason.Quit);

            Assert.False(rig.Output.IsRumbling);
            OutputCall stop = rig.Rumble.Last();
            Near(shut, stop.Time, 1e-9, "time of the stop command");
            Assert.True(rig.Output.IsNeutral);

            int callsBefore = rig.Output.Calls.Count;
            rig.Run(1.0); // the game keeps reporting after the mod was turned off
            rig.Send(HapticEvent.TalismanDetonated());
            rig.Run(0.5);
            Assert.Equal(callsBefore, rig.Output.Calls.Count);
            Assert.False(rig.Output.IsRumbling);
        }

        // ------------------------------------------------------------ demo

        [Fact]
        public void DemoBegin_SilencesARealPreparation_WhichIsOnlyRecomputedAfterTheDemo()
        {
            var rig = new TestRig();
            FeedPrepare(rig);
            rig.Run(0.6);
            Assert.True(rig.Output.IsRumbling);

            double began = rig.Clock.Now;
            rig.Send(HapticEvent.DemoBegin());
            List<Sample> demo = RunSampled(rig, 1.0); // the real game keeps reporting behind the demo
            Assert.All(demo, x => Assert.False(x.On, "real preparation felt during the demo at " + Inv(x.T) + " s"));
            var burst = Assert.Single(rig.RumbleBursts());
            Assert.True(burst.End <= began + Frame + Eps);
            Assert.Equal("demo running", rig.Events("TalismanPrepare").Last().Status);

            rig.Send(HapticEvent.DemoEnd());
            List<Sample> back = RunSampled(rig, 0.3);
            Near(rig.Settings.Talisman.PrepareStartIntensity, back[0].Low, Tol, "level of the recomputed preparation on its first frame");
            Assert.Equal(EffectKind.TalismanPrepare, rig.Engine.CurrentEffect);
        }

        [Fact]
        public void Demo_SimulatedTalisman_UsesTheSameRampAndImpact_AndRealEventsAreIgnoredMeanwhile()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.DemoBegin());
            Feed(rig, _ => HapticEvent.TalismanPrepare().AsSimulated());
            List<Sample> s = RunSampled(rig, 1.0);
            double start = s[0].T;

            // A real detonation behind the demo is not felt.
            rig.Send(HapticEvent.TalismanDetonated());
            s.AddRange(RunSampled(rig, 0.3));
            foreach (Sample x in s)
            {
                double low, high;
                PrepareLevelByTime(rig.Settings, x.T - start, out low, out high);
                Near(low, x.Low, Tol, "low motor at " + Inv(x.T) + " s");
                Near(high, x.High, Tol, "high motor at " + Inv(x.T) + " s");
            }
            Assert.Equal("demo running", rig.Events("TalismanDetonated").Single().Status);
            Assert.Empty(rig.Effects("TalismanDetonation"));

            // The simulated one is: same impact as in play.
            StopFeeding(rig);
            double detonated = rig.Clock.Now;
            rig.Send(HapticEvent.TalismanDetonated().AsSimulated());
            List<Sample> impact = RunSampled(rig, 0.6);
            Near(ImpactLow(rig.Settings), impact.Max(x => x.Low), Tol, "peak low motor");
            Near(ImpactHigh(rig.Settings), impact.Max(x => x.High), Tol, "peak high motor");
            AssertImpactEndsOnTime(impact, detonated, rig.Settings.Talisman.DetonationMs / 1000.0);
            Assert.All(rig.Log.Records.Where(r => r.Type == HapticLogRecord.TypeEffect), r => Assert.True(r.Sim));
        }

        [Fact]
        public void DemoEnd_SilencesASimulatedPreparationAtOnce()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.DemoBegin());
            Feed(rig, _ => HapticEvent.TalismanPrepare().AsSimulated());
            rig.Run(0.6);
            Assert.True(rig.Output.IsRumbling);
            StopFeeding(rig);

            double ended = rig.Clock.Now;
            rig.Send(HapticEvent.DemoEnd());
            rig.Run(Frame);
            Assert.False(rig.Output.IsRumbling);

            rig.Run(1.0);
            var burst = Assert.Single(rig.RumbleBursts());
            Assert.True(burst.End <= ended + Frame + Eps, "still vibrating " + Inv(burst.End - ended) + " s after the demo ended");
            Assert.True(rig.Output.IsNeutral);
        }

        // ------------------------------------------------------------ together with the charged attack

        [Fact]
        public void ChargeAndTalisman_Together_StayOnTheirOwnChannels()
        {
            var rig = new TestRig();
            Action<double> both = _ =>
            {
                rig.Send(HapticEvent.ChargeProgress(TriggerSide.Right, 0.5f));
                rig.Send(HapticEvent.TalismanPrepare());
            };
            rig.EveryFrame = both;
            List<Sample> s = RunSampled(rig, 0.8);
            double prepStart = s[0].T;
            foreach (Sample x in s)
            {
                double low, high;
                PrepareLevelByTime(rig.Settings, x.T - prepStart, out low, out high);
                Near(low, x.Low, Tol, "low motor at " + Inv(x.T) + " s");
                Near(high, x.High, Tol, "high motor at " + Inv(x.T) + " s");
            }
            Assert.Single(Sets(rig));
            Near(ExpectedStrength(rig.Settings, 0.5f), rig.Output.RightTriggerStrength, 1e-4, "trigger while preparing");

            // The talisman is cancelled: the trigger keeps its resistance.
            FeedCharge(rig, TriggerSide.Right, 0.5f);
            rig.Send(HapticEvent.TalismanCancelled());
            rig.Run(0.3);
            Assert.False(rig.Output.IsRumbling);
            Assert.Empty(Clears(rig));
            Assert.Single(Sets(rig));
            Near(ExpectedStrength(rig.Settings, 0.5f), rig.Output.RightTriggerStrength, 1e-4, "trigger after the talisman was cancelled");

            // The charge ends while a new preparation plays: the vibration keeps going.
            rig.EveryFrame = both;
            rig.Run(0.3);
            FeedPrepare(rig);
            rig.Send(HapticEvent.ChargeEnded());
            Assert.Single(Clears(rig));
            Assert.Equal(0f, rig.Output.RightTriggerStrength);
            List<Sample> after = RunSampled(rig, 0.3);
            Assert.All(after, x => Assert.True(x.On, "preparation interrupted by the end of the charge at " + Inv(x.T) + " s"));
            Assert.Equal(EffectKind.TalismanPrepare, rig.Engine.CurrentEffect);
            Assert.Single(Clears(rig));
        }

        // ------------------------------------------------------------ settings

        [Fact]
        public void Talisman_Disabled_ProducesNoVibration()
        {
            var rig = new TestRig();
            rig.Settings.Talisman.Enabled = false;

            FeedPrepare(rig);
            rig.Run(1.0);
            StopFeeding(rig);
            rig.Send(HapticEvent.TalismanDetonated());
            rig.Run(0.5);
            rig.Send(HapticEvent.TalismanCancelled());
            rig.Run(0.2);

            Assert.False(EverRumbled(rig));
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.All(rig.Events("TalismanPrepare"), r => Assert.Equal("disabled", r.Status));
            Assert.Equal("disabled", rig.Events("TalismanDetonated").Single().Status);
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeEffect);
        }

        [Fact]
        public void Talisman_DisabledWhilePreparing_GoesSilentWithinStaleMs()
        {
            var rig = new TestRig();
            FeedPrepare(rig);
            rig.Run(0.6);
            Assert.True(rig.Output.IsRumbling);

            double disabled = rig.Clock.Now;
            rig.Settings.Talisman.Enabled = false;
            rig.Run(1.5); // the game keeps reporting

            var burst = Assert.Single(rig.RumbleBursts());
            Assert.True(burst.End - disabled <= rig.Settings.Talisman.StaleMs / 1000.0 + Frame + Eps,
                "still vibrating " + Inv(burst.End - disabled) + " s after the option was turned off");
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void MasterIntensity_ScalesPreparationAndImpact()
        {
            var rig = new TestRig();
            rig.Settings.MasterIntensity = 0.5f;
            rig.Settings.Sanitize();
            TalismanSettings t = rig.Settings.Talisman;

            FeedPrepare(rig);
            List<Sample> prep = RunSampled(rig, 1.5);
            Near(t.PrepareStartIntensity * 0.5, prep[0].Low, Tol, "start of the preparation at half intensity");
            Near(t.PrepareEndIntensity * 0.5, prep[prep.Count - 1].Low, Tol, "end of the preparation at half intensity");
            Near(t.PrepareEndIntensity * t.PrepareHighRatio * 0.5, prep[prep.Count - 1].High, Tol, "high motor at half intensity");
            Assert.All(prep, x => Assert.True(x.Low <= t.PrepareEndIntensity * 0.5 + Tol));
            AssertNonDecreasing(prep, "preparation at half intensity");

            StopFeeding(rig);
            rig.Send(HapticEvent.TalismanDetonated());
            List<Sample> impact = RunSampled(rig, 0.5);
            Near(t.DetonationLow * 0.5, impact.Max(x => x.Low), Tol, "impact low motor at half intensity");
            Near(t.DetonationHigh * 0.5, impact.Max(x => x.High), Tol, "impact high motor at half intensity");
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void MaxRumble_CapsPreparationAndImpact()
        {
            var rig = new TestRig();
            rig.Settings.MaxRumble = 0.3f;
            rig.Settings.Sanitize();

            FeedPrepare(rig);
            List<Sample> prep = RunSampled(rig, 1.5);
            Near(0.30, prep[prep.Count - 1].Low, 0.001, "preparation held at the ceiling");
            AssertNonDecreasing(prep, "capped preparation");

            StopFeeding(rig);
            rig.Send(HapticEvent.TalismanDetonated());
            List<Sample> impact = RunSampled(rig, 0.5);
            Near(0.30, impact.Max(x => x.Low), 0.001, "impact low motor at the ceiling");
            Near(0.30, impact.Max(x => x.High), 0.001, "impact high motor at the ceiling");

            Assert.All(rig.Rumble, c =>
            {
                Assert.True(c.A <= 0.3f + 1e-4f, "low motor above MaxRumble at " + Inv(c.Time) + " s");
                Assert.True(c.B <= 0.3f + 1e-4f, "high motor above MaxRumble at " + Inv(c.Time) + " s");
            });
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void MasterIntensityAboveOne_IsStillCappedByMaxRumble()
        {
            var rig = new TestRig();
            rig.Settings.MasterIntensity = 2f;
            rig.Settings.Sanitize();
            float ceiling = rig.Settings.MaxRumble;

            FeedPrepare(rig);
            List<Sample> prep = RunSampled(rig, 1.5);
            Near(ceiling, prep[prep.Count - 1].Low, 0.001, "preparation at the ceiling");
            AssertNonDecreasing(prep, "boosted preparation");

            StopFeeding(rig);
            rig.Send(HapticEvent.TalismanDetonated());
            rig.Run(0.5);

            Assert.All(rig.Rumble, c =>
            {
                Assert.True(c.A <= ceiling + 1e-4f, "low motor above MaxRumble at " + Inv(c.Time) + " s");
                Assert.True(c.B <= ceiling + 1e-4f, "high motor above MaxRumble at " + Inv(c.Time) + " s");
            });
        }

        // ------------------------------------------------------------ other channels, log

        [Fact]
        public void Talisman_NeverTouchesTriggersOrLightbar()
        {
            var rig = new TestRig();
            FeedPrepare(rig);
            rig.Run(1.0);
            StopFeeding(rig);
            rig.Send(HapticEvent.TalismanDetonated());
            rig.Run(0.5);
            FeedPrepare(rig, 0.5f);
            rig.Run(0.3);
            StopFeeding(rig);
            rig.Send(HapticEvent.TalismanCancelled());
            rig.Run(0.5);

            Assert.True(EverRumbled(rig));
            Assert.All(rig.Output.Calls, c => Assert.Equal(OutputCallKind.Rumble, c.Kind));
            Assert.False(rig.Engine.IsCharging);
            Assert.True(rig.Output.IsNeutral);
        }

        [Fact]
        public void Talisman_Log_HasEventsChosenEffectsAndOutput_InOrder()
        {
            var rig = new TestRig();
            FeedPrepare(rig);
            rig.Run(1.0);
            StopFeeding(rig);
            double detonated = rig.Clock.Now;
            rig.Send(HapticEvent.TalismanDetonated());
            rig.Run(0.5);

            // 120 reports were submitted in that second; the log keeps about ten of them.
            List<HapticLogRecord> prepares = rig.Events("TalismanPrepare").ToList();
            Between(prepares.Count, 5, 30, "TalismanPrepare records for one second of per-frame reports");
            Assert.All(prepares, r => Assert.Equal("ok", r.Status));
            HapticLogRecord detonation = Assert.Single(rig.Events("TalismanDetonated"));
            Assert.Equal("ok", detonation.Status);
            Near(detonated, detonation.T, 1e-9, "relative time of the detonation event");

            List<HapticLogRecord> effects = rig.Log.Records.Where(r => r.Type == HapticLogRecord.TypeEffect).ToList();
            Assert.Equal(
                new[]
                {
                    "TalismanPrepare|start",
                    "TalismanPrepare|replaced by TalismanDetonation",
                    "TalismanDetonation|start",
                    "TalismanDetonation|end: finished",
                },
                effects.Select(r => r.Name + "|" + r.Text).ToArray());
            Near(rig.Settings.Talisman.DetonationMs / 1000.0, effects[2].A, 1e-4, "length announced for the impact");
            Near(detonated, effects[2].T, 1e-9, "relative time of the impact");

            List<OutputCall> rumble = rig.Rumble;
            List<HapticLogRecord> rumbleRecords = OutputRecords(rig, "rumble");
            Assert.Equal(rumble.Count, rumbleRecords.Count);
            for (int i = 0; i < rumble.Count; i++)
            {
                Near(rumble[i].Time, rumbleRecords[i].T, 1e-9, "relative time of rumble record " + i.ToString(CultureInfo.InvariantCulture));
                Near(rumble[i].A, rumbleRecords[i].A, 1e-6, "low motor in the record");
                Near(rumble[i].B, rumbleRecords[i].B, 1e-6, "high motor in the record");
                Assert.Equal("Sent", rumbleRecords[i].Status);
                Assert.Equal("recording", rumbleRecords[i].Text);
            }
            for (int i = 1; i < rig.Log.Records.Count; i++)
            {
                Assert.True(rig.Log.Records[i].T >= rig.Log.Records[i - 1].T, "log times must not go backwards");
            }
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeError);
            Assert.All(rig.Log.Records, r => Assert.False(r.Sim));
        }
    }
}
