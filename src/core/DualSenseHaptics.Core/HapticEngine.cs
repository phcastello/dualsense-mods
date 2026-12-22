using System;
using System.Globalization;

namespace DualSenseHaptics.Core
{
    /// <summary>The effects the engine can play on the rumble motors. Values are stable: they are written to logs.</summary>
    public enum EffectKind
    {
        None = 0,
        ParryPerfect = 1,
        ParryImprecise = 2,
        ParryLate = 3,
        Damage = 4,
        TalismanPrepare = 5,
        TalismanDetonation = 6,
        Death = 7,
        /// <summary>The game's own vibration, passed through when the mod has nothing of its own to play.</summary>
        Native = 8,
    }

    /// <summary>
    /// Receives game events and decides what the controller does: which rumble pattern plays,
    /// which one wins when several overlap, how long it lasts, when it is cancelled, when the
    /// lightbar alerts about low health and when everything is given back.
    ///
    /// Single-threaded: call <see cref="Submit"/> and <see cref="Tick"/> from the same thread.
    /// Neither waits on anything; both swallow their own errors so the game loop is never broken.
    /// The engine is the only emitter: one rumble value per tick, chosen by priority, never summed.
    /// </summary>
    public sealed class HapticEngine
    {
        public const string CoreVersion = "0.1.0";

        private const int PriorityDeath = 100;
        private const int PriorityParryLate = 80;
        private const int PriorityParry = 70;
        private const int PriorityDetonation = 60;
        private const int PriorityDamage = 50;
        private const int PriorityPrepare = 20;
        private const int PriorityNative = 0;

        private const int GroupParry = 0;
        private const int GroupDamage = 1;
        private const int GroupLate = 2;
        private const int GroupDetonation = 3;
        private const int GroupImpact = 4;
        private const int GroupCount = 5;

        /// <summary>
        /// A short effect asked for during one long frame would begin and end between two ticks. It is
        /// then played from the first tick instead, unless it is older than this (seconds).
        /// </summary>
        private const double LateStartLimit = 0.25;

        private const double ContinuousLogSeconds = 0.1;
        private const double RetrySeconds = 0.25;
        private const int MaxRetries = 40;
        private const int MaxErrorRecords = 50;

        private sealed class Instance
        {
            public EffectKind Kind;
            public int Priority;
            public double Start;
            public double Created;
            public long ContactId;
            public RumblePattern? Pattern;
            public bool Owned;
            public bool Sustained;
            public double LastFeed;
            public float Progress = -1f;
            public float Lost;
            public float Max;
            /// <summary>ParryLate only: damage reported until this time belongs to the same hit.</summary>
            public double AbsorbUntil = double.NegativeInfinity;
            /// <summary>A tick has already had the chance to play this effect.</summary>
            public bool Ticked;
            /// <summary>It took the place of an effect still on the motors: a moment of silence must come first.</summary>
            public bool NeedsGap;
            /// <summary>How long that silence is (seconds).</summary>
            public double Silence;
            /// <summary>When it first reached the motors. NaN while it has only been hidden under a stronger one.</summary>
            public double FeltAt = double.NaN;
        }

        /// <summary>A log that throws is switched off; it never stops an effect or reaches the game.</summary>
        private sealed class GuardedLog : IHapticLog
        {
            private readonly IHapticLog _inner;
            private bool _broken;

            public GuardedLog(IHapticLog inner)
            {
                _inner = inner;
            }

            public bool Enabled
            {
                get
                {
                    if (_broken) return false;
                    try
                    {
                        return _inner.Enabled;
                    }
                    catch (Exception)
                    {
                        _broken = true;
                        return false;
                    }
                }
            }

            public void Write(HapticLogRecord record)
            {
                if (_broken) return;
                try
                {
                    _inner.Write(record);
                }
                catch (Exception)
                {
                    _broken = true;
                }
            }

            public void Flush()
            {
                if (_broken) return;
                try
                {
                    _inner.Flush();
                }
                catch (Exception)
                {
                    _broken = true;
                }
            }
        }

        private struct HealthState
        {
            public bool Known;
            public float Current;
            public float Max;
        }

        private readonly IHapticClock _clock;
        private readonly IHapticOutput _output;
        private readonly IHapticLog _log;
        private readonly double _t0;
        private HapticSettings _settings;

        private Instance? _death;
        private Instance? _parry;
        private Instance? _talisman;
        private Instance? _damage;
        private Instance? _native;
        /// <summary>The effect whose values were last sent to the motors (null when they were told to stop).</summary>
        private Instance? _emitted;
        private double _lastOwnedEnd = double.NegativeInfinity;
        /// <summary>An effect the player set to strength 0 "plays" until this time: it only keeps the game's vibration away.</summary>
        private double _mutedUntil = double.NegativeInfinity;

        private const int DupMemory = 8;
        private readonly double[] _dupTime = new double[GroupCount * DupMemory];
        private readonly long[] _dupContact = new long[GroupCount * DupMemory];
        private readonly int[] _dupNext = new int[GroupCount];

        private readonly LateParryDetector _late = new LateParryDetector();
        private readonly LowHealthMonitor _monitor = new LowHealthMonitor();

        private HealthState _realHealth;
        private HealthState _demoHealth;
        private bool _realDead;
        private bool _demoDead;
        private bool _realHeld;
        private bool _demoHeld;
        private double _realDeathTime;
        private double _demoDeathTime;

        private bool _suspended;
        private SuspendReason _suspendReason;
        private bool _demoActive;
        private bool _disposed;

        // rumble channel
        private float _sentLow = float.NaN;
        private float _sentHigh = float.NaN;
        private double _quietSince = double.NegativeInfinity;      // when the motors last went from on to off
        private double _rumbleLastSend = double.NegativeInfinity;
        private double _zeroConfirmAt = double.NaN;    // NaN = nothing to confirm
        private const double StopRetrySeconds = 0.1;
        private const int MaxStopRetries = 100;       // about ten seconds of trying
        private bool _stopRetry;
        private double _stopRetryAt;
        private int _stopRetries;

        // lightbar channel
        private bool _alertActive;
        private double _alertStart;
        private bool _lightbarOwned;
        private bool _lightbarTouched;
        private byte _sentR, _sentG, _sentB;
        private bool _lightbarUnsure;
        private double _lightbarLastSend = double.NegativeInfinity;
        private bool _lightbarLogged;
        private OutputStatus _lightbarLastStatus;
        private bool _restorePending;
        private double _restoreRetryAt;
        private int _restoreRetries;

        // trigger channel
        private bool _charging;
        private int _chargeSide = -1;
        private float _chargeProgress;
        private double _chargeLastFeed;
        private readonly bool[] _triggerOn = new bool[2];
        private readonly float[] _triggerSent = new float[2];
        private readonly double[] _triggerLastSend = { double.NegativeInfinity, double.NegativeInfinity };
        private readonly bool[] _triggerClearPending = new bool[2];
        private readonly double[] _triggerRetryAt = new double[2];
        private readonly int[] _triggerRetries = new int[2];
        private bool _triggersTouched;

        // talisman preparation that hit its time limit: stays quiet until the game stops reporting it
        private bool _prepTimedOut;
        private double _prepLastFeed;

        // log throttling for per-frame events
        private double _chargeLogAt = double.NegativeInfinity;
        private string? _chargeLogStatus;
        private double _prepLogAt = double.NegativeInfinity;
        private string? _prepLogStatus;
        private int _errorCount;
        private bool _unsupportedRumbleLogged, _unsupportedLightbarLogged, _unsupportedTriggerLogged;

        public HapticEngine(IHapticClock clock, IHapticOutput output, HapticSettings? settings = null, IHapticLog? log = null)
        {
            if (clock == null) throw new ArgumentNullException("clock");
            if (output == null) throw new ArgumentNullException("output");
            _clock = clock;
            _output = output;
            _log = new GuardedLog(log ?? NullHapticLog.Instance);
            _settings = settings ?? new HapticSettings();
            _settings.Sanitize();
            _t0 = Now();
            for (int i = 0; i < _dupTime.Length; i++) _dupTime[i] = double.NegativeInfinity;
        }

        /// <summary>Live settings. Edit the fields and call <see cref="HapticSettings.Sanitize"/>, or assign a new object.</summary>
        public HapticSettings Settings
        {
            get { return _settings; }
            set
            {
                _settings = value ?? new HapticSettings();
                _settings.Sanitize();
            }
        }

        public bool IsSuspended { get { return _suspended; } }
        public SuspendReason SuspendedBecause { get { return _suspendReason; } }
        public bool IsDemoActive { get { return _demoActive; } }
        public bool IsDisposed { get { return _disposed; } }
        public bool IsLowHealthAlertActive { get { return _alertActive; } }
        public bool IsCharging { get { return _charging; } }

        /// <summary>The effect that currently owns the rumble motors.</summary>
        public EffectKind CurrentEffect
        {
            get
            {
                Instance? top = PickTop(Now());
                return top == null ? EffectKind.None : top.Kind;
            }
        }

        /// <summary>First line of a log session: what produced it. No personal or device data.</summary>
        public void WriteSessionHeader(string game, string modVersion, string? extra = null)
        {
            if (!_log.Enabled) return;
            string text = "mod=" + modVersion + ";core=" + CoreVersion + ";output=" + SafeName() + ";caps=" + SafeCaps();
            if (!string.IsNullOrEmpty(extra)) text += ";" + extra;
            _log.Write(new HapticLogRecord { T = Rel(Now()), Type = HapticLogRecord.TypeSession, Name = game ?? "", Text = text });
        }

        /// <summary>Lets an adapter record its own problems in the same log.</summary>
        public void LogError(string where, string message)
        {
            LogErrorAt(Now(), where, message);
        }

        private void LogErrorAt(double now, string where, string message)
        {
            if (_errorCount >= MaxErrorRecords) return;
            _errorCount++;
            if (_log.Enabled)
            {
                _log.Write(new HapticLogRecord { T = Rel(now), Type = HapticLogRecord.TypeError, Name = where ?? "", Text = message });
            }
        }

        /// <summary>Lets an adapter record a state note (for example "attack is on a face button").</summary>
        public void LogState(string name, string text)
        {
            if (_log.Enabled)
            {
                _log.Write(new HapticLogRecord { T = Rel(Now()), Type = HapticLogRecord.TypeState, Name = name ?? "", Text = text });
            }
        }

        // ------------------------------------------------------------------ events

        /// <summary>Tells the engine something happened. Returns immediately.</summary>
        public void Submit(HapticEvent e)
        {
            if (_disposed) return;
            double now = Now();
            string? status;
            try
            {
                status = Handle(now, ref e);
            }
            catch (Exception ex)
            {
                status = "error";
                SafeSilence(now);
                LogErrorAt(now, "submit:" + e.Kind, ex.GetType().Name + ": " + ex.Message);
            }
            LogEvent(now, ref e, status);
        }

        private string? Handle(double now, ref HapticEvent e)
        {
            switch (e.Kind)
            {
                case HapticEventKind.None:
                    return "ignored";
                case HapticEventKind.Suspend:
                    DoSuspend(now, (SuspendReason)e.Arg);
                    return null;
                case HapticEventKind.Resume:
                    DoResume(now, e.B, e.C);
                    return null;
                case HapticEventKind.DemoBegin:
                    return BeginDemo(now);
                case HapticEventKind.DemoEnd:
                    if (!_demoActive) return "no demo running";
                    EndDemo(now, "ended");
                    return null;
            }

            if (e.Simulated && !_demoActive) return "no demo running";
            if (!e.Simulated && _demoActive)
            {
                TrackRealOnly(now, ref e);
                return "demo running";
            }
            if (_suspended)
            {
                if (!e.Simulated) TrackRealOnly(now, ref e);
                return "suspended";
            }

            switch (e.Kind)
            {
                case HapticEventKind.ParryPerfect:
                    return OnParry(now, ref e, EffectKind.ParryPerfect, _settings.ParryPerfect);
                case HapticEventKind.ParryImprecise:
                    return OnParry(now, ref e, EffectKind.ParryImprecise, _settings.ParryImprecise);
                case HapticEventKind.ParryLate:
                    // The adapter is sure: whatever the heuristic was still weighing is settled.
                    _late.Discard("discarded: the adapter reported the late attempt");
                    return StartLate(now, e.ContactId, double.NaN);
                case HapticEventKind.ParryableImpact:
                    if (!_settings.ParryLate.Enabled || !_settings.ParryLate.HeuristicEnabled) return "late heuristic disabled";
                    // The same contact reported twice is one attack, not two close ones.
                    if (e.ContactId != 0 && IsDuplicate(now, GroupImpact, e.ContactId))
                    {
                        const ImpactFlags CleanHit = ImpactFlags.Parryable | ImpactFlags.FacingOk;
                        if (((ImpactFlags)e.Arg & (CleanHit | ImpactFlags.Chained)) != CleanHit &&
                            _late.Discard("discarded: contradictory reports of one impact"))
                        {
                            LogStateAt(now, "late", _late.LastDecision);
                        }
                        return "duplicate";
                    }
                    // Another attack connected while a late press was waiting: ambiguous, so no signal.
                    if (_late.CancelPending()) LogStateAt(now, "late", "cancelled: another impact before confirmation");
                    _late.OnImpact(now, e.ContactId, (ImpactFlags)e.Arg, _settings.ParryLate);
                    return _late.HasCandidate ? null : _late.LastDecision;
                case HapticEventKind.ParryPressed:
                {
                    if (!_settings.ParryLate.Enabled || !_settings.ParryLate.HeuristicEnabled) return "late heuristic disabled";
                    long contact;
                    double impactTime;
                    if (_late.OnPress(now, _settings.ParryLate, Held, out contact, out impactTime))
                    {
                        return StartLate(now, contact, impactTime);
                    }
                    // Nothing waits for a confirmation while dead.
                    if (IsDead && _late.CancelPending()) return "dead";
                    return _late.LastDecision;
                }
                case HapticEventKind.ParryPressStatus:
                    return OnPressStatus(now, (PressStatus)e.Arg);
                case HapticEventKind.Damage:
                    return OnDamage(now, ref e);
                case HapticEventKind.Health:
                    return OnHealth(now, ref e);
                case HapticEventKind.HealthUnknown:
                    if (_demoActive) _demoHealth = default(HealthState); else _realHealth = default(HealthState);
                    EvaluateLowHealth(now, false);
                    return null;
                case HapticEventKind.ChargeProgress:
                    return OnCharge(now, ref e);
                case HapticEventKind.ChargeEnded:
                    EndCharge(now, "ended");
                    return null;
                case HapticEventKind.TalismanPrepare:
                    return OnTalismanPrepare(now, ref e);
                case HapticEventKind.TalismanDetonated:
                    return OnTalismanDetonated(now);
                case HapticEventKind.TalismanCancelled:
                    _prepTimedOut = false;
                    if (_talisman != null && _talisman.Kind == EffectKind.TalismanPrepare)
                    {
                        EndInstance(now, ref _talisman, "cancelled");
                        return null;
                    }
                    return "nothing to cancel";
                case HapticEventKind.Death:
                    return OnDeath(now);
                case HapticEventKind.Revive:
                    OnRevive(now, e.B, e.C, "revive");
                    return null;
                case HapticEventKind.NativeRumble:
                    return OnNative(now, ref e);
                case HapticEventKind.NativeRumbleStop:
                    if (_native != null) EndInstance(now, ref _native, "stopped by the game");
                    return null;
                default:
                    return "unknown event";
            }
        }

        /// <summary>While a demo runs or the engine is suspended, real events only keep health tracking current.</summary>
        private void TrackRealOnly(double now, ref HapticEvent e)
        {
            switch (e.Kind)
            {
                case HapticEventKind.Damage:
                case HapticEventKind.Health:
                    StoreHealth(ref _realHealth, e.B, e.C);
                    break;
                case HapticEventKind.HealthUnknown:
                    _realHealth = default(HealthState);
                    break;
                case HapticEventKind.Death:
                    if (!_realDead) _realDeathTime = now;
                    _realDead = true;
                    break;
                case HapticEventKind.ParryPressStatus:
                    if (e.Arg >= (int)PressStatus.Held && e.Arg <= (int)PressStatus.Used) _realHeld = (PressStatus)e.Arg == PressStatus.Held;
                    break;
                case HapticEventKind.Revive:
                    _realDead = false;
                    StoreHealth(ref _realHealth, e.B, e.C);
                    break;
            }
        }

        private static void StoreHealth(ref HealthState h, float current, float max)
        {
            if (float.IsNaN(current) || float.IsNaN(max) || float.IsInfinity(current) || float.IsInfinity(max)) return;
            if (!(max > 0f) || current < 0f) return;
            h.Known = true;
            h.Current = current;
            h.Max = max;
        }

        private bool IsDead { get { return _demoActive ? _demoDead : _realDead; } }
        private double DeathTime { get { return _demoActive ? _demoDeathTime : _realDeathTime; } }

        /// <summary>The game says it still holds a parry press it may use.</summary>
        private bool Held { get { return _demoActive ? _demoHeld : _realHeld; } }

        private string? OnPressStatus(double now, PressStatus status)
        {
            if (status != PressStatus.Held && status != PressStatus.Unused && status != PressStatus.Used) return "unknown status";
            bool held = status == PressStatus.Held;
            if (_demoActive) _demoHeld = held; else _realHeld = held;
            if (status == PressStatus.Used && _late.CancelPending())
            {
                // The press that looked late was used by the game after all: not a clean late case.
                return "late signal cancelled: the game used the press";
            }
            return null;
        }

        private void SetDead(bool dead)
        {
            if (_demoActive) _demoDead = dead; else _realDead = dead;
        }

        private void SetHealth(float current, float max)
        {
            if (_demoActive) StoreHealth(ref _demoHealth, current, max);
            else StoreHealth(ref _realHealth, current, max);
        }

        private HealthState GetHealth()
        {
            return _demoActive ? _demoHealth : _realHealth;
        }

        /// <summary>
        /// True when the same contact was already reported a moment ago. Remembers the last few
        /// contacts of each family, so two hits reported twice in any order (A, B, A, B) still count once each.
        /// </summary>
        private bool IsDuplicate(double now, int group, long contactId)
        {
            double window = _settings.DuplicateWindowMs / 1000.0;
            int first = group * DupMemory;
            for (int i = first; i < first + DupMemory; i++)
            {
                if (_dupContact[i] == contactId && now - _dupTime[i] <= window) return true;
            }
            int slot = first + _dupNext[group];
            _dupNext[group] = (_dupNext[group] + 1) % DupMemory;
            _dupTime[slot] = now;
            _dupContact[slot] = contactId;
            return false;
        }

        private string? OnParry(double now, ref HapticEvent e, EffectKind kind, ParrySettings ps)
        {
            if (_late.HasPending) LogStateAt(now, "late", "cancelled: a parry succeeded");
            _late.OnParrySuccess();
            if (IsDead) return "dead";
            if (!ps.Enabled) return "disabled";
            if (IsDuplicate(now, GroupParry, e.ContactId)) return "duplicate";
            // Only a pulse that is still playing absorbs a second parry of its kind. Decided by the
            // clock alone, so it does not depend on whether a tick happened to run in between.
            if (_parry != null && _parry.Kind == kind && IsAudible(_parry, now) && now - _parry.Created < _settings.CoalesceWindowMs / 1000.0)
            {
                return "coalesced with the previous parry";
            }
            RumblePattern pattern = kind == EffectKind.ParryPerfect ? EffectPatterns.ParryPerfect(_settings) : EffectPatterns.ParryImprecise(_settings);
            StartOwned(now, ref _parry, kind, PriorityParry, pattern, e.ContactId, true);
            return null;
        }

        private string? StartLate(double now, long contactId, double impactTime)
        {
            if (IsDead) return "dead";
            if (!_settings.ParryLate.Enabled) return "disabled";
            if (IsDuplicate(now, GroupLate, contactId)) return "duplicate";
            // The double pulse replaces the ordinary impact of the same hit instead of adding to it.
            if (_damage != null && !IsSilent(EffectKind.ParryLate))
            {
                bool sameHit = double.IsNaN(impactTime) || (contactId != 0 && contactId == _damage.ContactId) || Math.Abs(_damage.Created - impactTime) <= 0.05;
                if (sameHit) EndInstance(now, ref _damage, "replaced by ParryLate");
            }
            Instance late = StartOwned(now, ref _parry, EffectKind.ParryLate, PriorityParryLate, EffectPatterns.ParryLate(_settings), contactId, true);
            // A direct event names the hit only by its moment: damage reported together with it is that hit.
            if (double.IsNaN(impactTime)) late.AbsorbUntil = now + 0.05;
            return null;
        }

        private string? OnDamage(double now, ref HapticEvent e)
        {
            SetHealth(e.B, e.C);
            EvaluateLowHealth(now, false);
            // Damage without identity (poison, fire) is no other attack: it says nothing about the press.
            if (_late.HasPending && e.A > 0f && e.ContactId != 0 && now - _late.PendingImpact > 0.05 &&
                e.ContactId != _late.PendingContact && _late.CancelPending())
            {
                LogStateAt(now, "late", "cancelled: other damage before confirmation");
            }
            if (IsDead) return "dead";
            if (!_settings.Damage.Enabled) return "disabled";
            if (!(e.A > 0f)) return "no health lost";
            float max = e.C > 0f ? e.C : GetHealth().Max;
            if (!(max > 0f)) return "max health unknown";
            if (e.ContactId != 0 && IsDuplicate(now, GroupDamage, e.ContactId)) return "duplicate";
            if (_parry != null && _parry.Kind == EffectKind.ParryLate && IsAudible(_parry, now) &&
                ((e.ContactId != 0 && e.ContactId == _parry.ContactId) || now <= _parry.AbsorbUntil))
            {
                // The same hit, reported after its double pulse: the pulses stand for it, with no tail.
                return "replaced by ParryLate";
            }

            if (_damage != null && now - _damage.Created <= _settings.Damage.CombineWindowMs / 1000.0)
            {
                _damage.Lost += e.A;
                _damage.Max = max;
                _damage.Pattern = EffectPatterns.Damage(_settings, _damage.Lost, max);
                LogEffect(now, EffectKind.Damage, "combined", _damage.Lost);
                if (e.ContactId != 0 && _damage.ContactId == 0)
                {
                    // A real hit joined a tick of poison: from here on it is a hit, with all that goes with it.
                    _damage.ContactId = e.ContactId;
                    if (!IsSilent(EffectKind.Damage)) MakeRoomForHit(now, e.ContactId);
                    ReplaceRecentNative(now, EffectKind.Damage);
                }
                return null;
            }

            RumblePattern pattern = EffectPatterns.Damage(_settings, e.A, max);
            if (e.ContactId == 0 && _damage != null && _damage.ContactId != 0 && _damage.Pattern != null && _damage.Pattern.HeavyLeft(now - _damage.Start) > pattern.HeavyLeft(0.0))
            {
                // A tick of poison must not cut the impact of a real hit short.
                return "weaker than the impact still playing";
            }
            if (e.ContactId != 0 && !IsSilent(EffectKind.Damage)) MakeRoomForHit(now, e.ContactId);
            Instance inst = StartOwned(now, ref _damage, EffectKind.Damage, PriorityDamage, pattern, e.ContactId, false);
            inst.Lost = e.A;
            inst.Max = max;
            return null;
        }

        /// <summary>
        /// The long effects that outrank a hit would hide all of it. Once they have been felt for a
        /// moment they end, so a new hit is felt while it happens.
        /// </summary>
        private void MakeRoomForHit(double now, long contactId)
        {
            const double Felt = 0.15;
            if (_parry != null && _parry.Ticked && _parry.Kind == EffectKind.ParryImprecise && _parry.Pattern != null && _parry.ContactId != contactId)
            {
                _parry.Pattern = _parry.Pattern.Cut(Math.Max(Felt, now - _parry.Start));
            }
            if (_talisman != null && _talisman.Ticked && _talisman.Kind == EffectKind.TalismanDetonation && _talisman.Pattern != null)
            {
                double from = _talisman.FeltAt;
                if (double.IsNaN(from))
                {
                    // Hidden under a parry so far: its moment begins when that parry is over.
                    from = now;
                    if (_parry != null && _parry.Pattern != null) from = Math.Max(from, _parry.Start + _parry.Pattern.TotalSeconds);
                }
                _talisman.Pattern = _talisman.Pattern.Cut(Math.Max(from + Felt, now) - _talisman.Start);
            }
        }

        private string? OnHealth(double now, ref HapticEvent e)
        {
            SetHealth(e.B, e.C);
            if (IsDead && _settings.Death.ImplicitReviveMs > 0 && e.B > 0f && now - DeathTime >= _settings.Death.ImplicitReviveMs / 1000.0)
            {
                OnRevive(now, e.B, e.C, "implicit revive");
                return null;
            }
            EvaluateLowHealth(now, false);
            return null;
        }

        private string? OnDeath(double now)
        {
            if (IsDead) return "duplicate";
            SetDead(true);
            if (_demoActive) _demoDeathTime = now; else _realDeathTime = now;
            // With the death effect switched off, the game keeps its own vibration for this moment.
            ClearSlots(now, "death", true, _settings.Death.Enabled);
            EndCharge(now, "death");
            _late.Reset();
            _prepTimedOut = false;
            EvaluateLowHealth(now, false);
            if (!_settings.Death.Enabled) return "disabled";
            StartOwned(now, ref _death, EffectKind.Death, PriorityDeath, EffectPatterns.Death(_settings), 0, false);
            return null;
        }

        private void OnRevive(double now, float current, float max, string reason)
        {
            SetDead(false);
            ClearSlots(now, reason, true);
            EndCharge(now, reason);
            _late.Reset();
            _prepTimedOut = false;
            SetHealth(current, max);
            EvaluateLowHealth(now, true);
            SendRumble(now, 0f, 0f, false);
            LogStateAt(now, "life", reason);
        }

        private string? OnCharge(double now, ref HapticEvent e)
        {
            if (!_settings.Charge.Enabled) return "disabled";
            if (IsDead) return "dead";
            if (e.Arg < 0)
            {
                if (_charging) EndCharge(now, "attack is not on a trigger");
                return "attack is not on a trigger";
            }
            int side = e.Arg == 0 ? 0 : 1;
            if (_charging && _chargeSide != side) EndCharge(now, "side changed");
            _chargeSide = side;
            _chargeProgress = MathUtil.Clamp01(e.A);
            _chargeLastFeed = now;
            if (!_charging)
            {
                _charging = true;
                LogStateAt(now, "charge", "start " + (side == 0 ? "left" : "right"));
            }
            return null;
        }

        private void EndCharge(double now, string reason)
        {
            if (_charging)
            {
                _charging = false;
                LogStateAt(now, "charge", "end: " + reason);
            }
            _chargeSide = -1;
            _chargeLogAt = double.NegativeInfinity;
            for (int side = 0; side < 2; side++)
            {
                if (_triggerOn[side]) ClearTriggerNow(now, side);
            }
        }

        private string? OnTalismanPrepare(double now, ref HapticEvent e)
        {
            if (!_settings.Talisman.Enabled) return "disabled";
            if (IsDead) return "dead";
            if (_prepTimedOut)
            {
                _prepLastFeed = now;
                return "preparation timed out";
            }
            if (_talisman != null && _talisman.Kind == EffectKind.TalismanPrepare)
            {
                _talisman.LastFeed = now;
                if (e.A >= 0f) _talisman.Progress = MathUtil.Clamp01(e.A);
                return null;
            }
            if (_talisman != null && _talisman.Kind == EffectKind.TalismanDetonation)
            {
                return "detonation still playing";
            }
            _talisman = new Instance
            {
                Kind = EffectKind.TalismanPrepare,
                Priority = PriorityPrepare,
                Start = now,
                Created = now,
                Owned = true,
                Sustained = true,
                LastFeed = now,
                Progress = e.A >= 0f ? MathUtil.Clamp01(e.A) : -1f,
            };
            LogEffect(now, EffectKind.TalismanPrepare, "start", 0f);
            return null;
        }

        private string? OnTalismanDetonated(double now)
        {
            _prepTimedOut = false;
            if (!_settings.Talisman.Enabled) return "disabled";
            if (IsDead) return "dead";
            if (IsDuplicate(now, GroupDetonation, 0)) return "duplicate";
            StartOwned(now, ref _talisman, EffectKind.TalismanDetonation, PriorityDetonation, EffectPatterns.TalismanDetonation(_settings), 0, false);
            return null;
        }

        private string? OnNative(double now, ref HapticEvent e)
        {
            // A stop from the game is honoured first, whatever the mod is playing or has just played:
            // a vibration the game turned off must never come back afterwards.
            if (!(e.C > 0f) || (!(e.A > 0f) && !(e.B > 0f)))
            {
                if (_native != null) EndInstance(now, ref _native, "zero request");
                return "zero request";
            }
            if (!_settings.Native.PassThrough) return "pass-through disabled";
            Instance? owned = PickTopOwned(now);
            string? refused = null;
            // The preparation ramp has no accent of its own: a short vibration of the game (a talisman
            // sticking, a charge level reached) is felt over it. Every other mod effect replaces the game one.
            if (owned != null && !Shares(owned)) refused = "replaced by " + owned.Kind;
            else if (now < _mutedUntil) refused = "replaced by an effect set to strength 0";
            else if (now - LastOwnedEnd(now) < _settings.Native.SuppressAfterMs / 1000.0) refused = "suppressed after a mod effect";
            if (refused != null)
            {
                // The game's last request is the one that counts: the one it replaced does not come back.
                if (_native != null) EndInstance(now, ref _native, "replaced by a newer request of the game");
                return refused;
            }
            _native = new Instance
            {
                Kind = EffectKind.Native,
                Priority = PriorityNative,
                Start = now,
                Created = now,
                Owned = false,
                Pattern = EffectPatterns.Native(_settings, e.A, e.B, e.C),
            };
            LogEffect(now, EffectKind.Native, "start", 0f);
            return null;
        }

        /// <summary>
        /// When the last mod effect ended, by the clock: an effect that is over but was not switched
        /// off yet (no tick since) already counts, so the answer does not depend on the frame rate.
        /// </summary>
        private double LastOwnedEnd(double now)
        {
            double last = _lastOwnedEnd;
            if (_mutedUntil <= now && _mutedUntil > last) last = _mutedUntil;
            LaterEnd(ref last, _death, now);
            LaterEnd(ref last, _parry, now);
            LaterEnd(ref last, _talisman, now);
            LaterEnd(ref last, _damage, now);
            return last;
        }

        private static void LaterEnd(ref double last, Instance? inst, double now)
        {
            if (inst == null || Shares(inst) || inst.Pattern == null) return;
            double end = inst.Start + inst.Pattern.TotalSeconds;
            if (end <= now && end > last) last = end;
        }

        // ------------------------------------------------------------------ rumble instances

        private Instance StartOwned(double now, ref Instance? slot, EffectKind kind, int priority, RumblePattern pattern, long contactId, bool separate)
        {
            if (IsSilent(kind))
            {
                // It takes no slot, so it cuts and hides no other effect of the mod. The game's own
                // vibration for the same event still does not come back.
                Instance silent = new Instance { Kind = kind, Start = now, Created = now, ContactId = contactId, Pattern = pattern, Owned = true };
                LogEffect(now, kind, "silent (strength 0)", 0f);
                if (!Shares(silent))
                {
                    _mutedUntil = Math.Max(_mutedUntil, now + pattern.TotalSeconds);
                    ReplaceRecentNative(now, kind);
                }
                return silent;
            }
            double start = now;
            bool needsGap = false;
            double silence = 0.0;
            if (separate && _settings.RetriggerGapMs > 0)
            {
                // Two pulses right behind a hit would read as one group of three: they get a longer rest.
                silence = _settings.RetriggerGapMs / 1000.0;
                bool sameSlot = slot != null && !slot.Sustained && (IsAudible(slot, now) || (ReferenceEquals(slot, _emitted) && MotorsOn));
                if (!sameSlot && kind == EffectKind.ParryLate) silence = Math.Max(silence, (_settings.ParryLate.GapMs + 40) / 1000.0);
                if (sameSlot || (MotorsOn && WouldFuse(now, kind, pattern)))
                {
                    // Whatever is on the motors (a hit, a detonation, the game's own vibration, or one
                    // that is over but not switched off yet) would swallow this one.
                    start = now + silence;
                    needsGap = true;
                    if (!sameSlot) CutFelt(now, kind);
                }
                else if (!MotorsOn)
                {
                    // The motors stopped a moment ago: without the rest of the silence the two would
                    // feel like one longer vibration.
                    double rest = _quietSince + silence - now;
                    if (rest > 0.0 && now >= _quietSince) start = now + rest;
                }
            }
            if (slot != null) LogEffect(now, slot.Kind, "replaced by " + kind, 0f);
            Instance inst = new Instance
            {
                Kind = kind,
                Priority = priority,
                Start = start,
                Created = now,
                ContactId = contactId,
                Pattern = pattern,
                Owned = true,
                NeedsGap = needsGap,
                Silence = silence,
            };
            slot = inst;
            LogEffect(now, kind, "start", (float)pattern.TotalSeconds);
            if (!Shares(inst)) ReplaceRecentNative(now, kind);
            return inst;
        }

        /// <summary>Started right now, this effect would change neither motor enough to be noticed.</summary>
        private bool WouldFuse(double now, EffectKind kind, RumblePattern pattern)
        {
            // The game's vibration for this very event: ours takes its place, there is nothing to separate.
            if (_native != null && ReferenceEquals(_native, _emitted) && now - _native.Created <= _settings.Native.ReplaceWindowMs / 1000.0) return false;
            // A grainy effect drops by itself within its first beat: it needs no silence to be told apart.
            if (pattern.TextureHz > 0.0 && pattern.TextureDepth >= 0.5f) return false;
            const float Step = 0.3f;
            float low, high;
            pattern.Evaluate(0.0, out low, out high);
            float scale = _settings.MasterIntensity * StrengthOf(kind);
            low = MathUtil.Clamp(low * scale, 0f, _settings.MaxRumble);
            high = MathUtil.Clamp(high * scale, 0f, _settings.MaxRumble);
            return Math.Abs(low - _sentLow) < Step && Math.Abs(high - _sentHigh) < Step;
        }

        /// <summary>
        /// What a parry interrupts does not come back after it: its rest would fuse with the end of the
        /// parry. One that has only just begun is kept, or it would never be felt. The game's own
        /// vibration is not touched: the game replaces it itself when it asks for the one of the parry.
        /// </summary>
        private void CutFelt(double now, EffectKind by)
        {
            const double Felt = 0.08;
            string reason = "cut short by " + by;
            // NaN (never felt) compares as false: such an effect is kept.
            if (_damage != null && now - _damage.FeltAt >= Felt) EndInstance(now, ref _damage, reason);
            if (_talisman != null && !_talisman.Sustained && now - _talisman.FeltAt >= Felt) EndInstance(now, ref _talisman, reason);
        }

        /// <summary>The game's vibration for the same event arrives just before ours: ours replaces it.</summary>
        private void ReplaceRecentNative(double now, EffectKind by)
        {
            if (_native != null && now - _native.Created <= _settings.Native.ReplaceWindowMs / 1000.0)
            {
                EndInstance(now, ref _native, "replaced by " + by);
            }
        }

        /// <summary>
        /// Effects that are no event of the game: the preparation ramp and the ticks of continuous
        /// damage. The game's own vibration is felt over them instead of being replaced.
        /// </summary>
        private static bool Shares(Instance inst)
        {
            return inst.Owned && (inst.Sustained || (inst.Kind == EffectKind.Damage && inst.ContactId == 0));
        }

        private static bool IsAudible(Instance inst, double now)
        {
            if (inst.Sustained) return true;
            return inst.Pattern != null && now - inst.Start < inst.Pattern.TotalSeconds;
        }

        private void EndInstance(double now, ref Instance? slot, string reason)
        {
            if (slot == null) return;
            LogEffect(now, slot.Kind, "end: " + reason, 0f);
            if (slot.Owned && !Shares(slot)) _lastOwnedEnd = now;
            slot = null;
        }

        private void ClearSlots(double now, string reason, bool includeDeath, bool includeNative = true)
        {
            EndInstance(now, ref _parry, reason);
            EndInstance(now, ref _damage, reason);
            EndInstance(now, ref _talisman, reason);
            if (includeNative) EndInstance(now, ref _native, reason);
            if (includeDeath) EndInstance(now, ref _death, reason);
            _lastOwnedEnd = double.NegativeInfinity;
            _mutedUntil = double.NegativeInfinity;
        }

        private void ExpireSlot(double now, ref Instance? slot)
        {
            Instance? inst = slot;
            if (inst == null) return;
            if (inst.Sustained)
            {
                TalismanSettings t = _settings.Talisman;
                if (now - inst.LastFeed > t.StaleMs / 1000.0)
                {
                    EndInstance(now, ref slot, "interrupted (no longer reported)");
                }
                else if (now - inst.Start > t.PrepareMaxMs / 1000.0)
                {
                    EndInstance(now, ref slot, "time limit");
                    _prepTimedOut = true;
                    _prepLastFeed = inst.LastFeed;
                }
                return;
            }
            if (inst.Pattern == null || now - inst.Start >= inst.Pattern.TotalSeconds)
            {
                // It ended by the clock, not at the moment this tick noticed it. The later end is
                // kept, because several effects may run out in one tick.
                double last = _lastOwnedEnd;
                if (inst.Owned) LaterEnd(ref last, inst, now);
                EndInstance(now, ref slot, "finished");
                _lastOwnedEnd = last;
            }
        }

        /// <summary>What the motors were last told is not silence.</summary>
        private bool MotorsOn { get { return _sentLow > 0f || _sentHigh > 0f; } }

        /// <summary>
        /// First tick an effect could play in. If its whole length already went by (one long frame),
        /// it starts now, so it is felt instead of being logged as played and never sent. The same
        /// when the silence it needed before it fell between two ticks and never reached the motors.
        /// </summary>
        private void FirstTick(double now, Instance? inst)
        {
            if (inst == null || inst.Ticked) return;
            if (inst.Sustained || inst.Pattern == null) return;
            bool tooOld = now - Math.Max(inst.Created, inst.Start) > LateStartLimit; // too old to mean anything
            bool needsGap = inst.NeedsGap;
            inst.NeedsGap = false;                                         // this tick sends the silence
            if (now < inst.Start) return;                                  // no chance to play it yet
            if (needsGap && !tooOld && MotorsOn)
            {
                inst.Start = now + inst.Silence;
                return;
            }
            inst.Ticked = true;
            // Two pulses that lost the first one would read as a parry: they need both.
            double needed = inst.Kind == EffectKind.ParryLate ? _settings.ParryLate.PulseMs / 1000.0 : inst.Pattern.TotalSeconds;
            if (now - inst.Start < needed) return;                         // enough of it is still ahead
            if (tooOld) return;
            inst.Start = now;
            LogEffect(now, inst.Kind, "started late (long frame)", 0f);
        }

        private static void Consider(ref Instance? top, Instance? candidate, double now)
        {
            if (candidate == null) return;
            if (!candidate.Sustained && (candidate.Pattern == null || now - candidate.Start >= candidate.Pattern.TotalSeconds)) return;
            if (top == null || candidate.Priority > top.Priority || (candidate.Priority == top.Priority && candidate.Start > top.Start))
            {
                top = candidate;
            }
        }

        private Instance? PickTopOwned(double now)
        {
            Instance? top = null;
            Consider(ref top, _death, now);
            Consider(ref top, _parry, now);
            Consider(ref top, _talisman, now);
            Consider(ref top, _damage, now);
            return top;
        }

        private Instance? PickTop(double now)
        {
            Instance? top = PickTopOwned(now);
            Consider(ref top, _native, now);
            return top;
        }

        /// <summary>The player turned this effect down to nothing.</summary>
        private bool IsSilent(EffectKind kind)
        {
            return !(StrengthOf(kind) > 0f);
        }

        /// <summary>The player's own multiplier for one effect. Read live: a change is felt at once.</summary>
        private float StrengthOf(EffectKind kind)
        {
            switch (kind)
            {
                case EffectKind.ParryPerfect: return _settings.ParryPerfect.Strength;
                case EffectKind.ParryImprecise: return _settings.ParryImprecise.Strength;
                case EffectKind.ParryLate: return _settings.ParryLate.Strength;
                case EffectKind.Damage: return _settings.Damage.Strength;
                case EffectKind.TalismanPrepare:
                case EffectKind.TalismanDetonation: return _settings.Talisman.Strength;
                case EffectKind.Death: return _settings.Death.Strength;
                default: return 1f;
            }
        }

        private void Evaluate(Instance inst, double now, out float low, out float high)
        {
            low = 0f;
            high = 0f;
            if (inst.Sustained)
            {
                TalismanSettings t = _settings.Talisman;
                float k = inst.Progress >= 0f ? inst.Progress : (float)((now - inst.Start) / (t.PrepareRampMs / 1000.0));
                float intensity = MathUtil.Lerp(t.PrepareStartIntensity, t.PrepareEndIntensity, k);
                low = intensity;
                high = intensity * t.PrepareHighRatio;
            }
            else if (inst.Pattern != null)
            {
                inst.Pattern.Evaluate(now - inst.Start, out low, out high);
            }

            if (inst.Owned)
            {
                float scale = _settings.MasterIntensity * StrengthOf(inst.Kind);
                low = MathUtil.Clamp(low * scale, 0f, _settings.MaxRumble);
                high = MathUtil.Clamp(high * scale, 0f, _settings.MaxRumble);
            }
            else
            {
                low = MathUtil.Clamp01(low * _settings.Native.Intensity);
                high = MathUtil.Clamp01(high * _settings.Native.Intensity);
            }
        }

        // ------------------------------------------------------------------ tick

        /// <summary>Advances every effect and updates the controller. Call once per frame.</summary>
        public void Tick()
        {
            if (_disposed) return;
            double now = Now();
            try
            {
                if (_suspended)
                {
                    ServicePending(now);
                    return;
                }

                if (_native != null && !_settings.Native.PassThrough) EndInstance(now, ref _native, "pass-through disabled");
                FirstTick(now, _death);
                FirstTick(now, _parry);
                FirstTick(now, _talisman);
                FirstTick(now, _damage);
                FirstTick(now, _native);

                ExpireSlot(now, ref _death);
                ExpireSlot(now, ref _parry);
                ExpireSlot(now, ref _talisman);
                ExpireSlot(now, ref _damage);
                ExpireSlot(now, ref _native);
                if (_prepTimedOut && now - _prepLastFeed > _settings.Talisman.StaleMs / 1000.0) _prepTimedOut = false;
                _late.Expire(now, _settings.ParryLate);
                long lateContact;
                double lateImpact;
                bool waiting = _late.HasPending;
                if (waiting && (!_settings.ParryLate.Enabled || !_settings.ParryLate.HeuristicEnabled))
                {
                    _late.CancelPending();
                    LogStateAt(now, "late", "cancelled: heuristic switched off");
                }
                else if (_late.DropStale(now, _settings.ParryLate, Held))
                {
                    LogStateAt(now, "late", "discarded: not resolved in time");
                }
                else if (_late.TryConfirm(now, _settings.ParryLate, Held, out lateContact, out lateImpact))
                {
                    string? refused = StartLate(now, lateContact, lateImpact);
                    FirstTick(now, _parry);     // this very tick plays it
                    LogStateAt(now, "late", refused == null ? "confirmed" : "confirmed but not played: " + refused);
                }
                else if (waiting && !_late.HasPending)
                {
                    LogStateAt(now, "late", _late.LastDecision);
                }

                float low = 0f, high = 0f;
                Instance? top = PickTop(now);
                if (top != null) Evaluate(top, now, out low, out high);
                if (top != null && double.IsNaN(top.FeltAt) && (low > 0f || high > 0f)) top.FeltAt = now;
                if (top != null && Shares(top) && _native != null && IsAudible(_native, now))
                {
                    // Not added together: per motor, whichever of the two is stronger at this instant.
                    float nativeLow, nativeHigh;
                    Evaluate(_native, now, out nativeLow, out nativeHigh);
                    if (nativeLow > low) low = nativeLow;
                    if (nativeHigh > high) high = nativeHigh;
                }
                _emitted = low > 0f || high > 0f ? top : null;
                SendRumble(now, low, high, false);

                ServiceCharge(now);
                ServiceLightbar(now);
                ServicePending(now);
            }
            catch (Exception ex)
            {
                SafeSilence(now);
                LogErrorAt(now, "tick", ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static float Quantize(float v)
        {
            return (float)Math.Round(MathUtil.Clamp01(v) * 100.0) / 100f;
        }

        private void SendRumble(double now, float low, float high, bool force)
        {
            low = Quantize(low);
            high = Quantize(high);
            bool zero = low <= 0f && high <= 0f;
            bool same = low == _sentLow && high == _sentHigh;
            if (!force && same)
            {
                if (zero)
                {
                    ServiceStop(now);
                }
                else if (_settings.RumbleKeepAliveMs > 0 && now - _rumbleLastSend >= _settings.RumbleKeepAliveMs / 1000.0)
                {
                    CallRumble(now, low, high);
                }
                return;
            }

            bool wasRumbling = _sentLow > 0f || _sentHigh > 0f;
            OutputStatus status = CallRumble(now, low, high);
            if (MotorsOn && low <= 0f && high <= 0f) _quietSince = now;
            _sentLow = low;
            _sentHigh = high;
            if (zero)
            {
                _zeroConfirmAt = (wasRumbling || force) && _settings.ZeroConfirmMs > 0 ? now + _settings.ZeroConfirmMs / 1000.0 : double.NaN;
                NoteStop(now, status, true);
            }
            else
            {
                _zeroConfirmAt = double.NaN;
                _stopRetry = false;
            }
        }

        /// <summary>
        /// While the motors are meant to be off: repeats the stop once as a confirmation, and keeps
        /// repeating it for as long as the output refuses it. A stop that was lost (a wireless stall)
        /// must never leave the motors running until some later effect.
        /// </summary>
        private void ServiceStop(double now)
        {
            if (now >= _zeroConfirmAt)
            {
                _zeroConfirmAt = double.NaN;
                NoteStop(now, CallRumble(now, 0f, 0f), false);
            }
            else if (_stopRetry && now >= _stopRetryAt)
            {
                NoteStop(now, CallRumble(now, 0f, 0f), false);
            }
        }

        private void NoteStop(double now, OutputStatus status, bool fresh)
        {
            if (fresh) _stopRetries = 0;
            // Only a refused write is retried. "Unavailable" means there is no controller to stop.
            if (status == OutputStatus.Failed && _stopRetries < MaxStopRetries)
            {
                _stopRetries++;
                _stopRetry = true;
                _stopRetryAt = now + StopRetrySeconds;
            }
            else
            {
                _stopRetry = false;
            }
        }

        private OutputStatus CallRumble(double now, float low, float high)
        {
            _rumbleLastSend = now;
            if ((SafeCapabilities() & OutputCapabilities.Rumble) == 0)
            {
                if (!_unsupportedRumbleLogged)
                {
                    _unsupportedRumbleLogged = true;
                    LogOutput(now, "rumble", low, high, 0f, 0, OutputStatus.Unsupported);
                }
                return OutputStatus.Unsupported;
            }
            OutputStatus status;
            try
            {
                status = _output.SetRumble(low, high);
            }
            catch (Exception ex)
            {
                status = OutputStatus.Failed;
                LogErrorAt(now, "output:rumble", ex.GetType().Name + ": " + ex.Message);
            }
            LogOutput(now, "rumble", low, high, 0f, 0, status);
            return status;
        }

        private void ServiceCharge(double now)
        {
            if (!_charging) return;
            ChargeSettings c = _settings.Charge;
            if (now - _chargeLastFeed > c.StaleMs / 1000.0)
            {
                EndCharge(now, "interrupted (no longer reported)");
                return;
            }
            int side = _chargeSide;
            if (side < 0) return;
            if ((SafeCapabilities() & OutputCapabilities.Triggers) == 0)
            {
                if (!_unsupportedTriggerLogged)
                {
                    _unsupportedTriggerLogged = true;
                    LogOutput(now, "trigger", c.StartPosition, 0f, 0f, side, OutputStatus.Unsupported);
                }
                return;
            }
            if (now - _triggerLastSend[side] < 1.0 / c.UpdateHz) return;
            float strength = MathUtil.Lerp(c.MinStrength, c.MaxStrength, _chargeProgress);
            if (_triggerOn[side] && Math.Abs(strength - _triggerSent[side]) < 0.04f) return;

            _triggerLastSend[side] = now;
            OutputStatus status;
            try
            {
                status = _output.SetTriggerResistance(side == 0 ? TriggerSide.Left : TriggerSide.Right, c.StartPosition, strength);
            }
            catch (Exception ex)
            {
                status = OutputStatus.Failed;
                LogErrorAt(now, "output:trigger", ex.GetType().Name + ": " + ex.Message);
            }
            LogOutput(now, "trigger", c.StartPosition, strength, 0f, side, status);
            if (status == OutputStatus.Sent)
            {
                _triggerOn[side] = true;
                _triggerSent[side] = strength;
                _triggersTouched = true;
                _triggerClearPending[side] = false;
            }
            else if (status == OutputStatus.Failed)
            {
                // The command may have reached the controller all the same: treat the resistance
                // as possibly on, so the end of the charge still clears it, and send the value again.
                _triggerOn[side] = true;
                _triggerSent[side] = float.NaN;
                _triggersTouched = true;
            }
        }

        private void ClearTriggerNow(double now, int side)
        {
            OutputStatus status;
            try
            {
                status = _output.ClearTrigger(side == 0 ? TriggerSide.Left : TriggerSide.Right);
            }
            catch (Exception ex)
            {
                status = OutputStatus.Failed;
                LogErrorAt(now, "output:trigger-clear", ex.GetType().Name + ": " + ex.Message);
            }
            LogOutput(now, "trigger-clear", 0f, 0f, 0f, side, status);
            if (status == OutputStatus.Sent || status == OutputStatus.Unsupported)
            {
                _triggerOn[side] = false;
                _triggerClearPending[side] = false;
                _triggerRetries[side] = 0;
            }
            else
            {
                // The resistance may still be on the controller: keep trying for a while.
                _triggerClearPending[side] = true;
                _triggerRetryAt[side] = now + RetrySeconds;
                _triggerRetries[side]++;
                if (_triggerRetries[side] > MaxRetries)
                {
                    // Stop the periodic attempts, but remember that no clear ever went through:
                    // the next pause, charge end or shutdown tries again, and a new charge re-sends its value.
                    _triggerClearPending[side] = false;
                    _triggerOn[side] = true;
                    _triggerSent[side] = float.NaN;
                    _triggerRetries[side] = 0;
                }
            }
        }

        private void EvaluateLowHealth(double now, bool fresh)
        {
            LowHealthSettings s = _settings.LowHealth;
            HealthState h = GetHealth();
            bool want;
            if (!s.Enabled || !h.Known || IsDead)
            {
                _monitor.Reset();
                want = false;
            }
            else
            {
                if (fresh) _monitor.Reset();
                _monitor.Update(h.Current, h.Max, s.EnterFraction, s.ExitFraction);
                want = _monitor.Active && !_suspended;
            }

            if (want && !_alertActive)
            {
                _alertActive = true;
                _alertStart = now;
                _lightbarLogged = false;
                LogStateAt(now, "low-health", "on");
            }
            else if (!want && _alertActive)
            {
                _alertActive = false;
                LogStateAt(now, "low-health", "off");
                RestoreLightbarNow(now);
            }
        }

        private void ServiceLightbar(double now)
        {
            if (!_alertActive) return;
            LowHealthSettings s = _settings.LowHealth;
            if (!s.Enabled)
            {
                EvaluateLowHealth(now, false);
                return;
            }
            if ((SafeCapabilities() & OutputCapabilities.Lightbar) == 0)
            {
                if (!_unsupportedLightbarLogged)
                {
                    _unsupportedLightbarLogged = true;
                    LogOutput(now, "lightbar", s.Red, s.Green, s.Blue, 0, OutputStatus.Unsupported);
                }
                return;
            }
            if (now - _lightbarLastSend < 1.0 / s.UpdateHz) return;

            float brightness = Heartbeat.Evaluate(now - _alertStart, s.BeatsPerMinute, s.FloorBrightness);
            byte r = (byte)Math.Round(s.Red * brightness);
            byte g = (byte)Math.Round(s.Green * brightness);
            byte b = (byte)Math.Round(s.Blue * brightness);
            if (_lightbarOwned && !_lightbarUnsure && r == _sentR && g == _sentG && b == _sentB) return;

            _lightbarLastSend = now;
            OutputStatus status;
            try
            {
                status = _output.SetLightbar(r, g, b);
            }
            catch (Exception ex)
            {
                status = OutputStatus.Failed;
                LogErrorAt(now, "output:lightbar", ex.GetType().Name + ": " + ex.Message);
            }
            if (status == OutputStatus.Sent)
            {
                _lightbarOwned = true;
                _lightbarTouched = true;
                _lightbarUnsure = false;
                _restorePending = false;
                _sentR = r;
                _sentG = g;
                _sentB = b;
            }
            else if (status == OutputStatus.Failed)
            {
                // It may have reached the controller all the same: the colour still has to be given back.
                _lightbarOwned = true;
                _lightbarTouched = true;
                _lightbarUnsure = true;
            }
            // The lightbar is updated many times per second: log the first call and every change of outcome.
            if (!_lightbarLogged || status != _lightbarLastStatus)
            {
                _lightbarLogged = true;
                _lightbarLastStatus = status;
                LogOutput(now, "lightbar", r, g, b, 0, status);
            }
        }

        private void RestoreLightbarNow(double now)
        {
            if (!_lightbarOwned && !_restorePending && !_lightbarTouched) return;
            OutputStatus status;
            try
            {
                status = _output.RestoreLightbar();
            }
            catch (Exception ex)
            {
                status = OutputStatus.Failed;
                LogErrorAt(now, "output:lightbar-restore", ex.GetType().Name + ": " + ex.Message);
            }
            LogOutput(now, "lightbar-restore", 0f, 0f, 0f, 0, status);
            if (status == OutputStatus.Sent || status == OutputStatus.Unsupported)
            {
                _lightbarOwned = false;
                _restorePending = false;
                _restoreRetries = 0;
            }
            else
            {
                _restorePending = true;
                _restoreRetryAt = now + RetrySeconds;
                _restoreRetries++;
                if (_restoreRetries > MaxRetries)
                {
                    _restorePending = false;
                    _restoreRetries = 0;
                }
            }
        }

        /// <summary>Retries anything that must be given back to the user and could not be yet.</summary>
        private void ServicePending(double now)
        {
            if (_restorePending && !_alertActive && now >= _restoreRetryAt) RestoreLightbarNow(now);
            for (int side = 0; side < 2; side++)
            {
                if (_triggerClearPending[side] && !(_charging && _chargeSide == side) && now >= _triggerRetryAt[side])
                {
                    ClearTriggerNow(now, side);
                }
            }
            if (_suspended) ServiceStop(now);
        }

        // ------------------------------------------------------------------ lifecycle

        private void DoSuspend(double now, SuspendReason reason)
        {
            if (_demoActive) EndDemo(now, "suspended");
            ClearSlots(now, "suspended", true);
            EndCharge(now, "suspended");
            for (int side = 0; side < 2; side++)
            {
                if (_triggerOn[side]) ClearTriggerNow(now, side);
            }
            _late.Reset();
            _prepTimedOut = false;
            bool first = !_suspended;
            _suspended = true;
            _suspendReason = reason;
            if (_alertActive)
            {
                _alertActive = false;
                LogStateAt(now, "low-health", "off");
            }
            if (_lightbarOwned || _restorePending) RestoreLightbarNow(now);
            SendRumble(now, 0f, 0f, true);
            if (first) LogStateAt(now, "suspended", reason.ToString());
            _log.Flush();
        }

        private void DoResume(double now, float current, float max)
        {
            StoreHealth(ref _realHealth, current, max);
            if (!_suspended)
            {
                if (!_demoActive) EvaluateLowHealth(now, false);
                return;
            }
            _suspended = false;
            // The controller may be a different one, or may have lost its state: send everything again.
            _sentLow = float.NaN;
            _sentHigh = float.NaN;
            _lightbarLastSend = double.NegativeInfinity;
            _triggerLastSend[0] = double.NegativeInfinity;
            _triggerLastSend[1] = double.NegativeInfinity;
            LogStateAt(now, "suspended", "resumed");
            EvaluateLowHealth(now, false);
            // A colour that could not be given back earlier (the retries ran out) is tried again now.
            if (!_alertActive && _lightbarOwned && !_restorePending) RestoreLightbarNow(now);
        }

        private string? BeginDemo(double now)
        {
            if (_suspended) return "suspended";
            if (_demoActive) return "demo already running";
            ClearSlots(now, "demo", true);
            EndCharge(now, "demo");
            _late.Reset();
            _prepTimedOut = false;
            _demoActive = true;
            _demoHealth = default(HealthState);
            _demoDead = false;
            _demoHeld = false;
            EvaluateLowHealth(now, true);
            SendRumble(now, 0f, 0f, false);
            LogStateAt(now, "demo", "on");
            return null;
        }

        private void EndDemo(double now, string reason)
        {
            ClearSlots(now, "demo " + reason, true);
            EndCharge(now, "demo " + reason);
            _late.Reset();
            _prepTimedOut = false;
            _demoActive = false;
            _demoHealth = default(HealthState);
            _demoDead = false;
            _demoHeld = false;
            // Back to the real game: decide the low-health alert again from real health.
            EvaluateLowHealth(now, true);
            SendRumble(now, 0f, 0f, false);
            LogStateAt(now, "demo", "off: " + reason);
        }

        /// <summary>
        /// Stops everything, gives the lightbar and the triggers back, and makes the engine inert.
        /// Call when the mod is disabled or the game exits.
        /// </summary>
        public void Shutdown(SuspendReason reason = SuspendReason.Disabled)
        {
            if (_disposed) return;
            double now = Now();
            try
            {
                DoSuspend(now, reason);
                if (_lightbarTouched)
                {
                    // One last unconditional restore: the user's colour must come back.
                    _restorePending = true;
                    RestoreLightbarNow(now);
                }
                if (_triggersTouched)
                {
                    ClearTriggerNow(now, 0);
                    ClearTriggerNow(now, 1);
                }
                LogStateAt(now, "shutdown", reason.ToString());
            }
            catch (Exception ex)
            {
                LogErrorAt(now, "shutdown", ex.GetType().Name + ": " + ex.Message);
            }
            _disposed = true;
            _log.Flush();
        }

        /// <summary>Last resort after an internal error: silence the motors without relying on engine state.</summary>
        private void SafeSilence(double now)
        {
            try
            {
                _parry = null;
                _damage = null;
                _talisman = null;
                _death = null;
                _native = null;
                _sentLow = 0f;
                _sentHigh = 0f;
                _output.SetRumble(0f, 0f);
            }
            catch (Exception)
            {
                // Nothing else can be done here.
            }
        }

        private OutputCapabilities SafeCapabilities()
        {
            try
            {
                return _output.Capabilities;
            }
            catch (Exception)
            {
                return OutputCapabilities.None;
            }
        }

        private string SafeName()
        {
            try
            {
                return _output.Name ?? "";
            }
            catch (Exception)
            {
                return "";
            }
        }

        private string SafeCaps()
        {
            return SafeCapabilities().ToString().Replace(", ", "+");
        }

        // ------------------------------------------------------------------ logging

        private double Rel(double now)
        {
            return now - _t0;
        }

        /// <summary>The corrected clock, for the demonstration.</summary>
        internal double CurrentTime { get { return Now(); } }

        private const double MaxClock = 1e12;      // seconds; about 30 thousand years
        private double _clockShift;
        private double _lastNow = double.NegativeInfinity;

        /// <summary>
        /// The clock as the engine uses it: it never runs backwards. A clock that steps back (or
        /// returns nonsense) is continued from where it was, so nothing old is replayed and nothing
        /// new is muted or left on the motors.
        /// </summary>
        private double Now()
        {
            double raw = _clock.Now;
            // Not a time at all (this is also false for NaN): keep the last good one.
            if (!(raw > -MaxClock && raw < MaxClock))
            {
                if (double.IsNegativeInfinity(_lastNow)) _lastNow = 0.0;
                return _lastNow;
            }
            double now = raw + _clockShift;
            if (now < _lastNow)
            {
                _clockShift += _lastNow - now;
                now = _lastNow;
            }
            _lastNow = now;
            return now;
        }

        private void LogEvent(double now, ref HapticEvent e, string? status)
        {
            if (!_log.Enabled) return;
            // Per-frame events are logged about ten times per second, plus every change of outcome.
            if (e.Kind == HapticEventKind.ChargeProgress)
            {
                if (status == _chargeLogStatus && now - _chargeLogAt < ContinuousLogSeconds) return;
                _chargeLogAt = now;
                _chargeLogStatus = status;
            }
            else if (e.Kind == HapticEventKind.TalismanPrepare)
            {
                if (status == _prepLogStatus && now - _prepLogAt < ContinuousLogSeconds) return;
                _prepLogAt = now;
                _prepLogStatus = status;
            }
            _log.Write(new HapticLogRecord
            {
                T = Rel(now),
                Type = HapticLogRecord.TypeEvent,
                Name = e.Kind.ToString(),
                Status = status ?? "ok",
                Contact = e.ContactId,
                A = e.A,
                B = e.B,
                C = e.C,
                Arg = e.Arg,
                Sim = e.Simulated,
            });
        }

        private void LogEffect(double now, EffectKind kind, string what, float a)
        {
            if (!_log.Enabled) return;
            _log.Write(new HapticLogRecord { T = Rel(now), Type = HapticLogRecord.TypeEffect, Name = kind.ToString(), Text = what, A = a, Sim = _demoActive });
        }

        private void LogStateAt(double now, string name, string text)
        {
            if (!_log.Enabled) return;
            _log.Write(new HapticLogRecord { T = Rel(now), Type = HapticLogRecord.TypeState, Name = name, Text = text, Sim = _demoActive });
        }

        private void LogOutput(double now, string op, float a, float b, float c, int side, OutputStatus status)
        {
            if (!_log.Enabled) return;
            _log.Write(new HapticLogRecord
            {
                T = Rel(now),
                Type = HapticLogRecord.TypeOutput,
                Name = op,
                Status = status.ToString(),
                A = a,
                B = b,
                C = c,
                Arg = side,
                Sim = _demoActive,
                Text = SafeName(),
            });
        }

        /// <summary>Formats a number the same way on every machine (never a decimal comma).</summary>
        internal static string Inv(double v)
        {
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }
}
