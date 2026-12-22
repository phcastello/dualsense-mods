using System;
using System.Linq;
using DualSenseHaptics.Core;
using Xunit;

namespace DualSenseHaptics.Core.Tests
{
    /// <summary>Defects found in review, each reduced to the shortest sequence that shows it.</summary>
    public class ReviewFixTests
    {
        private const ImpactFlags Clean = ImpactFlags.Parryable | ImpactFlags.FacingOk;

        private static HapticEvent Status(PressStatus status)
        {
            return HapticEvent.ParryPressStatus(status);
        }

        private static string[] LateNotes(TestRig rig)
        {
            return rig.Log.Records.Where(r => r.Type == HapticLogRecord.TypeState && r.Name == "late").Select(r => r.Text ?? "").ToArray();
        }

        private static int LateStarts(TestRig rig)
        {
            return rig.Effects("ParryLate").Count(r => r.Text == "start");
        }

        [Fact]
        public void Cooldown_CountsFromTheSignals_NotFromThePresses()
        {
            // First signal said at 0.60 (the game kept the press until then), second press at 0.95,
            // answered at 1.45: 850 ms between the two signals, although the press came 350 ms after the first.
            var rig = new TestRig();
            rig.Run(0.10);
            rig.Send(HapticEvent.ParryableImpact(1, Clean));
            rig.Run(0.08);
            rig.Send(Status(PressStatus.Held));
            rig.Send(HapticEvent.ParryPressed());
            rig.Run(0.42);
            rig.Send(Status(PressStatus.Unused));
            rig.Run(0.30);
            rig.Send(HapticEvent.ParryableImpact(2, Clean));
            rig.Run(0.05);
            rig.Send(Status(PressStatus.Held));
            rig.Send(HapticEvent.ParryPressed());
            rig.Run(0.50);
            rig.Send(Status(PressStatus.Unused));
            rig.Run(0.50);

            Assert.Equal(new[] { "confirmed", "confirmed" }, LateNotes(rig));
            Assert.Equal(2, LateStarts(rig));
        }

        [Fact]
        public void Cooldown_RefusesASecondSignalTooSoon_AndTheLogSaysSo()
        {
            var rig = new TestRig();
            rig.Settings.ParryLate.CooldownMs = 2000;
            rig.Run(0.10);
            for (int i = 1; i <= 2; i++)
            {
                rig.Send(HapticEvent.ParryableImpact(i, Clean));
                rig.Run(0.08);
                rig.Send(Status(PressStatus.Held));
                rig.Send(HapticEvent.ParryPressed());
                rig.Run(0.40);
                rig.Send(Status(PressStatus.Unused));
                rig.Run(0.30);
            }

            Assert.Equal(new[] { "confirmed", "discarded: cooldown" }, LateNotes(rig));
            Assert.Equal(1, LateStarts(rig));
        }

        [Theory]
        [InlineData(ImpactFlags.None)]
        [InlineData(ImpactFlags.Parryable)]
        [InlineData(ImpactFlags.FacingOk)]
        [InlineData(ImpactFlags.Parryable | ImpactFlags.FacingOk | ImpactFlags.Chained)]
        public void OneImpactReportedTwice_WithContradictoryFacts_IsNotCalledLate(ImpactFlags second)
        {
            var rig = new TestRig();
            rig.Run(0.10);
            rig.Send(HapticEvent.ParryableImpact(5, Clean));
            rig.Send(HapticEvent.ParryableImpact(5, second));
            rig.Run(0.08);
            rig.Send(HapticEvent.ParryPressed());
            rig.Run(0.60);

            Assert.Equal(0, LateStarts(rig));
            Assert.Empty(rig.RumbleBursts());
        }

        [Fact]
        public void OneImpactReportedTwice_WithTheSameFacts_IsStillOneLateCase()
        {
            var rig = new TestRig();
            rig.Run(0.10);
            rig.Send(HapticEvent.ParryableImpact(5, Clean));
            rig.Send(HapticEvent.ParryableImpact(5, Clean));
            rig.Run(0.08);
            rig.Send(HapticEvent.ParryPressed());
            rig.Run(0.60);

            Assert.Equal(1, LateStarts(rig));
            Assert.Equal(2, rig.RumbleBursts().Count);
        }

        [Fact]
        public void AnotherHitWhileWaiting_KeepsItsWholeImpact()
        {
            var alone = new TestRig();
            alone.Run(0.50);
            alone.Send(HapticEvent.Damage(20f, 60f, 100f, 9));
            alone.Run(1.0);

            var rig = new TestRig();
            rig.Run(0.10);
            rig.Send(HapticEvent.ParryableImpact(1, Clean));
            rig.Run(0.08);
            rig.Send(Status(PressStatus.Held));
            rig.Send(HapticEvent.ParryPressed());
            rig.Run(0.32);
            rig.Send(HapticEvent.Damage(20f, 60f, 100f, 9));
            rig.Run(0.05);
            rig.Send(Status(PressStatus.Unused));
            rig.Run(0.95);

            Assert.Equal(new[] { "cancelled: other damage before confirmation" }, LateNotes(rig));
            var expected = Assert.Single(alone.RumbleBursts());
            var got = Assert.Single(rig.RumbleBursts());
            Assert.Equal(expected.End - expected.Start, got.End - got.Start, 3);
        }

        private sealed class SteppingClock : IHapticClock
        {
            public double Now { get; set; }
        }

        [Fact]
        public void Demo_SurvivesAClockThatStepsBack()
        {
            var clock = new SteppingClock { Now = 1000.0 };
            var output = new RecordingOutput(new ManualClock());
            var engine = new HapticEngine(clock, output, Reference.Settings());
            var demo = new HapticDemo(engine, clock);
            Assert.True(demo.StartSingle(0));
            double budget = demo.Steps[0].LeadSeconds + demo.Steps[0].PlaySeconds + 0.5;
            for (double t = 0.0; t < budget; t += 1.0 / 120.0)
            {
                clock.Now += 1.0 / 120.0;
                if (Math.Abs(t - 0.5) < 1.0 / 240.0) clock.Now -= 900.0;
                demo.Tick();
                engine.Tick();
            }

            Assert.False(demo.IsRunning);
            Assert.True(output.IsNeutral);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void LightbarWriteOfUnknownFate_IsSentAgain_AndGivenBack(bool recovers)
        {
            var clock = new ManualClock();
            var output = new FlakyLightbar { Answer = OutputStatus.Failed };
            var engine = new HapticEngine(clock, output, Reference.Settings());
            engine.Submit(HapticEvent.Health(10f, 100f));
            for (int i = 0; i < 60; i++)
            {
                clock.Advance(1.0 / 60.0);
                if (recovers && i == 30) output.Answer = OutputStatus.Sent;
                engine.Tick();
            }
            Assert.True(output.Writes > 10);
            output.Answer = OutputStatus.Sent;
            engine.Submit(HapticEvent.Health(90f, 100f));
            Assert.True(output.Restores >= 1);
        }

        [Theory]
        [InlineData(0.030)]
        [InlineData(0.080)]
        [InlineData(0.150)]
        public void LateSignal_IsStillSaid_WhilePoisonOrFireKeepsHurting(double pressDelay)
        {
            // The adapter reports such damage about every 0.4 s, without a contact id; the game
            // answers for the press after about 0.5 s, so a report falls inside almost every wait.
            for (int phase = 0; phase < 40; phase++)
            {
                var rig = new TestRig();
                double impact = 0.50, press = impact + pressDelay, answer = press + 0.504, dot = 0.10 + phase * 0.01;
                bool hit = false, pressed = false, answered = false;
                while (rig.Clock.Now < 2.0)
                {
                    rig.Run(TestRig.Frame);
                    double now = rig.Clock.Now;
                    if (now >= dot) { rig.Send(HapticEvent.Damage(1f, 70f, 100f, 0)); dot += 0.4; }
                    if (!hit && now >= impact) { hit = true; rig.Send(HapticEvent.Damage(20f, 80f, 100f, 77)); rig.Send(HapticEvent.ParryableImpact(77, Clean)); }
                    if (!pressed && now >= press) { pressed = true; rig.Send(Status(PressStatus.Held)); rig.Send(HapticEvent.ParryPressed()); }
                    if (!answered && now >= answer) { answered = true; rig.Send(Status(PressStatus.Unused)); }
                }
                Assert.Equal(1, LateStarts(rig));
            }
        }

        [Theory]
        [InlineData(0.105, 0.070)]      // the first tick falls inside the silence, then a long frame
        [InlineData(0.127, 0.071)]      // the first tick is the one that sends the silence
        [InlineData(0.131, 0.072)]
        [InlineData(0.201, 0.100)]
        public void SecondParry_IsFelt_EvenWhenALongFrameFollowsTheSilence(double firstTick, double longFrame)
        {
            var clock = new ManualClock();
            var output = new RecordingOutput(clock);
            var engine = new HapticEngine(clock, output, Reference.Settings());
            engine.Tick();
            clock.Set(0.100);
            engine.Submit(HapticEvent.ParryImprecise(1));
            engine.Tick();
            clock.Set(0.101);
            engine.Submit(HapticEvent.ParryPerfect(2));
            clock.Set(firstTick);
            engine.Tick();
            Assert.False(output.IsRumbling);                        // the silence between the two
            clock.Advance(longFrame);
            engine.Tick();
            Assert.True(output.IsRumbling);
            Assert.Equal(EffectKind.ParryPerfect, engine.CurrentEffect);
            clock.Advance(0.5);
            engine.Tick();
            Assert.False(output.IsRumbling);
        }

        [Fact]
        public void GameRumbleAfterAModEffect_GetsTheSameAnswerAtAnyFrameRate()
        {
            // The pulse lasts 45 ms and the game asks 155 ms after its end; the ban lasts 150 ms.
            for (int frame = 7; frame <= 44; frame++)
            {
                for (int phase = 0; phase < frame; phase++)
                {
                    var clock = new ManualClock();
                    var log = new MemoryHapticLog();
                    var engine = new HapticEngine(clock, new RecordingOutput(clock), Reference.Settings(), log);
                    int next = phase;
                    for (int ms = 0; ms <= 210; ms++)
                    {
                        clock.Set(ms / 1000.0);
                        if (ms == 1) engine.Submit(HapticEvent.ParryPerfect(1));
                        if (ms == 201) engine.Submit(HapticEvent.NativeRumble(0.5f, 0.5f, 0.2f));
                        if (ms >= next) { engine.Tick(); next += frame; }
                    }
                    string? status = log.Records.Single(r => r.Type == HapticLogRecord.TypeEvent && r.Name == "NativeRumble").Status;
                    Assert.Equal("ok", status);
                }
            }
        }

        [Fact]
        public void TwoEffectsEndedInOneTick_KeepTheLaterEnd()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100f, 100f));
            rig.Run(0.10);
            rig.Send(HapticEvent.Damage(1f, 99f, 100f, 1));     // about 115 ms
            rig.Send(HapticEvent.ParryImprecise(2));            // 230 ms
            rig.Run(TestRig.Frame);
            rig.Clock.Advance(0.30);
            rig.Engine.Tick();                                  // both run out here
            rig.Clock.Advance(0.05);
            rig.Send(HapticEvent.NativeRumble(1f, 1f, 0.5f));
            Assert.Equal("suppressed after a mod effect", rig.Events("NativeRumble").Single().Status);
        }

        [Theory]
        [InlineData(1L, 0.02, 0L, 0.08, true)]      // another id, but reported at the moment of the impact
        [InlineData(1L, 0.08, 1L, 0.12, true)]      // the very same contact, whenever it is reported
        [InlineData(1L, 0.08, 2L, 0.12, false)]     // a second hit, after the impact
        [InlineData(0L, 0.08, 0L, 0.12, false)]     // two unknown contacts are not one contact
        [InlineData(1L, -0.06, 2L, 0.02, false)]    // a hit from before the impact
        public void LateSignalAtThePress_ReplacesOnlyTheImpactOfItsOwnHit(long impact, double damageAt, long damage, double pressAt, bool replaced)
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100f, 100f));
            rig.Run(0.50);
            double t = rig.Clock.Now;       // the impact
            var plan = new[]
            {
                (At: 0.0, Event: HapticEvent.ParryableImpact(impact, Clean)),
                (At: damageAt, Event: HapticEvent.Damage(40f, 60f, 100f, damage)),
                (At: pressAt, Event: HapticEvent.ParryPressed()),
            };
            if (damageAt < 0.0) t += -damageAt;
            foreach (var step in plan.OrderBy(p => p.At))
            {
                rig.Run(t + step.At - rig.Clock.Now);
                rig.Send(step.Event);
            }
            double press = rig.Clock.Now;
            rig.Run(1.0);

            Assert.Equal(1, LateStarts(rig));
            Assert.Equal(replaced, rig.Effects("Damage").Any(r => r.Text == "end: replaced by ParryLate"));
            // The two pulses last 160 ms; an impact of another hit is still felt after them.
            Assert.Equal(!replaced, rig.PeakLow(press + 0.175, press + 1.0) > 0f);
        }

        [Theory]
        [InlineData(1L, 0f, 9L, "confirmed")]                                       // a report that took no health
        [InlineData(1L, 20f, 9L, "cancelled: other damage before confirmation")]    // another attack
        [InlineData(1L, 20f, 1L, "confirmed")]                                      // the very hit the signal is about
        [InlineData(1L, 20f, 0L, "confirmed")]                                      // poison or fire: no attack at all
        [InlineData(0L, 20f, 0L, "confirmed")]
        public void DamageReportedWhileALateSignalWaits(long impact, float lost, long damage, string note)
        {
            var rig = new TestRig();
            rig.Run(0.10);
            rig.Send(HapticEvent.ParryableImpact(impact, Clean));
            rig.Run(0.08);
            rig.Send(Status(PressStatus.Held));
            rig.Send(HapticEvent.ParryPressed());
            rig.Run(0.20);
            rig.Send(HapticEvent.Damage(lost, 60f, 100f, damage));
            rig.Run(0.20);
            rig.Send(Status(PressStatus.Unused));
            rig.Run(0.50);

            Assert.Equal(new[] { note }, LateNotes(rig));
            Assert.Equal(note == "confirmed" ? 1 : 0, LateStarts(rig));
        }

        [Fact]
        public void Cooldown_WithConfirmMs_CountsFromTheSignals_NotFromThePress()
        {
            // The game reports nothing about its presses. First signal at 0.48; second press at 0.70,
            // answered at 1.00: 520 ms between the signals, although the press came 220 ms after the first.
            var rig = new TestRig();
            rig.Settings.ParryLate.ConfirmMs = 300;
            rig.Run(0.10);
            rig.Send(HapticEvent.ParryableImpact(1, Clean));
            rig.Run(0.08);
            rig.Send(HapticEvent.ParryPressed());
            rig.Run(0.47);
            rig.Send(HapticEvent.ParryableImpact(2, Clean));
            rig.Run(0.05);
            rig.Send(HapticEvent.ParryPressed());
            rig.Run(1.0);

            Assert.Equal(new[] { "confirmed", "confirmed" }, LateNotes(rig));
            Assert.Equal(2, LateStarts(rig));
        }

        [Fact]
        public void ContradictoryReportWhileALateSignalWaits_IsWrittenInTheLog()
        {
            var rig = new TestRig();
            rig.Run(0.10);
            rig.Send(HapticEvent.ParryableImpact(5, Clean));
            rig.Clock.Advance(0.005);
            rig.Send(Status(PressStatus.Held));
            rig.Send(HapticEvent.ParryPressed());
            rig.Clock.Advance(0.005);
            rig.Send(HapticEvent.ParryableImpact(5, ImpactFlags.None));
            rig.Run(0.20);
            rig.Send(Status(PressStatus.Unused));
            rig.Run(0.50);

            Assert.Equal(new[] { "discarded: contradictory reports of one impact" }, LateNotes(rig));
            Assert.Equal(0, LateStarts(rig));
        }

        [Fact]
        public void ParryDuringTheSilenceOfALateSignal_At30Fps_IsFeltOnTheNextFrame()
        {
            // The motors are already quiet between the two pulses: no second silence is needed.
            var rig = new TestRig();
            const double frame = 1.0 / 30.0;
            void Step() { rig.Clock.Advance(frame); rig.Engine.Tick(); }
            rig.Send(HapticEvent.ParryLate(1));
            Step();
            Assert.True(rig.Output.IsRumbling);
            Step();
            Assert.False(rig.Output.IsRumbling);
            rig.Send(HapticEvent.ParryPerfect(2));
            Step();
            Assert.True(rig.Output.IsRumbling);
            Assert.Equal(EffectKind.ParryPerfect, rig.Engine.CurrentEffect);
        }

        [Fact]
        public void ParryThatInterruptedAnother_IsNotPlayedHalfASecondLater_AfterAFreeze()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.ParryPerfect(1));
            rig.Clock.Advance(0.010);
            rig.Engine.Tick();
            Assert.True(rig.Output.IsRumbling);
            rig.Send(HapticEvent.ParryImprecise(2));
            rig.Clock.Advance(0.500);
            rig.Engine.Tick();
            rig.Run(0.60);

            Assert.Single(rig.RumbleBursts());      // only the first pulse; the second is too old to mean anything
        }

        [Theory]
        [InlineData("Death")]
        [InlineData("TalismanDetonation")]
        [InlineData("Damage")]
        public void GameRumbleRightAfterAModEffect_IsSuppressed_EvenBeforeTheNextTick(string effect)
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100f, 100f));
            rig.Run(0.10);
            rig.Send(effect == "Death" ? HapticEvent.Death() : effect == "Damage" ? HapticEvent.Damage(20f, 80f, 100f, 1) : HapticEvent.TalismanDetonated());
            double length = rig.Effects(effect).Single(r => r.Text == "start").A;
            rig.Run(length - 0.02);
            rig.Clock.Advance(0.05);        // one slow frame: the effect ends in the middle of it
            rig.Send(HapticEvent.NativeRumble(1f, 1f, 0.5f));
            Assert.Equal("suppressed after a mod effect", rig.Events("NativeRumble").Single().Status);
            rig.Run(0.10);
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void GameRumbleAfterTwoModEffectsEndedInOneFreeze_IsSuppressedByTheLaterEnd()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100f, 100f));
            rig.Run(0.10);
            rig.Send(HapticEvent.Damage(1f, 99f, 100f, 1));     // about 115 ms
            rig.Send(HapticEvent.ParryImprecise(2));            // 230 ms
            rig.Run(TestRig.Frame);
            rig.Clock.Advance(0.30);
            rig.Send(HapticEvent.NativeRumble(1f, 1f, 0.5f));
            Assert.Equal("suppressed after a mod effect", rig.Events("NativeRumble").Single().Status);
        }

        [Fact]
        public void LightbarWriteOfUnknownFate_IsRepeatedUntilAccepted_AndThenNoMore()
        {
            var rig = new TestRig();
            rig.Settings.LowHealth.Red = 1;                     // a colour the heartbeat does not change: 0.9 and 1.0 both round to 1
            rig.Settings.LowHealth.FloorBrightness = 0.9f;
            int Writes(OutputStatus status) { return rig.Output.CallsOf(OutputCallKind.Lightbar).Count(c => c.Status == status); }
            rig.Send(HapticEvent.Health(10f, 100f));
            rig.Run(0.30);
            rig.Send(HapticEvent.Health(90f, 100f));
            rig.Run(0.30);
            Assert.Equal(1, Writes(OutputStatus.Sent));

            rig.Output.ForcedStatus = OutputStatus.Failed;      // the second alert begins while the output refuses
            rig.Send(HapticEvent.Health(10f, 100f));
            rig.Run(0.30);
            Assert.True(Writes(OutputStatus.Failed) > 5);
            rig.Output.ForcedStatus = null;
            rig.Run(1.00);
            Assert.Equal(2, Writes(OutputStatus.Sent));         // accepted once, and an unchanged colour is not sent again
        }

        [Fact]
        public void LightbarThatWasNeverReached_IsNeverRestored()
        {
            var rig = new TestRig();
            rig.Output.ForcedStatus = OutputStatus.Unavailable;
            rig.Send(HapticEvent.Health(10f, 100f));
            rig.Run(0.30);
            rig.Send(HapticEvent.Health(90f, 100f));
            rig.Run(0.50);
            rig.Engine.Shutdown(SuspendReason.Quit);
            Assert.Empty(rig.Output.CallsOf(OutputCallKind.LightbarRestore));
        }

        [Fact]
        public void LightbarTouchedOnlyByFailedWrites_IsRestoredOnceMoreAtShutdown()
        {
            var rig = new TestRig();
            rig.Output.ForcedStatus = OutputStatus.Failed;
            rig.Send(HapticEvent.Health(10f, 100f));
            rig.Run(0.30);
            rig.Output.ForcedStatus = null;
            rig.Send(HapticEvent.Health(90f, 100f));
            rig.Run(0.30);
            int before = rig.Output.CallsOf(OutputCallKind.LightbarRestore).Count;
            Assert.True(before >= 1);

            rig.Engine.Shutdown(SuspendReason.Quit);
            Assert.Equal(before + 1, rig.Output.CallsOf(OutputCallKind.LightbarRestore).Count);
        }

        private sealed class BrokenLog : IHapticLog
        {
            public bool EnabledThrows, WriteThrows, FlushThrows;
            public int Writes;
            public bool Enabled { get { if (EnabledThrows) throw new InvalidOperationException("enabled"); return true; } }
            public void Write(HapticLogRecord record) { Writes++; if (WriteThrows) throw new InvalidOperationException("write"); }
            public void Flush() { if (FlushThrows) throw new InvalidOperationException("flush"); }
        }

        [Theory]
        [InlineData("enabled")]
        [InlineData("write")]
        [InlineData("flush")]
        public void ALogThatThrowsAnywhere_IsSwitchedOff_AndTheEffectsGoOn(string where)
        {
            var clock = new ManualClock();
            var output = new RecordingOutput(clock);
            var log = new BrokenLog { EnabledThrows = where == "enabled", WriteThrows = where == "write", FlushThrows = where == "flush" };
            HapticEngine engine = null!;
            Assert.Null(Record.Exception(() => engine = new HapticEngine(clock, output, Reference.Settings(), log)));
            for (int i = 1; i <= 3; i++)
            {
                Assert.Null(Record.Exception(() => engine.Submit(HapticEvent.ParryPerfect(i))));
                clock.Advance(TestRig.Frame);
                Assert.Null(Record.Exception(() => engine.Tick()));
                Assert.True(output.IsRumbling);
                clock.Advance(0.2);
                Assert.Null(Record.Exception(() => engine.Tick()));
                Assert.False(output.IsRumbling);
                clock.Advance(0.2);                         // past the silence between two parries
            }
            if (where != "flush") Assert.True(log.Writes <= 1);
            Assert.Null(Record.Exception(() => engine.Submit(HapticEvent.Suspend(SuspendReason.Paused))));
            Assert.Null(Record.Exception(() => engine.Shutdown()));
            Assert.True(output.IsNeutral);
        }

        [Theory]
        [InlineData(true)]      // a simulated death in between
        [InlineData(false)]     // the same death reported again while suspended
        public void ImplicitRevive_CountsFromTheFirstRealDeath(bool demo)
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(80f, 100f));
            rig.Run(0.10);
            if (!demo) rig.Send(HapticEvent.Suspend(SuspendReason.FocusLost));
            rig.Send(HapticEvent.Death());
            rig.Run(1.5);
            if (demo) rig.Send(HapticEvent.DemoBegin());
            rig.Send(demo ? HapticEvent.Death().AsSimulated() : HapticEvent.Death());
            rig.Run(0.1);
            rig.Send(demo ? HapticEvent.DemoEnd() : HapticEvent.Resume());
            rig.Run(0.9);
            rig.Send(HapticEvent.Health(80f, 100f));        // 2.5 s after the death; the limit is 2 s
            rig.Send(HapticEvent.ParryPerfect(1));
            Assert.Equal("ok", rig.Events("ParryPerfect").Last().Status);
        }

        [Theory]
        [InlineData(true, 99)]
        [InlineData(false, 99)]
        [InlineData(true, -1)]
        [InlineData(false, -1)]
        public void UnknownPressStatus_DuringADemoOrASuspension_DoesNotReleaseThePress(bool demo, int unknown)
        {
            var rig = new TestRig();
            rig.Run(0.10);
            rig.Send(Status(PressStatus.Held));
            rig.Send(demo ? HapticEvent.DemoBegin() : HapticEvent.Suspend(SuspendReason.FocusLost));
            rig.Send(Status((PressStatus)unknown));
            rig.Send(demo ? HapticEvent.DemoEnd() : HapticEvent.Resume());
            rig.Run(0.10);
            rig.Send(HapticEvent.ParryableImpact(1, Clean));
            rig.Run(0.05);
            rig.Send(HapticEvent.ParryPressed());
            rig.Run(0.10);
            Assert.Equal(0, LateStarts(rig));               // the game still holds a press: the signal waits
            rig.Send(Status(PressStatus.Unused));
            rig.Run(0.10);
            Assert.Equal(1, LateStarts(rig));
        }

        [Fact]
        public void DemoCountdown_StaysRight_WhenTheClockStepsBack()
        {
            var clock = new SteppingClock { Now = 1000.0 };
            var engine = new HapticEngine(clock, new RecordingOutput(new ManualClock()), Reference.Settings());
            var demo = new HapticDemo(engine, clock);
            Assert.True(demo.StartSingle(0));
            clock.Now += 0.5;
            demo.Tick();
            engine.Tick();
            double before = demo.PhaseRemaining;
            clock.Now -= 900.0;
            Assert.Equal(before, demo.PhaseRemaining, 3);
        }

        [Fact]
        public void LateAttemptReportedByTheAdapter_IsNotSaidAgainForThePressThatFollows()
        {
            var rig = new TestRig();
            rig.Run(0.10);
            rig.Send(HapticEvent.ParryableImpact(1, Clean));
            rig.Run(0.02);
            rig.Send(HapticEvent.ParryLate(1));
            rig.Run(0.10);
            rig.Send(HapticEvent.ParryPressed());
            rig.Run(1.0);
            Assert.Equal(1, LateStarts(rig));
            Assert.Equal(2, rig.RumbleBursts().Count);
        }

        [Fact]
        public void Replay_OfAFourHourSession_KeepsItsLastEvents()
        {
            string line = new HapticLogRecord { T = 4 * 3600.0, Type = HapticLogRecord.TypeEvent, Name = "ParryPerfect", Status = "ok", Contact = 1 }.ToJson();
            ReplayResult replay = HapticReplay.Run(new[] { line }, Reference.Settings(), 0.1, 1.0);
            Assert.Equal(0, replay.LinesIgnored);
            Assert.Equal(1, replay.EventsReplayed);
        }

        [Fact]
        public void ReplayTail_IsLimited()
        {
            string line = new HapticLogRecord { T = 0.5, Type = HapticLogRecord.TypeEvent, Name = "ParryPerfect", Status = "ok", Contact = 1 }.ToJson();
            Assert.InRange(HapticReplay.Run(new[] { line }, Reference.Settings(), 0.1, 7200.0).DurationSeconds, 1.0, 3700.0);
        }

        [Fact]
        public void LogFieldsWithLargeWholeNumbers_AreRead()
        {
            HapticLogRecord rec;
            Assert.True(HapticLogRecord.TryParse("{\"t\":1,\"type\":\"event\",\"name\":\"Health\",\"b\":10000000000000000,\"c\":20000000000000000}", out rec));
            Assert.Equal(1e16f, rec.B);
            Assert.Equal(2e16f, rec.C);
        }

        private sealed class FlakyLightbar : IHapticOutput
        {
            public OutputStatus Answer;
            public int Writes, Restores;
            public string Name { get { return "flaky"; } }
            public OutputCapabilities Capabilities { get { return OutputCapabilities.Rumble | OutputCapabilities.Lightbar; } }
            public OutputStatus SetRumble(float low, float high) { return OutputStatus.Sent; }
            public OutputStatus SetLightbar(byte red, byte green, byte blue) { Writes++; return Answer; }
            public OutputStatus RestoreLightbar() { Restores++; return OutputStatus.Sent; }
            public OutputStatus SetTriggerResistance(TriggerSide side, float startPosition, float strength) { return OutputStatus.Unsupported; }
            public OutputStatus ClearTrigger(TriggerSide side) { return OutputStatus.Unsupported; }
        }
    }
}
