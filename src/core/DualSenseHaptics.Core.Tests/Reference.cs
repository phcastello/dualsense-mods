using System;
using DualSenseHaptics.Core;

namespace DualSenseHaptics.Core.Tests
{
    /// <summary>
    /// A fixed set of strengths and lengths for the tests about behaviour (priority, silence,
    /// cancellation, long frames, replay). They check exact numbers, so they must not depend on how
    /// the mod is tuned. The tuning a player really gets is pinned in <see cref="DefaultTuningTests"/>.
    /// </summary>
    internal static class Reference
    {
        public static HapticSettings Settings(Action<HapticSettings>? change = null)
        {
            var s = new HapticSettings { MaxRumble = 0.9f, RetriggerGapMs = 25 };
            s.ParryPerfect = new ParrySettings { DurationMs = 45, Low = 0.3f, High = 1f };
            s.ParryImprecise = new ParrySettings { DurationMs = 230, Low = 0.6f, High = 0.2f, TextureHz = 14f, TextureDepth = 0.7f, FadeFraction = 0.35f };
            s.ParryLate.PulseMs = 40;
            s.ParryLate.GapMs = 80;
            s.ParryLate.Low = 0.15f;
            s.ParryLate.High = 0.85f;
            s.Damage = new DamageSettings { MinIntensity = 0.3f, MaxIntensity = 0.9f, MinMs = 110, MaxMs = 320, FullScaleFraction = 0.3f, HighRatio = 0.55f, FadeFraction = 0.6f };
            s.Talisman.PrepareStartIntensity = 0.06f;
            s.Talisman.PrepareEndIntensity = 0.5f;
            s.Talisman.PrepareHighRatio = 0.6f;
            s.Talisman.PrepareRampMs = 1200;
            s.Talisman.DetonationMs = 160;
            s.Talisman.DetonationLow = 0.95f;
            s.Talisman.DetonationHigh = 0.75f;
            s.Talisman.DetonationFadeFraction = 0.5f;
            s.Death.DurationMs = 650;
            s.Death.StartIntensity = 0.85f;
            s.Death.HighRatio = 0.4f;
            if (change != null) change(s);
            return s;
        }
    }
}
