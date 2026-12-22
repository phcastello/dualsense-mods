using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace NineSolsDualSense
{
    internal enum RowKind
    {
        Slider = 0,
        Toggle = 1,
        Choice = 2,
    }

    /// <summary>One setting shown in the window: which entry, what it is called, how it is written and changed.</summary>
    internal sealed class SettingRow
    {
        public readonly ConfigEntryBase Entry;
        public readonly RowKind Kind;
        public readonly string Pt;
        public readonly string En;
        /// <summary>Shown only with "fine adjustments" open.</summary>
        public bool Fine;
        /// <summary>It still counts with the switch of its page off, so it stays usable.</summary>
        public bool Always;

        // Slider only. Range and step are in the entry's own unit; what is shown is value * Scale + Unit.
        public float Min, Max, Step = 1f, Scale = 1f;
        public string Unit = "";
        /// <summary>This entry must stay at or above / at or below the other one, which is pushed along.</summary>
        public SettingRow? NotBelow, NotAbove;
        /// <summary>Grain only: its depth, without which this setting does nothing.</summary>
        public SettingRow? Depth;

        // Choice only: the names in the order of the enum's values.
        public string[] NamesPt = new string[0], NamesEn = new string[0];

        public SettingRow(ConfigEntryBase entry, RowKind kind, string pt, string en)
        {
            Entry = entry;
            Kind = kind;
            Pt = pt;
            En = en;
        }

        public bool IsDefault
        {
            get
            {
                // The file holds fewer digits than a float: a value read back may differ in the last one.
                if (Entry.SettingType == typeof(float)) return Mathf.Abs(Number - Convert.ToSingle(Entry.DefaultValue)) < 0.0005f;
                return Equals(Entry.BoxedValue, Entry.DefaultValue);
            }
        }

        public float Number { get { return Convert.ToSingle(Entry.BoxedValue); } }

        public string Text
        {
            get { return Mathf.RoundToInt(Number * Scale) + Unit; }
        }

        /// <summary>The nearest step to a number, as the type the entry holds.</summary>
        public object Snap(float number)
        {
            float snapped = Mathf.Clamp(Mathf.Round(number / Step) * Step, Min, Max);
            if (Entry.SettingType == typeof(int)) return Mathf.RoundToInt(snapped);
            return (float)Math.Round(snapped, 3);
        }
    }

    internal sealed class SettingPage
    {
        public string Pt = "", En = "";
        public string NotePt = "", NoteEn = "";
        /// <summary>The demonstration step that lets this page be felt, or null.</summary>
        public string? DemoId;
        /// <summary>The switch of the whole effect, drawn at the top, or null.</summary>
        public SettingRow? Switch;
        public readonly List<SettingRow> Rows = new List<SettingRow>();
        public bool HasFine
        {
            get
            {
                for (int i = 0; i < Rows.Count; i++) if (Rows[i].Fine) return true;
                return false;
            }
        }
    }

    /// <summary>What the window shows, page by page. Everything here is also in the config file, which has a few more entries.</summary>
    internal static class SettingPages
    {
        public static List<SettingPage> Build(ModConfig config)
        {
            List<SettingPage> pages = new List<SettingPage>();

            SettingPage general = Add(pages, "Geral", "General", null,
                "Vale para todos os efeitos. Acima de 100%, reforça só o que ainda não está no máximo.",
                "Applies to every effect. Above 100% it only raises what is not at the maximum yet.");
            general.Switch = Toggle(config.Entry("1. General", "Enabled"), "Mod ligado", "Mod on");
            general.Rows.Add(Percent(config.Entry("1. General", "MasterIntensity"), "Força geral", "Overall strength", 0f, 2f));
            general.Rows.Add(new SettingRow(config.Entry("1. General", "PanelLanguage"), RowKind.Choice, "Idioma desta tela", "Language of this window")
            {
                NamesPt = new[] { "Automático", "Português", "English" },
                NamesEn = new[] { "Automatic", "Português", "English" },
                Always = true,
            });

            const string Parry = "4. Parry";
            SettingPage perfect = Add(pages, "Parry perfeito", "Perfect parry", "parry-perfect",
                "Um pulso curto e seco.", "One short, dry pulse.");
            perfect.Switch = On(config.Entry(Parry, "PerfectEnabled"));
            perfect.Rows.Add(Strength(config.Entry(Parry, "PerfectStrength")));
            perfect.Rows.Add(Time(config.Entry(Parry, "PerfectDurationMs"), "Duração", "Length", 20f, 500f, 10f));
            perfect.Rows.Add(Heavy(config.Entry(Parry, "PerfectLow")));
            perfect.Rows.Add(Light(config.Entry(Parry, "PerfectHigh")));
            AddGrain(perfect, Grain(config.Entry(Parry, "PerfectTextureHz"), true), GrainDepth(config.Entry(Parry, "PerfectTextureDepth")));
            perfect.Rows.Add(FineToggle(config.Entry(Parry, "CounterAsPerfect"), "Contra-ataque também conta", "A counter counts too"));

            SettingPage imprecise = Add(pages, "Parry impreciso", "Imprecise parry", "parry-imprecise",
                "Uma vibração mais longa e granulada.", "A longer, grainy vibration.");
            imprecise.Switch = On(config.Entry(Parry, "ImpreciseEnabled"));
            imprecise.Rows.Add(Strength(config.Entry(Parry, "ImpreciseStrength")));
            imprecise.Rows.Add(Time(config.Entry(Parry, "ImpreciseDurationMs"), "Duração", "Length", 50f, 1000f, 10f));
            imprecise.Rows.Add(Grain(config.Entry(Parry, "ImpreciseTextureHz"), false));
            imprecise.Rows.Add(Heavy(config.Entry(Parry, "ImpreciseLow")));
            imprecise.Rows.Add(Light(config.Entry(Parry, "ImpreciseHigh")));
            imprecise.Rows.Add(GrainDepth(config.Entry(Parry, "ImpreciseTextureDepth")));

            const string Late = "5. LateParry";
            SettingPage late = Add(pages, "Parry atrasado", "Late parry", "parry-late",
                "Dois pulsos separados, só quando fica claro que você apertou tarde demais.",
                "Two separate pulses, only when it is clear that you pressed too late.");
            late.Switch = On(config.Entry(Late, "Enabled"));
            late.Rows.Add(Strength(config.Entry(Late, "Strength")));
            late.Rows.Add(Time(config.Entry(Late, "PulseMs"), "Duração de cada pulso", "Length of each pulse", 20f, 200f, 10f));
            late.Rows.Add(Time(config.Entry(Late, "GapMs"), "Silêncio entre os pulsos", "Silence between the pulses", 40f, 400f, 10f));
            late.Rows.Add(Heavy(config.Entry(Late, "Low")));
            late.Rows.Add(Light(config.Entry(Late, "High")));
            late.Rows.Add(Fine(Time(config.Entry(Late, "WindowMs"), "Até quanto depois do golpe conta", "How long after the hit counts", 20f, 500f, 10f)));
            late.Rows.Add(FineToggle(config.Entry(Late, "WaitForGame"), "Esperar a confirmação do jogo (0,5 s)", "Wait for the game to confirm (0.5 s)"));

            const string Hit = "6. Damage";
            SettingPage damage = Add(pages, "Dano recebido", "Damage taken", "damage",
                "Impacto proporcional à vida perdida. O teste toca um golpe leve, um médio e um forte.",
                "An impact in proportion to the health lost. The test plays a light, a medium and a heavy hit.");
            damage.Switch = On(config.Entry(Hit, "Enabled"));
            damage.Rows.Add(Strength(config.Entry(Hit, "Strength")));
            SettingRow weakest = Percent(config.Entry(Hit, "MinIntensity"), "Força do golpe mais leve", "Strength of the lightest hit", 0f, 1f);
            SettingRow strongest = Percent(config.Entry(Hit, "MaxIntensity"), "Força do golpe mais forte", "Strength of the heaviest hit", 0f, 1f);
            Pair(weakest, strongest);
            damage.Rows.Add(weakest);
            damage.Rows.Add(strongest);
            SettingRow shortest = Time(config.Entry(Hit, "MinMs"), "Duração do golpe mais leve", "Length of the lightest hit", 20f, 1000f, 10f);
            SettingRow longest = Time(config.Entry(Hit, "MaxMs"), "Duração do golpe mais forte", "Length of the heaviest hit", 20f, 1500f, 10f);
            Pair(shortest, longest);
            damage.Rows.Add(shortest);
            damage.Rows.Add(longest);
            damage.Rows.Add(Fine(Plain(config.Entry(Hit, "FullScalePercent"), "Vida perdida que dá o impacto máximo", "Health lost for the strongest impact", 5f, 100f, 1f, "%")));
            damage.Rows.Add(Fine(Percent(config.Entry(Hit, "HighRatio"), "Motor leve em relação ao pesado", "Light motor against the heavy one", 0f, 1f)));
            damage.Rows.Add(FineToggle(config.Entry(Hit, "DamageOverTime"), "Sentir também o dano contínuo", "Feel continuous damage too"));

            const string Low = "7. LowHealth";
            SettingPage low = Add(pages, "Vida baixa", "Low health", "low-health",
                "A barra de luz pulsa como um coração. Depois volta a cor escolhida na Steam.",
                "The lightbar pulses like a heartbeat. Then the colour chosen in Steam comes back.");
            low.Switch = On(config.Entry(Low, "Enabled"));
            SettingRow enter = Plain(config.Entry(Low, "EnterPercent"), "Começa com a vida em", "Starts with health at", 5f, 90f, 1f, "%");
            SettingRow exit = Plain(config.Entry(Low, "ExitPercent"), "Termina com a vida acima de", "Ends with health above", 5f, 99f, 1f, "%");
            Pair(enter, exit);
            low.Rows.Add(enter);
            low.Rows.Add(exit);
            low.Rows.Add(Plain(config.Entry(Low, "BeatsPerMinute"), "Batimentos por minuto", "Beats per minute", 30f, 180f, 5f, ""));
            low.Rows.Add(Plain(config.Entry(Low, "Red"), "Cor: vermelho", "Colour: red", 0f, 255f, 5f, ""));
            low.Rows.Add(Plain(config.Entry(Low, "Green"), "Cor: verde", "Colour: green", 0f, 255f, 5f, ""));
            low.Rows.Add(Plain(config.Entry(Low, "Blue"), "Cor: azul", "Colour: blue", 0f, 255f, 5f, ""));
            low.Rows.Add(Fine(Percent(config.Entry(Low, "FloorBrightness"), "Brilho entre os batimentos", "Brightness between beats", 0f, 0.9f)));

            const string Charge = "8. ChargedAttack";
            SettingPage charge = Add(pages, "Ataque carregado", "Charged attack", "trigger-charge",
                "O gatilho endurece conforme o ataque carrega. Só funciona no jogo com o ataque em L2 ou R2. No teste, aperte L2 e depois R2, devagar.",
                "The trigger gets harder as the attack charges. In play it needs the attack on L2 or R2. In the test, squeeze L2 and then R2, slowly.");
            charge.Switch = On(config.Entry(Charge, "Enabled"));
            SettingRow first = Percent(config.Entry(Charge, "MinStrength"), "Resistência no começo", "Resistance at the start", 0f, 1f);
            SettingRow full = Percent(config.Entry(Charge, "MaxStrength"), "Resistência com a carga cheia", "Resistance at full charge", 0f, 1f);
            Pair(first, full);
            charge.Rows.Add(first);
            charge.Rows.Add(full);
            charge.Rows.Add(Percent(config.Entry(Charge, "StartPosition"), "Ponto do gatilho em que endurece", "Point of the trigger where it hardens", 0f, 0.9f));
            charge.Rows.Add(new SettingRow(config.Entry(Charge, "TriggerSide"), RowKind.Choice, "Gatilho do ataque", "Trigger of the attack")
            {
                NamesPt = new[] { "Automático", "Nenhum", "L2", "R2" },
                NamesEn = new[] { "Automatic", "None", "L2", "R2" },
            });

            const string Talisman = "9. Talisman";
            SettingPage talisman = Add(pages, "Explosão de talismã", "Talisman explosion", "talisman",
                "Vibração crescente na preparação e um impacto na explosão.",
                "A rising vibration while it is prepared and an impact when it explodes.");
            talisman.Switch = On(config.Entry(Talisman, "Enabled"));
            talisman.Rows.Add(Strength(config.Entry(Talisman, "Strength")));
            talisman.Rows.Add(Percent(config.Entry(Talisman, "PrepareStartIntensity"), "Preparação: força no começo", "Preparation: strength at the start", 0f, 1f));
            talisman.Rows.Add(Percent(config.Entry(Talisman, "PrepareEndIntensity"), "Preparação: força no fim", "Preparation: strength at the end", 0f, 1f));
            talisman.Rows.Add(Time(config.Entry(Talisman, "PrepareRampMs"), "Preparação: tempo até o fim", "Preparation: time to the end", 200f, 5000f, 100f));
            talisman.Rows.Add(Time(config.Entry(Talisman, "DetonationMs"), "Explosão: duração", "Explosion: length", 50f, 1000f, 10f));
            talisman.Rows.Add(Heavy(config.Entry(Talisman, "DetonationLow")));
            talisman.Rows.Add(Light(config.Entry(Talisman, "DetonationHigh")));

            const string Death = "10. Death";
            SettingPage death = Add(pages, "Morte", "Death", "death-revive",
                "Uma vibração que diminui até parar.", "A vibration that fades to nothing.");
            death.Switch = On(config.Entry(Death, "Enabled"));
            death.Rows.Add(Strength(config.Entry(Death, "Strength")));
            death.Rows.Add(Time(config.Entry(Death, "DurationMs"), "Duração", "Length", 100f, 1500f, 50f));
            death.Rows.Add(Fine(Percent(config.Entry(Death, "StartIntensity"), "Força no começo", "Strength at the start", 0f, 1f)));

            SettingPage game = Add(pages, "Vibração do jogo", "The game's vibration", null,
                "A vibração original, para tudo que não tem efeito do mod.",
                "The original vibration, for everything the mod has no effect for.");
            game.Switch = Toggle(config.Entry("2. Rumble", "KeepGameRumble"), "Manter", "Keep");
            game.Rows.Add(Percent(config.Entry("2. Rumble", "GameRumbleIntensity"), "Força", "Strength", 0f, 1f));
            // These two are about the mod's effects as well.
            game.Rows.Add(Usable(Toggle(config.Entry("2. Rumble", "RespectGameVibrationOption"), "Obedecer à opção de vibração do jogo", "Follow the game's vibration option")));
            game.Rows.Add(Usable(Toggle(config.Entry("2. Rumble", "OnlyWhenUsingController"), "Vibrar só ao jogar com o controle", "Vibrate only while playing on the controller")));
            return pages;
        }

        private static void AddGrain(SettingPage page, SettingRow grain, SettingRow depth)
        {
            grain.Depth = depth;
            page.Rows.Add(grain);
            page.Rows.Add(depth);
        }

        private static SettingRow Usable(SettingRow row)
        {
            row.Always = true;
            return row;
        }

        private static SettingPage Add(List<SettingPage> pages, string pt, string en, string? demo, string notePt, string noteEn)
        {
            SettingPage page = new SettingPage { Pt = pt, En = en, DemoId = demo, NotePt = notePt, NoteEn = noteEn };
            pages.Add(page);
            return page;
        }

        private static SettingRow Fine(SettingRow row)
        {
            row.Fine = true;
            return row;
        }

        private static void Pair(SettingRow lower, SettingRow upper)
        {
            lower.NotAbove = upper;
            upper.NotBelow = lower;
        }

        private static SettingRow Toggle(ConfigEntryBase entry, string pt, string en)
        {
            return new SettingRow(entry, RowKind.Toggle, pt, en);
        }

        private static SettingRow On(ConfigEntryBase entry)
        {
            return Toggle(entry, "Efeito", "Effect");
        }

        private static SettingRow FineToggle(ConfigEntryBase entry, string pt, string en)
        {
            return Fine(Toggle(entry, pt, en));
        }

        private static SettingRow Plain(ConfigEntryBase entry, string pt, string en, float min, float max, float step, string unit)
        {
            return new SettingRow(entry, RowKind.Slider, pt, en) { Min = min, Max = max, Step = step, Unit = unit };
        }

        private static SettingRow Percent(ConfigEntryBase entry, string pt, string en, float min, float max)
        {
            return new SettingRow(entry, RowKind.Slider, pt, en) { Min = min, Max = max, Step = 0.05f, Scale = 100f, Unit = "%" };
        }

        private static SettingRow Time(ConfigEntryBase entry, string pt, string en, float min, float max, float step)
        {
            return Plain(entry, pt, en, min, max, step, " ms");
        }

        private static SettingRow Strength(ConfigEntryBase entry)
        {
            return Percent(entry, "Força", "Strength", 0f, 1f);
        }

        private static SettingRow Heavy(ConfigEntryBase entry)
        {
            return Fine(Percent(entry, "Motor pesado (grave)", "Heavy motor (deep)", 0f, 1f));
        }

        private static SettingRow Light(ConfigEntryBase entry)
        {
            return Fine(Percent(entry, "Motor leve (agudo)", "Light motor (sharp)", 0f, 1f));
        }

        private static SettingRow Grain(ConfigEntryBase entry, bool fine)
        {
            SettingRow row = Plain(entry, "Granulação (cortes por segundo)", "Grain (cuts per second)", 0f, 30f, 1f, "");
            row.Fine = fine;
            return row;
        }

        private static SettingRow GrainDepth(ConfigEntryBase entry)
        {
            return Fine(Percent(entry, "Profundidade da granulação", "Depth of the grain", 0f, 1f));
        }
    }
}
