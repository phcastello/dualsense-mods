using System;
using BepInEx.Logging;
using DualSenseHaptics.Core;

namespace NineSolsDualSense
{
    /// <summary>
    /// What the Harmony hooks reach. Every member is safe to call at any moment of the game's
    /// life and never throws: a problem in the mod must never become a problem in the game.
    /// </summary>
    internal static class Mod
    {
        private const int MaxReportedErrors = 25;

        public static ManualLogSource? Log;
        public static HapticEngine? Engine;
        public static ModConfig? Config;
        public static GameRumble? Rumble;

        private static int _errors;

        /// <summary>True while the engine is the single emitter of rumble.</summary>
        public static bool EngineOwnsRumble
        {
            get
            {
                HapticEngine? e = Engine;
                return e != null && !e.IsDisposed && !e.IsSuspended;
            }
        }

        public static void Submit(HapticEvent e)
        {
            try
            {
                HapticEngine? engine = Engine;
                if (engine != null) engine.Submit(e);
            }
            catch (Exception ex)
            {
                Report("submit", ex);
            }
        }

        public static void State(string name, string text)
        {
            try
            {
                HapticEngine? engine = Engine;
                if (engine != null) engine.LogState(name, text);
            }
            catch (Exception)
            {
                // Logging must never break the game.
            }
        }

        /// <summary>Records a problem once per occurrence, up to a limit, in both logs.</summary>
        public static void Report(string where, Exception ex)
        {
            try
            {
                if (_errors >= MaxReportedErrors) return;
                _errors++;
                string message = ex.GetType().Name + ": " + ex.Message;
                ManualLogSource? log = Log;
                if (log != null)
                {
                    log.LogWarning("[" + where + "] " + message + (_errors == MaxReportedErrors ? " (further errors are not shown)" : ""));
                }
                HapticEngine? engine = Engine;
                if (engine != null) engine.LogError(where, message);
            }
            catch (Exception)
            {
                // Nothing else to do.
            }
        }

        public static void Info(string text)
        {
            ManualLogSource? log = Log;
            if (log != null) log.LogInfo(text);
        }
    }
}
