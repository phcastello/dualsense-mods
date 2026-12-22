using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DualSenseHaptics.Core;
using InControl;
using Steamworks;

namespace NineSolsDualSense
{
    /// <summary>
    /// The only file that touches Steamworks. It uses the Steam session the game already opened:
    /// it never initialises or shuts down the Steam API and never pumps its callbacks. It only
    /// turns on the Steam Input interface (which the game leaves off) to reach the lightbar and
    /// the adaptive triggers of the controller Steam is already driving.
    ///
    /// Every Steamworks call sits in a method marked NoInlining and is reached through a
    /// try/catch, so a different Steamworks.NET build makes the feature unavailable instead of
    /// breaking the plugin.
    /// </summary>
    internal sealed class SteamInputBridge
    {
        // ISteamInput vtable: SetDualSenseTriggerEffect was appended as the 48th method (index 47)
        // in Steamworks SDK 1.55 without changing the interface name "SteamInput006". The game's
        // steam_api64.dll (SDK 1.53a) has no flat export for it, so it is reached through the
        // interface the running Steam client hands out.
        private const int TriggerEffectSlot = 47;
        private const string InterfaceVersion = "SteamInput006";
        private const int ParamSize = 120;       // sizeof(ScePadTriggerEffectParam)
        private const int CommandSize = 56;      // sizeof(ScePadTriggerEffectCommand)
        private const int ModeOff = 0;
        private const int ModeFeedback = 1;

        private const int TypePs4 = 5;           // k_ESteamInputType_PS4Controller
        private const int TypePs5 = 13;          // k_ESteamInputType_PS5Controller

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SetTriggerEffectFn(IntPtr self, ulong inputHandle, IntPtr param);

        private readonly InputHandle_t[] _handles = new InputHandle_t[16];
        private string _choice = "";

        private bool _enabled = true;
        private bool _initOk;
        private bool _failed;
        private int _initAttempts;
        private double _nextInitAt;
        private double _nextRefreshAt;
        private bool _refreshNow = true;

        private ulong _handle;
        private int _handleType;
        private bool _ledOverridden;
        private bool _vibrating;

        private bool _triggerResolved;
        private bool _triggerAllowed = true;
        private SetTriggerEffectFn? _trigger;
        private IntPtr _iface = IntPtr.Zero;
        private IntPtr _param = IntPtr.Zero;
        private bool _leftActive, _rightActive;
        private string _triggerNote = "not resolved yet";

        /// <summary>Master switch from the config. Turning it off restores everything first.</summary>
        public bool Enabled
        {
            get { return _enabled; }
            set
            {
                if (_enabled && !value) ReleaseAll();
                _enabled = value;
            }
        }

        public bool TriggerAllowed
        {
            get { return _triggerAllowed; }
            set
            {
                if (_triggerAllowed && !value)
                {
                    ClearTrigger(TriggerSide.Left);
                    ClearTrigger(TriggerSide.Right);
                }
                _triggerAllowed = value;
            }
        }

        /// <summary>Lightbar and triggers can be attempted (now or as soon as Steam answers).</summary>
        public bool Usable { get { return _enabled && !_failed; } }

        public bool HasController { get { return _handle != 0UL; } }

        public bool IsDualSense { get { return _handle != 0UL && _handleType == TypePs5; } }

        /// <summary>Short status for the demo panel and the log. No identifiers.</summary>
        public string Status
        {
            get
            {
                if (!_enabled) return "off (config)";
                if (_failed) return "unavailable";
                if (!_initOk) return _initAttempts == 0 ? "not started yet (starts when a controller is seen)" : "waiting for Steam";
                if (_handle == 0UL) return "no PlayStation controller reported by Steam Input";
                return (_handleType == TypePs5 ? "DualSense" : "DualShock 4") + " via Steam Input";
            }
        }

        public string TriggerStatus
        {
            get
            {
                if (!_enabled) return "off (config)";
                if (!_triggerAllowed) return "off (config)";
                if (_failed) return "unavailable";
                if (!_initOk) return "waiting for Steam";
                if (_handle == 0UL) return "no controller yet";
                if (_handleType != TypePs5) return "needs a DualSense";
                return _triggerNote;
            }
        }

        /// <summary>The set of controllers changed: look again on the next tick.</summary>
        public void RequestRefresh()
        {
            _refreshNow = true;
        }

        /// <summary>Call once per frame. Cheap: it talks to Steam about twice a second.</summary>
        public void Tick(double now)
        {
            if (!_enabled || _failed) return;
            if (!_initOk)
            {
                // Start as soon as the game sees a controller, so the status is known before the
                // first effect needs it. Limited to one attempt every few seconds.
                GameRumble? rumble = Mod.Rumble;
                if (rumble != null && rumble.HasDevice) Ready(now);
                return;
            }
            if (!_refreshNow && now < _nextRefreshAt) return;
            _refreshNow = false;
            _nextRefreshAt = now + 0.5;
            try
            {
                if (!SteamAlive()) return;
                RefreshCore();
            }
            catch (Exception ex)
            {
                Fail("steam:refresh", ex);
            }
        }

        // ------------------------------------------------------------------ lightbar

        public OutputStatus SetLed(byte r, byte g, byte b, double now)
        {
            if (!Ready(now)) return _failed || !_enabled ? OutputStatus.Unsupported : OutputStatus.Unavailable;
            if (_handle == 0UL) return OutputStatus.Unavailable;
            try
            {
                SetLedCore(_handle, r, g, b, false);
                _ledOverridden = true;
                return OutputStatus.Sent;
            }
            catch (Exception ex)
            {
                Fail("steam:led", ex);
                return OutputStatus.Failed;
            }
        }

        /// <summary>Gives the lightbar back to the colour the user chose in Steam.</summary>
        public OutputStatus RestoreLed()
        {
            if (!_ledOverridden) return OutputStatus.Sent;
            _ledOverridden = false;
            if (!_initOk || _handle == 0UL) return OutputStatus.Unavailable;
            try
            {
                if (!SteamAlive()) return OutputStatus.Unavailable;
                SetLedCore(_handle, 0, 0, 0, true);
                return OutputStatus.Sent;
            }
            catch (Exception ex)
            {
                Fail("steam:led-restore", ex);
                return OutputStatus.Failed;
            }
        }

        // ------------------------------------------------------------------ rumble (optional backend)

        public OutputStatus Vibrate(float low, float high, double now)
        {
            bool zero = low <= 0f && high <= 0f;
            if (zero && (!_initOk || _handle == 0UL)) return OutputStatus.Unavailable;
            if (!Ready(now)) return _failed || !_enabled ? OutputStatus.Unsupported : OutputStatus.Unavailable;
            if (_handle == 0UL) return OutputStatus.Unavailable;
            try
            {
                VibrateCore(_handle, ToUShort(low), ToUShort(high));
                _vibrating = !zero;
                return OutputStatus.Sent;
            }
            catch (Exception ex)
            {
                Fail("steam:rumble", ex);
                return OutputStatus.Failed;
            }
        }

        // ------------------------------------------------------------------ adaptive triggers

        /// <param name="position">0..9, where the resistance begins.</param>
        /// <param name="strength">1..8.</param>
        public OutputStatus SetTriggerFeedback(TriggerSide side, int position, int strength, double now)
        {
            if (!_triggerAllowed) return OutputStatus.Unsupported;
            if (!Ready(now)) return _failed || !_enabled ? OutputStatus.Unsupported : OutputStatus.Unavailable;
            if (_handle == 0UL) return OutputStatus.Unavailable;
            if (_handleType != TypePs5) return OutputStatus.Unsupported;
            if (!ResolveTrigger()) return OutputStatus.Unsupported;
            try
            {
                if (position < 0) position = 0;
                if (position > 9) position = 9;
                if (strength < 1) strength = 1;
                if (strength > 8) strength = 8;
                SendTrigger(_handle, side, ModeFeedback, (byte)position, (byte)strength);
                if (side == TriggerSide.Left) _leftActive = true; else _rightActive = true;
                return OutputStatus.Sent;
            }
            catch (Exception ex)
            {
                DisableTrigger("call failed: " + ex.GetType().Name);
                Mod.Report("steam:trigger", ex);
                return OutputStatus.Failed;
            }
        }

        public OutputStatus ClearTrigger(TriggerSide side)
        {
            bool active = side == TriggerSide.Left ? _leftActive : _rightActive;
            if (!active) return OutputStatus.Sent;
            if (side == TriggerSide.Left) _leftActive = false; else _rightActive = false;
            if (_trigger == null || !_initOk || _handle == 0UL) return OutputStatus.Unavailable;
            try
            {
                if (!SteamAlive()) return OutputStatus.Unavailable;
                SendTrigger(_handle, side, ModeOff, 0, 0);
                return OutputStatus.Sent;
            }
            catch (Exception ex)
            {
                DisableTrigger("call failed: " + ex.GetType().Name);
                Mod.Report("steam:trigger-off", ex);
                return OutputStatus.Failed;
            }
        }

        /// <summary>Restores the lightbar and releases both triggers. Safe to call at any time.</summary>
        public void ReleaseAll()
        {
            ClearTrigger(TriggerSide.Left);
            ClearTrigger(TriggerSide.Right);
            RestoreLed();
            StopVibration();
        }

        /// <summary>Stops a vibration started through Steam Input (only the optional backend starts one).</summary>
        private void StopVibration()
        {
            if (!_vibrating) return;
            _vibrating = false;
            if (!_initOk || _handle == 0UL) return;
            try
            {
                if (SteamAlive()) VibrateCore(_handle, 0, 0);
            }
            catch (Exception ex)
            {
                Mod.Report("steam:rumble-stop", ex);
            }
        }

        /// <summary>Frees the small native buffer. The Steam Input interface is left running: the session belongs to the game.</summary>
        public void Dispose()
        {
            if (_param != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_param);
                _param = IntPtr.Zero;
            }
            _trigger = null;
        }

        // ------------------------------------------------------------------ internals

        private bool Ready(double now)
        {
            if (!_enabled || _failed) return false;
            if (_initOk) return true;
            if (now < _nextInitAt) return false;
            _nextInitAt = now + 3.0;
            try
            {
                if (!SteamAlive()) return false;      // Steam is not up (yet); try again later
                _initAttempts++;
                if (InitCore())
                {
                    _initOk = true;
                    _refreshNow = true;
                    Mod.State("steam-input", "interface started (explicit RunFrame)");
                    RefreshCore();
                    return true;
                }
                if (_initAttempts >= 3)
                {
                    _failed = true;
                    Mod.State("steam-input", "ISteamInput::Init returned false; lightbar and triggers are unavailable");
                }
                return false;
            }
            catch (Exception ex)
            {
                Fail("steam:init", ex);
                return false;
            }
        }

        private void Fail(string where, Exception ex)
        {
            _failed = true;
            _handle = 0UL;
            _vibrating = false;
            _ledOverridden = false;
            _leftActive = false;
            _rightActive = false;
            Mod.Report(where, ex);
        }

        private void DisableTrigger(string why)
        {
            _trigger = null;
            _triggerResolved = true;
            _leftActive = false;
            _rightActive = false;
            _triggerNote = "unavailable (" + why + ")";
            Mod.State("trigger-effect", _triggerNote);
        }

        private void SetHandle(ulong handle, int type)
        {
            if (handle == _handle) return;
            // Another controller (or none). Give the previous one back first: Steam keeps a handle
            // valid across reconnects, so an override left on it would stay until the game exits.
            ulong old = _handle;
            if (old != 0UL && (_ledOverridden || _leftActive || _rightActive || _vibrating))
            {
                try
                {
                    if (_ledOverridden) SetLedCore(old, 0, 0, 0, true);
                    if (_leftActive) SendTrigger(old, TriggerSide.Left, ModeOff, 0, 0);
                    if (_rightActive) SendTrigger(old, TriggerSide.Right, ModeOff, 0, 0);
                    if (_vibrating) VibrateCore(old, 0, 0);
                    Mod.State("steam-input", "previous controller released");
                }
                catch (Exception ex)
                {
                    Mod.Report("steam:release-previous", ex);
                }
            }
            _vibrating = false;
            _handle = handle;
            _handleType = type;
            _ledOverridden = false;
            _leftActive = false;
            _rightActive = false;
            Mod.State("steam-input", handle == 0UL ? "no PlayStation controller" : (type == TypePs5 ? "DualSense found" : "DualShock 4 found"));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool SteamAlive()
        {
            // Never SteamManager.Initialized: that getter can create a SteamManager.
            return CallbackDispatcher.IsInitialized;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool InitCore()
        {
            // true = we call RunFrame ourselves; the game's own SteamAPI.RunCallbacks stays untouched.
            return SteamInput.Init(true);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void RefreshCore()
        {
            SteamInput.RunFrame();

            ulong found = 0UL;
            int type = 0;

            // Preferred: the exact controller behind the XInput slot the game is reading.
            bool slotKnown = false;
            GameRumble? rumble = Mod.Rumble;
            int gameSlot = XInputSlot(rumble == null ? null : rumble.CurrentDevice);
            if (gameSlot >= 0)
            {
                InputHandle_t h = SteamInput.GetControllerForGamepadIndex(gameSlot);
                int t = TypeOf(h);
                // Steam knows which controller sits behind that slot. If it is not a PlayStation
                // one, the player is using something else: leave every other controller alone.
                slotKnown = h.m_InputHandle != 0UL;
                if (t == TypePs5 || t == TypePs4)
                {
                    found = h.m_InputHandle;
                    type = t;
                }
            }

            // Otherwise Steam does not say who is behind the device the game reads. A PlayStation
            // controller is accepted only when it is the only controller Steam reports at all, or the
            // only one it places in that very slot: a controller nobody is playing with stays alone.
            string how = found != 0UL ? "slot" : slotKnown ? "none (another kind of controller in that slot)" : "none";
            if (found == 0UL && !slotKnown)
            {
                int n = SteamInput.GetConnectedControllers(_handles);
                int count = 0;
                for (int i = 0; i < n && i < _handles.Length; i++)
                {
                    int t = TypeOf(_handles[i]);
                    if (t == TypePs5 || t == TypePs4)
                    {
                        int slot = gameSlot < 0 ? -1 : SteamInput.GetGamepadIndexForController(_handles[i]);
                        bool sameSlot = gameSlot >= 0 && slot == gameSlot;
                        if (!sameSlot && (slot >= 0 || n != 1)) continue;
                        how = sameSlot ? "same slot" : "only controller";
                        count++;
                        found = _handles[i].m_InputHandle;
                        type = t;
                    }
                }
                if (count != 1)
                {
                    found = 0UL;
                    type = 0;
                    how = "none";
                }
            }

            // Written only when it changes: it tells why the light and the triggers do or do not answer.
            string choice = "controller chosen by: " + how + "; game slot: " + (gameSlot < 0 ? "unknown" : gameSlot.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (choice != _choice)
            {
                _choice = choice;
                Mod.State("steam-input", choice);
            }
            SetHandle(found, type);
            // Known before the first use, so the panel can tell whether the triggers will answer.
            if (_triggerAllowed && IsDualSense && !_triggerResolved) ResolveTrigger();
        }

        /// <summary>XInput slot (0 to 3) of the device the game reads, or -1 when it is not an XInput one.</summary>
        private static int XInputSlot(InputDevice? device)
        {
            XInputDevice? managed = device as XInputDevice;
            if (managed != null) return managed.DeviceIndex;
            // This game reads controllers through InControl's native library, which gives the slot
            // only as text and counts from 1: "XInput::1" is slot 0.
            const string Prefix = "XInput::";
            NativeInputDevice? native = device as NativeInputDevice;
            if (native == null || native.Info.driverType != InputDeviceDriverType.XInput) return -1;
            string? location = native.Info.location;
            int number;
            if (location == null || !location.StartsWith(Prefix, StringComparison.Ordinal)) return -1;
            if (!int.TryParse(location.Substring(Prefix.Length), out number) || number < 1 || number > 4) return -1;
            return number - 1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int TypeOf(InputHandle_t handle)
        {
            if (handle.m_InputHandle == 0UL) return 0;
            return (int)SteamInput.GetInputTypeForHandle(handle);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SetLedCore(ulong handle, byte r, byte g, byte b, bool restoreUserDefault)
        {
            // Flags: 0 = set colour, 1 = restore the user's default.
            SteamInput.SetLEDColor(new InputHandle_t(handle), r, g, b, restoreUserDefault ? 1u : 0u);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void VibrateCore(ulong handle, ushort low, ushort high)
        {
            SteamInput.TriggerVibration(new InputHandle_t(handle), low, high);
        }

        private static ushort ToUShort(float v)
        {
            if (float.IsNaN(v) || v <= 0f) return 0;
            if (v >= 1f) return ushort.MaxValue;
            return (ushort)(v * 65535f);
        }

        // ---- trigger effect through the interface vtable

        private bool ResolveTrigger()
        {
            if (_triggerResolved) return _trigger != null;
            _triggerResolved = true;
            try
            {
                if (IntPtr.Size != 8)
                {
                    _triggerNote = "unavailable (not a 64-bit process)";
                    return false;
                }
                IntPtr iface = GetInterfaceCore();
                if (iface == IntPtr.Zero)
                {
                    _triggerNote = "unavailable (Steam did not return " + InterfaceVersion + ")";
                    return false;
                }
                IntPtr vtable = Marshal.ReadIntPtr(iface);
                if (vtable == IntPtr.Zero)
                {
                    _triggerNote = "unavailable (empty interface)";
                    return false;
                }
                IntPtr previous = Marshal.ReadIntPtr(vtable, (TriggerEffectSlot - 1) * IntPtr.Size);
                IntPtr target = Marshal.ReadIntPtr(vtable, TriggerEffectSlot * IntPtr.Size);
                string? problem = NativeGuard.CheckSameCode(previous, target);
                if (problem != null)
                {
                    _triggerNote = "unavailable (" + problem + ")";
                    return false;
                }
                _param = Marshal.AllocHGlobal(ParamSize);
                _iface = iface;
                _trigger = (SetTriggerEffectFn)Marshal.GetDelegateForFunctionPointer(target, typeof(SetTriggerEffectFn));
                _triggerNote = "available (ISteamInput slot " + TriggerEffectSlot + ")";
                return true;
            }
            catch (Exception ex)
            {
                _trigger = null;
                _triggerNote = "unavailable (" + ex.GetType().Name + ")";
                Mod.Report("steam:trigger-resolve", ex);
                return false;
            }
            finally
            {
                Mod.State("trigger-effect", _triggerNote);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IntPtr GetInterfaceCore()
        {
            return SteamClient.GetISteamInput(SteamAPI.GetHSteamUser(), SteamAPI.GetHSteamPipe(), InterfaceVersion);
        }

        private void SendTrigger(ulong handle, TriggerSide side, int mode, byte p0, byte p1)
        {
            SetTriggerEffectFn? fn = _trigger;
            if (fn == null || _param == IntPtr.Zero || _iface == IntPtr.Zero || handle == 0UL) return;
            for (int i = 0; i < ParamSize; i += 8) Marshal.WriteInt64(_param, i, 0L);
            int index = side == TriggerSide.Left ? 0 : 1;
            int command = 8 + CommandSize * index;
            Marshal.WriteByte(_param, 0, (byte)(side == TriggerSide.Left ? 0x01 : 0x02));   // triggerMask
            Marshal.WriteInt32(_param, command, mode);                                       // command[index].mode
            Marshal.WriteByte(_param, command + 8, p0);                                      // feedback.position
            Marshal.WriteByte(_param, command + 9, p1);                                      // feedback.strength
            fn(_iface, handle, _param);
        }
    }

    /// <summary>Sanity checks before calling a function pointer read from a foreign vtable.</summary>
    internal static class NativeGuard
    {
        private const uint FromAddress = 0x00000004;
        private const uint UnchangedRefCount = 0x00000002;
        private const uint MemCommit = 0x1000;
        private const uint ExecuteMask = 0x10 | 0x20 | 0x40 | 0x80;

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryBasicInformation
        {
            public IntPtr BaseAddress;
            public IntPtr AllocationBase;
            public uint AllocationProtect;
            public uint Alignment1;
            public IntPtr RegionSize;
            public uint State;
            public uint Protect;
            public uint Type;
            public uint Alignment2;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetModuleHandleExW(uint flags, IntPtr address, out IntPtr module);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr VirtualQuery(IntPtr address, out MemoryBasicInformation info, IntPtr length);

        /// <summary>
        /// Null when <paramref name="candidate"/> is committed, executable code in the same module
        /// as <paramref name="known"/>; otherwise the reason it was rejected.
        /// </summary>
        public static string? CheckSameCode(IntPtr known, IntPtr candidate)
        {
            if (known == IntPtr.Zero || candidate == IntPtr.Zero) return "missing entry";
            if (known == candidate) return "duplicate entry";
            IntPtr moduleKnown, moduleCandidate;
            if (!GetModuleHandleExW(FromAddress | UnchangedRefCount, known, out moduleKnown)) return "known entry is not in a module";
            if (!GetModuleHandleExW(FromAddress | UnchangedRefCount, candidate, out moduleCandidate)) return "entry is not in a module";
            if (moduleKnown == IntPtr.Zero || moduleKnown != moduleCandidate) return "entry is in another module";
            MemoryBasicInformation info;
            IntPtr size = (IntPtr)Marshal.SizeOf(typeof(MemoryBasicInformation));
            if (VirtualQuery(candidate, out info, size) == IntPtr.Zero) return "entry cannot be queried";
            if (info.State != MemCommit) return "entry is not committed memory";
            if ((info.Protect & ExecuteMask) == 0) return "entry is not executable code";
            return null;
        }
    }
}
