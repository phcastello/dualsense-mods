using System;
using System.Collections.Generic;
using System.Linq;
using DualSenseHaptics.Core;
using Xunit;

namespace DualSenseHaptics.Core.Tests
{
    /// <summary>
    /// The strengths and lengths a player gets without touching the configuration. The first tuning
    /// passed every other test and could hardly be felt while playing: it was weaker than the
    /// vibration of the game it replaced. These tests keep that from coming back.
    /// </summary>
    public class DefaultTuningTests
    {
        /// <summary>What reached the motors, sampled every millisecond.</summary>
        private sealed class Felt
        {
            public readonly List<(float Low, float High)> Samples = new List<(float, float)>();
            public double LowMs { get { return Samples.Sum(s => (double)s.Low); } }
            public double HighMs { get { return Samples.Sum(s => (double)s.High); } }
            public double OnMs { get { return Samples.Count(s => s.Low > 0f || s.High > 0f); } }
            /// <summary>Stretches with both motors silent between two vibrations, in ms.</summary>
            public List<int> Silences()
            {
                var gaps = new List<int>();
                int quiet = 0;
                bool started = false;
                foreach (var s in Samples)
                {
                    bool on = s.Low > 0f || s.High > 0f;
                    if (on) { if (started && quiet > 0) gaps.Add(quiet); started = true; quiet = 0; }
                    else quiet++;
                }
                return gaps;
            }
        }

        private static Felt Play(int fps, params (double AtMs, HapticEvent Event)[] plan)
        {
            var clock = new ManualClock();
            var output = new RecordingOutput(clock);
            var engine = new HapticEngine(clock, output);
            var felt = new Felt();
            clock.Set(1.0);
            engine.Submit(HapticEvent.Health(135f, 135f));
            engine.Tick();
            double nextTick = 0;
            int i = 0;
            for (int ms = 0; ms < 2500; ms++)
            {
                clock.Set(1.0 + ms / 1000.0);
                while (i < plan.Length && plan[i].AtMs <= ms) engine.Submit(plan[i++].Event);
                if (ms >= nextTick) { engine.Tick(); nextTick += 1000.0 / fps; }
                OutputCall? last = output.CallsOf(OutputCallKind.Rumble).Cast<OutputCall?>().LastOrDefault();
                felt.Samples.Add(last == null ? (0f, 0f) : (last.Value.A, last.Value.B));
            }
            Assert.False(output.IsRumbling);
            return felt;
        }

        // Measured in Nine Sols: 0.3/0.3 for 200 ms on any parry; 1/1 for 400 ms on any hit taken.
        private const double GameParry = 0.3 * 200;
        private const double GameHit = 1.0 * 400;

        [Theory]
        [InlineData(30)]
        [InlineData(60)]
        [InlineData(120)]
        public void Parries_AreStrongerThanTheGameVibrationTheyReplace(int fps)
        {
            foreach (HapticEvent e in new[] { HapticEvent.ParryPerfect(1), HapticEvent.ParryImprecise(1) })
            {
                Felt felt = Play(fps, (5, e));
                Assert.True(felt.LowMs >= (fps == 30 ? 1.1 : 1.3) * GameParry, e.Kind + " heavy motor: " + felt.LowMs);
                Assert.True(felt.HighMs >= GameParry, e.Kind + " light motor: " + felt.HighMs);
                Assert.Equal(1f, felt.Samples.Max(s => s.Low));
            }
        }

        [Fact]
        public void AnOrdinaryHit_IsAboutAsStrongAsTheGameVibrationItReplaces()
        {
            Felt felt = Play(60, (5, HapticEvent.Damage(30f, 105f, 135f, 1)));     // the usual hit of the real session
            Assert.InRange(felt.LowMs, 0.85 * GameHit, 1.2 * GameHit);
            Assert.InRange(felt.HighMs, 0.75 * GameHit, 1.2 * GameHit);
        }

        [Fact]
        public void Damage_StillFollowsTheHealthLost_AndHasALimit()
        {
            double[] low = new[] { 5f, 15f, 25f, 34f }.Select(lost => Play(120, (5, HapticEvent.Damage(lost, 135f - lost, 135f, 1))).LowMs).ToArray();
            for (int i = 1; i < low.Length; i++) Assert.True(low[i] > 1.25 * low[i - 1], string.Join(" ", low));
            Felt huge = Play(120, (5, HapticEvent.Damage(130f, 5f, 135f, 1)));
            Assert.InRange(huge.LowMs, low[3], 1.05 * low[3]);
            Assert.True(huge.OnMs <= 510);
        }

        [Theory]
        [InlineData(30)]
        [InlineData(60)]
        [InlineData(120)]
        public void TheThreeParryAnswers_AreToldApartByShape(int fps)
        {
            Felt perfect = Play(fps, (5, HapticEvent.ParryPerfect(1)));
            Felt imprecise = Play(fps, (5, HapticEvent.ParryImprecise(1)));
            Felt late = Play(fps, (5, HapticEvent.ParryLate(1)));

            Assert.Empty(perfect.Silences());                                   // one pulse
            Assert.InRange(perfect.OnMs, fps == 30 ? 65 : 80, 135);             // short, at any frame rate
            Assert.Empty(imprecise.Silences());                                 // one vibration...
            Assert.True(imprecise.OnMs >= 3 * 90 && imprecise.OnMs > 2.5 * perfect.OnMs);
            Assert.True(Dips(imprecise) >= 3);                                  // ...with a grain
            Assert.Single(late.Silences());                                     // two pulses
            Assert.InRange(late.Silences()[0], 70, 150);
        }

        private static int Dips(Felt felt)
        {
            int dips = 0;
            for (int i = 1; i < felt.Samples.Count; i++)
            {
                if (felt.Samples[i - 1].Low > 0.6f && felt.Samples[i].Low < 0.3f) dips++;
            }
            return dips;
        }

        [Fact]
        public void PerfectParriesInAQuickString_NeverMergeIntoOne()
        {
            foreach (int fps in new[] { 30, 60, 120 })
            {
                for (int apart = 90; apart <= 220; apart++)
                {
                    for (int phase = 0; phase < 34; phase += 3)
                    {
                        Felt felt = Play(fps, (phase, HapticEvent.ParryPerfect(1)), (phase + apart, HapticEvent.ParryPerfect(2)), (phase + 2 * apart, HapticEvent.ParryPerfect(3)));
                        List<int> silences = felt.Silences();
                        Assert.True(silences.Count == 2, fps + " fps, " + apart + " ms apart, phase " + phase + ": " + string.Join(" ", silences));
                        Assert.True(silences.All(s => s >= 28), fps + " fps, " + apart + " ms apart, phase " + phase + ": " + string.Join(" ", silences));
                    }
                }
            }
        }

        [Fact]
        public void Talisman_GrowsFromClearlyPresent_AndTheDetonationIsStrongerStill()
        {
            var s = new HapticSettings();
            Assert.True(s.Talisman.PrepareStartIntensity >= 0.2f);
            Assert.True(s.Talisman.PrepareEndIntensity >= 2.5f * s.Talisman.PrepareStartIntensity);
            Assert.True(s.Talisman.DetonationLow > s.Talisman.PrepareEndIntensity);
            Felt felt = Play(60, (5, HapticEvent.TalismanDetonated()));
            Assert.True(felt.LowMs > 200 && felt.HighMs > 200);
        }

        [Fact]
        public void Death_FadesAllTheWay_AndIsBrief()
        {
            Felt felt = Play(60, (5, HapticEvent.Death()));
            Assert.InRange(felt.OnMs, 800, 1050);
            Assert.Equal(1f, felt.Samples.Max(x => x.Low), 1);
            for (int i = 30; i < felt.Samples.Count; i++) Assert.True(felt.Samples[i].Low <= felt.Samples[i - 1].Low);
        }
    }
}
