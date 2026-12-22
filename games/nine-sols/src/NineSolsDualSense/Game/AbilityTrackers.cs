using System;
using DualSenseHaptics.Core;
using HarmonyLib;
using InControl;
using UnityEngine;

namespace NineSolsDualSense
{
    /// <summary>
    /// Charged attack: reads the game's own charge timer every frame and reports real progress.
    /// The trigger is only named when the attack really is on L2/R2; the mod never rebinds anything.
    /// </summary>
    internal sealed class ChargeTracker
    {
        private const float FullChargeMarker = 900f;     // the game adds 999 to the timer at full charge

        private AccessTools.FieldRef<Player, bool>? _isCharged;
        private AccessTools.FieldRef<Player, float>? _minChargeTime;
        private bool _resolved;

        private bool _active;
        private TriggerSide? _autoSide;
        private float _nextBindingCheck;
        private string _note = "";

        /// <summary>Human-readable state of the binding, for the demonstration panel.</summary>
        public string BindingNote { get { return _note; } }

        public void Reset()
        {
            _active = false;
        }

        public void Tick()
        {
            RefreshBinding();

            Player? p = GameState.Player;
            if (p == null || !GameState.InLevel)
            {
                End();
                return;
            }
            Resolve();
            float timer = p.AttackChargedTimer;
            float min = _minChargeTime != null ? _minChargeTime(p) : 0.5f;
            if (!(timer > min))
            {
                End();
                return;
            }

            float progress = 1f;
            bool full = timer >= FullChargeMarker || (_isCharged != null && _isCharged(p));
            if (!full)
            {
                float duration = 0f;
                PlayerMainAbilityCollection? abilities = GameState.Abilities;
                if (abilities != null && abilities.ChargedAttackChargeTime != null) duration = abilities.ChargedAttackChargeTime.Value;
                progress = duration > 0.01f ? Mathf.Clamp01((timer - min) / duration) : 1f;
            }
            _active = true;
            Mod.Submit(HapticEvent.ChargeProgress(Side(), progress));
        }

        private void End()
        {
            if (!_active) return;
            _active = false;
            Mod.Submit(HapticEvent.ChargeEnded());
        }

        private TriggerSide? Side()
        {
            ModConfig? cfg = Mod.Config;
            TriggerSideChoice choice = cfg == null ? TriggerSideChoice.Auto : cfg.ChargeTriggerSide.Value;
            switch (choice)
            {
                case TriggerSideChoice.None: return null;
                case TriggerSideChoice.L2: return TriggerSide.Left;
                case TriggerSideChoice.R2: return TriggerSide.Right;
                default: return _autoSide;
            }
        }

        /// <summary>Once a second: is the attack bound to a trigger in the game's own controls?</summary>
        private void RefreshBinding()
        {
            float now = Time.unscaledTime;
            if (now < _nextBindingCheck) return;
            _nextBindingCheck = now + 1f;

            string note;
            TriggerSide? side = null;
            try
            {
                ModConfig? cfg = Mod.Config;
                TriggerSideChoice choice = cfg == null ? TriggerSideChoice.Auto : cfg.ChargeTriggerSide.Value;
                PlayerInputBinder? binder = GameState.Binder;
                if (choice == TriggerSideChoice.None)
                {
                    note = "off (config)";
                }
                else if (choice == TriggerSideChoice.L2 || choice == TriggerSideChoice.R2)
                {
                    note = choice + " (config)";
                }
                else if (binder == null || binder.gameplayActions == null || binder.gameplayActions.Attack == null)
                {
                    note = "unknown";
                }
                else
                {
                    bool left = false, right = false;
                    foreach (BindingSource binding in binder.gameplayActions.Attack.Bindings)
                    {
                        DeviceBindingSource? device = binding as DeviceBindingSource;
                        if (device == null) continue;
                        if (device.Control == InputControlType.LeftTrigger) left = true;
                        else if (device.Control == InputControlType.RightTrigger) right = true;
                    }
                    if (left && !right) side = TriggerSide.Left;
                    else if (right && !left) side = TriggerSide.Right;
                    else if (left && right) side = TriggerSide.Right;
                    note = side.HasValue ? (side.Value == TriggerSide.Left ? "L2" : "R2") : "not on a trigger";
                }
            }
            catch (Exception ex)
            {
                note = "unknown";
                Mod.Report("charge:binding", ex);
            }

            _autoSide = side;
            if (note != _note)
            {
                _note = note;
                Mod.State("attack-binding", note);
            }
        }

        private void Resolve()
        {
            if (_resolved) return;
            _resolved = true;
            try
            {
                _isCharged = AccessTools.FieldRefAccess<Player, bool>("isCharged");
            }
            catch (Exception)
            {
                _isCharged = null;      // the timer's own marker still tells a full charge
            }
            try
            {
                _minChargeTime = AccessTools.FieldRefAccess<Player, float>("MinChargeTime");
            }
            catch (Exception)
            {
                _minChargeTime = null;
            }
        }
    }

    /// <summary>
    /// Talisman explosion: a rising vibration while it is being prepared, an impact only when the
    /// game really detonates, and a clean cancel when the preparation is interrupted.
    /// </summary>
    internal static class TalismanTracker
    {
        private const float AutoDelaySeconds = 1.75f;    // the game's own timer for the automatic variant
        private const float AutoGraceSeconds = 0.5f;

        private static bool _preparing;
        private static bool _detonated;
        private static bool _recovering;
        private static float _preparingSince;
        private static float _autoArmedAt = -1f;

        public static void Reset()
        {
            _preparing = false;
            _detonated = false;
            _recovering = false;
            _autoArmedAt = -1f;
        }

        /// <summary>The explosion state begins: a new preparation.</summary>
        public static void OnExplodeStateEnter()
        {
            _recovering = false;
            _preparing = false;     // also when the previous one ended and this one began between two frames
        }

        /// <summary>
        /// The state moved on to its recovery animation, after an explosion or after the player let
        /// go without exploding. Either way the preparation is over although the state continues.
        /// </summary>
        public static void OnRecovery()
        {
            _recovering = true;
        }

        /// <summary>Call every frame.</summary>
        public static void Tick()
        {
            Player? p = GameState.Player;
            bool inLevel = p != null && GameState.InLevel;
            bool inState = inLevel && p!.fsm != null && p.fsm.State == PlayerStateType.FooExplode;
            if (!inState) _recovering = false;
            bool preparing = inState && !_recovering;

            if (preparing && !_preparing)
            {
                _preparing = true;
                _preparingSince = Time.time;
                _detonated = false;
            }
            else if (!preparing && _preparing)
            {
                _preparing = false;
                if (!_detonated) Mod.Submit(HapticEvent.TalismanCancelled());
            }
            if (_preparing && !_detonated) Mod.Submit(HapticEvent.TalismanPrepare(Ramp()));

            if (_autoArmedAt >= 0f)
            {
                float elapsed = Time.time - _autoArmedAt;
                if (!inLevel || elapsed < 0f || elapsed > AutoDelaySeconds + AutoGraceSeconds)
                {
                    _autoArmedAt = -1f;
                    Mod.Submit(HapticEvent.TalismanCancelled());
                }
                else if (Deposits() > 0)
                {
                    // Nothing attached to an enemy means nothing will explode: stay silent until there is.
                    Mod.Submit(HapticEvent.TalismanPrepare(Mathf.Clamp01(elapsed / AutoDelaySeconds)));
                }
            }
        }

        /// <summary>
        /// How far the ramp is, by the game's time since the preparation really began: a pause in the
        /// middle does not start it over, and it does not advance while the game stands still.
        /// </summary>
        private static float Ramp()
        {
            HapticEngine? engine = Mod.Engine;
            float seconds = engine == null ? 0f : engine.Settings.Talisman.PrepareRampMs / 1000f;
            return seconds > 0f ? Mathf.Clamp01((Time.time - _preparingSince) / seconds) : 1f;
        }

        public static void OnDetonation(int deposits)
        {
            if (deposits <= 0) return;      // the game returns without exploding anything
            _detonated = true;
            _autoArmedAt = -1f;
            Mod.Submit(HapticEvent.TalismanDetonated());
        }

        public static void OnTalismanAttack()
        {
            PlayerMainAbilityCollection? abilities = GameState.Abilities;
            if (abilities == null) return;
            // Plain flag reads. Never the ability's "IsActivated": that getter changes game state.
            PlayerAbilityData? auto = abilities.FooExplodeAutoStyle.AbilityData;
            if (auto != null && auto.IsAcquired && auto.IsEquipped) _autoArmedAt = Time.time;
        }

        private static int Deposits()
        {
            try
            {
                FooManager? manager = SingletonBehaviour<FooManager>.InstanceRaw;
                return manager == null || manager.deposits == null ? 0 : manager.deposits.Count;
            }
            catch (Exception)
            {
                return 0;
            }
        }
    }

    [HarmonyPatch(typeof(FooManager), "ExplodeWithDealer", new[] { typeof(EffectDealer), typeof(int) })]
    internal static class TalismanDetonationPatch
    {
        [HarmonyPrefix]
        private static void Prefix(FooManager __instance)
        {
            try
            {
                TalismanTracker.OnDetonation(__instance.deposits == null ? 0 : __instance.deposits.Count);
            }
            catch (Exception ex)
            {
                Mod.Report("hook:talisman-detonation", ex);
            }
        }
    }

    [HarmonyPatch(typeof(PlayerFooExplodeState), nameof(PlayerFooExplodeState.OnStateEnter))]
    internal static class TalismanExplodeEnterPatch
    {
        [HarmonyPrefix]
        private static void Prefix()
        {
            TalismanTracker.OnExplodeStateEnter();
        }
    }

    [HarmonyPatch(typeof(PlayerFooExplodeState), "AfterExplodeRecovery")]
    internal static class TalismanRecoveryPatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            TalismanTracker.OnRecovery();
        }
    }

    [HarmonyPatch(typeof(PlayerFooAttackState), nameof(PlayerFooAttackState.OnStateEnter))]
    internal static class TalismanAttackPatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            try
            {
                TalismanTracker.OnTalismanAttack();
            }
            catch (Exception ex)
            {
                Mod.Report("hook:talisman-attack", ex);
            }
        }
    }
}
