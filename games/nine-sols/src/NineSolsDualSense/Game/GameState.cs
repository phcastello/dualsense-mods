using System;
using DualSenseHaptics.Core;
using UnityEngine;

namespace NineSolsDualSense
{
    /// <summary>
    /// Read-only view of the game. Nothing here changes game state, consumes input or creates
    /// objects: only fields and getters the game itself reads every frame, and never the
    /// singletons' creating accessor.
    /// </summary>
    internal static class GameState
    {
        /// <summary>The player, or null outside a level.</summary>
        public static Player? Player
        {
            get
            {
                try
                {
                    if (!SingletonBehaviour<GameCore>.IsAvailable()) return null;
                    GameCore? core = SingletonBehaviour<GameCore>.InstanceRaw;
                    if (core == null) return null;
                    Player? p = core.player;
                    return p == null ? null : p;
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }

        public static PlayerInputBinder? Binder
        {
            get
            {
                try
                {
                    PlayerInputBinder? b = SingletonBehaviour<PlayerInputBinder>.InstanceRaw;
                    return b == null ? null : b;
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }

        public static PlayerMainAbilityCollection? Abilities
        {
            get
            {
                try
                {
                    if (!SingletonBehaviour<GameCore>.IsAvailable()) return null;
                    GameCore? core = SingletonBehaviour<GameCore>.InstanceRaw;
                    if (core == null) return null;
                    PlayerMainAbilityCollection? a = core.playerAbilityCollection;
                    return a == null ? null : a;
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }

        /// <summary>A level is loaded and being played (not loading, not changing scene).</summary>
        public static bool InLevel
        {
            get
            {
                try
                {
                    if (!SingletonBehaviour<GameCore>.IsAvailable()) return false;
                    GameCore? core = SingletonBehaviour<GameCore>.InstanceRaw;
                    return core != null && core.currentCoreState == GameCore.GameCoreState.Playing;
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        /// <summary>A level exists but is loading, unloading or changing scene.</summary>
        public static bool InTransition
        {
            get
            {
                try
                {
                    if (DestroyAllGameObjects.DestroyingAll) return true;
                    if (!SingletonBehaviour<GameCore>.IsAvailable()) return false;
                    GameCore? core = SingletonBehaviour<GameCore>.InstanceRaw;
                    return core != null && core.currentCoreState != GameCore.GameCoreState.Playing;
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        /// <summary>The game is paused by a menu (hit-stop and slow motion do not count).</summary>
        public static bool Paused
        {
            get
            {
                try
                {
                    // Two separate switches: the pause of the time manager, and the freeze behind the
                    // game's own report window (F8). Not RCGTime.IsPaused: hit-stop would count too.
                    if (TimePauseManager.GlobalSimulationSpeed == 0f || RCGTime.GlobalSimulationSpeed == 0f) return true;
                    TimePauseManager? manager = SingletonBehaviour<TimePauseManager>.InstanceRaw;
                    if (manager == null) return false;
                    TimeScaleModifier? ui = manager.uiTimeScaleModifier;
                    return ui != null && ui.finalTimeScale == 0f;
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        /// <summary>Reads the player's health. False when there is no trustworthy value yet.</summary>
        public static bool TryGetHealth(out float current, out float max)
        {
            current = 0f;
            max = 0f;
            try
            {
                if (!InLevel) return false;
                Player? p = Player;
                if (p == null) return false;
                PlayerHealth? h = p.health;
                if (h == null || h.maxHealth == null) return false;
                max = h.maxHealth.Value;
                if (!(max > 0f)) return false;
                current = h.currentValue;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static bool PlayerIsDead
        {
            get
            {
                try
                {
                    Player? p = Player;
                    return p != null && p.fsm != null && p.fsm.State == PlayerStateType.Dead;
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        /// <summary>Health for a Resume/Revive event: the real values, or "unknown".</summary>
        public static HapticEvent ResumeEvent()
        {
            float current, max;
            return TryGetHealth(out current, out max) ? HapticEvent.Resume(current, max) : HapticEvent.Resume();
        }

        /// <summary>Identity of one contact: which hitbox, on which frame. Runtime-only numbers.</summary>
        public static long ContactId(UnityEngine.Object? source)
        {
            try
            {
                if (source == null) return 0L;
                return ((long)(uint)source.GetInstanceID() << 32) | (uint)Time.frameCount;
            }
            catch (Exception)
            {
                return 0L;
            }
        }
    }
}
