using System;
using System.Reflection;
using DualSenseHaptics.Core;
using InControl;
using UnityEngine;

namespace NineSolsDualSense
{
    /// <summary>
    /// Rumble through the same path the game itself uses (InControl), so Steam Input keeps
    /// working exactly as before and the game never sees a second controller.
    /// </summary>
    internal sealed class GameRumble
    {
        /// <summary>True only while the mod itself writes to the device; the hooks let that call through.</summary>
        public static bool Writing;

        /// <summary>Set for the last stop before the game's input system goes away: nothing would send a queued one.</summary>
        public static bool FlushNow;

        private InputDevice? _lastGameDevice;
        private InputDevice? _motorDevice;
        private bool _gameWroteLast;
        private bool _motorOn;
        private string _kind = "none";
        private Action<uint, byte, byte>? _nativeSetHaptic;
        private bool _nativeResolved;

        /// <summary>The hooks report which device the game last tried to vibrate.</summary>
        public void NoteGameDevice(InputDevice device)
        {
            _lastGameDevice = device;
        }

        /// <summary>The controller the game is using right now, or null.</summary>
        public InputDevice? CurrentDevice
        {
            get
            {
                try
                {
                    InputDevice? d = null;
                    PlayerInputBinder? binder = SingletonBehaviour<PlayerInputBinder>.InstanceRaw;
                    if (binder != null && binder.gameplayActions != null) d = binder.gameplayActions.Device;
                    if (!Usable(d)) d = _lastGameDevice;
                    if (!Usable(d)) d = InputManager.ActiveDevice;
                    if (!Usable(d))
                    {
                        // Nothing pressed yet (title screen, demonstration): the first controller the game sees.
                        var devices = InputManager.Devices;
                        if (devices != null)
                        {
                            for (int i = 0; i < devices.Count; i++)
                            {
                                if (Usable(devices[i]))
                                {
                                    d = devices[i];
                                    break;
                                }
                            }
                        }
                    }
                    return Usable(d) ? d : null;
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }

        public bool HasDevice { get { return CurrentDevice != null; } }

        /// <summary>Class of the device in use ("XInput", "Native", ...). A type name, never an identifier of the hardware.</summary>
        public string DeviceKind
        {
            get
            {
                InputDevice? d = CurrentDevice;
                _kind = Describe(d);
                return _kind;
            }
        }

        /// <summary>True when the game's own vibration option is on (or cannot be read).</summary>
        public static bool GameVibrationOptionOn
        {
            get
            {
                try
                {
                    PlayerInputBinder? binder = SingletonBehaviour<PlayerInputBinder>.InstanceRaw;
                    if (binder == null || binder.isVibrate == null) return true;
                    return binder.isVibrate.CurrentValue != 0;
                }
                catch (Exception)
                {
                    return true;
                }
            }
        }

        /// <summary>True when the last input of the player came from a controller (or it cannot be read).</summary>
        public static bool PlayerIsOnController
        {
            get
            {
                try
                {
                    PlayerInputBinder? binder = SingletonBehaviour<PlayerInputBinder>.InstanceRaw;
                    if (binder == null) return true;
                    PlayerBaseActionSet? set = binder.CurrentActions;
                    if (set == null) return true;
                    return set.LastInputType == BindingSourceType.DeviceBindingSource;
                }
                catch (Exception)
                {
                    return true;
                }
            }
        }

        /// <summary>Why a non-zero rumble would not be sent right now, or null when it would.</summary>
        public string? BlockedReason(bool demo)
        {
            ModConfig? cfg = Mod.Config;
            if (CurrentDevice == null) return "no controller";
            if (cfg != null && cfg.RespectGameVibrationOption.Value && !GameVibrationOptionOn) return "vibration is off in the game's options";
            if (!demo && cfg != null && cfg.OnlyWhenUsingController.Value && !PlayerIsOnController) return "keyboard/mouse in use";
            return null;
        }

        /// <summary>
        /// The game wrote to the motors by itself (the engine was silent) after the mod's last
        /// write. Until the engine takes over again, those motors are the game's.
        /// </summary>
        public void NoteGameWrite()
        {
            _gameWroteLast = true;
        }

        /// <summary>
        /// While the settings window is open InControl does not advance, so the native device would keep
        /// what the game asks for (above all its stop) queued until the window closes. It is sent now.
        /// </summary>
        public void PassGameWrite(InputDevice device, float low, float high)
        {
            if (!InputGuard.Holding) return;
            // Without the focus the original game stays silent too; only its stop is worth sending.
            if ((low > 0f || high > 0f) && !Application.isFocused) return;
            NativeInputDevice? native = device as NativeInputDevice;
            if (native == null) return;
            Action<uint, byte, byte>? send = ResolveNative();
            if (send != null) send(native.Handle, ToByte(low), ToByte(high));
        }

        public OutputStatus Write(float low, float high)
        {
            InputDevice? device = CurrentDevice;
            bool zero = low <= 0f && high <= 0f;

            if (Mod.EngineOwnsRumble)
            {
                _gameWroteLast = false;
            }
            else if (zero && _gameWroteLast)
            {
                // The engine is silent and the game has been driving the motors since: a late
                // "stop" of ours (confirmation, repeated suspend) must not cut the game's vibration.
                return OutputStatus.Sent;
            }

            // The effect was started on another controller: stop it there, not only on the current one.
            InputDevice? started = _motorDevice;
            if (started != null && !ReferenceEquals(started, device))
            {
                _motorDevice = null;
                if (Usable(started)) WriteRaw(started!, 0f, 0f);
            }

            if (device == null)
            {
                _motorOn = false;
                return OutputStatus.Unavailable;
            }
            if (!zero)
            {
                HapticEngine? engine = Mod.Engine;
                bool demo = engine != null && engine.IsDemoActive;
                if (BlockedReason(demo) != null)
                {
                    if (_motorOn) WriteRaw(device, 0f, 0f);
                    _motorOn = false;
                    _motorDevice = null;
                    return OutputStatus.Unavailable;
                }
            }
            WriteRaw(device, low, high);
            _motorOn = !zero;
            _motorDevice = zero ? null : device;
            return OutputStatus.Sent;
        }

        private void WriteRaw(InputDevice device, float low, float high)
        {
            Writing = true;
            try
            {
                // InControl: left motor = low frequency (heavy), right motor = high frequency (light).
                device.Vibrate(low, high);

                // The native device only queues the value and sends it from its own Update, at most
                // every 20 ms and not at all while the window is unfocused. Send it now as well, so
                // short pulses keep their length and a stop is never left waiting.
                NativeInputDevice? native = device as NativeInputDevice;
                if (native != null)
                {
                    ModConfig? cfg = Mod.Config;
                    // With the game's input switched off (settings window open) nothing would ever send the queued one.
                    if (FlushNow || cfg == null || cfg.NativeDirectFlush.Value || !InputManager.Enabled)
                    {
                        Action<uint, byte, byte>? send = ResolveNative();
                        if (send != null) send(native.Handle, ToByte(low), ToByte(high));
                    }
                }
            }
            finally
            {
                Writing = false;
            }
        }

        private Action<uint, byte, byte>? ResolveNative()
        {
            if (_nativeResolved) return _nativeSetHaptic;
            _nativeResolved = true;
            try
            {
                Type? native = typeof(InputDevice).Assembly.GetType("InControl.Native", false);
                MethodInfo? method = native == null ? null : native.GetMethod(
                    "SetHapticState",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                    null,
                    new[] { typeof(uint), typeof(byte), typeof(byte) },
                    null);
                if (method != null)
                {
                    _nativeSetHaptic = (Action<uint, byte, byte>)Delegate.CreateDelegate(typeof(Action<uint, byte, byte>), method);
                }
            }
            catch (Exception ex)
            {
                _nativeSetHaptic = null;
                Mod.Report("rumble:native-resolve", ex);
            }
            return _nativeSetHaptic;
        }

        private static byte ToByte(float v)
        {
            if (float.IsNaN(v) || v <= 0f) return 0;
            if (v >= 1f) return 255;
            return (byte)(v * 255f);
        }

        private static bool Usable(InputDevice? d)
        {
            return d != null && !ReferenceEquals(d, InputDevice.Null) && d.IsAttached;
        }

        private static string Describe(InputDevice? d)
        {
            if (d == null) return "none";
            if (d is XInputDevice) return "XInput";
            if (d is NativeInputDevice) return "Native";
            return "Other:" + d.GetType().Name;
        }
    }
}
