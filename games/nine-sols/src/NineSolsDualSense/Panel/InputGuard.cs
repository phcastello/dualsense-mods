using System;
using System.Reflection;
using HarmonyLib;
using InControl;
using InputExtension;
using UnityEngine;
using UnityEngine.EventSystems;

namespace NineSolsDualSense
{
    /// <summary>
    /// While the settings window is open the game receives no input: a click on the window would
    /// otherwise also be an attack or a press on the menu behind it. It uses the switch the game
    /// itself uses when its window loses focus, so closing the window is the same as coming back
    /// to the game. Nothing is remapped and nothing of the player's settings is touched.
    /// </summary>
    internal sealed class InputGuard
    {
        private const float DevicePollSeconds = 0.5f;
        private const float ReleaseTimeout = 1f;

        /// <summary>The game's input is being held, and its mouse pointer must stay visible.</summary>
        public static bool Holding { get; private set; }

        private bool _engaged;
        private bool _pointerWasVisible;
        private CursorLockMode _pointerLock;
        private InControlInputModule? _module;
        private bool _moduleMouse;
        private float _nextDevicePoll;
        private float _releaseSince = -1f;
        private Action<float>? _updateDevices;
        private bool _updateDevicesResolved;

        /// <summary>Call every frame, even when the mod is off: it is what gives the input back.</summary>
        public void Tick(bool wanted)
        {
            if (wanted)
            {
                _releaseSince = -1f;
                if (!_engaged) Engage();
                Hold();
                return;
            }
            if (!_engaged) return;
            // The key or button that closed the window must be up again, or the game would see it as pressed.
            if (_releaseSince < 0f)
            {
                _releaseSince = Time.unscaledTime;
                Hold();
                return;
            }
            if (Input.anyKey && Time.unscaledTime - _releaseSince < ReleaseTimeout)
            {
                Hold();
                return;
            }
            Release();
        }

        private void Engage()
        {
            _engaged = true;
            _pointerWasVisible = Cursor.visible;
            _pointerLock = Cursor.lockState;
            Holding = true;
            _nextDevicePoll = 0f;
        }

        private void Hold()
        {
            // Set again whenever the game turned it back on (it does when its window gets the focus).
            if (InputManager.IsSetup && InputManager.Enabled) InputManager.Enabled = false;
            HoldMenuMouse();
            if (!Cursor.visible) Cursor.visible = true;
            if (Cursor.lockState == CursorLockMode.Locked) Cursor.lockState = CursorLockMode.None;
            PollDevices();
        }

        /// <summary>The game's menus read the mouse directly, not through the switch above.</summary>
        private void HoldMenuMouse()
        {
            EventSystem? events = EventSystem.current;
            InControlInputModule? module = events == null ? null : events.currentInputModule as InControlInputModule;
            if (module == null || ReferenceEquals(module, _module)) return;
            RestoreMenuMouse();
            _module = module;
            _moduleMouse = module.allowMouseInput;
            module.allowMouseInput = false;
        }

        private void RestoreMenuMouse()
        {
            if (_module != null) _module.allowMouseInput = _moduleMouse;
            _module = null;
        }

        /// <summary>
        /// With its input off, InControl stops noticing controllers that connect or disconnect. Someone
        /// adjusting effects may well turn the controller on now, so this part is kept going.
        /// </summary>
        private void PollDevices()
        {
            if (Time.unscaledTime < _nextDevicePoll || !Application.isFocused || !InputManager.IsSetup) return;
            _nextDevicePoll = Time.unscaledTime + DevicePollSeconds;
            if (!_updateDevicesResolved)
            {
                _updateDevicesResolved = true;
                MethodInfo? method = AccessTools.Method(typeof(InputManager), "UpdateDeviceManagers", new[] { typeof(float) });
                if (method != null) _updateDevices = (Action<float>)Delegate.CreateDelegate(typeof(Action<float>), method);
            }
            if (_updateDevices != null) _updateDevices(0f);
        }

        /// <summary>Gives the input back at once. Safe to call at any time.</summary>
        public void Release()
        {
            if (!_engaged) return;
            _engaged = false;
            _releaseSince = -1f;
            Holding = false;
            try
            {
                RestoreMenuMouse();
            }
            finally
            {
                // Without the focus the game keeps its input off, and turns it on when the focus returns.
                if (InputManager.IsSetup && Application.isFocused) InputManager.Enabled = true;
                Cursor.visible = _pointerWasVisible;
                Cursor.lockState = _pointerLock;
            }
        }
    }

    /// <summary>The game hides the pointer every frame while a controller is in use; not while the settings window is open.</summary>
    [HarmonyPatch(typeof(RCGInput), nameof(RCGInput.SetCursorVisible))]
    internal static class PointerPatch
    {
        private static void Prefix(ref bool visible)
        {
            if (InputGuard.Holding) visible = true;
        }
    }
}
