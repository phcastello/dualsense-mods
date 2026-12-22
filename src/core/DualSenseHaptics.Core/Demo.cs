using System;
using System.Collections.Generic;

namespace DualSenseHaptics.Core
{
    /// <summary>One named effect of the demonstration, with its timeline of simulated events.</summary>
    public sealed class DemoStep
    {
        public string Id = "";
        public string TitlePt = "";
        public string TitleEn = "";
        public string NotePt = "";
        public string NoteEn = "";
        /// <summary>Time showing the name before anything is felt.</summary>
        public double LeadSeconds = 2.0;
        /// <summary>How long the step plays after the lead.</summary>
        public double PlaySeconds = 3.0;
        /// <summary>The step touches the triggers: the player is warned during the lead.</summary>
        public bool UsesTriggers;

        internal KeyValuePair<double, HapticEvent>[] Timeline = new KeyValuePair<double, HapticEvent>[0];
        /// <summary>Events that must be repeated every frame (charge progress, talisman preparation).</summary>
        internal Func<double, HapticEvent?>? Continuous;
    }

    public enum DemoPhase
    {
        Idle = 0,
        Lead = 1,
        Playing = 2,
    }

    /// <summary>
    /// Short, manual demonstration of every effect. It feeds simulated events into the SAME engine
    /// used in play, so the patterns and the output path are the real ones. Simulated health never
    /// touches the game's data. Stopping is immediate.
    /// </summary>
    public sealed class HapticDemo
    {
        private readonly HapticEngine _engine;
        private readonly IHapticClock _clock;
        private readonly List<DemoStep> _steps;

        private int _index = -1;
        private bool _single;
        private double _lead = -1.0;
        private double _phaseStart;
        private int _timelineNext;

        public HapticDemo(HapticEngine engine, IHapticClock clock)
        {
            if (engine == null) throw new ArgumentNullException("engine");
            if (clock == null) throw new ArgumentNullException("clock");
            _engine = engine;
            _clock = clock;
            _steps = BuildSteps();
        }

        public IList<DemoStep> Steps { get { return _steps; } }
        public DemoPhase Phase { get; private set; }
        public bool IsRunning { get { return Phase != DemoPhase.Idle; } }
        /// <summary>The step being shown, or the last one selected. -1 before the first.</summary>
        public int CurrentIndex { get { return _index; } }
        public DemoStep? Current { get { return _index >= 0 && _index < _steps.Count ? _steps[_index] : null; } }

        /// <summary>Seconds left in the current phase.</summary>
        public double PhaseRemaining
        {
            get
            {
                DemoStep? s = Current;
                if (s == null || Phase == DemoPhase.Idle) return 0.0;
                double length = Phase == DemoPhase.Lead ? LeadOf(s) : s.PlaySeconds;
                double left = length - (_engine.CurrentTime - _phaseStart);
                return left > 0.0 ? left : 0.0;
            }
        }

        /// <summary>Plays every step in order.</summary>
        public bool StartAll()
        {
            return Start(0, false);
        }

        /// <summary>Plays one step and stops.</summary>
        public bool StartSingle(int index)
        {
            return Start(index, true);
        }

        /// <summary>
        /// Plays one step after a lead of the caller's choice: someone who has just pressed "test" on
        /// that very effect does not need its name announced first.
        /// </summary>
        public bool StartSingle(int index, double leadSeconds)
        {
            if (!Start(index, true)) return false;
            _lead = leadSeconds > 0.0 ? leadSeconds : 0.0;
            return true;
        }

        private double LeadOf(DemoStep step)
        {
            return _lead >= 0.0 ? _lead : step.LeadSeconds;
        }

        /// <summary>Repeats the current (or last) step on its own.</summary>
        public bool RepeatCurrent()
        {
            return Start(_index < 0 ? 0 : _index, true);
        }

        /// <summary>Plays the next step on its own (wraps around).</summary>
        public bool PlayNext()
        {
            int next = _index + 1;
            if (next >= _steps.Count) next = 0;
            return Start(next, true);
        }

        /// <summary>Plays the previous step on its own (wraps around).</summary>
        public bool PlayPrevious()
        {
            int prev = _index - 1;
            if (prev < 0) prev = _steps.Count - 1;
            return Start(prev, true);
        }

        private bool Start(int index, bool single)
        {
            if (index < 0 || index >= _steps.Count) return false;
            if (_engine.IsDisposed || _engine.IsSuspended) return false;
            if (IsRunning) Stop();
            _engine.Submit(HapticEvent.DemoBegin());
            if (!_engine.IsDemoActive) return false;
            _single = single;
            Enter(index);
            return true;
        }

        private void Enter(int index)
        {
            _index = index;
            _lead = -1.0;
            Phase = DemoPhase.Lead;
            _phaseStart = _engine.CurrentTime;
            _timelineNext = 0;
        }

        /// <summary>Stops now: silences everything and returns the engine to the real game state.</summary>
        public void Stop()
        {
            if (!IsRunning) return;
            Phase = DemoPhase.Idle;
            _engine.Submit(HapticEvent.DemoEnd());
        }

        /// <summary>Advances the demonstration. Call once per frame, before the engine's Tick.</summary>
        public void Tick()
        {
            if (!IsRunning) return;
            if (!_engine.IsDemoActive)
            {
                // The engine ended the demo on its own (pause, focus lost, shutdown).
                Phase = DemoPhase.Idle;
                return;
            }
            DemoStep step = _steps[_index];
            double now = _engine.CurrentTime;

            if (Phase == DemoPhase.Lead)
            {
                if (now - _phaseStart < LeadOf(step)) return;
                Phase = DemoPhase.Playing;
                _phaseStart = now;
                _timelineNext = 0;
            }

            double t = now - _phaseStart;
            while (_timelineNext < step.Timeline.Length && step.Timeline[_timelineNext].Key <= t)
            {
                _engine.Submit(step.Timeline[_timelineNext].Value.AsSimulated());
                _timelineNext++;
            }
            if (step.Continuous != null && t < step.PlaySeconds)
            {
                HapticEvent? e = step.Continuous(t);
                if (e.HasValue) _engine.Submit(e.Value.AsSimulated());
            }

            if (t >= step.PlaySeconds)
            {
                if (_single || _index + 1 >= _steps.Count)
                {
                    Stop();
                }
                else
                {
                    // Start every step from a clean engine state.
                    _engine.Submit(HapticEvent.DemoEnd());
                    _engine.Submit(HapticEvent.DemoBegin());
                    if (!_engine.IsDemoActive)
                    {
                        Phase = DemoPhase.Idle;
                        return;
                    }
                    Enter(_index + 1);
                }
            }
        }

        private static KeyValuePair<double, HapticEvent> At(double seconds, HapticEvent e)
        {
            return new KeyValuePair<double, HapticEvent>(seconds, e);
        }

        private static List<DemoStep> BuildSteps()
        {
            List<DemoStep> steps = new List<DemoStep>();

            steps.Add(new DemoStep
            {
                Id = "parry-perfect",
                TitlePt = "Parry perfeito",
                TitleEn = "Perfect parry",
                NotePt = "Um pulso curto e seco, três vezes.",
                NoteEn = "One short, dry pulse, three times.",
                PlaySeconds = 3.0,
                Timeline = new[]
                {
                    At(0.0, HapticEvent.ParryPerfect(1)),
                    At(1.0, HapticEvent.ParryPerfect(2)),
                    At(2.0, HapticEvent.ParryPerfect(3)),
                },
            });

            steps.Add(new DemoStep
            {
                Id = "parry-imprecise",
                TitlePt = "Parry impreciso",
                TitleEn = "Imprecise parry",
                NotePt = "Vibração mais longa e granulada, três vezes.",
                NoteEn = "A longer, grainy vibration, three times.",
                PlaySeconds = 3.6,
                Timeline = new[]
                {
                    At(0.0, HapticEvent.ParryImprecise(11)),
                    At(1.2, HapticEvent.ParryImprecise(12)),
                    At(2.4, HapticEvent.ParryImprecise(13)),
                },
            });

            steps.Add(new DemoStep
            {
                Id = "parry-late",
                TitlePt = "Tentativa atrasada",
                TitleEn = "Late attempt",
                NotePt = "Dois pulsos curtos e separados, duas vezes.",
                NoteEn = "Two short, separate pulses, twice.",
                PlaySeconds = 3.0,
                Timeline = new[]
                {
                    At(0.0, HapticEvent.Health(100f, 100f)),
                    At(0.2, HapticEvent.ParryLate(21)),
                    At(1.6, HapticEvent.ParryLate(22)),
                },
            });

            steps.Add(new DemoStep
            {
                Id = "damage",
                TitlePt = "Dano recebido",
                TitleEn = "Damage taken",
                NotePt = "Três impactos: leve, médio e forte (vida simulada).",
                NoteEn = "Three impacts: light, medium and heavy (simulated health).",
                PlaySeconds = 4.2,
                Timeline = new[]
                {
                    At(0.0, HapticEvent.Health(100f, 100f)),
                    At(0.2, HapticEvent.Damage(4f, 96f, 100f, 31)),
                    At(1.5, HapticEvent.Damage(14f, 82f, 100f, 32)),
                    At(2.8, HapticEvent.Damage(32f, 50f, 100f, 33)),
                },
            });

            steps.Add(new DemoStep
            {
                Id = "low-health",
                TitlePt = "Vida baixa",
                TitleEn = "Low health",
                NotePt = "Só a barra de luz pulsa em vermelho; depois volta à sua cor.",
                NoteEn = "Only the lightbar pulses red; then your colour comes back.",
                PlaySeconds = 10.0,
                Timeline = new[]
                {
                    At(0.0, HapticEvent.Health(60f, 100f)),
                    At(1.0, HapticEvent.Health(20f, 100f)),
                    At(6.5, HapticEvent.Health(27f, 100f)),
                    At(8.0, HapticEvent.Health(60f, 100f)),
                },
            });

            steps.Add(new DemoStep
            {
                Id = "trigger-charge",
                TitlePt = "Ataque carregado (gatilhos)",
                TitleEn = "Charged attack (triggers)",
                NotePt = "ATENÇÃO: resistência leve em L2 e depois em R2. Aperte devagar para sentir.",
                NoteEn = "WARNING: light resistance on L2, then on R2. Squeeze slowly to feel it.",
                LeadSeconds = 4.0,
                PlaySeconds = 9.0,
                UsesTriggers = true,
                Timeline = new[]
                {
                    At(4.2, HapticEvent.ChargeEnded()),
                    At(8.7, HapticEvent.ChargeEnded()),
                },
                Continuous = t =>
                {
                    // Left for four seconds, a short rest, then right. Capped at 60% so it stays light.
                    if (t < 4.0) return HapticEvent.ChargeProgress(TriggerSide.Left, (float)Math.Min(0.6, t / 3.0 * 0.6));
                    if (t >= 4.5 && t < 8.5) return HapticEvent.ChargeProgress(TriggerSide.Right, (float)Math.Min(0.6, (t - 4.5) / 3.0 * 0.6));
                    return null;
                },
            });

            steps.Add(new DemoStep
            {
                Id = "talisman",
                TitlePt = "Explosão de talismã",
                TitleEn = "Talisman explosion",
                NotePt = "Vibração crescente e impacto; depois uma preparação interrompida, sem impacto.",
                NoteEn = "Rising vibration and an impact; then an interrupted preparation, no impact.",
                PlaySeconds = 6.0,
                Timeline = new[]
                {
                    At(2.0, HapticEvent.TalismanDetonated()),
                    At(4.8, HapticEvent.TalismanCancelled()),
                },
                Continuous = t =>
                {
                    if (t < 2.0) return HapticEvent.TalismanPrepare(-1f);
                    if (t >= 3.3 && t < 4.8) return HapticEvent.TalismanPrepare(-1f);
                    return null;
                },
            });

            steps.Add(new DemoStep
            {
                Id = "death-revive",
                TitlePt = "Morte e ressurreição",
                TitleEn = "Death and revival",
                NotePt = "Vibração que diminui até parar; ao reviver, tudo é encerrado (simulado).",
                NoteEn = "A vibration that fades to nothing; on revival everything is cleared (simulated).",
                PlaySeconds = 2.6,
                Timeline = new[]
                {
                    At(0.0, HapticEvent.Health(40f, 100f)),
                    At(0.2, HapticEvent.Death()),
                    At(1.8, HapticEvent.Revive(100f, 100f)),
                },
            });

            return steps;
        }
    }
}
