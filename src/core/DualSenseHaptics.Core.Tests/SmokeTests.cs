using System.Linq;
using DualSenseHaptics.Core;
using Xunit;

namespace DualSenseHaptics.Core.Tests
{
    public class SmokeTests
    {
        [Fact]
        public void PerfectParry_IsOneShortPulse_ThenSilence()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.ParryPerfect(1));
            rig.Run(0.5);

            var bursts = rig.RumbleBursts();
            Assert.Single(bursts);
            double length = bursts[0].End - bursts[0].Start;
            Assert.InRange(length, 0.03, 0.07);
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void ImpreciseParry_IsLonger_AndTextured()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.ParryImprecise(1));
            rig.Run(0.6);

            var calls = rig.Rumble;
            double first = calls.First(c => c.A > 0f).Time;
            double last = calls.Last(c => c.A > 0f || c.B > 0f).Time;
            Assert.True(last - first > 0.15, "imprecise parry should last clearly longer than the perfect pulse");
            // Texture: the level goes down and up again more than once while the effect lasts.
            int rises = 0;
            for (int i = 1; i < calls.Count; i++)
            {
                if (calls[i].A > calls[i - 1].A && calls[i - 1].A > 0f) rises++;
            }
            Assert.True(rises >= 1, "expected a modulated (grainy) vibration");
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void LowHealth_PulsesLightbar_AndRestoresOnRecovery()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(100, 100));
            rig.Run(0.2);
            Assert.False(rig.Output.LightbarOverridden);

            rig.Send(HapticEvent.Health(25, 100));
            rig.Run(1.0);
            Assert.True(rig.Output.LightbarOverridden);
            Assert.True(rig.Engine.IsLowHealthAlertActive);

            rig.Send(HapticEvent.Health(29, 100));
            rig.Run(0.5);
            Assert.True(rig.Engine.IsLowHealthAlertActive);

            rig.Send(HapticEvent.Health(31, 100));
            rig.Run(0.2);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.False(rig.Output.LightbarOverridden);
            Assert.DoesNotContain(rig.Output.Calls, c => c.Kind == OutputCallKind.Rumble && (c.A > 0 || c.B > 0));
        }

        [Fact]
        public void Suspend_ClearsEverything_Immediately()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(10, 100));
            rig.Send(HapticEvent.ParryImprecise(1));
            rig.EveryFrame = _ => rig.Send(HapticEvent.ChargeProgress(TriggerSide.Right, 0.8f));
            rig.Run(0.1);
            Assert.True(rig.Output.IsRumbling);
            Assert.True(rig.Output.LightbarOverridden);
            Assert.True(rig.Output.RightTriggerStrength > 0f);

            rig.EveryFrame = null;
            rig.Send(HapticEvent.Suspend(SuspendReason.Paused));
            Assert.True(rig.Output.IsNeutral);
        }

        [Fact]
        public void Demo_RunsAllSteps_AndEndsNeutral()
        {
            var rig = new TestRig();
            var demo = new HapticDemo(rig.Engine, rig.Clock);
            Assert.True(demo.StartAll());
            rig.EveryFrame = _ => demo.Tick();
            rig.Run(120.0);
            Assert.False(demo.IsRunning);
            Assert.False(rig.Engine.IsDemoActive);
            Assert.True(rig.Output.IsNeutral);
            Assert.Contains(rig.Output.Calls, c => c.Kind == OutputCallKind.Lightbar);
            Assert.Contains(rig.Output.Calls, c => c.Kind == OutputCallKind.Trigger && c.Side == TriggerSide.Left);
            Assert.Contains(rig.Output.Calls, c => c.Kind == OutputCallKind.Trigger && c.Side == TriggerSide.Right);
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeError);
        }
    }
}
