using System;

namespace DualSenseHaptics.Core
{
    /// <summary>What a game adapter can tell the engine. Values are stable: they are written to logs.</summary>
    public enum HapticEventKind
    {
        None = 0,
        /// <summary>A parry the game judged as perfect.</summary>
        ParryPerfect = 1,
        /// <summary>A parry the game judged as imprecise.</summary>
        ParryImprecise = 2,
        /// <summary>An enemy attack connected with the player. Input for the late-parry heuristic. Arg = <see cref="ImpactFlags"/>.</summary>
        ParryableImpact = 3,
        /// <summary>The player physically pressed the parry button on this frame.</summary>
        ParryPressed = 4,
        /// <summary>Health was really lost. A = lost, B = current, C = max.</summary>
        Damage = 5,
        /// <summary>Health snapshot. B = current, C = max.</summary>
        Health = 6,
        /// <summary>Charged attack progress. A = 0..1, Arg = trigger side (0 left, 1 right) or -1 when the attack is not on a trigger.</summary>
        ChargeProgress = 7,
        ChargeEnded = 8,
        /// <summary>Talisman explosion is being prepared. Send every frame while it lasts. A = 0..1, or negative for time-based ramp.</summary>
        TalismanPrepare = 9,
        TalismanDetonated = 10,
        TalismanCancelled = 11,
        Death = 12,
        /// <summary>B = current, C = max (negative when unknown).</summary>
        Revive = 13,
        /// <summary>The game's own vibration request. A = low, B = high, C = seconds.</summary>
        NativeRumble = 14,
        NativeRumbleStop = 15,
        /// <summary>Arg = <see cref="SuspendReason"/>.</summary>
        Suspend = 16,
        /// <summary>B = current, C = max (negative when unknown).</summary>
        Resume = 17,
        DemoBegin = 18,
        DemoEnd = 19,
        /// <summary>A late parry attempt the game (or the adapter) is already sure about.</summary>
        ParryLate = 20,
        /// <summary>The game no longer has a health value (the level was left): forget it and end the low-health alert.</summary>
        HealthUnknown = 21,
        /// <summary>
        /// What the game is doing with the parry presses it keeps in its input buffer. Optional: a game
        /// that reports it makes the late-parry heuristic wait for the fate of the press. Arg = <see cref="PressStatus"/>.
        /// </summary>
        ParryPressStatus = 22,
    }

    /// <summary>Fate of the parry presses a game keeps for a while (input buffering).</summary>
    public enum PressStatus
    {
        /// <summary>The game holds a press it may still turn into a parry. Send BEFORE the press event of the same frame.</summary>
        Held = 0,
        /// <summary>The game dropped every press it held without using it.</summary>
        Unused = 1,
        /// <summary>The game used a press it held (a parry, a counter, anything).</summary>
        Used = 2,
    }

    /// <summary>Evidence attached to <see cref="HapticEventKind.ParryableImpact"/>.</summary>
    [Flags]
    public enum ImpactFlags
    {
        None = 0,
        /// <summary>The attack could have been parried with a normal parry.</summary>
        Parryable = 1,
        /// <summary>The player was facing so that a parry would have worked.</summary>
        FacingOk = 2,
        /// <summary>Part of a multi-hit chain without a reliable per-hit identity.</summary>
        Chained = 4,
    }

    /// <summary>One thing that happened in the game. Cheap to create; safe to submit from hooks.</summary>
    public struct HapticEvent
    {
        public HapticEventKind Kind;
        /// <summary>Identity of the contact (0 = unknown). Only compared for equality; never logged as a device id.</summary>
        public long ContactId;
        public float A;
        public float B;
        public float C;
        public int Arg;
        /// <summary>True for demo events. Simulated events never touch real health tracking.</summary>
        public bool Simulated;

        public HapticEvent AsSimulated()
        {
            HapticEvent e = this;
            e.Simulated = true;
            return e;
        }

        public static HapticEvent ParryPerfect(long contactId = 0)
        {
            return new HapticEvent { Kind = HapticEventKind.ParryPerfect, ContactId = contactId };
        }

        public static HapticEvent ParryImprecise(long contactId = 0)
        {
            return new HapticEvent { Kind = HapticEventKind.ParryImprecise, ContactId = contactId };
        }

        public static HapticEvent ParryLate(long contactId = 0)
        {
            return new HapticEvent { Kind = HapticEventKind.ParryLate, ContactId = contactId };
        }

        public static HapticEvent ParryableImpact(long contactId, ImpactFlags flags)
        {
            return new HapticEvent { Kind = HapticEventKind.ParryableImpact, ContactId = contactId, Arg = (int)flags };
        }

        public static HapticEvent ParryPressed()
        {
            return new HapticEvent { Kind = HapticEventKind.ParryPressed };
        }

        /// <summary>Report it when it changes, not every frame.</summary>
        public static HapticEvent ParryPressStatus(PressStatus status)
        {
            return new HapticEvent { Kind = HapticEventKind.ParryPressStatus, Arg = (int)status };
        }

        /// <summary>Health really lost by one hit, with the health after it.</summary>
        public static HapticEvent Damage(float lost, float current, float max, long contactId = 0)
        {
            return new HapticEvent { Kind = HapticEventKind.Damage, A = lost, B = current, C = max, ContactId = contactId };
        }

        public static HapticEvent Health(float current, float max)
        {
            return new HapticEvent { Kind = HapticEventKind.Health, B = current, C = max };
        }

        /// <summary>There is no health to speak of any more (for example, back at the title screen).</summary>
        public static HapticEvent HealthUnknown()
        {
            return new HapticEvent { Kind = HapticEventKind.HealthUnknown };
        }

        /// <param name="side">Trigger the charged attack is bound to, or null when it is on a regular button.</param>
        public static HapticEvent ChargeProgress(TriggerSide? side, float progress)
        {
            return new HapticEvent { Kind = HapticEventKind.ChargeProgress, A = progress, Arg = side.HasValue ? (int)side.Value : -1 };
        }

        public static HapticEvent ChargeEnded()
        {
            return new HapticEvent { Kind = HapticEventKind.ChargeEnded };
        }

        /// <param name="progress">0..1 when the game exposes real progress; negative to ramp by time.</param>
        public static HapticEvent TalismanPrepare(float progress = -1f)
        {
            return new HapticEvent { Kind = HapticEventKind.TalismanPrepare, A = progress };
        }

        public static HapticEvent TalismanDetonated()
        {
            return new HapticEvent { Kind = HapticEventKind.TalismanDetonated };
        }

        public static HapticEvent TalismanCancelled()
        {
            return new HapticEvent { Kind = HapticEventKind.TalismanCancelled };
        }

        public static HapticEvent Death()
        {
            return new HapticEvent { Kind = HapticEventKind.Death };
        }

        public static HapticEvent Revive(float current = -1f, float max = -1f)
        {
            return new HapticEvent { Kind = HapticEventKind.Revive, B = current, C = max };
        }

        public static HapticEvent NativeRumble(float low, float high, float seconds)
        {
            return new HapticEvent { Kind = HapticEventKind.NativeRumble, A = low, B = high, C = seconds };
        }

        public static HapticEvent NativeRumbleStop()
        {
            return new HapticEvent { Kind = HapticEventKind.NativeRumbleStop };
        }

        public static HapticEvent Suspend(SuspendReason reason)
        {
            return new HapticEvent { Kind = HapticEventKind.Suspend, Arg = (int)reason };
        }

        public static HapticEvent Resume(float current = -1f, float max = -1f)
        {
            return new HapticEvent { Kind = HapticEventKind.Resume, B = current, C = max };
        }

        public static HapticEvent DemoBegin()
        {
            return new HapticEvent { Kind = HapticEventKind.DemoBegin, Simulated = true };
        }

        public static HapticEvent DemoEnd()
        {
            return new HapticEvent { Kind = HapticEventKind.DemoEnd, Simulated = true };
        }
    }
}
