using System.Collections.Generic;
using System.Linq;
using DualSenseHaptics.Core;
using Xunit;

namespace DualSenseHaptics.Core.Tests
{
    /// <summary>
    /// The example of docs/arquitetura.md, compiled and run: everything a second game needs to
    /// report a health loss. No Nine Sols, Unity, BepInEx or Steam type is involved.
    /// </summary>
    public class ExampleOtherGameTests
    {
        /// <summary>Stand-in for "however this game talks to its gamepad". Here: rumble only.</summary>
        private sealed class ExampleGamepad
        {
            public readonly List<(float Low, float High)> Writes = new List<(float, float)>();
            public void SetMotors(float low, float high) { Writes.Add((low, high)); }
            public bool Vibrating { get { return Writes.Count > 0 && (Writes[Writes.Count - 1].Low > 0f || Writes[Writes.Count - 1].High > 0f); } }
        }

        /// <summary>The output a second game would write: what it cannot do answers Unsupported.</summary>
        private sealed class ExampleGameOutput : IHapticOutput
        {
            private readonly ExampleGamepad _pad;
            public ExampleGameOutput(ExampleGamepad pad) { _pad = pad; }

            public string Name { get { return "my-game"; } }
            public OutputCapabilities Capabilities { get { return OutputCapabilities.Rumble; } }

            public OutputStatus SetRumble(float lowFrequency, float highFrequency)
            {
                _pad.SetMotors(lowFrequency, highFrequency);
                return OutputStatus.Sent;
            }

            public OutputStatus SetLightbar(byte red, byte green, byte blue) { return OutputStatus.Unsupported; }
            public OutputStatus RestoreLightbar() { return OutputStatus.Unsupported; }
            public OutputStatus SetTriggerResistance(TriggerSide side, float startPosition, float strength) { return OutputStatus.Unsupported; }
            public OutputStatus ClearTrigger(TriggerSide side) { return OutputStatus.Unsupported; }
        }

        /// <summary>The whole adapter of the imaginary game.</summary>
        private sealed class ExampleGameAdapter
        {
            private readonly HapticEngine _engine;
            public ExampleGameAdapter(IHapticClock clock, ExampleGamepad pad)
            {
                _engine = new HapticEngine(clock, new ExampleGameOutput(pad), new HapticSettings());
            }

            public void OnPlayerDamaged(float healthBefore, float healthAfter, float maxHealth)
            {
                float lost = healthBefore - healthAfter;
                if (lost > 0f) _engine.Submit(HapticEvent.Damage(lost, healthAfter, maxHealth));
            }

            public void OnHealthChanged(float current, float max) { _engine.Submit(HapticEvent.Health(current, max)); }
            public void OnFrame() { _engine.Tick(); }
            public void OnPause() { _engine.Submit(HapticEvent.Suspend(SuspendReason.Paused)); }
            public void OnUnpause(float current, float max) { _engine.Submit(HapticEvent.Resume(current, max)); }
            public void OnQuit() { _engine.Shutdown(SuspendReason.Quit); }
        }

        private static void RunFrames(ManualClock clock, ExampleGameAdapter game, double seconds)
        {
            const double frame = 1.0 / 60.0;
            for (double t = 0; t < seconds; t += frame)
            {
                clock.Advance(frame);
                game.OnFrame();
            }
        }

        [Fact]
        public void HealthLoss_GivesAnImpact_ThatEndsByItself()
        {
            var clock = new ManualClock();
            var pad = new ExampleGamepad();
            var game = new ExampleGameAdapter(clock, pad);

            game.OnHealthChanged(100f, 100f);
            RunFrames(clock, game, 0.1);
            Assert.False(pad.Vibrating);

            game.OnPlayerDamaged(100f, 80f, 100f);
            RunFrames(clock, game, 0.05);
            Assert.True(pad.Vibrating);

            RunFrames(clock, game, 1.0);
            Assert.False(pad.Vibrating);
        }

        [Fact]
        public void BiggerLoss_FeelsStronger_AndNeverPassesTheCeiling()
        {
            float Peak(float lost)
            {
                var clock = new ManualClock();
                var pad = new ExampleGamepad();
                var game = new ExampleGameAdapter(clock, pad);
                game.OnHealthChanged(100f, 100f);
                game.OnPlayerDamaged(100f, 100f - lost, 100f);
                RunFrames(clock, game, 1.0);
                return pad.Writes.Max(w => w.Low);
            }

            float small = Peak(3f);
            float large = Peak(40f);
            Assert.True(large > small, "a larger loss should give a stronger impact");
            Assert.True(large <= new HapticSettings().MaxRumble + 1e-4f);
        }

        [Fact]
        public void Pause_SilencesAtOnce_AndNothingOldComesBack()
        {
            var clock = new ManualClock();
            var pad = new ExampleGamepad();
            var game = new ExampleGameAdapter(clock, pad);
            game.OnHealthChanged(100f, 100f);

            game.OnPlayerDamaged(100f, 60f, 100f);
            RunFrames(clock, game, 0.03);
            Assert.True(pad.Vibrating);

            game.OnPause();
            Assert.False(pad.Vibrating);

            RunFrames(clock, game, 0.5);
            game.OnUnpause(60f, 100f);
            RunFrames(clock, game, 0.5);
            Assert.False(pad.Vibrating);

            game.OnQuit();
            Assert.False(pad.Vibrating);
        }
    }
}
