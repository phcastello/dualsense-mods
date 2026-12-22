using System.Linq;
using DualSenseHaptics.Core;
using Xunit;

namespace DualSenseHaptics.Core.Tests
{
    /// <summary>What the settings window relies on: a strength for each effect, and a test that starts at once.</summary>
    public class StrengthAndTestButtonTests
    {
        private sealed class Bench
        {
            public readonly ManualClock Clock = new ManualClock();
            public readonly RecordingOutput Output;
            public readonly HapticEngine Engine;

            public Bench(HapticSettings settings)
            {
                Output = new RecordingOutput(Clock);
                Engine = new HapticEngine(Clock, Output, settings);
                Clock.Set(1.0);
                Engine.Submit(HapticEvent.Health(100f, 100f));
                Engine.Tick();
            }

            public (float Low, float High) Last
            {
                get
                {
                    OutputCall? call = Output.CallsOf(OutputCallKind.Rumble).Cast<OutputCall?>().LastOrDefault();
                    return call == null ? (0f, 0f) : (call.Value.A, call.Value.B);
                }
            }
        }

        private static void SetStrength(HapticSettings s, string effect, float value)
        {
            switch (effect)
            {
                case "perfect": s.ParryPerfect.Strength = value; break;
                case "imprecise": s.ParryImprecise.Strength = value; break;
                case "late": s.ParryLate.Strength = value; break;
                case "damage": s.Damage.Strength = value; break;
                case "prepare":
                case "detonation": s.Talisman.Strength = value; break;
                default: s.Death.Strength = value; break;
            }
        }

        private static HapticEvent EventOf(string effect)
        {
            switch (effect)
            {
                case "perfect": return HapticEvent.ParryPerfect(1);
                case "imprecise": return HapticEvent.ParryImprecise(1);
                case "late": return HapticEvent.ParryLate(1);
                case "damage": return HapticEvent.Damage(20f, 80f, 100f, 1);
                case "prepare": return HapticEvent.TalismanPrepare(1f);
                case "detonation": return HapticEvent.TalismanDetonated();
                default: return HapticEvent.Death();
            }
        }

        private static (float Low, float High) FirstOutput(string effect, string? weakened, float strength)
        {
            var settings = new HapticSettings();
            if (weakened != null) SetStrength(settings, weakened, strength);
            var bench = new Bench(settings);
            bench.Engine.Submit(EventOf(effect));
            bench.Engine.Tick();
            return bench.Last;
        }

        /// <summary>The engine sends intensities in small steps, so half is only half to within one of them.</summary>
        private static void Half(float full, float half)
        {
            Assert.InRange(half, full * 0.5f - 0.0101f, full * 0.5f + 0.0101f);
        }

        [Theory]
        [InlineData("perfect")]
        [InlineData("imprecise")]
        [InlineData("late")]
        [InlineData("damage")]
        [InlineData("prepare")]
        [InlineData("detonation")]
        [InlineData("death")]
        public void Strength_ScalesItsOwnEffect_AndNoOther(string effect)
        {
            var full = FirstOutput(effect, null, 1f);
            Assert.True(full.Low > 0f && full.High > 0f);

            var half = FirstOutput(effect, effect, 0.5f);
            Half(full.Low, half.Low);
            Half(full.High, half.High);

            Assert.Equal((0f, 0f), FirstOutput(effect, effect, 0f));

            foreach (string other in new[] { "perfect", "imprecise", "late", "damage", "detonation", "death" })
            {
                if (other == effect || (effect == "prepare" && other == "detonation")) continue;
                Assert.Equal(full, FirstOutput(effect, other, 0.1f));
            }
        }

        [Fact]
        public void Strength_ChangedWhileTheEffectPlays_IsFeltOnTheNextTick()
        {
            var settings = new HapticSettings();
            var bench = new Bench(settings);
            bench.Engine.Submit(HapticEvent.Damage(30f, 70f, 100f, 1));
            bench.Engine.Tick();
            float before = bench.Last.Low;
            settings.Damage.Strength = 0.5f;
            bench.Clock.Set(1.05);
            bench.Engine.Tick();
            Half(before, bench.Last.Low);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(0.6)]
        public void TestButton_PlaysAfterTheLeadItAskedFor(double lead)
        {
            var bench = new Bench(new HapticSettings());
            var demo = new HapticDemo(bench.Engine, bench.Clock);
            Assert.True(demo.StartSingle(0, lead));
            Assert.Equal(lead, demo.PhaseRemaining, 6);

            double felt = -1.0;
            for (int ms = 0; ms < 1500 && felt < 0.0; ms += 5)
            {
                bench.Clock.Set(1.0 + ms / 1000.0);
                demo.Tick();
                bench.Engine.Tick();
                if (bench.Last.Low > 0f) felt = ms / 1000.0;
            }
            Assert.InRange(felt, lead, lead + 0.011);
        }

        [Fact]
        public void TestButton_LeadIsNotKeptForTheNextDemonstration()
        {
            var bench = new Bench(new HapticSettings());
            var demo = new HapticDemo(bench.Engine, bench.Clock);
            Assert.True(demo.StartSingle(0, 0.1));
            demo.Stop();
            Assert.True(demo.StartAll());
            Assert.Equal(demo.Steps[0].LeadSeconds, demo.PhaseRemaining, 6);
        }
    }
}
