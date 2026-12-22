using System.Linq;
using DualSenseHaptics.Core;
using Xunit;

namespace DualSenseHaptics.Core.Tests
{
    /// <summary>Found by the second review, once the settings window let every value reach its limits.</summary>
    public class SettingsWindowReviewTests
    {
        private sealed class Bench
        {
            public readonly ManualClock Clock = new ManualClock();
            public readonly RecordingOutput Output;
            public readonly HapticEngine Engine;
            public readonly HapticDemo Demo;

            public Bench(HapticSettings settings)
            {
                Output = new RecordingOutput(Clock);
                Engine = new HapticEngine(Clock, Output, settings);
                Demo = new HapticDemo(Engine, Clock);
                Clock.Set(1.0);
                Engine.Submit(HapticEvent.Health(100f, 100f));
                Engine.Tick();
            }

            /// <summary>Plays the events at their times (seconds from now) at 60 fps and returns the strongest motor value of each frame.</summary>
            public float[] Play(double seconds, params (double At, HapticEvent What)[] events)
            {
                double begin = Clock.Now;
                int next = 0;
                var felt = new System.Collections.Generic.List<float>();
                for (int frame = 0; frame <= seconds * 60; frame++)
                {
                    double t = frame / 60.0;
                    Clock.Set(begin + t);
                    while (next < events.Length && events[next].At <= t + 1e-9) Engine.Submit(events[next++].What);
                    Engine.Tick();
                    OutputCall? last = Output.CallsOf(OutputCallKind.Rumble).Cast<OutputCall?>().LastOrDefault();
                    felt.Add(last == null ? 0f : System.Math.Max(last.Value.A, last.Value.B));
                }
                return felt.ToArray();
            }

            public void RunDemo(double seconds)
            {
                double begin = Clock.Now;
                for (int frame = 0; frame <= seconds * 60; frame++)
                {
                    Clock.Set(begin + frame / 60.0);
                    Demo.Tick();
                    Engine.Tick();
                }
            }

            public int Step(string id)
            {
                return Demo.Steps.Select((s, i) => (s.Id, i)).Single(x => x.Id == id).i;
            }
        }

        private static float Peak(float[] felt, double from, double to)
        {
            return felt.Skip((int)(from * 60)).Take((int)((to - from) * 60)).DefaultIfEmpty(0f).Max();
        }

        private static HapticEvent Hit(float lost, long contact) { return HapticEvent.Damage(lost, 100f - lost, 100f, contact); }

        [Fact]
        public void A_hit_right_after_a_tick_of_poison_is_still_a_hit()
        {
            float[] alone = new Bench(new HapticSettings()).Play(0.6, (0.06, Hit(5f, 5)), (0.06, HapticEvent.NativeRumble(1f, 1f, 0.4f)));
            float[] poisoned = new Bench(new HapticSettings()).Play(0.6, (0.0, Hit(1f, 0)), (0.06, Hit(4f, 5)), (0.06, HapticEvent.NativeRumble(1f, 1f, 0.4f)));
            Assert.InRange(alone.Max(), 0.1f, 0.9f);
            Assert.True(poisoned.Max() <= alone.Max() + 0.05f, "the game's full vibration came through: " + poisoned.Max());
            Assert.Equal(0f, Peak(poisoned, 0.4, 0.6));
        }

        [Theory]
        [InlineData("late")]
        [InlineData("perfect")]
        [InlineData("imprecise")]
        [InlineData("talisman")]
        public void An_effect_turned_down_to_nothing_takes_nothing_from_a_hit(string silent)
        {
            HapticSettings s = new HapticSettings();
            HapticEvent other;
            switch (silent)
            {
                case "late": s.ParryLate.Strength = 0f; other = HapticEvent.ParryLate(9); break;
                case "perfect": s.ParryPerfect.Strength = 0f; other = HapticEvent.ParryPerfect(9); break;
                case "imprecise": s.ParryImprecise.Strength = 0f; other = HapticEvent.ParryImprecise(9); break;
                default: s.Talisman.Strength = 0f; other = HapticEvent.TalismanDetonated(); break;
            }
            float[] alone = new Bench(new HapticSettings()).Play(0.7, (0.0, Hit(32f, 1)));
            float[] with = new Bench(s).Play(0.7, (0.0, Hit(32f, 1)), (0.1, other));
            Assert.Equal(alone, with);
            float[] before = new Bench(s).Play(0.7, (0.0, other), (0.0, Hit(32f, 1)));
            Assert.Equal(alone, before);
        }

        [Fact]
        public void A_silent_perfect_parry_does_not_cut_an_imprecise_one()
        {
            HapticSettings s = new HapticSettings();
            float[] alone = new Bench(s).Play(0.6, (0.0, HapticEvent.ParryImprecise(1)));
            s.ParryPerfect.Strength = 0f;
            float[] with = new Bench(s).Play(0.6, (0.0, HapticEvent.ParryImprecise(1)), (0.1, HapticEvent.ParryPerfect(2)));
            Assert.Equal(alone, with);
        }

        [Fact]
        public void A_silent_hit_does_not_interrupt_the_preparation()
        {
            HapticSettings s = new HapticSettings();
            s.Damage.Strength = 0f;
            Bench b = new Bench(s);
            var events = Enumerable.Range(0, 60).Select(i => (i / 60.0, HapticEvent.TalismanPrepare(-1f))).ToList();
            events.Insert(31, (0.5, Hit(10f, 0)));
            float[] felt = b.Play(0.95, events.ToArray());
            Assert.DoesNotContain(felt.Skip(2), v => v <= 0f);
        }

        [Fact]
        public void A_silent_effect_still_stands_for_its_event()
        {
            HapticSettings s = new HapticSettings();
            s.Damage.Strength = 0f;
            float[] felt = new Bench(s).Play(0.8, (0.0, Hit(32f, 1)), (0.0, HapticEvent.NativeRumble(1f, 1f, 0.4f)));
            Assert.Equal(0f, felt.Max());
        }

        [Fact]
        public void An_explosion_hidden_until_now_is_not_cut_as_if_it_had_been_felt()
        {
            HapticSettings s = new HapticSettings();
            s.Damage.MaxIntensity = 0.5f;           // so that a strong value can only be the explosion
            s.Damage.MinIntensity = 0.3f;
            Bench b = new Bench(s);
            b.Play(1.2, (0.0, HapticEvent.ParryLate(1)), (0.10, HapticEvent.TalismanDetonated()), (0.13, Hit(32f, 2)));
            // Two pulses (0.25 s), and only then the explosion that was under them.
            double begin = 1.0;
            var after = b.Output.CallsOf(OutputCallKind.Rumble).Where(c => c.Time - begin > 0.26 && c.Time - begin < 0.40).ToList();
            Assert.Contains(after, c => c.A >= 0.9f);
        }

        [Fact]
        public void A_hit_hidden_under_an_explosion_survives_the_parry_that_follows()
        {
            Bench b = new Bench(new HapticSettings());
            float[] felt = b.Play(0.9, (0.0, HapticEvent.TalismanDetonated()), (0.02, Hit(32f, 1)), (0.12, HapticEvent.ParryPerfect(2)));
            Assert.True(Peak(felt, 0.30, 0.50) > 0.3f, "the hit was dropped without ever being felt");
        }

        [Fact]
        public void A_long_silence_before_the_pulses_does_not_make_them_too_old_to_play()
        {
            HapticSettings s = new HapticSettings();
            s.ParryLate.GapMs = 300;
            s.ParryLate.PulseMs = 30;
            Bench b = new Bench(s);
            double begin = b.Clock.Now;
            // The first pulse is due 340 ms after the signal, at 0.457 s. One slow frame jumps over all of it.
            bool sent = false;
            int pulses = 0;
            float before = 1f;
            for (int frame = 0; frame <= 120; frame++)
            {
                double t = frame / 60.0;
                if (t > 0.45 && t < 0.50) continue;
                b.Clock.Set(begin + t);
                if (frame == 0) b.Engine.Submit(Hit(32f, 1));
                if (!sent && t >= 0.1166)
                {
                    sent = true;
                    b.Engine.Submit(HapticEvent.ParryLate(2));
                }
                b.Engine.Tick();
                OutputCall last = b.Output.CallsOf(OutputCallKind.Rumble).Last();
                float felt = System.Math.Max(last.A, last.B);
                if (sent && felt > 0f && before <= 0f) pulses++;
                before = felt;
            }
            Assert.Equal(2, pulses);
        }

        [Theory]
        [InlineData(0.05f, 0.10f)]
        [InlineData(0.10f, 0.15f)]
        [InlineData(0.25f, 0.30f)]
        [InlineData(0.60f, 0.70f)]
        [InlineData(0.90f, 0.95f)]
        public void The_low_health_test_shows_the_alert_whatever_the_threshold(float enter, float exit)
        {
            HapticSettings s = new HapticSettings();
            s.LowHealth.EnterFraction = enter;
            s.LowHealth.ExitFraction = exit;
            Bench b = new Bench(s);
            Assert.True(b.Demo.StartSingle(b.Step("low-health"), 0.0));
            double begin = b.Clock.Now;
            b.RunDemo(11.0);
            var light = b.Output.CallsOf(OutputCallKind.Lightbar).ToList();
            Assert.NotEmpty(light);
            Assert.InRange(light.First().Time - begin, 0.9, 3.0);
            Assert.InRange(light.Last().Time - begin, 7.5, 9.5);
        }

        [Fact]
        public void The_test_of_the_charged_attack_alone_reaches_the_full_resistance()
        {
            HapticSettings s = new HapticSettings();
            s.Charge.MaxStrength = 1f;
            Bench alone = new Bench(s);
            Assert.True(alone.Demo.StartSingle(alone.Step("trigger-charge"), 0.0));
            alone.RunDemo(9.5);
            Assert.True(StrongestTrigger(alone) > 0.95f, "peak " + StrongestTrigger(alone));

            Bench all = new Bench(s);
            Assert.True(all.Demo.StartAll());
            all.RunDemo(70.0);
            Assert.InRange(StrongestTrigger(all), 0.3f, 0.75f);
        }

        private static float StrongestTrigger(Bench b)
        {
            return b.Output.CallsOf(OutputCallKind.Trigger).Select(c => System.Math.Max(c.A, c.B)).DefaultIfEmpty(0f).Max();
        }

        [Theory]
        [InlineData(1200)]
        [InlineData(5000)]
        public void The_talisman_test_reaches_the_end_of_the_ramp(int rampMs)
        {
            HapticSettings s = new HapticSettings();
            s.Talisman.PrepareRampMs = rampMs;
            s.Talisman.PrepareEndIntensity = 0.8f;
            Bench b = new Bench(s);
            Assert.True(b.Demo.StartSingle(b.Step("talisman"), 0.0));
            double begin = b.Clock.Now, ready = System.Math.Max(2.0, rampMs / 1000.0 + 0.4);
            b.RunDemo(ready + 4.5);
            float before = b.Output.CallsOf(OutputCallKind.Rumble).Where(c => c.Time - begin < ready - 0.02).Max(c => c.A);
            Assert.InRange(before, 0.78f, 0.81f);
            Assert.False(b.Demo.IsRunning);
        }
    }
}
