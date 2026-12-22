using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using DualSenseHaptics.Core;
using UnityEngine;

namespace NineSolsDualSense
{
    internal enum TriggerSideChoice
    {
        /// <summary>Read the game's own binding of the attack button.</summary>
        Auto = 0,
        /// <summary>Never use the triggers.</summary>
        None = 1,
        L2 = 2,
        R2 = 3,
    }

    internal enum PanelLanguage
    {
        Auto = 0,
        Portugues = 1,
        English = 2,
    }

    /// <summary>
    /// Every intensity and timing as a BepInEx setting. The file can be edited while the game
    /// runs: it is read again within two seconds of a change, with no restart and no rebuild.
    /// Mod updates keep the file, so preferences survive.
    /// </summary>
    internal sealed class ModConfig
    {
        private readonly ConfigFile _file;
        private readonly List<Action<HapticSettings>> _appliers = new List<Action<HapticSettings>>();
        private DateTime _stamp = DateTime.MinValue;
        private float _nextPoll;
        /// <summary>Changed in the settings window and not in the file yet.</summary>
        private readonly Dictionary<ConfigEntryBase, object> _pending = new Dictionary<ConfigEntryBase, object>();
        /// <summary>The last attempt to write the file failed; it is tried again.</summary>
        public bool SaveFailed { get; private set; }
        private float _saveAt;

        /// <summary>Something changed and the engine has not picked it up yet.</summary>
        public bool Dirty = true;

        public readonly ConfigEntry<bool> Enabled;
        public readonly ConfigEntry<PanelLanguage> Language;

        public readonly ConfigEntry<RumbleBackend> Backend;
        public readonly ConfigEntry<bool> RespectGameVibrationOption;
        public readonly ConfigEntry<bool> OnlyWhenUsingController;
        public readonly ConfigEntry<bool> NativeDirectFlush;

        public readonly ConfigEntry<bool> SteamInputEnabled;
        public readonly ConfigEntry<bool> TriggerEffects;

        public readonly ConfigEntry<bool> CounterAsPerfect;
        public readonly ConfigEntry<bool> LateWaitForGame;
        public readonly ConfigEntry<bool> CountLostInternalInjury;
        public readonly ConfigEntry<bool> DamageOverTime;
        public readonly ConfigEntry<int> DamageOverTimeIntervalMs;
        public readonly ConfigEntry<TriggerSideChoice> ChargeTriggerSide;

        public readonly ConfigEntry<KeyboardShortcut> KeyPanel;
        public readonly ConfigEntry<KeyboardShortcut> KeyRepeat;
        public readonly ConfigEntry<KeyboardShortcut> KeyNext;
        public readonly ConfigEntry<KeyboardShortcut> KeyPrevious;
        public readonly ConfigEntry<KeyboardShortcut> KeyPlayAll;
        public readonly ConfigEntry<KeyboardShortcut> KeyStop;

        public readonly ConfigEntry<bool> LogEnabled;
        public readonly ConfigEntry<int> LogKeepFiles;
        public readonly ConfigEntry<int> LogMaxMegabytes;

        public ModConfig(ConfigFile file)
        {
            _file = file;
            HapticSettings d = new HapticSettings();

            // ---- General
            Enabled = file.Bind("1. General", "Enabled", true,
                "Master switch. Off = the game behaves exactly as without the mod (its own vibration, Steam's colour, free triggers).");
            F("1. General", "MasterIntensity", d.MasterIntensity, 0f, 2f,
                "Multiplies every vibration the mod generates.", (s, v) => s.MasterIntensity = v);
            F("1. General", "MaxRumble", d.MaxRumble, 0f, 1f,
                "Hard ceiling for the vibration the mod generates.", (s, v) => s.MaxRumble = v);
            Language = file.Bind("1. General", "PanelLanguage", PanelLanguage.Auto,
                "Language of the settings window. Auto follows the system language.");

            // ---- Rumble path
            Backend = file.Bind("2. Rumble", "Backend", RumbleBackend.Game,
                "Game = the path the game itself uses (recommended). SteamInput = ISteamInput::TriggerVibration (experimental).");
            RespectGameVibrationOption = file.Bind("2. Rumble", "RespectGameVibrationOption", true,
                "When vibration is turned off in the game's options, the mod does not vibrate either.");
            OnlyWhenUsingController = file.Bind("2. Rumble", "OnlyWhenUsingController", true,
                "Do not vibrate while the last input came from keyboard or mouse (same rule the game uses).");
            B("2. Rumble", "KeepGameRumble", d.Native.PassThrough,
                "Keeps the game's own vibration for everything the mod has no effect for.", (s, v) => s.Native.PassThrough = v);
            F("2. Rumble", "GameRumbleIntensity", d.Native.Intensity, 0f, 1f,
                "Scale of the game's own vibration.", (s, v) => s.Native.Intensity = v);
            NativeDirectFlush = file.Bind("2. Rumble", "NativeDirectFlush", true,
                "Only matters when the game reads the controller without XInput: sends each change at once instead of waiting for the next input update.");

            // ---- Steam Input
            SteamInputEnabled = file.Bind("3. SteamInput", "Enabled", true,
                "Lets the mod turn on the Steam Input interface to reach the lightbar and the adaptive triggers. Off = vibration only.");
            TriggerEffects = file.Bind("3. SteamInput", "TriggerEffects", true,
                "Allows adaptive trigger resistance (DualSense only).");

            // ---- Parry
            ParrySection("4. Parry", "Perfect", d.ParryPerfect, s => s.ParryPerfect);
            ParrySection("4. Parry", "Imprecise", d.ParryImprecise, s => s.ParryImprecise);
            CounterAsPerfect = file.Bind("4. Parry", "CounterAsPerfect", true,
                "A successful counter feels like a perfect parry. Off = counters keep only the game's own vibration.");

            // ---- Late attempt
            B("5. LateParry", "Enabled", d.ParryLate.Enabled,
                "Two short pulses when a parry attempt was probably late.", (s, v) => s.ParryLate.Enabled = v);
            B("5. LateParry", "Heuristic", d.ParryLate.HeuristicEnabled,
                "Infers lateness from 'a parryable attack hit, then parry was pressed'. Ambiguous cases are discarded.", (s, v) => s.ParryLate.HeuristicEnabled = v);
            F("5. LateParry", "Strength", d.ParryLate.Strength, 0f, 1f, "Strength of this effect alone. 0 = silent; to get the game's own vibration back, turn the effect off instead.", (s, v) => s.ParryLate.Strength = v);
            I("5. LateParry", "PulseMs", d.ParryLate.PulseMs, 10, 200, "Length of each pulse.", (s, v) => s.ParryLate.PulseMs = v);
            I("5. LateParry", "GapMs", d.ParryLate.GapMs, 20, 400, "Silence between the two pulses.", (s, v) => s.ParryLate.GapMs = v);
            F("5. LateParry", "Low", d.ParryLate.Low, 0f, 1f, "Heavy motor.", (s, v) => s.ParryLate.Low = v);
            F("5. LateParry", "High", d.ParryLate.High, 0f, 1f, "Light motor.", (s, v) => s.ParryLate.High = v);
            I("5. LateParry", "WindowMs", d.ParryLate.WindowMs, 20, 1000,
                "A press this long after the hit still counts as late.", (s, v) => s.ParryLate.WindowMs = v);
            I("5. LateParry", "PrePressGuardMs", d.ParryLate.PrePressGuardMs, 0, 5000,
                "If parry was already pressed this shortly before the hit, the attempt was early or failed for another reason: no signal.", (s, v) => s.ParryLate.PrePressGuardMs = v);
            I("5. LateParry", "AmbiguityWindowMs", d.ParryLate.AmbiguityWindowMs, 0, 5000,
                "Two hits closer than this are ambiguous: no signal.", (s, v) => s.ParryLate.AmbiguityWindowMs = v);
            I("5. LateParry", "CooldownMs", d.ParryLate.CooldownMs, 0, 10000,
                "Minimum time between two late signals.", (s, v) => s.ParryLate.CooldownMs = v);
            LateWaitForGame = file.Bind("5. LateParry", "WaitForGame", true,
                "The game keeps a parry press for half a second and may still use it to parry the next hit of a string. On = the two pulses are played only when the game drops that press unused (about half a second after it), never when the game uses it. Off = they are played ConfirmMs after the press; in a string of hits a parry may then follow them.");
            I("5. LateParry", "ConfirmMs", d.ParryLate.ConfirmMs, 0, 1000,
                "Shortest time between the press and the two pulses. With WaitForGame on, the game already takes about 500 ms, so only larger values change anything. A parry or another hit in that time cancels the signal.", (s, v) => s.ParryLate.ConfirmMs = v);
            I("5. LateParry", "ConfirmMaxMs", d.ParryLate.ConfirmMaxMs, 100, 5000,
                "With WaitForGame: if the game still holds the press after this long, the signal is dropped instead of arriving too late to mean anything.", (s, v) => s.ParryLate.ConfirmMaxMs = v);

            // ---- Damage
            B("6. Damage", "Enabled", d.Damage.Enabled, "Impact when health is really lost.", (s, v) => s.Damage.Enabled = v);
            F("6. Damage", "Strength", d.Damage.Strength, 0f, 1f, "Strength of this effect alone. 0 = silent; to get the game's own vibration back, turn the effect off instead.", (s, v) => s.Damage.Strength = v);
            F("6. Damage", "MinIntensity", d.Damage.MinIntensity, 0f, 1f, "Intensity of the smallest hit.", (s, v) => s.Damage.MinIntensity = v);
            F("6. Damage", "MaxIntensity", d.Damage.MaxIntensity, 0f, 1f, "Intensity of the largest hit.", (s, v) => s.Damage.MaxIntensity = v);
            I("6. Damage", "MinMs", d.Damage.MinMs, 20, 5000, "Length of the smallest hit.", (s, v) => s.Damage.MinMs = v);
            I("6. Damage", "MaxMs", d.Damage.MaxMs, 20, 5000, "Length of the largest hit.", (s, v) => s.Damage.MaxMs = v);
            F("6. Damage", "FullScalePercent", Percent(d.Damage.FullScaleFraction), 1f, 100f,
                "Share of maximum health, lost in one hit, that gives the strongest impact.", (s, v) => s.Damage.FullScaleFraction = v / 100f);
            F("6. Damage", "HighRatio", d.Damage.HighRatio, 0f, 1f, "Light motor relative to the heavy one.", (s, v) => s.Damage.HighRatio = v);
            I("6. Damage", "CombineWindowMs", d.Damage.CombineWindowMs, 0, 1000,
                "Hits closer than this are felt as one impact with the summed loss.", (s, v) => s.Damage.CombineWindowMs = v);
            CountLostInternalInjury = file.Bind("6. Damage", "CountLostInternalInjury", false,
                "Also counts recoverable health that a hit wipes out. Off = only the drop of the health bar.");
            DamageOverTime = file.Bind("6. Damage", "DamageOverTime", true,
                "Continuous damage is felt as light periodic impacts with the loss accumulated in each interval.");
            DamageOverTimeIntervalMs = file.Bind("6. Damage", "DamageOverTimeIntervalMs", 400,
                new ConfigDescription("Interval of those periodic impacts.", new AcceptableValueRange<int>(100, 5000)));

            // ---- Low health
            B("7. LowHealth", "Enabled", d.LowHealth.Enabled,
                "Lightbar pulses like a heartbeat at low health. The colour chosen in Steam comes back afterwards.", (s, v) => s.LowHealth.Enabled = v);
            F("7. LowHealth", "EnterPercent", Percent(d.LowHealth.EnterFraction), 1f, 95f,
                "The alert starts at or below this share of maximum health.", (s, v) => s.LowHealth.EnterFraction = v / 100f);
            F("7. LowHealth", "ExitPercent", Percent(d.LowHealth.ExitFraction), 1f, 100f,
                "The alert stops above this share. Keep it above EnterPercent.", (s, v) => s.LowHealth.ExitFraction = v / 100f);
            F("7. LowHealth", "BeatsPerMinute", d.LowHealth.BeatsPerMinute, 30f, 180f, "Heartbeat rate.", (s, v) => s.LowHealth.BeatsPerMinute = v);
            I("7. LowHealth", "Red", d.LowHealth.Red, 0, 255, "Alert colour.", (s, v) => s.LowHealth.Red = v);
            I("7. LowHealth", "Green", d.LowHealth.Green, 0, 255, "Alert colour.", (s, v) => s.LowHealth.Green = v);
            I("7. LowHealth", "Blue", d.LowHealth.Blue, 0, 255, "Alert colour.", (s, v) => s.LowHealth.Blue = v);
            F("7. LowHealth", "FloorBrightness", d.LowHealth.FloorBrightness, 0f, 0.9f, "Brightness between beats.", (s, v) => s.LowHealth.FloorBrightness = v);

            // ---- Charged attack
            B("8. ChargedAttack", "Enabled", d.Charge.Enabled,
                "Progressive trigger resistance while the attack charges. Only when the attack is on L2 or R2.", (s, v) => s.Charge.Enabled = v);
            ChargeTriggerSide = file.Bind("8. ChargedAttack", "TriggerSide", TriggerSideChoice.Auto,
                "Auto reads the game's own controller bindings. If you moved the attack to a trigger inside Steam Input instead, the game cannot see it: choose L2 or R2 here. None = never.");
            F("8. ChargedAttack", "StartPosition", d.Charge.StartPosition, 0f, 0.9f, "Where in the trigger travel the resistance begins.", (s, v) => s.Charge.StartPosition = v);
            F("8. ChargedAttack", "MinStrength", d.Charge.MinStrength, 0f, 1f, "Resistance when the charge starts.", (s, v) => s.Charge.MinStrength = v);
            F("8. ChargedAttack", "MaxStrength", d.Charge.MaxStrength, 0f, 1f, "Resistance at full charge.", (s, v) => s.Charge.MaxStrength = v);

            // ---- Talisman
            B("9. Talisman", "Enabled", d.Talisman.Enabled, "Rising vibration while the explosion is prepared, impact on the detonation.", (s, v) => s.Talisman.Enabled = v);
            F("9. Talisman", "Strength", d.Talisman.Strength, 0f, 1f, "Strength of this effect alone. 0 = silent; to get the game's own vibration back, turn the effect off instead.", (s, v) => s.Talisman.Strength = v);
            F("9. Talisman", "PrepareStartIntensity", d.Talisman.PrepareStartIntensity, 0f, 1f, "Intensity when the preparation starts.", (s, v) => s.Talisman.PrepareStartIntensity = v);
            F("9. Talisman", "PrepareEndIntensity", d.Talisman.PrepareEndIntensity, 0f, 1f, "Intensity at the end of the ramp.", (s, v) => s.Talisman.PrepareEndIntensity = v);
            I("9. Talisman", "PrepareRampMs", d.Talisman.PrepareRampMs, 50, 20000, "Time to reach the end intensity.", (s, v) => s.Talisman.PrepareRampMs = v);
            I("9. Talisman", "DetonationMs", d.Talisman.DetonationMs, 20, 5000, "Length of the detonation impact.", (s, v) => s.Talisman.DetonationMs = v);
            F("9. Talisman", "DetonationLow", d.Talisman.DetonationLow, 0f, 1f, "Heavy motor.", (s, v) => s.Talisman.DetonationLow = v);
            F("9. Talisman", "DetonationHigh", d.Talisman.DetonationHigh, 0f, 1f, "Light motor.", (s, v) => s.Talisman.DetonationHigh = v);

            // ---- Death
            B("10. Death", "Enabled", d.Death.Enabled, "Short fading vibration on death.", (s, v) => s.Death.Enabled = v);
            F("10. Death", "Strength", d.Death.Strength, 0f, 1f, "Strength of this effect alone. 0 = silent; to get the game's own vibration back, turn the effect off instead.", (s, v) => s.Death.Strength = v);
            I("10. Death", "DurationMs", d.Death.DurationMs, 50, 5000, "Length of the fade.", (s, v) => s.Death.DurationMs = v);
            F("10. Death", "StartIntensity", d.Death.StartIntensity, 0f, 1f, "Intensity at the start of the fade.", (s, v) => s.Death.StartIntensity = v);

            // ---- Settings window and demonstration
            KeyPanel = file.Bind("11. Demo", "TogglePanel", new KeyboardShortcut(KeyCode.F7), "Opens or closes the settings window. Closing stops everything at once.");
            KeyRepeat = file.Bind("11. Demo", "RepeatEffect", new KeyboardShortcut(KeyCode.F9), "Settings window: tests the effect shown.");
            KeyNext = file.Bind("11. Demo", "NextEffect", new KeyboardShortcut(KeyCode.F10), "Settings window: goes to the next effect and tests it.");
            KeyPrevious = file.Bind("11. Demo", "PreviousEffect", new KeyboardShortcut(KeyCode.F6), "Settings window: goes to the previous effect and tests it.");
            KeyPlayAll = file.Bind("11. Demo", "PlayAll", new KeyboardShortcut(KeyCode.F11), "Settings window: plays every effect in sequence.");
            KeyStop = file.Bind("11. Demo", "Stop", new KeyboardShortcut(KeyCode.F4), "Settings window: stops the test at once and leaves the window open.");

            // ---- Log
            LogEnabled = file.Bind("12. Log", "Enabled", true,
                "Writes a local event log (events, relative times, chosen effect, output, errors). The only input recorded is the moment parry is pressed. No other key or button, no screen, audio or device identifiers. Takes effect on the next start.");
            LogKeepFiles = file.Bind("12. Log", "KeepFiles", 5, new ConfigDescription("How many past sessions to keep.", new AcceptableValueRange<int>(1, 50)));
            LogMaxMegabytes = file.Bind("12. Log", "MaxMegabytes", 8, new ConfigDescription("Size limit of one session log.", new AcceptableValueRange<int>(1, 64)));

            // ---- Advanced
            I("13. Advanced", "MaxEffectMs", d.MaxEffectMs, 50, 5000, "Hard ceiling for the length of any finite effect.", (s, v) => s.MaxEffectMs = v);
            I("13. Advanced", "DuplicateWindowMs", d.DuplicateWindowMs, 0, 500, "The same event repeated inside this window is ignored.", (s, v) => s.DuplicateWindowMs = v);
            I("13. Advanced", "CoalesceWindowMs", d.CoalesceWindowMs, 0, 1000, "A second parry of the same kind inside this window does not restart the pulse.", (s, v) => s.CoalesceWindowMs = v);
            I("13. Advanced", "RetriggerGapMs", d.RetriggerGapMs, 0, 200, "Shortest silence between a parry effect and the vibration before it.", (s, v) => s.RetriggerGapMs = v);
            I("13. Advanced", "ZeroConfirmMs", d.ZeroConfirmMs, 0, 2000, "After stopping, the stop command is sent once more after this delay.", (s, v) => s.ZeroConfirmMs = v);
            I("13. Advanced", "RumbleKeepAliveMs", d.RumbleKeepAliveMs, 0, 5000, "Re-sends an unchanged vibration this often. 0 = off.", (s, v) => s.RumbleKeepAliveMs = v);
            I("13. Advanced", "GameRumbleReplaceWindowMs", d.Native.ReplaceWindowMs, 0, 2000,
                "A vibration the game asked for this shortly before one of the mod's effects belongs to the same event and is replaced.", (s, v) => s.Native.ReplaceWindowMs = v);
            I("13. Advanced", "GameRumbleSuppressAfterMs", d.Native.SuppressAfterMs, 0, 5000,
                "The game's vibration requests are ignored this long after one of the mod's effects ends.", (s, v) => s.Native.SuppressAfterMs = v);

            file.SettingChanged += OnSettingChanged;
            RememberStamp();
        }

        /// <summary>Copies every setting into the engine's settings and sanitises them.</summary>
        public void ApplyTo(HapticSettings settings)
        {
            for (int i = 0; i < _appliers.Count; i++)
            {
                try
                {
                    _appliers[i](settings);
                }
                catch (Exception ex)
                {
                    Mod.Report("config:apply", ex);
                }
            }
            settings.Sanitize();
            Dirty = false;
        }

        private bool _reloadFailed;

        /// <summary>Call every frame: reads the file again a moment after it was edited.</summary>
        public void PollFile(float unscaledTime)
        {
            // With changes of the window still to be written, SaveChanges is what reads an outside edit.
            if (_pending.Count > 0 || unscaledTime < _nextPoll) return;
            _nextPoll = unscaledTime + 1f;
            try
            {
                string path = _file.ConfigFilePath;
                if (!File.Exists(path)) return;
                DateTime stamp = File.GetLastWriteTimeUtc(path);
                if (stamp == _stamp) return;
                // Written a moment ago: the editor may not have finished. Read it at the next poll.
                double age = (DateTime.UtcNow - stamp).TotalMilliseconds;
                if (age >= 0.0 && age < 500.0) return;
                // Taken before reading: an edit saved during the read is seen as a new one. A file still
                // held by the editor is tried again, so the old stamp comes back when the read fails.
                DateTime previous = _stamp;
                _stamp = stamp;
                try
                {
                    _file.Reload();
                }
                catch (Exception)
                {
                    _stamp = previous;
                    throw;
                }
                _reloadFailed = false;
                Dirty = true;
                Mod.State("config", "reloaded from disk");
            }
            catch (Exception ex)
            {
                // Tried again every second; only the first failure of a streak is reported.
                if (!_reloadFailed)
                {
                    _reloadFailed = true;
                    Mod.Report("config:reload", ex);
                }
            }
        }

        /// <summary>The entry with this name. Throws when there is none: the window lists only entries bound above.</summary>
        public ConfigEntryBase Entry(string section, string key)
        {
            return _file[new ConfigDefinition(section, key)];
        }

        /// <summary>
        /// A change made in the settings window. It is felt at once and written to the file a moment
        /// after the last one: dragging a slider must not write the file on every frame.
        /// </summary>
        public void Change(ConfigEntryBase entry, object value)
        {
            if (Equals(entry.BoxedValue, value)) return;
            bool save = _file.SaveOnConfigSet;
            _file.SaveOnConfigSet = false;
            try
            {
                entry.BoxedValue = value;
            }
            finally
            {
                _file.SaveOnConfigSet = save;
            }
            _pending[entry] = value;
            _saveAt = Time.unscaledTime + 0.5f;
        }

        /// <summary>Writes the changes of the settings window: when they settled, or now.</summary>
        public void SaveChanges(bool now)
        {
            if (_pending.Count == 0 || (!now && Time.unscaledTime < _saveAt)) return;
            try
            {
                KeepOutsideEdit();
                _file.Save();
                _pending.Clear();
                SaveFailed = false;
                RememberStamp();
            }
            catch (Exception ex)
            {
                // In use by another program, or read-only. The values stay in force; tried again later.
                _saveAt = Time.unscaledTime + 5f;
                // Only the first failure of a streak is reported; the window says it for as long as it lasts.
                if (!SaveFailed) Mod.Report("config:save", ex);
                SaveFailed = true;
            }
        }

        /// <summary>
        /// Saving writes every entry. If the file was edited by hand in the meantime, that edit is read
        /// first, and only what was changed in the window goes over it.
        /// </summary>
        private void KeepOutsideEdit()
        {
            string path = _file.ConfigFilePath;
            if (!File.Exists(path) || File.GetLastWriteTimeUtc(path) == _stamp) return;
            bool save = _file.SaveOnConfigSet;
            _file.SaveOnConfigSet = false;
            try
            {
                _file.Reload();
            }
            finally
            {
                foreach (KeyValuePair<ConfigEntryBase, object> change in _pending) change.Key.BoxedValue = change.Value;
                _file.SaveOnConfigSet = save;
                Dirty = true;
            }
        }

        private static float Percent(float fraction)
        {
            return (float)Math.Round(fraction * 100.0, 2);
        }

        public void Detach()
        {
            SaveChanges(true);
            _file.SettingChanged -= OnSettingChanged;
        }

        private void OnSettingChanged(object sender, SettingChangedEventArgs e)
        {
            Dirty = true;
            // BepInEx has just saved the file because of this change: do not read our own write back.
            if (_file.SaveOnConfigSet) RememberStamp();
        }

        private void RememberStamp()
        {
            try
            {
                string path = _file.ConfigFilePath;
                if (File.Exists(path)) _stamp = File.GetLastWriteTimeUtc(path);
            }
            catch (Exception)
            {
                // The next poll simply reloads once more.
            }
        }

        private void ParrySection(string section, string prefix, ParrySettings d, Func<HapticSettings, ParrySettings> pick)
        {
            B(section, prefix + "Enabled", d.Enabled, prefix + " parry effect.", (s, v) => pick(s).Enabled = v);
            F(section, prefix + "Strength", d.Strength, 0f, 1f, "Strength of this effect alone. 0 = silent; to get the game's own vibration back, turn the effect off instead.", (s, v) => pick(s).Strength = v);
            I(section, prefix + "DurationMs", d.DurationMs, 10, 5000, "Length of the effect.", (s, v) => pick(s).DurationMs = v);
            F(section, prefix + "Low", d.Low, 0f, 1f, "Heavy motor.", (s, v) => pick(s).Low = v);
            F(section, prefix + "High", d.High, 0f, 1f, "Light motor.", (s, v) => pick(s).High = v);
            F(section, prefix + "TextureHz", d.TextureHz, 0f, 60f, "On/off modulation that gives a grainy texture. 0 = none.", (s, v) => pick(s).TextureHz = v);
            F(section, prefix + "TextureDepth", d.TextureDepth, 0f, 1f, "How deep the modulation cuts.", (s, v) => pick(s).TextureDepth = v);
        }

        private void F(string section, string key, float def, float min, float max, string description, Action<HapticSettings, float> set)
        {
            ConfigEntry<float> entry = _file.Bind(section, key, def, new ConfigDescription(description, new AcceptableValueRange<float>(min, max)));
            _appliers.Add(s => set(s, entry.Value));
        }

        private void I(string section, string key, int def, int min, int max, string description, Action<HapticSettings, int> set)
        {
            ConfigEntry<int> entry = _file.Bind(section, key, def, new ConfigDescription(description, new AcceptableValueRange<int>(min, max)));
            _appliers.Add(s => set(s, entry.Value));
        }

        private void B(string section, string key, bool def, string description, Action<HapticSettings, bool> set)
        {
            ConfigEntry<bool> entry = _file.Bind(section, key, def, description);
            _appliers.Add(s => set(s, entry.Value));
        }
    }
}
