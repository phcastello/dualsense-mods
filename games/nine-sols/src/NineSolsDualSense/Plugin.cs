using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using BepInEx;
using DualSenseHaptics.Core;
using HarmonyLib;
using InControl;
using UnityEngine;

namespace NineSolsDualSense
{
    /// <summary>
    /// Monotonic real time: effects keep their length during hit-stop, slow motion and pause.
    /// A stopwatch, not Unity's clock: the plugin starts before the engine's first scene, and
    /// Unity's "real time since start-up" jumps backwards when that scene loads.
    /// </summary>
    internal sealed class UnityClock : IHapticClock
    {
        private readonly System.Diagnostics.Stopwatch _watch = System.Diagnostics.Stopwatch.StartNew();

        public double Now { get { return _watch.Elapsed.TotalSeconds; } }
    }

    [BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    public sealed class Plugin : BaseUnityPlugin
    {
        private static readonly Type[] PatchTypes =
        {
            typeof(BinderVibratePatch),
            typeof(XInputVibratePatch),
            typeof(NativeVibratePatch),
            typeof(AccurateParryPatch),
            typeof(NonAccurateParryPatch),
            typeof(ReceiveDamagePatch),
            typeof(ReceiveDotDamagePatch),
            typeof(DeadStateEnterPatch),
            typeof(DeadStateExitPatch),
            typeof(TalismanDetonationPatch),
            typeof(TalismanAttackPatch),
            typeof(TalismanExplodeEnterPatch),
            typeof(TalismanRecoveryPatch),
            typeof(PointerPatch),
        };

        private readonly UnityClock _clock = new UnityClock();
        private readonly GameRumble _rumble = new GameRumble();
        private readonly ChargeTracker _charge = new ChargeTracker();

        private Harmony? _harmony;
        private ModConfig? _config;
        private SteamInputBridge? _steam;
        private GameOutput? _output;
        private JsonlHapticLog? _log;
        private HapticEngine? _engine;
        private HapticDemo? _demo;
        private SettingsPanel? _panel;
        private readonly InputGuard _guard = new InputGuard();

        private bool _toldSuspended;
        private SuspendReason _toldReason;
        private bool _hadHealth;
        private float _lastHealth = -1f, _lastMax = -1f, _nextHealthAt;
        private bool _wasInLevel;
        private bool _shutDown;
        private bool _quitting;
        private bool _deviceEvents;
        private bool _deviceEventsFailed;
        private bool _quitEvent;
        private float _nextLogFlush;
        private string _patchSummary = "";
        private string _lastDeviceKind = "";

        private void Awake()
        {
            Mod.Log = Logger;
            try
            {
                // Two separate things destroy a plugin in this game:
                //  - the first scene load unloads BepInEx's object unless it is hidden from the scene
                //    system (seen in a real run: the mod was gone a moment after loading);
                //  - returning to the title screen destroys every object the game does not know about.
                gameObject.hideFlags = HideFlags.HideAndDontSave;
                RCGLifeCycle.DontDestroyForever(gameObject);
            }
            catch (Exception ex)
            {
                Logger.LogWarning("Could not register with the game's life cycle: " + ex.Message);
            }

            try
            {
                Initialise();
                Logger.LogInfo(MyPluginInfo.PLUGIN_NAME + " " + MyPluginInfo.PLUGIN_VERSION + " loaded. Hooks: " + _patchSummary);
            }
            catch (Exception ex)
            {
                // Whatever happens here, the game starts normally without the mod.
                Logger.LogError("Start-up failed; the mod stays inactive. " + ex);
                TearDown(SuspendReason.Disabled);
            }
        }

        private void Initialise()
        {
            _config = new ModConfig(Config);
            Mod.Config = _config;
            Mod.Rumble = _rumble;

            _steam = CreateSteamBridge();
            _output = new GameOutput(_clock, _rumble, _steam);

            HapticSettings settings = new HapticSettings();
            _config.ApplyTo(settings);
            _log = _config.LogEnabled.Value ? OpenLog() : null;
            _engine = new HapticEngine(_clock, _output, settings, _log);
            Mod.Engine = _engine;
            _demo = new HapticDemo(_engine, _clock);
            _panel = new SettingsPanel(_demo, _engine, _rumble, _steam, _charge, _config);

            ApplyRuntimeConfig();
            ApplyPatches();

            FollowInputManager();

            Application.quitting += OnQuitting;
            _quitEvent = true;

            _engine.WriteSessionHeader(
                "NineSols",
                MyPluginInfo.PLUGIN_VERSION,
                "game=" + Application.version + ";unity=" + Application.unityVersion + ";hooks=" + _patchSummary);
        }

        /// <summary>InControl forgets every listener when it resets, so this is asked for again when it comes back.</summary>
        private void FollowInputManager()
        {
            if (_deviceEvents || _deviceEventsFailed) return;
            try
            {
                InputManager.OnDeviceAttached += OnDevicesChanged;
                InputManager.OnDeviceDetached += OnDevicesChanged;
                InputManager.OnReset += OnInputReset;
                _deviceEvents = true;
            }
            catch (Exception ex)
            {
                _deviceEventsFailed = true;
                Mod.Report("init:device-events", ex);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static SteamInputBridge? CreateSteamBridge()
        {
            try
            {
                return new SteamInputBridge();
            }
            catch (Exception ex)
            {
                Mod.Report("init:steam-bridge", ex);
                return null;
            }
        }

        private void ApplyPatches()
        {
            _harmony = new Harmony(MyPluginInfo.PLUGIN_GUID);
            List<string> ok = new List<string>();
            List<string> failed = new List<string>();
            foreach (Type type in PatchTypes)
            {
                string name = type.Name.Replace("Patch", "");
                try
                {
                    _harmony.CreateClassProcessor(type).Patch();
                    ok.Add(name);
                }
                catch (Exception ex)
                {
                    failed.Add(name);
                    Exception root = ex.InnerException ?? ex;
                    Logger.LogWarning("Hook " + name + " is not available in this game version: " + root.GetType().Name + ": " + root.Message);
                }
            }
            _patchSummary = string.Join(",", ok.ToArray());
            if (failed.Count > 0) _patchSummary += ";missing=" + string.Join(",", failed.ToArray());
        }

        private JsonlHapticLog? OpenLog()
        {
            try
            {
                string folder = LogFolder;
                Directory.CreateDirectory(folder);
                PruneLogs(folder, _config == null ? 5 : _config.LogKeepFiles.Value);
                string name = "haptics-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".jsonl";
                long maxChars = (_config == null ? 8L : _config.LogMaxMegabytes.Value) * 1024L * 1024L;
                return JsonlHapticLog.TryCreateFile(Path.Combine(folder, name), maxChars);
            }
            catch (Exception ex)
            {
                Logger.LogWarning("Event log disabled: " + ex.Message);
                return null;
            }
        }

        /// <summary>Folder of the event logs: next to BepInEx's own log, inside the game or profile folder.</summary>
        internal static string LogFolder
        {
            get { return Path.Combine(Paths.BepInExRootPath, "NineSolsDualSense"); }
        }

        private static void PruneLogs(string folder, int keep)
        {
            try
            {
                string[] files = Directory.GetFiles(folder, "haptics-*.jsonl");
                Array.Sort(files, StringComparer.Ordinal);      // the name carries the date: oldest first
                for (int i = 0; i < files.Length - (keep - 1); i++) File.Delete(files[i]);
            }
            catch (Exception)
            {
                // Old logs staying behind is harmless.
            }
        }

        // ------------------------------------------------------------------ frame

        private void Update()
        {
            HapticEngine? engine = _engine;
            bool alive = engine != null && !engine.IsDisposed;
            try
            {
                // First and on its own: whatever fails below, the game gets its input back.
                _guard.Tick(alive && _panel != null && _panel.Visible);
            }
            catch (Exception ex)
            {
                Mod.Report("input-guard", ex);
            }
            if (engine == null || !alive) return;
            try
            {
                Frame(engine);
            }
            catch (Exception ex)
            {
                Mod.Report("update", ex);
            }
        }

        private void LateUpdate()
        {
            // A second service point per frame: an effect requested during the game's own Update
            // reaches the controller in the same frame.
            HapticEngine? engine = _engine;
            if (engine == null || engine.IsDisposed) return;
            try
            {
                engine.Tick();
            }
            catch (Exception ex)
            {
                Mod.Report("late-update", ex);
            }
        }

        private void Frame(HapticEngine engine)
        {
            if (!_deviceEvents && InputManager.IsSetup) FollowInputManager();

            ModConfig config = _config!;
            config.SaveChanges(false);
            config.PollFile(Time.unscaledTime);
            if (config.Dirty)
            {
                config.ApplyTo(engine.Settings);
                ApplyRuntimeConfig();
            }

            UpdateSuspension(engine);
            PollGame();

            SettingsPanel? panel = _panel;
            if (panel != null) panel.HandleKeys();
            HapticDemo? demo = _demo;
            if (demo != null) demo.Tick();

            // A demonstration that just ended (or a panel just closed) while the game is paused:
            // go back to silence before the engine advances, so no real effect shows for a frame.
            // It only speaks to the engine when something changed. The opposite too: one just asked
            // for in pause has woken the engine here, and starts before anything else can be felt.
            UpdateSuspension(engine);
            if (panel != null) panel.StartPending();

            engine.Tick();

            SteamInputBridge? steam = _steam;
            if (steam != null) steam.Tick(_clock.Now);

            // Nothing may stay only in memory for long: the log is what explains a problem afterwards.
            if (_log != null && Time.unscaledTime >= _nextLogFlush)
            {
                _nextLogFlush = Time.unscaledTime + 1f;
                _log.Flush();
            }
        }

        private void ApplyRuntimeConfig()
        {
            ModConfig? config = _config;
            if (config == null) return;
            if (_output != null) _output.Backend = config.Backend.Value;
            if (_steam != null)
            {
                // The master switch covers Steam Input too: off = nothing of the mod talks to Steam.
                _steam.Enabled = config.Enabled.Value && config.SteamInputEnabled.Value;
                _steam.TriggerAllowed = config.TriggerEffects.Value;
            }
        }

        /// <summary>Decides whether the engine must be silent right now, and tells it only when that changes.</summary>
        private void UpdateSuspension(HapticEngine engine)
        {
            SuspendReason reason;
            bool suspend = WantSuspend(out reason);
            if (suspend)
            {
                if (!_toldSuspended || _toldReason != reason || !engine.IsSuspended)
                {
                    _toldSuspended = true;
                    _toldReason = reason;
                    Mod.Submit(HapticEvent.Suspend(reason));
                    _charge.Reset();
                    // The talisman tracker is NOT reset: it keeps following the game while the engine
                    // is silent, so an explosion that already happened is not prepared again on return.
                }
            }
            else if (_toldSuspended || engine.IsSuspended)
            {
                _toldSuspended = false;
                // Recompute from the game's current state; nothing that happened meanwhile is replayed.
                Mod.Submit(GameState.ResumeEvent());
                if (_steam != null) _steam.RequestRefresh();
            }

            string kind = _rumble.DeviceKind;
            if (kind != _lastDeviceKind)
            {
                _lastDeviceKind = kind;
                Mod.State("controller", kind);
                if (_steam != null) _steam.RequestRefresh();
            }
        }

        private bool WantSuspend(out SuspendReason reason)
        {
            ModConfig? config = _config;
            if (config == null || !config.Enabled.Value)
            {
                reason = SuspendReason.Disabled;
                return true;
            }
            if (!Application.isFocused)
            {
                reason = SuspendReason.FocusLost;
                return true;
            }
            if (!_rumble.HasDevice)
            {
                reason = SuspendReason.Disconnected;
                return true;
            }
            if (GameState.InTransition)
            {
                reason = SuspendReason.SceneChange;
                return true;
            }
            // The demonstration is meant to be used from a menu, so it keeps the engine awake while
            // paused. Only a demonstration does: an open panel alone leaves real effects cleared in pause.
            bool demoBusy = _panel != null && _panel.NeedsEngine;
            if (!demoBusy && GameState.Paused)
            {
                reason = SuspendReason.Paused;
                return true;
            }
            reason = SuspendReason.Unknown;
            return false;
        }

        private void PollGame()
        {
            bool inLevel = GameState.InLevel;
            if (!inLevel && _wasInLevel)
            {
                CombatEvents.ResetSession();
                _charge.Reset();
                TalismanTracker.Reset();
            }
            _wasInLevel = inLevel;

            try { CombatEvents.PollParryPress(); } catch (Exception ex) { Mod.Report("poll:parry-press", ex); }
            try { CombatEvents.FlushDot(); } catch (Exception ex) { Mod.Report("poll:dot", ex); }
            try { CombatEvents.CheckRevive(); } catch (Exception ex) { Mod.Report("poll:revive", ex); }
            try { PollHealth(); } catch (Exception ex) { Mod.Report("poll:health", ex); }
            try { _charge.Tick(); } catch (Exception ex) { Mod.Report("poll:charge", ex); }
            try { TalismanTracker.Tick(); } catch (Exception ex) { Mod.Report("poll:talisman", ex); }
        }

        private void PollHealth()
        {
            float current, max;
            if (GameState.TryGetHealth(out current, out max))
            {
                // Zero while alive means the value is not initialised yet (or the death hook is about to fire).
                if (current <= 0f && !GameState.PlayerIsDead) return;
                float now = Time.unscaledTime;
                if (current != _lastHealth || max != _lastMax || now >= _nextHealthAt)
                {
                    _lastHealth = current;
                    _lastMax = max;
                    _nextHealthAt = now + 1f;
                    _hadHealth = true;
                    Mod.Submit(HapticEvent.Health(current, max));
                }
            }
            else if (_hadHealth && GameState.Player == null && !GameState.InTransition)
            {
                // Back at the title screen: there is no health any more, so nothing to warn about.
                _hadHealth = false;
                _lastHealth = -1f;
                _lastMax = -1f;
                Mod.Submit(HapticEvent.HealthUnknown());
            }
        }

        private void OnDevicesChanged(InputDevice device)
        {
            SteamInputBridge? steam = _steam;
            if (steam != null) steam.RequestRefresh();
        }

        /// <summary>
        /// InControl is about to drop its devices (the game is closing, or input restarts). The motors
        /// are stopped now, while there is still a device to tell. Must not throw into the game's reset.
        /// </summary>
        private void OnInputReset()
        {
            _deviceEvents = false;
            GameRumble.FlushNow = true;
            try
            {
                Mod.Submit(HapticEvent.Suspend(SuspendReason.Disconnected));
            }
            finally
            {
                GameRumble.FlushNow = false;
            }
        }

        private void OnGUI()
        {
            SettingsPanel? panel = _panel;
            if (panel == null || !panel.Visible) return;
            try
            {
                panel.Draw();
            }
            catch (Exception ex)
            {
                Mod.Report("panel", ex);
            }
        }

        // ------------------------------------------------------------------ end of life

        private void OnApplicationQuit()
        {
            _quitting = true;
            TearDown(SuspendReason.Quit);
        }

        /// <summary>Second route for the same moment: Unity raises this even when the message above is not delivered.</summary>
        private void OnQuitting()
        {
            _quitting = true;
            TearDown(SuspendReason.Quit);
        }

        private void OnDisable()
        {
            // The component being switched off is "the mod was disabled": give everything back.
            HapticEngine? engine = _engine;
            if (_panel != null) _panel.Close();
            _guard.Release();
            if (engine != null && !engine.IsDisposed && !_shutDown)
            {
                _toldSuspended = true;
                _toldReason = SuspendReason.Disabled;
                Mod.Submit(HapticEvent.Suspend(SuspendReason.Disabled));
            }
        }

        private void OnDestroy()
        {
            if (!_quitting && !_shutDown)
            {
                // Not expected while the game runs; say so where a user will look.
                Logger.LogWarning("The plugin object was destroyed while the game is running; the mod is inactive until the game restarts.");
            }
            TearDown(SuspendReason.Disabled);
        }

        /// <summary>Stops every effect, returns the lightbar and the triggers, removes the hooks. Safe to call twice.</summary>
        private void TearDown(SuspendReason reason)
        {
            if (_shutDown) return;
            _shutDown = true;

            try
            {
                _guard.Release();
            }
            catch (Exception ex)
            {
                Logger.LogWarning("Shutdown (input): " + ex.Message);
            }
            try
            {
                if (_demo != null) _demo.Stop();
                if (_engine != null) _engine.Shutdown(reason);
            }
            catch (Exception ex)
            {
                Logger.LogWarning("Shutdown: " + ex.Message);
            }
            try
            {
                if (_steam != null)
                {
                    _steam.ReleaseAll();
                    _steam.Dispose();
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning("Shutdown (Steam Input): " + ex.Message);
            }
            try
            {
                if (_deviceEvents)
                {
                    InputManager.OnDeviceAttached -= OnDevicesChanged;
                    InputManager.OnDeviceDetached -= OnDevicesChanged;
                    InputManager.OnReset -= OnInputReset;
                    _deviceEvents = false;
                }
                if (_quitEvent)
                {
                    Application.quitting -= OnQuitting;
                    _quitEvent = false;
                }
                if (_harmony != null) _harmony.UnpatchSelf();
                if (_config != null) _config.Detach();
            }
            catch (Exception ex)
            {
                Logger.LogWarning("Shutdown (hooks): " + ex.Message);
            }
            try
            {
                if (_log != null)
                {
                    _log.Flush();
                    _log.Dispose();
                }
            }
            catch (Exception)
            {
                // Nothing left to do with a log that cannot be closed.
            }

            Mod.Engine = null;
            try
            {
                Logger.LogInfo("Stopped (" + reason + "): vibration, lightbar and triggers were given back.");
            }
            catch (Exception)
            {
                // The logger may already be gone at exit.
            }
        }
    }
}
