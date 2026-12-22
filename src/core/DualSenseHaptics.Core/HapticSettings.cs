namespace DualSenseHaptics.Core
{
    /// <summary>
    /// Every intensity and timing of the engine. Plain mutable fields so an adapter can bind them to
    /// its own config system and change them while the game runs. Call <see cref="Sanitize"/> after editing.
    /// Intensities are 0..1, times are milliseconds.
    /// </summary>
    public sealed class HapticSettings
    {
        /// <summary>Multiplies every rumble the mod generates.</summary>
        public float MasterIntensity = 1.0f;
        /// <summary>Hard ceiling for rumble the mod generates, after the master multiplier.</summary>
        public float MaxRumble = 1.0f;
        /// <summary>Hard ceiling for the length of any finite rumble effect.</summary>
        public int MaxEffectMs = 1500;
        /// <summary>The same event repeated inside this window is a duplicate and is ignored.</summary>
        public int DuplicateWindowMs = 30;
        /// <summary>A second parry of the same kind inside this window does not restart the pulse.</summary>
        public int CoalesceWindowMs = 80;
        /// <summary>Shortest silence between a parry effect and the vibration before it, so both stay distinct.</summary>
        public int RetriggerGapMs = 45;
        /// <summary>Re-sends an unchanged non-zero rumble this often. 0 disables it.</summary>
        public int RumbleKeepAliveMs = 0;
        /// <summary>After stopping, the stop command is sent once more after this delay.</summary>
        public int ZeroConfirmMs = 120;

        public ParrySettings ParryPerfect = new ParrySettings
        {
            DurationMs = 100, Low = 1.00f, High = 1.00f, TextureHz = 0f, TextureDepth = 0f,
        };

        public ParrySettings ParryImprecise = new ParrySettings
        {
            DurationMs = 380, Low = 1.00f, High = 0.50f, TextureHz = 10f, TextureDepth = 0.8f, FadeFraction = 0.2f,
        };

        public LateParrySettings ParryLate = new LateParrySettings();
        public DamageSettings Damage = new DamageSettings();
        public LowHealthSettings LowHealth = new LowHealthSettings();
        public ChargeSettings Charge = new ChargeSettings();
        public TalismanSettings Talisman = new TalismanSettings();
        public DeathSettings Death = new DeathSettings();
        public NativeRumbleSettings Native = new NativeRumbleSettings();

        /// <summary>Clamps every value into a safe range. Never throws.</summary>
        public void Sanitize()
        {
            MasterIntensity = MathUtil.Clamp(MasterIntensity, 0f, 2f);
            MaxRumble = MathUtil.Clamp01(MaxRumble);
            MaxEffectMs = ClampInt(MaxEffectMs, 50, 5000);
            DuplicateWindowMs = ClampInt(DuplicateWindowMs, 0, 500);
            CoalesceWindowMs = ClampInt(CoalesceWindowMs, 0, 1000);
            RetriggerGapMs = ClampInt(RetriggerGapMs, 0, 200);
            RumbleKeepAliveMs = ClampInt(RumbleKeepAliveMs, 0, 5000);
            ZeroConfirmMs = ClampInt(ZeroConfirmMs, 0, 2000);

            if (ParryPerfect == null) ParryPerfect = new ParrySettings();
            if (ParryImprecise == null) ParryImprecise = new ParrySettings();
            if (ParryLate == null) ParryLate = new LateParrySettings();
            if (Damage == null) Damage = new DamageSettings();
            if (LowHealth == null) LowHealth = new LowHealthSettings();
            if (Charge == null) Charge = new ChargeSettings();
            if (Talisman == null) Talisman = new TalismanSettings();
            if (Death == null) Death = new DeathSettings();
            if (Native == null) Native = new NativeRumbleSettings();

            ParryPerfect.Sanitize(MaxEffectMs);
            ParryImprecise.Sanitize(MaxEffectMs);
            ParryLate.Sanitize(MaxEffectMs);
            Damage.Sanitize(MaxEffectMs);
            LowHealth.Sanitize();
            Charge.Sanitize();
            Talisman.Sanitize(MaxEffectMs);
            Death.Sanitize(MaxEffectMs);
            Native.Sanitize();
        }

        internal static int ClampInt(int v, int min, int max)
        {
            return v < min ? min : (v > max ? max : v);
        }
    }

    public sealed class ParrySettings
    {
        public bool Enabled = true;
        /// <summary>Scales this effect alone, 0..1, on top of the master multiplier.</summary>
        public float Strength = 1f;
        public int DurationMs = 100;
        /// <summary>Low-frequency (heavy) motor.</summary>
        public float Low = 1.0f;
        /// <summary>High-frequency (light) motor.</summary>
        public float High = 1.0f;
        /// <summary>On/off modulation that gives the effect a grainy texture. 0 disables it.</summary>
        public float TextureHz = 0f;
        /// <summary>How deep the modulation cuts, 0..1.</summary>
        public float TextureDepth = 0f;
        /// <summary>Share of the length, at the end, in which it fades to nothing. 0 = stops dry.</summary>
        public float FadeFraction = 0f;

        internal void Sanitize(int maxEffectMs)
        {
            Strength = MathUtil.Clamp01(Strength);
            DurationMs = HapticSettings.ClampInt(DurationMs, 10, maxEffectMs);
            Low = MathUtil.Clamp01(Low);
            High = MathUtil.Clamp01(High);
            TextureHz = MathUtil.Clamp(TextureHz, 0f, 60f);
            TextureDepth = MathUtil.Clamp01(TextureDepth);
            FadeFraction = MathUtil.Clamp01(FadeFraction);
        }
    }

    public sealed class LateParrySettings
    {
        /// <summary>Plays the double pulse at all (direct ParryLate events and the heuristic).</summary>
        public bool Enabled = true;
        /// <summary>Lets the engine infer lateness from "parryable impact, then press". Off = only direct ParryLate events.</summary>
        public bool HeuristicEnabled = true;
        /// <summary>Scales this effect alone, 0..1, on top of the master multiplier.</summary>
        public float Strength = 1f;
        public int PulseMs = 70;
        public int GapMs = 110;
        public float Low = 0.90f;
        public float High = 1.00f;
        /// <summary>A press this long after the impact still counts as late.</summary>
        public int WindowMs = 180;
        /// <summary>A press must come at least this long after the impact (same-instant presses are ambiguous).</summary>
        public int MinDelayMs = 1;
        /// <summary>If parry was already pressed this shortly before the impact, the attempt was early or failed for another reason: no signal.</summary>
        public int PrePressGuardMs = 450;
        /// <summary>Two impacts closer than this are ambiguous: no signal for either.</summary>
        public int AmbiguityWindowMs = 250;
        /// <summary>Minimum time between two late signals.</summary>
        public int CooldownMs = 400;
        /// <summary>
        /// Wait this long after the late press before playing the two pulses; a parry success or a new
        /// impact in that time cancels them. 0 = play at the instant of the press, unless the game
        /// reports that it still holds the press (see PressStatus), which always makes the signal wait.
        /// </summary>
        public int ConfirmMs = 0;
        /// <summary>A verdict the game keeps open for longer than this is dropped: too late to mean anything.</summary>
        public int ConfirmMaxMs = 1000;

        internal void Sanitize(int maxEffectMs)
        {
            Strength = MathUtil.Clamp01(Strength);
            PulseMs = HapticSettings.ClampInt(PulseMs, 10, 200);
            GapMs = HapticSettings.ClampInt(GapMs, 20, 400);
            if (PulseMs * 2 + GapMs > maxEffectMs)
            {
                // First the silence gives way, then the pulses: the whole effect always fits the limit.
                // The silence keeps enough length (one frame at 25 fps) to separate the pulses, unless it was asked shorter.
                int floor = System.Math.Min(GapMs, System.Math.Min(40, maxEffectMs - 20));
                GapMs = System.Math.Max(floor, maxEffectMs - PulseMs * 2);
                if (PulseMs * 2 + GapMs > maxEffectMs) PulseMs = System.Math.Max(10, (maxEffectMs - GapMs) / 2);
            }
            Low = MathUtil.Clamp01(Low);
            High = MathUtil.Clamp01(High);
            WindowMs = HapticSettings.ClampInt(WindowMs, 20, 1000);
            MinDelayMs = HapticSettings.ClampInt(MinDelayMs, 0, WindowMs);
            PrePressGuardMs = HapticSettings.ClampInt(PrePressGuardMs, 0, 5000);
            AmbiguityWindowMs = HapticSettings.ClampInt(AmbiguityWindowMs, 0, 5000);
            CooldownMs = HapticSettings.ClampInt(CooldownMs, 0, 10000);
            ConfirmMs = HapticSettings.ClampInt(ConfirmMs, 0, 1000);
            ConfirmMaxMs = HapticSettings.ClampInt(ConfirmMaxMs, System.Math.Max(100, ConfirmMs), 5000);
        }
    }

    public sealed class DamageSettings
    {
        public bool Enabled = true;
        /// <summary>Scales this effect alone, 0..1, on top of the master multiplier.</summary>
        public float Strength = 1f;
        /// <summary>Intensity of the smallest noticeable hit.</summary>
        public float MinIntensity = 0.45f;
        /// <summary>Intensity of a hit that takes <see cref="FullScaleFraction"/> of max health or more.</summary>
        public float MaxIntensity = 1.00f;
        public int MinMs = 160;
        public int MaxMs = 500;
        /// <summary>Fraction of max health lost in one hit that maps to the strongest impact.</summary>
        public float FullScaleFraction = 0.25f;
        /// <summary>High-frequency motor relative to the low-frequency one.</summary>
        public float HighRatio = 0.90f;
        /// <summary>Share of the length, at the end, in which the impact fades to nothing.</summary>
        public float FadeFraction = 0.35f;
        /// <summary>Hits closer than this are felt as one impact with the summed loss.</summary>
        public int CombineWindowMs = 80;

        internal void Sanitize(int maxEffectMs)
        {
            Strength = MathUtil.Clamp01(Strength);
            MinIntensity = MathUtil.Clamp01(MinIntensity);
            MaxIntensity = MathUtil.Clamp(MaxIntensity, MinIntensity, 1f);
            MinMs = HapticSettings.ClampInt(MinMs, 20, maxEffectMs);
            MaxMs = HapticSettings.ClampInt(MaxMs, MinMs, maxEffectMs);
            FullScaleFraction = MathUtil.Clamp(FullScaleFraction, 0.01f, 1f);
            HighRatio = MathUtil.Clamp01(HighRatio);
            FadeFraction = MathUtil.Clamp01(FadeFraction);
            CombineWindowMs = HapticSettings.ClampInt(CombineWindowMs, 0, 1000);
        }
    }

    public sealed class LowHealthSettings
    {
        public bool Enabled = true;
        /// <summary>The alert starts at or below this fraction of max health.</summary>
        public float EnterFraction = 0.25f;
        /// <summary>The alert stops above this fraction. Kept above <see cref="EnterFraction"/> to avoid flicker.</summary>
        public float ExitFraction = 0.30f;
        public float BeatsPerMinute = 75f;
        public int Red = 255;
        public int Green = 0;
        public int Blue = 0;
        /// <summary>Brightness between beats, 0..1.</summary>
        public float FloorBrightness = 0.04f;
        /// <summary>How often the lightbar may be updated.</summary>
        public int UpdateHz = 30;

        internal void Sanitize()
        {
            EnterFraction = MathUtil.Clamp(EnterFraction, 0.01f, 0.95f);
            ExitFraction = MathUtil.Clamp(ExitFraction, EnterFraction, 1f);
            BeatsPerMinute = MathUtil.Clamp(BeatsPerMinute, 30f, 180f);
            Red = HapticSettings.ClampInt(Red, 0, 255);
            Green = HapticSettings.ClampInt(Green, 0, 255);
            Blue = HapticSettings.ClampInt(Blue, 0, 255);
            FloorBrightness = MathUtil.Clamp(FloorBrightness, 0f, 0.9f);
            UpdateHz = HapticSettings.ClampInt(UpdateHz, 5, 60);
        }
    }

    public sealed class ChargeSettings
    {
        public bool Enabled = true;
        /// <summary>Where in the trigger travel the resistance begins, 0..1.</summary>
        public float StartPosition = 0.10f;
        public float MinStrength = 0.15f;
        public float MaxStrength = 0.85f;
        /// <summary>If no progress arrives for this long, the trigger is released.</summary>
        public int StaleMs = 350;
        public int UpdateHz = 20;

        internal void Sanitize()
        {
            StartPosition = MathUtil.Clamp(StartPosition, 0f, 0.9f);
            MinStrength = MathUtil.Clamp01(MinStrength);
            MaxStrength = MathUtil.Clamp(MaxStrength, MinStrength, 1f);
            StaleMs = HapticSettings.ClampInt(StaleMs, 150, 5000);
            UpdateHz = HapticSettings.ClampInt(UpdateHz, 2, 60);
        }
    }

    public sealed class TalismanSettings
    {
        public bool Enabled = true;
        /// <summary>Scales the preparation and the detonation, 0..1, on top of the master multiplier.</summary>
        public float Strength = 1f;
        public float PrepareStartIntensity = 0.25f;
        public float PrepareEndIntensity = 0.80f;
        /// <summary>Time to reach the end intensity when the game gives no real progress.</summary>
        public int PrepareRampMs = 1200;
        /// <summary>The preparation rumble is dropped after this long, whatever the game says.</summary>
        public int PrepareMaxMs = 8000;
        public float PrepareHighRatio = 0.6f;
        /// <summary>If no "still preparing" arrives for this long, the preparation is treated as interrupted.</summary>
        public int StaleMs = 350;
        public int DetonationMs = 350;
        public float DetonationLow = 1.00f;
        public float DetonationHigh = 1.00f;
        /// <summary>Share of the detonation, at the end, in which it fades to nothing.</summary>
        public float DetonationFadeFraction = 0.35f;

        internal void Sanitize(int maxEffectMs)
        {
            Strength = MathUtil.Clamp01(Strength);
            PrepareStartIntensity = MathUtil.Clamp01(PrepareStartIntensity);
            PrepareEndIntensity = MathUtil.Clamp01(PrepareEndIntensity);
            PrepareRampMs = HapticSettings.ClampInt(PrepareRampMs, 50, 20000);
            PrepareMaxMs = HapticSettings.ClampInt(PrepareMaxMs, 200, 30000);
            PrepareHighRatio = MathUtil.Clamp01(PrepareHighRatio);
            StaleMs = HapticSettings.ClampInt(StaleMs, 150, 5000);
            DetonationMs = HapticSettings.ClampInt(DetonationMs, 20, maxEffectMs);
            DetonationLow = MathUtil.Clamp01(DetonationLow);
            DetonationHigh = MathUtil.Clamp01(DetonationHigh);
            DetonationFadeFraction = MathUtil.Clamp01(DetonationFadeFraction);
        }
    }

    public sealed class DeathSettings
    {
        public bool Enabled = true;
        /// <summary>Scales this effect alone, 0..1, on top of the master multiplier.</summary>
        public float Strength = 1f;
        public int DurationMs = 1000;
        public float StartIntensity = 1.00f;
        public float HighRatio = 0.7f;
        /// <summary>After death, a health snapshot above zero this long later counts as an implicit revive. 0 disables it.</summary>
        public int ImplicitReviveMs = 2000;

        internal void Sanitize(int maxEffectMs)
        {
            Strength = MathUtil.Clamp01(Strength);
            DurationMs = HapticSettings.ClampInt(DurationMs, 50, maxEffectMs);
            StartIntensity = MathUtil.Clamp01(StartIntensity);
            HighRatio = MathUtil.Clamp01(HighRatio);
            ImplicitReviveMs = HapticSettings.ClampInt(ImplicitReviveMs, 0, 60000);
        }
    }

    public sealed class NativeRumbleSettings
    {
        /// <summary>Lets the game's own vibration through when the mod has no effect of its own to play.</summary>
        public bool PassThrough = true;
        public float Intensity = 1.0f;
        /// <summary>A native request made this shortly before one of the mod's effects belongs to the same event and is replaced.</summary>
        public int ReplaceWindowMs = 120;
        /// <summary>Native requests are ignored this long after one of the mod's effects ends.</summary>
        public int SuppressAfterMs = 150;
        public int MaxSeconds = 30;

        internal void Sanitize()
        {
            Intensity = MathUtil.Clamp(Intensity, 0f, 1f);
            ReplaceWindowMs = HapticSettings.ClampInt(ReplaceWindowMs, 0, 2000);
            SuppressAfterMs = HapticSettings.ClampInt(SuppressAfterMs, 0, 5000);
            MaxSeconds = HapticSettings.ClampInt(MaxSeconds, 1, 30);
        }
    }
}
