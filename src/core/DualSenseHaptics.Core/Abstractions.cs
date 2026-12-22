using System;

namespace DualSenseHaptics.Core
{
    /// <summary>Monotonic clock in seconds. Replaceable so tests and replays control time.</summary>
    public interface IHapticClock
    {
        /// <summary>Current time in seconds. Must never go backwards.</summary>
        double Now { get; }
    }

    public enum TriggerSide
    {
        Left = 0,
        Right = 1,
    }

    [Flags]
    public enum OutputCapabilities
    {
        None = 0,
        Rumble = 1,
        Lightbar = 2,
        Triggers = 4,
    }

    public enum OutputStatus
    {
        /// <summary>The call was handed to the transport.</summary>
        Sent = 0,
        /// <summary>This output can never do this.</summary>
        Unsupported = 1,
        /// <summary>It could, but not right now (no controller, API not ready).</summary>
        Unavailable = 2,
        /// <summary>The call was attempted and failed.</summary>
        Failed = 3,
    }

    /// <summary>
    /// Transport to the controller. Implementations must return quickly and never block:
    /// the engine calls them from the game's main thread.
    /// </summary>
    public interface IHapticOutput
    {
        /// <summary>Short transport name for the log (never a device identifier).</summary>
        string Name { get; }

        /// <summary>What the transport can do right now. May change (reconnect).</summary>
        OutputCapabilities Capabilities { get; }

        /// <summary>Both values 0..1. (0, 0) stops the motors.</summary>
        OutputStatus SetRumble(float lowFrequency, float highFrequency);

        /// <summary>Temporary lightbar colour. Must be undone with <see cref="RestoreLightbar"/>.</summary>
        OutputStatus SetLightbar(byte red, byte green, byte blue);

        /// <summary>Gives the lightbar back to whatever the user configured.</summary>
        OutputStatus RestoreLightbar();

        /// <summary>Resistance from <paramref name="startPosition"/> (0..1) with <paramref name="strength"/> (0..1).</summary>
        OutputStatus SetTriggerResistance(TriggerSide side, float startPosition, float strength);

        OutputStatus ClearTrigger(TriggerSide side);
    }

    /// <summary>Why the engine was told to go silent.</summary>
    public enum SuspendReason
    {
        Unknown = 0,
        Paused = 1,
        FocusLost = 2,
        SceneChange = 3,
        Disconnected = 4,
        Disabled = 5,
        Quit = 6,
    }

    internal static class MathUtil
    {
        public static float Clamp01(float v)
        {
            if (float.IsNaN(v)) return 0f;
            return v < 0f ? 0f : (v > 1f ? 1f : v);
        }

        public static double Clamp(double v, double min, double max)
        {
            if (double.IsNaN(v)) return min;
            return v < min ? min : (v > max ? max : v);
        }

        public static float Clamp(float v, float min, float max)
        {
            if (float.IsNaN(v)) return min;
            return v < min ? min : (v > max ? max : v);
        }

        public static float Lerp(float a, float b, float t)
        {
            return a + (b - a) * Clamp01(t);
        }

        public static double Lerp(double a, double b, double t)
        {
            return a + (b - a) * Clamp(t, 0.0, 1.0);
        }
    }
}
