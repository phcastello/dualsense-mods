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
            var engine = new HapticEngine(clock, output);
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
            var engine = new HapticEngine(clock, output);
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
