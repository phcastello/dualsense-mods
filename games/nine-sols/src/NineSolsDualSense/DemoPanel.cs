using System;
using BepInEx;
using BepInEx.Configuration;
using DualSenseHaptics.Core;
using UnityEngine;

namespace NineSolsDualSense
{
    /// <summary>
    /// The manual demonstration: a small panel that names each effect, counts down before it is
    /// felt, and can stop at once. It drives the same engine and the same outputs as play, with
    /// simulated events only; the game's real data is never touched.
    ///
    /// Keyboard only. No controller button changes meaning, and nothing on the panel can be
    /// clicked: the game hides the mouse pointer during play and would receive the same click
    /// (as an attack, a parry, or a press on whatever menu button lies behind the panel).
    /// </summary>
    internal sealed class DemoPanel
    {
        private const float Width = 560f;
        private const int WindowId = 0x4E534453;

        private readonly HapticDemo _demo;
        private readonly HapticEngine _engine;
        private readonly GameRumble _rumble;
        private readonly SteamInputBridge? _steam;
        private readonly ChargeTracker _charge;
        private readonly ModConfig _config;

        private Rect _window = new Rect(40f, 40f, Width, 100f);
        private GUIStyle? _title, _big, _note, _warn, _small;
        private string _message = "";
        private float _messageUntil;
        private Func<bool>? _pending;
        private float _pendingUntil;

        public bool Visible { get; private set; }

        /// <summary>
        /// The panel needs the engine awake although the game is paused: a demonstration is running
        /// or was just asked for. An open panel alone does not keep real effects alive in pause.
        /// </summary>
        public bool NeedsEngine
        {
            get { return Visible && (_demo.IsRunning || _pending != null); }
        }

        public DemoPanel(HapticDemo demo, HapticEngine engine, GameRumble rumble, SteamInputBridge? steam, ChargeTracker charge, ModConfig config)
        {
            _demo = demo;
            _engine = engine;
            _rumble = rumble;
            _steam = steam;
            _charge = charge;
            _config = config;
        }

        private bool Portuguese
        {
            get
            {
                switch (_config.Language.Value)
                {
                    case PanelLanguage.Portugues: return true;
                    case PanelLanguage.English: return false;
                    default: return Application.systemLanguage == SystemLanguage.Portuguese;
                }
            }
        }

        private string T(string pt, string en)
        {
            return Portuguese ? pt : en;
        }

        /// <summary>Call every frame, before the demo and the engine advance.</summary>
        public void HandleKeys()
        {
            if (!Visible)
            {
                if (Down(_config.KeyPanel)) Open();
                return;
            }
            // While something plays, stopping comes before any other reading of the same keys.
            if (NeedsEngine && Down(_config.KeyStop))
            {
                Stop();
                return;
            }
            ConfigEntry<KeyboardShortcut>? key = Pressed();
            if (key == null) return;
            if (ReferenceEquals(key, _config.KeyPanel)) Close();
            else if (ReferenceEquals(key, _config.KeyStop)) Stop();
            else if (ReferenceEquals(key, _config.KeyRepeat)) Request(_demo.RepeatCurrent);
            else if (ReferenceEquals(key, _config.KeyNext)) Request(_demo.PlayNext);
            else if (ReferenceEquals(key, _config.KeyPrevious)) Request(_demo.PlayPrevious);
            else if (ReferenceEquals(key, _config.KeyPlayAll)) Request(_demo.StartAll);
        }

        /// <summary>
        /// Starts what was asked for while the game was paused, as soon as the engine is awake. Call
        /// right after the engine was told to wake up and before it advances: the demonstration then
        /// takes over in that same frame, and no real effect is felt in between.
        /// </summary>
        public void StartPending()
        {
            Func<bool>? pending = _pending;
            if (pending == null) return;
            if (!_engine.IsSuspended)
            {
                _pending = null;
                Run(pending());
            }
            else if (Time.unscaledTime > _pendingUntil)
            {
                _pending = null;
                Run(false);
            }
        }

        private void Stop()
        {
            _pending = null;
            _demo.Stop();
        }

        /// <summary>The shortcut pressed in this frame. F7 and Shift+F7 are different ones: the one with more modifiers wins.</summary>
        private ConfigEntry<KeyboardShortcut>? Pressed()
        {
            ConfigEntry<KeyboardShortcut>? best = null;
            int most = -1;
            Better(_config.KeyPanel, ref best, ref most);
            Better(_config.KeyStop, ref best, ref most);
            Better(_config.KeyRepeat, ref best, ref most);
            Better(_config.KeyNext, ref best, ref most);
            Better(_config.KeyPrevious, ref best, ref most);
            Better(_config.KeyPlayAll, ref best, ref most);
            return best;
        }

        private static void Better(ConfigEntry<KeyboardShortcut> entry, ref ConfigEntry<KeyboardShortcut>? best, ref int most)
        {
            if (!Down(entry)) return;
            int modifiers = 0;
            foreach (KeyCode unused in entry.Value.Modifiers) modifiers++;
            if (modifiers <= most) return;
            most = modifiers;
            best = entry;
        }

        /// <summary>
        /// The key itself and the modifiers configured for it. Other keys or controller buttons
        /// being held do not matter: the stop key must work while the player is holding anything.
        /// </summary>
        private static bool Down(ConfigEntry<KeyboardShortcut> entry)
        {
            try
            {
                KeyboardShortcut shortcut = entry.Value;
                if (shortcut.MainKey == KeyCode.None || !UnityInput.Current.GetKeyDown(shortcut.MainKey)) return false;
                foreach (KeyCode modifier in shortcut.Modifiers)
                {
                    if (!UnityInput.Current.GetKey(modifier)) return false;
                }
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private void Request(Func<bool> start)
        {
            if (_engine.IsSuspended && _engine.SuspendedBecause == SuspendReason.Paused)
            {
                // In pause the engine is silent on purpose. It is woken only for the demonstration
                // (see StartPending), and goes back to silence when the demonstration ends.
                _pending = start;
                _pendingUntil = Time.unscaledTime + 0.5f;
                return;
            }
            Run(start());
        }

        private void Open()
        {
            Visible = true;
            _message = "";
        }

        /// <summary>Closing is the emergency stop: everything goes silent in the same frame.</summary>
        private void Close()
        {
            Stop();
            Visible = false;
        }

        private void Run(bool started)
        {
            if (started)
            {
                _message = "";
                return;
            }
            _message = WhyNot();
            _messageUntil = Time.unscaledTime + 4f;
        }

        private string WhyNot()
        {
            if (_engine.IsSuspended)
            {
                switch (_engine.SuspendedBecause)
                {
                    case SuspendReason.Disabled: return T("O mod está desativado na configuração.", "The mod is disabled in the config.");
                    case SuspendReason.Disconnected: return T("Nenhum controle encontrado. Ligue o controle e tente de novo.", "No controller found. Turn it on and try again.");
                    case SuspendReason.FocusLost: return T("A janela do jogo não está em foco.", "The game window is not focused.");
                    case SuspendReason.SceneChange: return T("O jogo está carregando. Tente em instantes.", "The game is loading. Try again in a moment.");
                    default: return T("O jogo está pausado. Tente de novo.", "The game is paused. Try again.");
                }
            }
            return T("Não foi possível iniciar.", "Could not start.");
        }

        public void Draw()
        {
            if (!Visible) return;
            EnsureStyles();

            float scale = Mathf.Max(1f, Screen.height / 1080f);
            Matrix4x4 old = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            try
            {
                _window = GUILayout.Window(WindowId, _window, DrawWindow, "Nine Sols DualSense " + MyPluginInfo.PLUGIN_VERSION, GUILayout.Width(Width));
            }
            finally
            {
                GUI.matrix = old;
            }
        }

        private void DrawWindow(int id)
        {
            GUILayout.Label(T("Demonstração dos efeitos", "Effect demonstration"), _title);
            GUILayout.Label(
                T("Tudo aqui é simulado: nada muda na sua partida. Use só as teclas indicadas; o painel não tem botões de mouse.",
                  "Everything here is simulated: nothing changes in your game. Use only the keys shown; the panel has no mouse buttons."),
                _small);

            DrawStatus();
            GUILayout.Space(6f);
            DrawCurrent();
            GUILayout.Space(6f);

            for (int i = 0; i < _demo.Steps.Count; i++)
            {
                DemoStep step = _demo.Steps[i];
                bool current = _demo.CurrentIndex == i;
                string label = (current ? "> " : "   ") + (i + 1) + ". " + T(step.TitlePt, step.TitleEn);
                GUILayout.Label(label, current ? _warn : _small);
            }

            GUILayout.Space(6f);
            GUILayout.Label(
                "[" + Key(_config.KeyNext) + "] " + T("próximo", "next") + "    " +
                "[" + Key(_config.KeyPrevious) + "] " + T("anterior", "previous") + "    " +
                "[" + Key(_config.KeyRepeat) + "] " + T("repetir este", "repeat this one"),
                _note);
            GUILayout.Label(
                "[" + Key(_config.KeyPlayAll) + "] " + T("todos em sequência", "all in sequence") + "    " +
                "[" + Key(_config.KeyStop) + "] " + T("PARAR", "STOP") + "    " +
                "[" + Key(_config.KeyPanel) + "] " + T("fechar (também para tudo)", "close (also stops everything)"),
                _note);

            if (_message.Length > 0 && Time.unscaledTime < _messageUntil) GUILayout.Label(_message, _warn);
        }

        private void DrawCurrent()
        {
            DemoStep? step = _demo.Current;
            if (!_demo.IsRunning || step == null)
            {
                GUILayout.Label(T("Escolha um efeito com as teclas abaixo.", "Pick an effect with the keys below."), _big);
                GUILayout.Label(" ", _note);
                return;
            }
            string title = T(step.TitlePt, step.TitleEn);
            double left = _demo.PhaseRemaining;
            if (_demo.Phase == DemoPhase.Lead)
            {
                GUILayout.Label(title + T(" — começa em ", " — starts in ") + Math.Ceiling(left).ToString("0") + " s", _big);
            }
            else
            {
                GUILayout.Label(title + T(" — tocando", " — playing") + " (" + left.ToString("0.0") + " s)", _big);
            }
            if (SwitchedOff(step))
            {
                GUILayout.Label(T("Este efeito está desligado na configuração: não haverá nada para sentir.", "This effect is off in the config: there will be nothing to feel."), _warn);
                return;
            }
            GUILayout.Label(T(step.NotePt, step.NoteEn), step.UsesTriggers ? _warn : _note);
        }

        private bool SwitchedOff(DemoStep step)
        {
            HapticSettings s = _engine.Settings;
            switch (step.Id)
            {
                case "parry-perfect": return !s.ParryPerfect.Enabled;
                case "parry-imprecise": return !s.ParryImprecise.Enabled;
                case "parry-late": return !s.ParryLate.Enabled;
                case "damage": return !s.Damage.Enabled;
                case "low-health": return !s.LowHealth.Enabled;
                case "trigger-charge": return !s.Charge.Enabled;
                case "talisman": return !s.Talisman.Enabled;
                case "death-revive": return !s.Death.Enabled;
                default: return false;
            }
        }

        /// <summary>The states come from the log vocabulary (English); the panel shows them in its own language.</summary>
        private string Word(string text)
        {
            if (!Portuguese) return text;
            switch (text)
            {
                case "off (config)": return "desligado (configuração)";
                case "unavailable": return "indisponível";
                case "not started yet (starts when a controller is seen)": return "ainda não iniciado (inicia quando um controle aparece)";
                case "waiting for Steam": return "aguardando a Steam";
                case "no PlayStation controller reported by Steam Input": return "o Steam Input não informa nenhum controle PlayStation";
                case "DualSense via Steam Input": return "DualSense pelo Steam Input";
                case "DualShock 4 via Steam Input": return "DualShock 4 pelo Steam Input";
                case "no controller yet": return "nenhum controle ainda";
                case "needs a DualSense": return "só funciona com um DualSense";
                case "not resolved yet": return "ainda não verificado";
                case "unknown": return "desconhecido";
                case "not on a trigger": return "não está em um gatilho";
                case "L2 (config)": return "L2 (configuração)";
                case "R2 (config)": return "R2 (configuração)";
                case "no controller": return "nenhum controle";
                case "vibration is off in the game's options": return "a vibração está desligada nas opções do jogo";
                case "keyboard/mouse in use": return "teclado ou mouse em uso";
            }
            const string Available = "available (", Unavailable = "unavailable (";
            if (text.StartsWith(Available, StringComparison.Ordinal)) return "disponível (" + text.Substring(Available.Length);
            if (text.StartsWith(Unavailable, StringComparison.Ordinal)) return "indisponível (" + text.Substring(Unavailable.Length);
            return text;
        }

        private string Word(SuspendReason reason)
        {
            switch (reason)
            {
                case SuspendReason.Paused: return T("jogo pausado", "game paused");
                case SuspendReason.FocusLost: return T("janela sem foco", "window not focused");
                case SuspendReason.SceneChange: return T("carregando", "loading");
                case SuspendReason.Disconnected: return T("nenhum controle", "no controller");
                case SuspendReason.Disabled: return T("mod desativado", "mod disabled");
                case SuspendReason.Quit: return T("encerrando", "closing");
                default: return T("motivo desconhecido", "unknown reason");
            }
        }

        private void DrawStatus()
        {
            string controller = _rumble.DeviceKind;
            string line1 = T("Controle visto pelo jogo: ", "Controller seen by the game: ") + (controller == "none" ? T("nenhum", "none") : controller);
            GUILayout.Label(line1, _small);

            string? blocked = _rumble.BlockedReason(true);
            if (blocked != null && controller != "none")
            {
                GUILayout.Label(T("Vibração bloqueada: ", "Vibration blocked: ") + Word(blocked), _warn);
            }

            if (_steam != null)
            {
                GUILayout.Label(T("Barra de luz (Steam Input): ", "Lightbar (Steam Input): ") + Word(_steam.Status), _small);
                GUILayout.Label(T("Gatilhos adaptáveis: ", "Adaptive triggers: ") + Word(_steam.TriggerStatus), _small);
            }
            else
            {
                GUILayout.Label(T("Steam Input indisponível: só vibração.", "Steam Input unavailable: vibration only."), _small);
            }

            string binding = _charge.BindingNote;
            if (binding.Length > 0)
            {
                GUILayout.Label(T("Ataque (para a carga no gatilho): ", "Attack (for the charge on the trigger): ") + Word(binding), _small);
            }

            if (_engine.IsSuspended)
            {
                GUILayout.Label(T("Motor em silêncio: ", "Engine silent: ") + Word(_engine.SuspendedBecause), _warn);
            }
        }

        private static string Key(ConfigEntry<KeyboardShortcut> entry)
        {
            try
            {
                return entry.Value.ToString();
            }
            catch (Exception)
            {
                return "?";
            }
        }

        private void EnsureStyles()
        {
            if (_title != null) return;
            _title = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold, wordWrap = true };
            _big = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold, wordWrap = true };
            _note = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true };
            _small = new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = true };
            _warn = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold, wordWrap = true };
            _warn.normal.textColor = new Color(1f, 0.82f, 0.25f);
        }
    }
}
