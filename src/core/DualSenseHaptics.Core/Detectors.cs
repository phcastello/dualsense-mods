namespace DualSenseHaptics.Core
{
    /// <summary>
    /// Low-health alert with hysteresis: turns on at or below the enter fraction and only
    /// turns off above the (higher) exit fraction, so it does not flicker around the limit.
    /// </summary>
    public sealed class LowHealthMonitor
    {
        public bool Active { get; private set; }

        public void Reset()
        {
            Active = false;
        }

        /// <summary>Feeds a health snapshot. Returns true when the alert state changed.</summary>
        public bool Update(float current, float max, float enterFraction, float exitFraction)
        {
            if (float.IsNaN(current) || float.IsNaN(max) || !(max > 0f))
            {
                // Unknown health: keep whatever we had.
                return false;
            }
            if (exitFraction < enterFraction) exitFraction = enterFraction;
            float fraction = current / max;
            bool before = Active;
            if (!Active)
            {
                if (fraction <= enterFraction) Active = true;
            }
            else if (fraction > exitFraction)
            {
                Active = false;
            }
            return before != Active;
        }
    }

    /// <summary>
    /// Decides whether a parry press was "probably late": a parryable attack connected with the
    /// player and the physical press came shortly AFTER it, on the same clock. Anything ambiguous
    /// is discarded. Being hit is never enough on its own.
    ///
    /// A game that buffers inputs may still use that same press to parry the NEXT hit of a string.
    /// So the verdict can be made to wait: for a fixed time (ConfirmMs), and for as long as the
    /// game reports that it still holds the press. It is dropped if a parry succeeds, another
    /// attack connects, or the game uses the press meanwhile.
    /// </summary>
    public sealed class LateParryDetector
    {
        private const double Never = double.NegativeInfinity;

        private double _lastPress = Never;
        private double _lastImpact = Never;
        private double _lastSignal = Never;
        private bool _candidate;
        private double _candidateTime;
        private long _candidateContact;
        private bool _pending;
        private double _pendingDue;
        private double _pendingSince;
        private double _pendingImpact;
        private long _pendingContact;

        /// <summary>Why the last impact or press did not produce a signal. For the log.</summary>
        public string LastDecision { get; private set; } = "";

        public bool HasCandidate { get { return _candidate; } }

        /// <summary>A late press was seen and is waiting for its confirmation time.</summary>
        public bool HasPending { get { return _pending; } }

        public double PendingImpact { get { return _pendingImpact; } }
        public long PendingContact { get { return _pendingContact; } }

        public void Reset()
        {
            _candidate = false;
            _pending = false;
            _lastPress = Never;
            _lastImpact = Never;
            LastDecision = "reset";
        }

        /// <summary>An enemy attack connected with the player.</summary>
        public void OnImpact(double now, long contactId, ImpactFlags flags, LateParrySettings s)
        {
            bool tooClose = now - _lastImpact < s.AmbiguityWindowMs / 1000.0;
            _lastImpact = now;
            if (tooClose)
            {
                _candidate = false;
                LastDecision = "discarded: impacts too close together";
                return;
            }
            if ((flags & ImpactFlags.Parryable) == 0)
            {
                _candidate = false;
                LastDecision = "discarded: attack not parryable";
                return;
            }
            if ((flags & ImpactFlags.FacingOk) == 0)
            {
                _candidate = false;
                LastDecision = "discarded: wrong facing";
                return;
            }
            if ((flags & ImpactFlags.Chained) != 0)
            {
                _candidate = false;
                LastDecision = "discarded: chained hit without reliable identity";
                return;
            }
            if (now - _lastPress <= s.PrePressGuardMs / 1000.0)
            {
                _candidate = false;
                LastDecision = "discarded: parry was pressed before the impact";
                return;
            }
            _candidate = true;
            _candidateTime = now;
            _candidateContact = contactId;
            LastDecision = "candidate";
        }

        /// <summary>The player physically pressed parry. True when the press was probably late.</summary>
        public bool OnPress(double now, LateParrySettings s, out long contactId, out double impactTime)
        {
            return OnPress(now, s, false, out contactId, out impactTime);
        }

        /// <summary>The player physically pressed parry. True when the press was probably late and may be said now.</summary>
        /// <param name="held">The game reports that it still holds a press it may use.</param>
        public bool OnPress(double now, LateParrySettings s, bool held, out long contactId, out double impactTime)
        {
            contactId = 0;
            impactTime = 0.0;
            bool late = false;
            if (_candidate)
            {
                double delay = now - _candidateTime;
                if (delay > s.WindowMs / 1000.0)
                {
                    LastDecision = "discarded: press too long after the impact";
                }
                else if (delay <= 0.0 || delay < s.MinDelayMs / 1000.0)
                {
                    LastDecision = "discarded: press and impact at the same instant";
                }
                else if (s.ConfirmMs <= 0 && !held && now - _lastSignal < s.CooldownMs / 1000.0)
                {
                    LastDecision = "discarded: cooldown";
                }
                else if (s.ConfirmMs > 0 || held)
                {
                    // Probably late, but not said yet: see TryConfirm.
                    _pending = true;
                    _pendingSince = now;
                    _pendingDue = now + s.ConfirmMs / 1000.0;
                    _pendingContact = _candidateContact;
                    _pendingImpact = _candidateTime;
                    LastDecision = "late: waiting for confirmation";
                }
                else
                {
                    late = true;
                    contactId = _candidateContact;
                    impactTime = _candidateTime;
                    _lastSignal = now;
                    LastDecision = "late";
                }
                _candidate = false;
            }
            else
            {
                LastDecision = "no candidate";
            }
            _lastPress = now;
            return late;
        }

        /// <summary>A parry succeeded: whatever was pending is no longer a clean "late" case.</summary>
        public void OnParrySuccess()
        {
            if (_candidate || _pending)
            {
                _candidate = false;
                _pending = false;
                LastDecision = "discarded: a parry succeeded";
            }
        }

        /// <summary>
        /// Drops a verdict that is still waiting for confirmation. True when there was one.
        /// Called when another attack connects: the press can no longer be tied to one hit.
        /// </summary>
        public bool CancelPending()
        {
            if (!_pending) return false;
            _pending = false;
            return true;
        }

        /// <summary>Forgets the impact and any verdict still waiting. True when a verdict was waiting.</summary>
        public bool Discard(string reason)
        {
            bool had = _pending;
            if (_candidate || _pending) LastDecision = reason;
            _candidate = false;
            _pending = false;
            return had;
        }

        /// <summary>
        /// Call every frame, before <see cref="TryConfirm"/>. True when a waiting verdict was given up
        /// because the game kept the press for longer than a late signal would still make sense.
        /// </summary>
        public bool DropStale(double now, LateParrySettings s, bool held)
        {
            if (!_pending) return false;
            if (now - _pendingSince <= (held ? s.ConfirmMaxMs : System.Math.Max(s.ConfirmMaxMs, s.ConfirmMs + 250)) / 1000.0) return false;
            _pending = false;
            LastDecision = "discarded: not resolved in time";
            return true;
        }

        /// <summary>
        /// Call every frame. True once, when a late press has waited its confirmation time, the game
        /// no longer holds it, and nothing contradicted it meanwhile.
        /// </summary>
        public bool TryConfirm(double now, LateParrySettings s, bool held, out long contactId, out double impactTime)
        {
            contactId = 0;
            impactTime = 0.0;
            if (!_pending || held || now < _pendingDue) return false;
            _pending = false;
            if (now - _lastSignal < s.CooldownMs / 1000.0)
            {
                LastDecision = "discarded: cooldown";
                return false;
            }
            contactId = _pendingContact;
            impactTime = _pendingImpact;
            _lastSignal = now;
            LastDecision = "late";
            return true;
        }

        /// <summary>Drops a candidate that can no longer be confirmed.</summary>
        public void Expire(double now, LateParrySettings s)
        {
            if (_candidate && now - _candidateTime > s.WindowMs / 1000.0)
            {
                _candidate = false;
                LastDecision = "expired";
            }
        }
    }
}
