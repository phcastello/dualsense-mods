using System;
using DualSenseHaptics.Core;
using HarmonyLib;
using InControl;
using UnityEngine;

namespace NineSolsDualSense
{
    /// <summary>
    /// Keeps a single emitter of vibration. While the engine is running, what the game asks the
    /// controller to do is handed to the engine as a "native" request (which it plays, replaces
    /// or suppresses by its priority rules) instead of reaching the motors directly. While the
    /// engine is suspended or the mod is off, the game's calls go through untouched.
    ///
    /// The game's own method keeps running in full (its timers, cancellation and option checks
    /// are the original ones); only the final write to the device is redirected.
    /// </summary>
    internal static class RumbleRouter
    {
        private static float _pendingSeconds = -1f;
        private static int _pendingFrame = -1;

        /// <summary>The game's vibration helper is about to write to the device: remember how long it asked for.</summary>
        public static void BeginGameRequest(float seconds)
        {
            _pendingSeconds = seconds;
            _pendingFrame = Time.frameCount;
        }

        public static void EndGameRequest()
        {
            _pendingSeconds = -1f;
            _pendingFrame = -1;
        }

        /// <summary>Returns true to let the original write happen, false when the engine took it over.</summary>
        public static bool OnDeviceVibrate(InputDevice device, float left, float right)
        {
            try
            {
                if (GameRumble.Writing) return true;            // the mod's own write
                // A controller being removed (unplugged, or every device when the game closes): InControl
                // asks for a stop as its last act on it. It is let through. An XInput device obeys at
                // once; the native one would only queue it, so Plugin.OnInputReset stops that one earlier.
                if (device != null && !device.IsAttached && !(left > 0f) && !(right > 0f))
                {
                    if (Mod.EngineOwnsRumble) Mod.Submit(HapticEvent.NativeRumbleStop());
                    return true;
                }
                GameRumble? rumble = Mod.Rumble;
                if (rumble != null && device != null) rumble.NoteGameDevice(device);
                if (!Mod.EngineOwnsRumble)
                {
                    // Off or suspended: the game drives the motors as always, and the mod remembers it.
                    if (rumble != null)
                    {
                        rumble.NoteGameWrite();
                        if (device != null) rumble.PassGameWrite(device, left, right);
                    }
                    return true;
                }

                bool zero = !(left > 0f) && !(right > 0f);
                if (zero)
                {
                    Mod.Submit(HapticEvent.NativeRumbleStop());
                }
                else
                {
                    float seconds = _pendingFrame == Time.frameCount && _pendingSeconds > 0f ? _pendingSeconds : 30f;
                    Mod.Submit(HapticEvent.NativeRumble(left, right, seconds));
                }
                return false;
            }
            catch (Exception ex)
            {
                Mod.Report("hook:device-vibrate", ex);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(PlayerInputBinder), nameof(PlayerInputBinder.Vibrate),
        new[] { typeof(float), typeof(float), typeof(float) })]
    internal static class BinderVibratePatch
    {
        [HarmonyPrefix]
        private static void Prefix(float duration)
        {
            RumbleRouter.BeginGameRequest(duration);
        }

        [HarmonyPostfix]
        private static void Postfix()
        {
            RumbleRouter.EndGameRequest();
        }
    }

    [HarmonyPatch(typeof(XInputDevice), nameof(XInputDevice.Vibrate), new[] { typeof(float), typeof(float) })]
    internal static class XInputVibratePatch
    {
        [HarmonyPrefix]
        private static bool Prefix(InputDevice __instance, float leftMotor, float rightMotor)
        {
            return RumbleRouter.OnDeviceVibrate(__instance, leftMotor, rightMotor);
        }
    }

    [HarmonyPatch(typeof(NativeInputDevice), nameof(NativeInputDevice.Vibrate), new[] { typeof(float), typeof(float) })]
    internal static class NativeVibratePatch
    {
        [HarmonyPrefix]
        private static bool Prefix(InputDevice __instance, float leftMotor, float rightMotor)
        {
            return RumbleRouter.OnDeviceVibrate(__instance, leftMotor, rightMotor);
        }
    }
}
