using System;
using DualSenseHaptics.Core;
using HarmonyLib;
using UnityEngine;

namespace NineSolsDualSense
{
    // Every hook in this file only OBSERVES. No prefix returns false, no argument or result is
    // changed, no game method with side effects is called: precision windows, damage, movement,
    // progression, achievements and inputs stay exactly as the game computes them.

    /// <summary>What was true just before the game applied a hit.</summary>
    internal struct DamageSnapshot
    {
        public bool Valid;
        public float Health;
        public float Injury;
        public long Contact;
        /// <summary>The hit is one a normal parry could have stopped, by every rule that can be checked.</summary>
        public bool CleanParryable;
        public bool Chained;
    }

    internal static class CombatEvents
    {
        private static int _lastDealerId;
        private static float _lastDealerTime = -100f;

        private static float _dotLost;
        private static float _dotSince = -1f;
        private static float _dotBefore;

        private static bool _deathLatch;

        /// <summary>The game keeps a parry press for this long (game time) and may use it for a later hit.</summary>
        private const float GameBufferSeconds = 0.5f;
        private static int _bufferCount;
        private static float _bufferFirst = -1f;
        private static bool _heldReported;
        private static bool _awaiting;
        private static bool _orderNoted;

        public static bool DeathLatched { get { return _deathLatch; } }

        public static void ResetSession()
        {
            _lastDealerId = 0;
            _lastDealerTime = -100f;
            _dotLost = 0f;
            _dotSince = -1f;
            _deathLatch = false;
            ForgetBuffer();
        }

        /// <summary>
        /// The game's input buffer is no longer followed (level left, option switched off). Reported
        /// as "used" so that a signal still waiting is dropped instead of being played out of place.
        /// </summary>
        private static void ForgetBuffer()
        {
            _bufferCount = 0;
            _bufferFirst = -1f;
            _awaiting = false;
            if (_heldReported)
            {
                _heldReported = false;
                Mod.Submit(HapticEvent.ParryPressStatus(PressStatus.Used));
            }
        }

        // ---------------------------------------------------------------- parry

        public static void OnParry(bool accurate, bool countered, DamageDealer? dealer)
        {
            ModConfig? cfg = Mod.Config;
            if (countered && cfg != null && !cfg.CounterAsPerfect.Value) return;
            long id = GameState.ContactId(dealer);
            Mod.Submit(accurate ? HapticEvent.ParryPerfect(id) : HapticEvent.ParryImprecise(id));
        }

        /// <summary>Called every frame: reports the physical press exactly when the game sees it.</summary>
        public static void PollParryPress()
        {
            Player? p = GameState.Player;
            if (p == null)
            {
                ForgetBuffer();
                return;
            }
            PlayerInputBinder? binder = GameState.Binder;
            if (binder == null || binder.gameplayActions == null) return;
            InControl.PlayerAction? parry = binder.gameplayActions.Parry;
            if (parry == null) return;
            bool pressed = parry.WasPressed;
            // Before the press itself: the engine must already know the game is holding it.
            FollowBuffer(p, parry, pressed);
            if (pressed) Mod.Submit(HapticEvent.ParryPressed());
        }

        /// <summary>
        /// Follows what the game does with the parry presses it buffers. A press made just after a
        /// hit can still parry the NEXT hit while the game holds it, so the "late" signal waits:
        /// it is played only when the game drops the press unused, and never when the game uses it.
        /// Reads two values of the game's own queue; changes nothing.
        /// </summary>
        private static void FollowBuffer(Player p, InControl.PlayerAction parry, bool pressed)
        {
            ModConfig? cfg = Mod.Config;
            if (cfg != null && !cfg.LateWaitForGame.Value)
            {
                ForgetBuffer();
                return;
            }
            PlayerInputCommandQueue? queue = p.inputCommandQueue;
            if (queue == null) return;

            // FirstInputAt is safe before the queue knows the action; the count is only asked afterwards.
            float first = queue.FirstInputAt(parry);
            int count = first >= 0f ? queue.ActionPressCount(parry) : 0;

            // The queue may read the input one frame after the press is visible here (it depends on the
            // order in which Unity runs the scripts). Such a press counts as held until the next frame.
            int known = _bufferCount + (_awaiting ? 1 : 0);
            bool expired = _bufferFirst >= 0f && _bufferFirst + GameBufferSeconds < Time.time;
            bool notYet = pressed && !expired && count <= known;
            if (notYet && count == 0 && !_orderNoted)
            {
                _orderNoted = true;
                Mod.State("parry-queue", "a press was not in the game's queue in its own frame");
            }

            int left = known + (pressed && !notYet ? 1 : 0) - count;
            if (known > 0 && left > 0 && (!expired || left > 1))
            {
                // Entries left the queue. One, by age: the game dropped it. Earlier than that, or more
                // than one at once: the game used them (when in doubt, the signal stays silent).
                _heldReported = false;
                Mod.Submit(HapticEvent.ParryPressStatus(PressStatus.Used));
            }

            bool held = count > 0 || notYet;
            if (held != _heldReported)
            {
                _heldReported = held;
                Mod.Submit(HapticEvent.ParryPressStatus(held ? PressStatus.Held : PressStatus.Unused));
            }
            _awaiting = notYet;
            _bufferCount = count;
            _bufferFirst = first;
        }

        // ---------------------------------------------------------------- damage

        public static DamageSnapshot BeforeDamage(PlayerHealth health, DamageDealer? dealer)
        {
            DamageSnapshot s = default(DamageSnapshot);
            Player? p = GameState.Player;
            if (p == null || !ReferenceEquals(health, p.health)) return s;
            s.Valid = true;
            s.Health = health.currentValue;
            s.Injury = health.CurrentInternalInjury;
            s.Contact = GameState.ContactId(dealer);
            if (dealer != null)
            {
                int id = dealer.GetInstanceID();
                float now = Time.unscaledTime;
                // The same hitbox again within a moment: a multi-hit attack. Its hits cannot be told apart reliably.
                s.Chained = id == _lastDealerId && now - _lastDealerTime < 1.0f;
                _lastDealerId = id;
                _lastDealerTime = now;
                try
                {
                    s.CleanParryable = IsCleanParryable(p, health, dealer);
                }
                catch (Exception)
                {
                    s.CleanParryable = false;   // when in doubt there is no "late" signal
                }
            }
            return s;
        }

        public static void AfterDamage(PlayerHealth health, bool applied, DamageSnapshot before)
        {
            if (!before.Valid) return;
            float max = health.maxHealth.Value;
            float current = health.currentValue;
            float lost = before.Health - current;
            if (!applied)
            {
                // The game answers "not applied" both when nothing happened (invincible) and when
                // the whole hit was turned into recoverable damage. Only the health really lost counts.
                if (lost > 0f && current > 0f && !GameState.PlayerIsDead)
                {
                    Mod.Submit(HapticEvent.Damage(lost, current, max, before.Contact));
                }
                return;
            }
            ModConfig? cfg = Mod.Config;
            if (cfg != null && cfg.CountLostInternalInjury.Value)
            {
                float injuryLost = before.Injury - health.CurrentInternalInjury;
                if (injuryLost > 0f) lost += injuryLost;
            }

            bool dead = current <= 0f || GameState.PlayerIsDead;
            if (dead)
            {
                // The death effect speaks for this hit; only keep the health picture right.
                Mod.Submit(HapticEvent.Health(current, max));
                return;
            }

            if (lost > 0f) Mod.Submit(HapticEvent.Damage(lost, current, max, before.Contact));
            else Mod.Submit(HapticEvent.Health(current, max));

            // Anchor for the "probably late" heuristic. Sent after the damage so the two short
            // pulses, if they come, replace this hit's impact instead of adding to it.
            ImpactFlags flags = ImpactFlags.None;
            if (before.CleanParryable) flags |= ImpactFlags.Parryable | ImpactFlags.FacingOk;
            if (before.Chained) flags |= ImpactFlags.Chained;
            Mod.Submit(HapticEvent.ParryableImpact(before.Contact, flags));
        }

        /// <summary>
        /// True only when every checkable rule says a plain parry would have stopped this hit:
        /// the attack is parryable, the player owns the parry, was in a state that can parry,
        /// was facing right (or the attack ignores facing), and no press was already waiting.
        /// </summary>
        private static bool IsCleanParryable(Player p, PlayerHealth health, DamageDealer dealer)
        {
            if (!dealer.parriable) return false;
            if (dealer.bindParriable == null) return false;
            const DamageType NotParryable = DamageType.TrapDamage | DamageType.LiquidDamage | DamageType.MonsterTouchWithoutInterrupt;
            if ((dealer.type & NotParryable) != 0) return false;

            PlayerMainAbilityCollection? abilities = GameState.Abilities;
            if (abilities == null || abilities.ParryAbility == null || !abilities.ParryAbility.IsAcquired) return false;
            if (p.IsUsingDummyPlayer()) return false;
            if (p.IsInQTETutorial) return false;

            PlayerStateType state = p.fsm.State;
            if (state != PlayerStateType.Normal && state != PlayerStateType.Hurt && state != PlayerStateType.Parried &&
                state != PlayerStateType.ParryCounterAttack && state != PlayerStateType.Parry)
            {
                return false;
            }

            PlayerInputBinder? binder = GameState.Binder;
            if (binder == null || binder.gameplayActions == null) return false;

            // A press was already buffered when the hit landed: the parry failed for another reason.
            if (p.inputCommandQueue != null && p.inputCommandQueue.FirstInputAt(binder.gameplayActions.Parry) >= 0f) return false;

            // Same facing rule the game applies before it accepts a parry.
            float x = Mathf.Sign((health.transform.position - dealer.transform.position).x);
            float attackDir = dealer.GlobalAttackDir;
            if (attackDir != 0f) x = attackDir;
            // The rule a parry started NOW would get (the game picks it when the parry begins). The
            // value stored on the parry dealer is the one of the previous parry and may be stale.
            bool holding = p.isOnRope || p.isOnLedge || p.isOnWall;
            bool ignoresFacing = !holding && (p.IsAirBorne || p.isStandOnPile);
            if (ignoresFacing) return true;
            if (dealer.facingDetectionRule == FacingDetectionRule.IgnoreFacing) return true;
            EffectDealer? parryDealer = health.parryDealer;
            if (parryDealer == null) return false;
            if (parryDealer.GetDirection().x * x < 0f) return true;
            InControl.PlayerTwoAxisAction? move = binder.gameplayActions.Move;
            return move != null && move.X * x < 0f;
        }

        // ---------------------------------------------------------------- damage over time

        public static void BeforeDot(PlayerHealth health)
        {
            Player? p = GameState.Player;
            _dotBefore = p != null && ReferenceEquals(health, p.health) ? health.currentValue : -1f;
        }

        public static void AfterDot(PlayerHealth health)
        {
            if (_dotBefore < 0f) return;
            float current = health.currentValue;
            float lost = _dotBefore - current;
            _dotBefore = -1f;
            if (!(lost > 0f)) return;
            ModConfig? cfg = Mod.Config;
            if (cfg != null && !cfg.DamageOverTime.Value)
            {
                Mod.Submit(HapticEvent.Health(current, health.maxHealth.Value));
                return;
            }
            if (_dotSince < 0f) _dotSince = Time.unscaledTime;
            _dotLost += lost;
        }

        /// <summary>Called every frame: turns accumulated continuous damage into one light impact per interval.</summary>
        public static void FlushDot()
        {
            if (_dotSince < 0f) return;
            ModConfig? cfg = Mod.Config;
            float interval = (cfg == null ? 400 : cfg.DamageOverTimeIntervalMs.Value) / 1000f;
            if (Time.unscaledTime - _dotSince < interval) return;
            float lost = _dotLost;
            _dotLost = 0f;
            _dotSince = -1f;
            float current, max;
            if (!GameState.TryGetHealth(out current, out max)) return;
            if (current <= 0f || GameState.PlayerIsDead)
            {
                Mod.Submit(HapticEvent.Health(current, max));
                return;
            }
            Mod.Submit(HapticEvent.Damage(lost, current, max, 0L));
        }

        // ---------------------------------------------------------------- death and revival

        public static void OnDeath()
        {
            _deathLatch = true;
            _dotLost = 0f;
            _dotSince = -1f;
            Mod.Submit(HapticEvent.Death());
        }

        /// <summary>Called from hooks and every frame: the player is back when out of the dead state with health above zero.</summary>
        public static void CheckRevive()
        {
            if (!_deathLatch) return;
            Player? p = GameState.Player;
            if (p == null)
            {
                // The level is gone (back to the menu): nothing left to revive here.
                _deathLatch = false;
                Mod.Submit(HapticEvent.Revive());
                return;
            }
            if (p.fsm == null || p.fsm.State == PlayerStateType.Dead) return;
            float current, max;
            if (!GameState.TryGetHealth(out current, out max) || !(current > 0f)) return;
            _deathLatch = false;
            Mod.Submit(HapticEvent.Revive(current, max));
        }
    }

    // ==================================================================== patches

    [HarmonyPatch(typeof(PlayerParryState), nameof(PlayerParryState.AccurateParry),
        new[] { typeof(ParryResultData), typeof(ParryParam), typeof(DamageDealer) })]
    internal static class AccurateParryPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ParryResultData parryResultData, DamageDealer bindDamage)
        {
            try
            {
                // The analyzer mistakes this read of a struct field for a write.
#pragma warning disable Harmony003
                bool countered = parryResultData.isCountered;
#pragma warning restore Harmony003
                CombatEvents.OnParry(true, countered, bindDamage);
            }
            catch (Exception ex)
            {
                Mod.Report("hook:parry-accurate", ex);
            }
        }
    }

    [HarmonyPatch(typeof(PlayerParryState), "NonAccurateParry",
        new[] { typeof(EffectHitData), typeof(ParryParam), typeof(DamageDealer) })]
    internal static class NonAccurateParryPatch
    {
        [HarmonyPostfix]
        private static void Postfix(DamageDealer bindDamage)
        {
            try
            {
                CombatEvents.OnParry(false, false, bindDamage);
            }
            catch (Exception ex)
            {
                Mod.Report("hook:parry-imprecise", ex);
            }
        }
    }

    [HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth.ReceiveDamage),
        new[] { typeof(DamageDealer), typeof(EffectHitData) })]
    internal static class ReceiveDamagePatch
    {
        [HarmonyPrefix]
        private static void Prefix(PlayerHealth __instance, DamageDealer damageDealer, out DamageSnapshot __state)
        {
            __state = default(DamageSnapshot);
            try
            {
                __state = CombatEvents.BeforeDamage(__instance, damageDealer);
            }
            catch (Exception ex)
            {
                Mod.Report("hook:damage-before", ex);
            }
        }

        [HarmonyPostfix]
        private static void Postfix(PlayerHealth __instance, bool __result, DamageSnapshot __state)
        {
            try
            {
                CombatEvents.AfterDamage(__instance, __result, __state);
            }
            catch (Exception ex)
            {
                Mod.Report("hook:damage-after", ex);
            }
        }
    }

    [HarmonyPatch(typeof(PlayerHealth), nameof(PlayerHealth.ReceiveDOT_Damage), new[] { typeof(float) })]
    internal static class ReceiveDotDamagePatch
    {
        [HarmonyPrefix]
        private static void Prefix(PlayerHealth __instance)
        {
            try
            {
                CombatEvents.BeforeDot(__instance);
            }
            catch (Exception ex)
            {
                Mod.Report("hook:dot-before", ex);
            }
        }

        [HarmonyPostfix]
        private static void Postfix(PlayerHealth __instance)
        {
            try
            {
                CombatEvents.AfterDot(__instance);
            }
            catch (Exception ex)
            {
                Mod.Report("hook:dot-after", ex);
            }
        }
    }

    [HarmonyPatch(typeof(PlayerDeadState), nameof(PlayerDeadState.OnStateEnter))]
    internal static class DeadStateEnterPatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            try
            {
                CombatEvents.OnDeath();
            }
            catch (Exception ex)
            {
                Mod.Report("hook:death", ex);
            }
        }
    }

    [HarmonyPatch(typeof(PlayerDeadState), nameof(PlayerDeadState.OnStateExit))]
    internal static class DeadStateExitPatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            try
            {
                CombatEvents.CheckRevive();
            }
            catch (Exception ex)
            {
                Mod.Report("hook:revive", ex);
            }
        }
    }
}
