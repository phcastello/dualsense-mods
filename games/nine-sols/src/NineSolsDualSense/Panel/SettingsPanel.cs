using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using DualSenseHaptics.Core;
using UnityEngine;

namespace NineSolsDualSense
{
    /// <summary>
    /// The settings window: every effect with its strength and lengths, and a button that lets it be
    /// felt right there. A test drives the same engine and the same outputs as play, with simulated
    /// events only; the game's real data is never touched.
    ///
    /// Mouse and keyboard. While it is open the game receives no input (see <see cref="InputGuard"/>),
    /// so a click here is never an attack. No controller button changes meaning.
    ///
    /// Everything is drawn at fixed places: the same controls exist in every pass, which Unity's
    /// immediate-mode interface needs to keep track of the one being dragged.
    /// </summary>
    internal sealed class SettingsPanel
    {
        private const float Width = 1000f, Height = 690f;
        private const float NavX = 16f, NavWidth = 230f, PageX = 270f, PageWidth = 714f, RowHeight = 36f;
        /// <summary>Pause between pressing "test" and feeling the effect: enough to put the hand back on the controller.</summary>
        private const double TestLead = 0.6, TriggerTestLead = 1.5;

        private readonly HapticDemo _demo;
        private readonly HapticEngine _engine;
        private readonly GameRumble _rumble;
        private readonly SteamInputBridge? _steam;
        private readonly ChargeTracker _charge;
        private readonly ModConfig _config;
        private readonly List<SettingPage> _pages;

        private int _page;
        private bool _fine;
        private float _resetAllUntil;
        private string _message = "";
        private float _messageUntil;
        private Func<bool>? _pending;
        private float _pendingUntil;

        public bool Visible { get; private set; }

        /// <summary>
        /// The window needs the engine awake although the game is paused: a test is running or was
        /// just asked for. An open window alone does not keep real effects alive in pause.
        /// </summary>
        public bool NeedsEngine
        {
            get { return Visible && (_demo.IsRunning || _pending != null); }
        }

        public SettingsPanel(HapticDemo demo, HapticEngine engine, GameRumble rumble, SteamInputBridge? steam, ChargeTracker charge, ModConfig config)
        {
            _demo = demo;
            _engine = engine;
            _rumble = rumble;
            _steam = steam;
            _charge = charge;
            _config = config;
            _pages = SettingPages.Build(config);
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

        // ------------------------------------------------------------------ keys and tests

        /// <summary>Call every frame, before the demo and the engine advance.</summary>
        public void HandleKeys()
        {
            if (!Visible)
            {
                if (Down(_config.KeyPanel)) Open();
                return;
            }
            FollowDemo();
            // While something plays, stopping comes before any other reading of the same keys.
            if (NeedsEngine && Down(_config.KeyStop))
            {
                Stop();
                return;
            }
            ConfigEntry<KeyboardShortcut>? key = Pressed();
            if (key == null)
            {
                if (UnityInput.Current.GetKeyDown(KeyCode.Escape)) Close();
                return;
            }
            if (ReferenceEquals(key, _config.KeyPanel)) Close();
            else if (ReferenceEquals(key, _config.KeyStop)) Stop();
            else if (ReferenceEquals(key, _config.KeyRepeat)) TestPage();
            else if (ReferenceEquals(key, _config.KeyNext)) TestNeighbour(1);
            else if (ReferenceEquals(key, _config.KeyPrevious)) TestNeighbour(-1);
            else if (ReferenceEquals(key, _config.KeyPlayAll)) Request(_demo.StartAll);
        }

        /// <summary>While effects play in sequence, the window shows the page of the one being felt.</summary>
        private void FollowDemo()
        {
            DemoStep? step = _demo.Current;
            if (!_demo.IsRunning || step == null) return;
            // A slider being dragged would go on in the page that takes its place, on another setting.
            if (GUIUtility.hotControl != 0 && UnityInput.Current.GetMouseButton(0)) return;
            for (int i = 0; i < _pages.Count; i++)
            {
                if (_pages[i].DemoId == step.Id) _page = i;
            }
        }

        private void Select(int page)
        {
            if (page == _page) return;
            Stop();
            GUIUtility.hotControl = 0;      // lets go of a slider still held
            _page = page;
            _message = "";
        }

        private void TestNeighbour(int direction)
        {
            int page = _page;
            for (int i = 0; i < _pages.Count; i++)
            {
                page = (page + direction + _pages.Count) % _pages.Count;
                if (_pages[page].DemoId == null) continue;
                Select(page);
                TestPage();
                return;
            }
        }

        private void TestPage()
        {
            string? id = _pages[_page].DemoId;
            for (int i = 0; id != null && i < _demo.Steps.Count; i++)
            {
                if (_demo.Steps[i].Id != id) continue;
                int step = i;
                double lead = _demo.Steps[i].UsesTriggers ? TriggerTestLead : TestLead;
                Request(() => _demo.StartSingle(step, lead));
                return;
            }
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
            _resetAllUntil = 0f;
        }

        /// <summary>Closing is the emergency stop: everything goes silent in the same frame.</summary>
        public void Close()
        {
            Stop();
            Visible = false;
            _config.SaveChanges(true);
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

        // ------------------------------------------------------------------ changes

        private void Change(SettingRow row, object value)
        {
            _config.Change(row.Entry, value);
            // Cuts without any depth would change nothing that can be felt.
            if (row.Depth != null && row.Number > 0f && row.Depth.Number <= 0f) _config.Change(row.Depth.Entry, 0.8f);
            // A pair (lightest and heaviest hit, start and end of the alert) never crosses: the other one follows.
            if (row.NotAbove != null && row.NotAbove.Number < row.Number) _config.Change(row.NotAbove.Entry, value);
            if (row.NotBelow != null && row.NotBelow.Number > row.Number) _config.Change(row.NotBelow.Entry, value);
        }

        private void Reset(SettingPage page)
        {
            if (page.Switch != null) _config.Change(page.Switch.Entry, page.Switch.Entry.DefaultValue);
            for (int i = 0; i < page.Rows.Count; i++) _config.Change(page.Rows[i].Entry, page.Rows[i].Entry.DefaultValue);
        }

        // ------------------------------------------------------------------ drawing

        public void Draw()
        {
            if (!Visible) return;
            EnsureStyles();
            float scale = Mathf.Min(Mathf.Max(1f, Screen.height / 1080f), Mathf.Min(Screen.width / (Width + 20f), Screen.height / (Height + 20f)));
            Matrix4x4 old = GUI.matrix;
            bool enabled = GUI.enabled;
            Vector3 corner = new Vector3((Screen.width - Width * scale) / 2f, (Screen.height - Height * scale) / 2f, 0f);
            GUI.matrix = Matrix4x4.TRS(corner, Quaternion.identity, new Vector3(scale, scale, 1f));
            try
            {
                GUI.DrawTexture(new Rect(-2f, -2f, Width + 4f, Height + 4f), _line!);
                GUI.DrawTexture(new Rect(0f, 0f, Width, Height), _back!);
                DrawHeader();
                DrawNavigation();
                DrawStatus();
                DrawPage(_pages[_page]);
                DrawFooter();
            }
            finally
            {
                GUI.matrix = old;
                GUI.enabled = enabled;
            }
        }

        private void DrawHeader()
        {
            GUI.Label(new Rect(NavX, 12f, 600f, 30f), "Nine Sols DualSense " + MyPluginInfo.PLUGIN_VERSION, _title);
            if (GUI.Button(new Rect(Width - 146f, 12f, 130f, 32f), T("Fechar", "Close") + " (" + Key(_config.KeyPanel) + ")", _button)) Close();
            GUI.DrawTexture(new Rect(NavX, 54f, Width - 2f * NavX, 1f), _line!);
        }

        private void DrawNavigation()
        {
            for (int i = 0; i < _pages.Count; i++)
            {
                SettingPage page = _pages[i];
                Rect place = new Rect(NavX, 66f + i * 38f, NavWidth, 34f);
                if (GUI.Button(place, T(page.Pt, page.En), i == _page ? _navOn : _nav)) Select(i);
                bool on = page.Switch == null || (bool)page.Switch.Entry.BoxedValue;
                GUI.Label(new Rect(place.xMax - 44f, place.y, 38f, place.height), on ? "" : "off", _navOff);
            }
        }

        private void DrawPage(SettingPage page)
        {
            bool on = page.Switch == null || (bool)page.Switch.Entry.BoxedValue;
            GUI.Label(new Rect(PageX, 64f, 430f, 32f), T(page.Pt, page.En), _big);
            if (page.Switch != null)
            {
                GUI.Label(new Rect(PageX + 430f, 66f, 160f, 30f), T(page.Switch.Pt, page.Switch.En), _right);
                if (GUI.Button(new Rect(PageX + PageWidth - 114f, 66f, 114f, 30f), OnOff(on), on ? _buttonOn : _button)) Change(page.Switch, !on);
            }
            GUI.Label(new Rect(PageX, 100f, PageWidth, 42f), T(page.NotePt, page.NoteEn), _note);

            float y = 148f;
            for (int i = 0; i < page.Rows.Count; i++)
            {
                if (page.Rows[i].Fine && !_fine) continue;
                GUI.enabled = on || page.Rows[i].Always;
                DrawRow(page.Rows[i], y);
                y += RowHeight;
            }
            GUI.enabled = true;

            if (_page == 0) DrawPresets(y + 8f);
            if (page.DemoId == "low-health") DrawSwatch(page);

            const float Actions = 560f;
            if (page.HasFine)
            {
                string label = _fine ? T("Esconder ajustes finos", "Hide fine adjustments") : T("Mostrar ajustes finos", "Show fine adjustments");
                if (GUI.Button(new Rect(PageX + PageWidth - 200f, Actions, 200f, 36f), label, _button)) _fine = !_fine;
            }
            if (page.DemoId != null)
            {
                bool busy = NeedsEngine;
                string test = busy ? T("Parar", "Stop") + " (" + Key(_config.KeyStop) + ")" : T("Testar", "Test") + " (" + Key(_config.KeyRepeat) + ")";
                if (GUI.Button(new Rect(PageX, Actions, 180f, 36f), test, _buttonOn))
                {
                    if (busy) Stop();
                    else TestPage();
                }
                if (GUI.Button(new Rect(PageX + 190f, Actions, 200f, 36f), T("Voltar ao padrão", "Back to default"), _button)) Reset(page);
            }
            else if (_page == 0)
            {
                bool sure = Time.unscaledTime < _resetAllUntil;
                string label = sure ? T("Clique de novo para confirmar", "Click again to confirm") : T("Voltar tudo ao padrão", "Everything back to default");
                if (GUI.Button(new Rect(PageX, Actions, 260f, 36f), label, sure ? _buttonOn : _button))
                {
                    _resetAllUntil = sure ? 0f : Time.unscaledTime + 4f;
                    for (int i = 0; sure && i < _pages.Count; i++) Reset(_pages[i]);
                }
            }
            else if (GUI.Button(new Rect(PageX, Actions, 200f, 36f), T("Voltar ao padrão", "Back to default"), _button)) Reset(page);

            GUI.Label(new Rect(PageX, Actions + 42f, PageWidth, 24f), Announcement(page, on), _warn);
        }

        private void DrawRow(SettingRow row, float y)
        {
            GUI.Label(new Rect(PageX, y, 292f, 30f), T(row.Pt, row.En), _label);
            if (row.Kind == RowKind.Toggle)
            {
                bool on = (bool)row.Entry.BoxedValue;
                if (GUI.Button(new Rect(PageX + 300f, y + 1f, 114f, 28f), OnOff(on), on ? _buttonOn : _button)) Change(row, !on);
            }
            else if (row.Kind == RowKind.Choice)
            {
                string[] names = Portuguese ? row.NamesPt : row.NamesEn;
                int value = Mathf.Clamp(Convert.ToInt32(row.Entry.BoxedValue), 0, names.Length - 1);
                if (GUI.Button(new Rect(PageX + 300f, y + 1f, 180f, 28f), names[value], _button))
                {
                    Change(row, Enum.ToObject(row.Entry.SettingType, (value + 1) % names.Length));
                }
            }
            else
            {
                DrawSlider(row, y);
            }

            bool enabled = GUI.enabled;
            bool changed = !row.IsDefault;
            GUI.enabled = enabled && changed;
            if (GUI.Button(new Rect(PageX + PageWidth - 64f, y + 2f, 64f, 26f), changed ? T("padrão", "default") : "", changed ? _small : GUIStyle.none)) Change(row, row.Entry.DefaultValue);
            GUI.enabled = enabled;
        }

        private void DrawSlider(SettingRow row, float y)
        {
            float number = row.Number;
            if (GUI.Button(new Rect(PageX + 300f, y + 2f, 28f, 26f), "-", _button)) Change(row, row.Snap(number - row.Step));
            if (GUI.Button(new Rect(PageX + 542f, y + 2f, 28f, 26f), "+", _button)) Change(row, row.Snap(number + row.Step));

            // A value written by hand in the file may lie outside the slider: it is shown at the end and kept.
            float shown = Mathf.Clamp(number, row.Min, row.Max);
            Rect track = new Rect(PageX + 338f, y + 11f, 194f, 8f);
            float filled = Mathf.InverseLerp(row.Min, row.Max, shown);
            GUI.DrawTexture(track, _track!);
            GUI.DrawTexture(new Rect(track.x, track.y, track.width * filled, track.height), GUI.enabled ? _accent! : _line!);
            float moved = GUI.HorizontalSlider(new Rect(track.x, y + 3f, track.width, 24f), shown, row.Min, row.Max, _slider, _thumb);
            if (Mathf.Abs(moved - shown) > row.Step * 0.001f) Change(row, row.Snap(moved));

            GUI.Label(new Rect(PageX + 576f, y, 68f, 30f), row.Text, _value);
        }

        private void DrawPresets(float y)
        {
            SettingRow master = _pages[0].Rows[0];
            GUI.Label(new Rect(PageX, y, 292f, 30f), T("Atalhos de força", "Strength shortcuts"), _label);
            Preset(master, 0, 0.5f, T("Suave", "Soft"), y);
            Preset(master, 1, 0.75f, T("Média", "Medium"), y);
            Preset(master, 2, 1f, T("Forte (padrão)", "Strong (default)"), y);
        }

        private void Preset(SettingRow master, int index, float value, string name, float y)
        {
            bool current = Mathf.Abs(master.Number - value) < 0.001f;
            if (GUI.Button(new Rect(PageX + 300f + index * 138f, y, 130f, 30f), name, current ? _buttonOn : _button)) Change(master, value);
        }

        private void DrawSwatch(SettingPage page)
        {
            LowHealthSettings low = _engine.Settings.LowHealth;
            Color old = GUI.color;
            GUI.color = new Color(low.Red / 255f, low.Green / 255f, low.Blue / 255f, 1f);
            GUI.DrawTexture(new Rect(PageX + 400f, 568f, 60f, 20f), Texture2D.whiteTexture);
            GUI.color = old;
        }

        private string OnOff(bool on)
        {
            return on ? T("Ligado", "On") : T("Desligado", "Off");
        }

        /// <summary>One line on what is happening: the test, or why there is nothing to feel.</summary>
        private string Announcement(SettingPage page, bool on)
        {
            if (_message.Length > 0 && Time.unscaledTime < _messageUntil) return _message;
            DemoStep? step = _demo.Current;
            if (_demo.IsRunning && step != null)
            {
                if (!on) return T("Este efeito está desligado: não há nada para sentir.", "This effect is off: there is nothing to feel.");
                double left = _demo.PhaseRemaining;
                if (_demo.Phase == DemoPhase.Lead) return T("Começa em ", "Starts in ") + Math.Ceiling(left).ToString("0") + " s";
                return T("Tocando: ", "Playing: ") + left.ToString("0.0") + " s";
            }
            string? blocked = _rumble.BlockedReason(true);
            if (blocked != null) return T("Sem vibração agora: ", "No vibration now: ") + Word(blocked);
            if (!on && page.DemoId != null) return T("Desligado: fica só a vibração do próprio jogo.", "Off: only the game's own vibration is left.");
            return "";
        }

        private void DrawFooter()
        {
            GUI.DrawTexture(new Rect(NavX, 636f, Width - 2f * NavX, 1f), _line!);
            if (GUI.Button(new Rect(PageX, 646f, 260f, 32f), T("Testar todos em sequência", "Test all in sequence") + " (" + Key(_config.KeyPlayAll) + ")", _button)) Request(_demo.StartAll);
            bool live = GameState.InLevel && !GameState.Paused;
            bool unsaved = _config.SaveFailed;
            GUI.Label(
                new Rect(PageX + 274f, 642f, PageWidth - 274f, 40f),
                unsaved
                    ? T("Não consegui salvar: o arquivo de configuração está em uso ou protegido. Os ajustes valem até fechar o jogo.", "Could not save: the config file is in use or read-only. Changes last until the game closes.")
                    : live
                    ? T("O jogo não está pausado, e o personagem fica parado enquanto esta tela está aberta.", "The game is not paused, and the character stands still while this window is open.")
                    : T("Os ajustes valem na hora e ficam salvos. Os testes são simulados: nada muda na sua partida.", "Changes apply at once and are saved. Tests are simulated: nothing changes in your game."),
                live || unsaved ? _warnSmall : _tiny);
        }

        private void DrawStatus()
        {
            string controller = _rumble.DeviceKind;
            string text = T("Controle: ", "Controller: ") + (controller == "none" ? T("nenhum", "none") : T("conectado", "connected") + " (" + controller + ")");
            if (_steam != null)
            {
                text += "\n" + T("Barra de luz: ", "Lightbar: ") + Word(_steam.Status);
                text += "\n" + T("Gatilhos: ", "Triggers: ") + Word(_steam.TriggerStatus);
            }
            else
            {
                text += "\n" + T("Steam Input indisponível: só vibração.", "Steam Input unavailable: vibration only.");
            }
            string binding = _charge.BindingNote;
            if (binding.Length > 0) text += "\n" + T("Botão de ataque: ", "Attack button: ") + Word(binding);
            if (_engine.IsSuspended) text += "\n" + T("Efeitos em silêncio: ", "Effects silent: ") + Word(_engine.SuspendedBecause);
            GUI.Label(new Rect(NavX, 456f, NavWidth, 220f), text, _tiny);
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

        // ------------------------------------------------------------------ look

        private Texture2D? _back, _line, _track, _accent;
        private GUIStyle? _title, _big, _label, _note, _tiny, _warn, _warnSmall, _value, _right, _button, _buttonOn, _small, _nav, _navOn, _navOff, _slider, _thumb;

        private static Texture2D Solid(float r, float g, float b, float a = 1f)
        {
            // Kept across scene changes, like the mod itself.
            Texture2D texture = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            texture.SetPixel(0, 0, new Color(r, g, b, a));
            texture.Apply();
            return texture;
        }

        private static GUIStyle TextStyle(int size, FontStyle style, TextAnchor anchor, Color color, bool wrap)
        {
            GUIStyle result = new GUIStyle(GUI.skin.label) { fontSize = size, fontStyle = style, alignment = anchor, wordWrap = wrap, richText = false };
            result.normal.textColor = color;
            result.hover.textColor = color;
            return result;
        }

        private static GUIStyle ButtonStyle(Texture2D normal, Texture2D hover, Color text, int size, TextAnchor anchor)
        {
            GUIStyle result = new GUIStyle { fontSize = size, alignment = anchor, clipping = TextClipping.Clip, font = GUI.skin.font };
            result.normal.background = normal;
            result.normal.textColor = text;
            result.hover.background = hover;
            result.hover.textColor = text;
            result.active.background = hover;
            result.active.textColor = text;
            result.padding = new RectOffset(10, 10, 0, 0);
            return result;
        }

        private void EnsureStyles()
        {
            if (_back != null && _title != null) return;
            Color white = new Color(0.93f, 0.94f, 0.96f), grey = new Color(0.66f, 0.69f, 0.74f), yellow = new Color(1f, 0.82f, 0.35f);
            _back = Solid(0.075f, 0.085f, 0.105f, 0.985f);
            _line = Solid(0.27f, 0.30f, 0.36f);
            _track = Solid(0.20f, 0.22f, 0.27f);
            _accent = Solid(0.16f, 0.45f, 0.85f);
            Texture2D face = Solid(0.17f, 0.19f, 0.235f), over = Solid(0.24f, 0.27f, 0.33f), accentOver = Solid(0.21f, 0.53f, 0.95f);
            Texture2D clear = Solid(0f, 0f, 0f, 0f), knob = Solid(0.90f, 0.92f, 0.96f);

            _title = TextStyle(19, FontStyle.Bold, TextAnchor.MiddleLeft, white, false);
            _big = TextStyle(22, FontStyle.Bold, TextAnchor.MiddleLeft, white, false);
            _label = TextStyle(15, FontStyle.Normal, TextAnchor.MiddleLeft, white, false);
            _value = TextStyle(15, FontStyle.Bold, TextAnchor.MiddleRight, white, false);
            _right = TextStyle(15, FontStyle.Normal, TextAnchor.MiddleRight, grey, false);
            _note = TextStyle(14, FontStyle.Normal, TextAnchor.UpperLeft, grey, true);
            _tiny = TextStyle(12, FontStyle.Normal, TextAnchor.UpperLeft, grey, true);
            _warn = TextStyle(15, FontStyle.Bold, TextAnchor.MiddleLeft, yellow, false);
            _warnSmall = TextStyle(12, FontStyle.Bold, TextAnchor.UpperLeft, yellow, true);
            _button = ButtonStyle(face, over, white, 14, TextAnchor.MiddleCenter);
            _buttonOn = ButtonStyle(_accent, accentOver, Color.white, 14, TextAnchor.MiddleCenter);
            _small = ButtonStyle(face, over, grey, 12, TextAnchor.MiddleCenter);
            _small.padding = new RectOffset(2, 2, 0, 0);
            _nav = ButtonStyle(face, over, white, 15, TextAnchor.MiddleLeft);
            _navOn = ButtonStyle(_accent, accentOver, Color.white, 15, TextAnchor.MiddleLeft);
            _navOff = TextStyle(12, FontStyle.Bold, TextAnchor.MiddleRight, yellow, false);
            _slider = new GUIStyle { fixedHeight = 24f };
            _slider.normal.background = clear;
            _thumb = new GUIStyle { fixedHeight = 24f, fixedWidth = 12f };
            _thumb.normal.background = knob;
        }
    }
}
