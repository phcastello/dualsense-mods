using System;
using DualSenseHaptics.Core;

namespace NineSolsDualSense
{
    internal enum RumbleBackend
    {
        /// <summary>The path the game itself uses (InControl, through Steam's emulated controller).</summary>
        Game = 0,
        /// <summary>ISteamInput::TriggerVibration. Experimental alternative.</summary>
        SteamInput = 1,
    }

    /// <summary>
    /// The engine's single door to the controller: rumble by the game's own path, lightbar and
    /// adaptive triggers by Steam Input. One emitter per kind of output.
    /// </summary>
    internal sealed class GameOutput : IHapticOutput
    {
        private readonly IHapticClock _clock;
        private readonly GameRumble _rumble;
        private readonly SteamInputBridge? _steam;
        private RumbleBackend _backend = RumbleBackend.Game;
        private bool _steamRumbleOn;
        private bool _lastPathSteam;

        public GameOutput(IHapticClock clock, GameRumble rumble, SteamInputBridge? steam)
        {
            _clock = clock;
            _rumble = rumble;
            _steam = steam;
        }

        public RumbleBackend Backend
        {
            get { return _backend; }
            set
            {
                if (value == _backend) return;
                // Never leave a motor running on the path we are leaving.
                try
                {
                    if (_backend == RumbleBackend.Game) _rumble.Write(0f, 0f);
                    else if (_steam != null && _steamRumbleOn) _steam.Vibrate(0f, 0f, _clock.Now);
                }
                catch (Exception ex)
                {
                    Mod.Report("output:backend-switch", ex);
                }
                _steamRumbleOn = false;
                _backend = value;
            }
        }

        public string Name
        {
            get { return _backend == RumbleBackend.Game ? "incontrol+steaminput" : "steaminput"; }
        }

        public OutputCapabilities Capabilities
        {
            get
            {
                OutputCapabilities caps = OutputCapabilities.Rumble;
                SteamInputBridge? steam = _steam;
                if (steam != null && steam.Usable)
                {
                    caps |= OutputCapabilities.Lightbar;
                    if (steam.TriggerAllowed) caps |= OutputCapabilities.Triggers;
                }
                return caps;
            }
        }

        public OutputStatus SetRumble(float lowFrequency, float highFrequency)
        {
            SteamInputBridge? steam = _steam;
            bool zero = lowFrequency <= 0f && highFrequency <= 0f;

            // The Steam path only while Steam Input really holds the controller in use. In every
            // other case (Steam Input off, not answering, another kind of controller) the game's
            // own path is used, so there is always vibration.
            bool useSteam = _backend == RumbleBackend.SteamInput && steam != null && steam.Usable && steam.HasController;
            if (useSteam != _lastPathSteam)
            {
                // The path changed between two calls: never leave a motor running on the one being left.
                try
                {
                    if (_lastPathSteam)
                    {
                        if (steam != null && _steamRumbleOn) steam.Vibrate(0f, 0f, _clock.Now);
                    }
                    else
                    {
                        _rumble.Write(0f, 0f);
                    }
                }
                catch (Exception ex)
                {
                    Mod.Report("output:path-switch", ex);
                }
                _steamRumbleOn = false;
                _lastPathSteam = useSteam;
            }
            if (!useSteam || steam == null) return _rumble.Write(lowFrequency, highFrequency);

            if (zero)
            {
                // Whatever the game itself left on its own path while the mod was silent is cleared too.
                _rumble.Write(0f, 0f);
            }
            else
            {
                HapticEngine? engine = Mod.Engine;
                bool demo = engine != null && engine.IsDemoActive;
                if (_rumble.BlockedReason(demo) != null)
                {
                    if (_steamRumbleOn) steam.Vibrate(0f, 0f, _clock.Now);
                    _steamRumbleOn = false;
                    return OutputStatus.Unavailable;
                }
            }
            OutputStatus status = steam.Vibrate(lowFrequency, highFrequency, _clock.Now);
            if (status == OutputStatus.Sent) _steamRumbleOn = !zero;
            return status;
        }

        public OutputStatus SetLightbar(byte red, byte green, byte blue)
        {
            SteamInputBridge? steam = _steam;
            if (steam == null) return OutputStatus.Unsupported;
            return steam.SetLed(red, green, blue, _clock.Now);
        }

        public OutputStatus RestoreLightbar()
        {
            SteamInputBridge? steam = _steam;
            if (steam == null) return OutputStatus.Unsupported;
            return steam.RestoreLed();
        }

        public OutputStatus SetTriggerResistance(TriggerSide side, float startPosition, float strength)
        {
            SteamInputBridge? steam = _steam;
            if (steam == null) return OutputStatus.Unsupported;
            if (strength <= 0f) return steam.ClearTrigger(side);
            int position = (int)Math.Round(Clamp01(startPosition) * 9.0);
            int level = (int)Math.Round(Clamp01(strength) * 8.0);
            if (level < 1) level = 1;
            return steam.SetTriggerFeedback(side, position, level, _clock.Now);
        }

        public OutputStatus ClearTrigger(TriggerSide side)
        {
            SteamInputBridge? steam = _steam;
            if (steam == null) return OutputStatus.Unsupported;
            return steam.ClearTrigger(side);
        }

        private static float Clamp01(float v)
        {
            if (float.IsNaN(v) || v < 0f) return 0f;
            return v > 1f ? 1f : v;
        }
    }
}
