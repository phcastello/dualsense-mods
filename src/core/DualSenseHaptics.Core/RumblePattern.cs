using System;

namespace DualSenseHaptics.Core
{
    /// <summary>A stretch of rumble that moves linearly from the start values to the end values.</summary>
    public struct RumbleSegment
    {
        public double Seconds;
        public float LowStart;
        public float LowEnd;
        public float HighStart;
        public float HighEnd;

        public static RumbleSegment Constant(double seconds, float low, float high)
        {
            return new RumbleSegment { Seconds = seconds, LowStart = low, LowEnd = low, HighStart = high, HighEnd = high };
        }

        public static RumbleSegment Ramp(double seconds, float lowStart, float lowEnd, float highStart, float highEnd)
        {
            return new RumbleSegment { Seconds = seconds, LowStart = lowStart, LowEnd = lowEnd, HighStart = highStart, HighEnd = highEnd };
        }

        public static RumbleSegment Silence(double seconds)
        {
            return Constant(seconds, 0f, 0f);
        }
    }

    /// <summary>A finite rumble shape. Immutable; evaluation never allocates.</summary>
    public sealed class RumblePattern
    {
        private readonly RumbleSegment[] _segments;

        public double TotalSeconds { get; }
        public double TextureHz { get; }
        public float TextureDepth { get; }

        public RumblePattern(RumbleSegment[] segments, double textureHz = 0.0, float textureDepth = 0f)
        {
            _segments = segments ?? new RumbleSegment[0];
            double total = 0.0;
            for (int i = 0; i < _segments.Length; i++)
            {
                if (_segments[i].Seconds < 0.0 || double.IsNaN(_segments[i].Seconds)) _segments[i].Seconds = 0.0;
                total += _segments[i].Seconds;
            }
            TotalSeconds = total;
            TextureHz = textureHz > 0.0 ? textureHz : 0.0;
            TextureDepth = MathUtil.Clamp01(textureDepth);
        }

        public int SegmentCount { get { return _segments.Length; } }

        /// <summary>The same shape, ending dry after <paramref name="seconds"/> if it is longer than that.</summary>
        public RumblePattern Cut(double seconds)
        {
            if (!(seconds < TotalSeconds)) return this;
            var kept = new System.Collections.Generic.List<RumbleSegment>();
            double left = seconds;
            for (int i = 0; i < _segments.Length && left > 0.0; i++)
            {
                RumbleSegment s = _segments[i];
                if (s.Seconds > left)
                {
                    float k = (float)(left / s.Seconds);
                    s.LowEnd = MathUtil.Lerp(s.LowStart, s.LowEnd, k);
                    s.HighEnd = MathUtil.Lerp(s.HighStart, s.HighEnd, k);
                    s.Seconds = left;
                }
                left -= s.Seconds;
                kept.Add(s);
            }
            return new RumblePattern(kept.ToArray(), TextureHz, TextureDepth);
        }

        /// <summary>What the heavy motor still has to do from <paramref name="t"/> on, in seconds at full strength (texture aside).</summary>
        public double HeavyLeft(double t)
        {
            double acc = 0.0, sum = 0.0;
            for (int i = 0; i < _segments.Length; i++)
            {
                RumbleSegment s = _segments[i];
                double from = Math.Max(0.0, t - acc);
                if (s.Seconds > 0.0 && from < s.Seconds)
                {
                    float start = MathUtil.Lerp(s.LowStart, s.LowEnd, (float)(from / s.Seconds));
                    sum += (s.Seconds - from) * (start + s.LowEnd) / 2.0;
                }
                acc += s.Seconds;
            }
            return sum;
        }

        /// <summary>Values at <paramref name="t"/> seconds from the start. False once the pattern is over.</summary>
        public bool Evaluate(double t, out float low, out float high)
        {
            low = 0f;
            high = 0f;
            if (t < 0.0) return true;
            if (t >= TotalSeconds) return false;

            double acc = 0.0;
            for (int i = 0; i < _segments.Length; i++)
            {
                RumbleSegment s = _segments[i];
                if (s.Seconds <= 0.0) continue;
                if (t < acc + s.Seconds)
                {
                    float k = (float)((t - acc) / s.Seconds);
                    low = MathUtil.Lerp(s.LowStart, s.LowEnd, k);
                    high = MathUtil.Lerp(s.HighStart, s.HighEnd, k);
                    break;
                }
                acc += s.Seconds;
            }

            if (TextureHz > 0.0 && TextureDepth > 0f)
            {
                double phase = t * TextureHz;
                phase -= Math.Floor(phase);
                if (phase >= 0.5)
                {
                    float gain = 1f - TextureDepth;
                    low *= gain;
                    high *= gain;
                }
            }
            return true;
        }
    }

    /// <summary>Builds the shape of each effect from the settings. The game sees these; tests pin them down.</summary>
    public static class EffectPatterns
    {
        private static double Ms(int ms, HapticSettings s)
        {
            int capped = ms > s.MaxEffectMs ? s.MaxEffectMs : ms;
            return (capped < 0 ? 0 : capped) / 1000.0;
        }

        /// <summary>One short, dry pulse.</summary>
        public static RumblePattern ParryPerfect(HapticSettings s)
        {
            ParrySettings p = s.ParryPerfect;
            return new RumblePattern(
                new[] { RumbleSegment.Constant(Ms(p.DurationMs, s), p.Low, p.High) },
                p.TextureHz, p.TextureDepth);
        }

        /// <summary>Longer, grainy, fading at the end.</summary>
        public static RumblePattern ParryImprecise(HapticSettings s)
        {
            ParrySettings p = s.ParryImprecise;
            double total = Ms(p.DurationMs, s);
            double sustain = total * (1.0 - p.FadeFraction);
            return new RumblePattern(
                new[]
                {
                    RumbleSegment.Constant(sustain, p.Low, p.High),
                    RumbleSegment.Ramp(total - sustain, p.Low, 0f, p.High, 0f),
                },
                p.TextureHz, p.TextureDepth);
        }

        /// <summary>Two short pulses with a clear silence between them.</summary>
        public static RumblePattern ParryLate(HapticSettings s)
        {
            LateParrySettings p = s.ParryLate;
            double pulse = p.PulseMs / 1000.0;
            double gap = p.GapMs / 1000.0;
            double max = s.MaxEffectMs / 1000.0;
            if (pulse * 2 + gap > max)
            {
                gap = Math.Max(0.02, max - pulse * 2);
            }
            return new RumblePattern(new[]
            {
                RumbleSegment.Constant(pulse, p.Low, p.High),
                RumbleSegment.Silence(gap),
                RumbleSegment.Constant(pulse, p.Low, p.High),
            });
        }

        /// <summary>How hard a hit is, 0..1, from the fraction of max health it took.</summary>
        public static float DamageScale(HapticSettings s, float lost, float max)
        {
            if (!(lost > 0f) || !(max > 0f)) return 0f;
            return MathUtil.Clamp01((lost / max) / s.Damage.FullScaleFraction);
        }

        /// <summary>Impact whose strength and length grow with the health really lost.</summary>
        public static RumblePattern Damage(HapticSettings s, float lost, float max)
        {
            DamageSettings d = s.Damage;
            float k = DamageScale(s, lost, max);
            float intensity = MathUtil.Lerp(d.MinIntensity, d.MaxIntensity, k);
            double total = Ms((int)Math.Round(MathUtil.Lerp((float)d.MinMs, (float)d.MaxMs, k)), s);
            double hold = total * (1.0 - d.FadeFraction);
            float high = intensity * d.HighRatio;
            return new RumblePattern(new[]
            {
                RumbleSegment.Constant(hold, intensity, high),
                RumbleSegment.Ramp(total - hold, intensity, 0f, high, 0f),
            });
        }

        public static RumblePattern TalismanDetonation(HapticSettings s)
        {
            TalismanSettings t = s.Talisman;
            double total = Ms(t.DetonationMs, s);
            double hold = total * (1.0 - t.DetonationFadeFraction);
            return new RumblePattern(new[]
            {
                RumbleSegment.Constant(hold, t.DetonationLow, t.DetonationHigh),
                RumbleSegment.Ramp(total - hold, t.DetonationLow, 0f, t.DetonationHigh, 0f),
            });
        }

        /// <summary>Starts strong and fades to nothing. Finite by construction.</summary>
        public static RumblePattern Death(HapticSettings s)
        {
            DeathSettings d = s.Death;
            float high = d.StartIntensity * d.HighRatio;
            return new RumblePattern(new[]
            {
                RumbleSegment.Ramp(Ms(d.DurationMs, s), d.StartIntensity, 0f, high, 0f),
            });
        }

        /// <summary>The game's own request: constant for its duration.</summary>
        public static RumblePattern Native(HapticSettings s, float low, float high, float seconds)
        {
            double secs = seconds;
            if (double.IsNaN(secs) || secs < 0.0) secs = 0.0;
            if (secs > s.Native.MaxSeconds) secs = s.Native.MaxSeconds;
            return new RumblePattern(new[]
            {
                RumbleSegment.Constant(secs, MathUtil.Clamp01(low), MathUtil.Clamp01(high)),
            });
        }
    }

    /// <summary>Brightness of the low-health lightbar over time: two beats, then rest.</summary>
    public static class Heartbeat
    {
        public static float Evaluate(double secondsSinceStart, float beatsPerMinute, float floor)
        {
            if (beatsPerMinute < 1f) beatsPerMinute = 1f;
            double period = 60.0 / beatsPerMinute;
            double t = secondsSinceStart < 0.0 ? 0.0 : secondsSinceStart;
            double phase = t - Math.Floor(t / period) * period;
            double scale = Math.Min(1.0, period / 0.8);
            double first = Beat(phase, scale);
            double second = 0.65 * Beat(phase - 0.30 * period, scale);
            double v = first > second ? first : second;
            float f = MathUtil.Clamp01(floor);
            return MathUtil.Clamp01(f + (1f - f) * (float)v);
        }

        private static double Beat(double t, double scale)
        {
            if (t < 0.0) return 0.0;
            double rise = 0.04 * scale;
            double decay = 0.11 * scale;
            if (t < rise) return t / rise;
            return Math.Exp(-(t - rise) / decay);
        }
    }
}
