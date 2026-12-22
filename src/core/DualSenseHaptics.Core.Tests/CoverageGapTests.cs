using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using DualSenseHaptics.Core;
using Xunit;

namespace DualSenseHaptics.Core.Tests
{
    /// <summary>
    /// Helpers of this file only. It covers what no other test file touches: the log on disk, the JSON
    /// reader, replay options, the demonstration's controls and its non-parry steps, the bounds of every
    /// setting, the event factories and what happens after an internal error.
    /// </summary>
    internal static class CoverageGapKit
    {
        public const double Frame = TestRig.Frame;
        public const double Eps = 1e-6;
        /// <summary>The engine rounds rumble to hundredths: half a step of tolerance on expected levels.</summary>
        public const double Level = 0.0051;
        public const ImpactFlags Clean = ImpactFlags.Parryable | ImpactFlags.FacingOk;

        public static string Inv(double v)
        {
            return v.ToString("0.######", CultureInfo.InvariantCulture);
        }

        public static void Near(double expected, double actual, double tolerance, string what)
        {
            Assert.True(Math.Abs(expected - actual) <= tolerance,
                what + ": expected " + Inv(expected) + " +/- " + Inv(tolerance) + " but was " + Inv(actual));
        }

        /// <summary>Times are read on a 120 fps grid: one frame of tolerance.</summary>
        public static void NearFrame(double expected, double actual, string what)
        {
            Near(expected, actual, Frame + Eps, what);
        }

        public static bool IsOn(OutputCall c)
        {
            return c.Kind == OutputCallKind.Rumble && (c.A > 0f || c.B > 0f);
        }

        /// <summary>A call that makes the controller do something, as opposed to giving something back.</summary>
        public static bool IsActive(OutputCall c)
        {
            return IsOn(c) || c.Kind == OutputCallKind.Lightbar || c.Kind == OutputCallKind.Trigger;
        }

        /// <summary>Every call with its exact values: two equal dumps mean the controller was told exactly the same.</summary>
        public static string Dump(IEnumerable<OutputCall> calls)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            return string.Join("\n", calls.Select(c =>
                c.Time.ToString("R", inv) + " " + c.Kind + " " + c.A.ToString("R", inv) + " " + c.B.ToString("R", inv) + " "
                + c.C.ToString("R", inv) + " " + c.Side + " " + c.Status));
        }

        public static string[] Statuses(TestRig rig, HapticEventKind kind)
        {
            return rig.Events(kind.ToString()).Select(r => r.Status ?? "").ToArray();
        }

        public static List<string> Lines(IEnumerable<HapticLogRecord> records)
        {
            return records.Select(r => r.ToJson()).ToList();
        }

        /// <summary>Runs something under another culture and always puts the previous one back.</summary>
        public static void WithCulture(string name, Action body)
        {
            CultureInfo before = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo(name);
                body();
            }
            finally
            {
                CultureInfo.CurrentCulture = before;
            }
        }

        /// <summary>An empty folder next to the test binaries: inside whichever copy of the sources is being tested.</summary>
        public static string Scratch(string name)
        {
            string dir = Path.Combine(AppContext.BaseDirectory, "coverage-gap-scratch", name);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            return dir;
        }
    }

    /// <summary>A text writer that counts flushes and can break on purpose, like a disk that fills up.</summary>
    internal sealed class CoverageGapWriter : TextWriter
    {
        private readonly StringBuilder _text = new StringBuilder();

        public bool FailWrites;
        public bool FailFlushes;
        public int WriteAttempts;
        public int Flushes;
        public int FlushedLength;
        public int Disposals;

        public CoverageGapWriter() : base(CultureInfo.InvariantCulture) { }

        public override Encoding Encoding { get { return Encoding.UTF8; } }
        public int Length { get { return _text.Length; } }
        public List<string> Lines { get { return _text.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList(); } }

        public override void Write(char value)
        {
            WriteAttempts++;
            if (FailWrites) throw new IOException("disk full");
            _text.Append(value);
        }

        public override void WriteLine(string? value)
        {
            WriteAttempts++;
            if (FailWrites) throw new IOException("disk full");
            _text.Append(value).Append('\n');
        }

        public override void Flush()
        {
            if (FailFlushes) throw new IOException("disk gone");
            Flushes++;
            FlushedLength = _text.Length;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Disposals++;
            base.Dispose(disposing);
        }
    }

    /// <summary>A log whose every member fails.</summary>
    internal sealed class CoverageGapThrowingLog : IHapticLog
    {
        public bool Enabled { get { return true; } }
        public void Write(HapticLogRecord record) { throw new InvalidOperationException("log write"); }
        public void Flush() { throw new InvalidOperationException("log flush"); }
    }

    // =====================================================================================
    //  Events: the vocabulary every adapter uses, and the names and numbers found in logs
    // =====================================================================================

    public class CoverageGapEventTests
    {
        [Fact]
        public void EveryEventKind_HasAFactory_ThatFillsExactlyItsOwnFields()
        {
            var expected = new List<(HapticEvent E, HapticEventKind Kind, long Contact, float A, float B, float C, int Arg, bool Sim)>
            {
                (HapticEvent.ParryPerfect(7), HapticEventKind.ParryPerfect, 7, 0f, 0f, 0f, 0, false),
                (HapticEvent.ParryImprecise(8), HapticEventKind.ParryImprecise, 8, 0f, 0f, 0f, 0, false),
                (HapticEvent.ParryLate(9), HapticEventKind.ParryLate, 9, 0f, 0f, 0f, 0, false),
                (HapticEvent.ParryableImpact(10, ImpactFlags.Parryable | ImpactFlags.Chained), HapticEventKind.ParryableImpact, 10, 0f, 0f, 0f, 5, false),
                (HapticEvent.ParryPressed(), HapticEventKind.ParryPressed, 0, 0f, 0f, 0f, 0, false),
                (HapticEvent.ParryPressStatus(PressStatus.Used), HapticEventKind.ParryPressStatus, 0, 0f, 0f, 0f, 2, false),
                (HapticEvent.Damage(12f, 88f, 100f, 11), HapticEventKind.Damage, 11, 12f, 88f, 100f, 0, false),
                (HapticEvent.Health(60f, 120f), HapticEventKind.Health, 0, 0f, 60f, 120f, 0, false),
                (HapticEvent.HealthUnknown(), HapticEventKind.HealthUnknown, 0, 0f, 0f, 0f, 0, false),
                (HapticEvent.ChargeProgress(TriggerSide.Right, 0.4f), HapticEventKind.ChargeProgress, 0, 0.4f, 0f, 0f, 1, false),
                (HapticEvent.ChargeEnded(), HapticEventKind.ChargeEnded, 0, 0f, 0f, 0f, 0, false),
                (HapticEvent.TalismanPrepare(0.3f), HapticEventKind.TalismanPrepare, 0, 0.3f, 0f, 0f, 0, false),
                (HapticEvent.TalismanDetonated(), HapticEventKind.TalismanDetonated, 0, 0f, 0f, 0f, 0, false),
                (HapticEvent.TalismanCancelled(), HapticEventKind.TalismanCancelled, 0, 0f, 0f, 0f, 0, false),
                (HapticEvent.Death(), HapticEventKind.Death, 0, 0f, 0f, 0f, 0, false),
                (HapticEvent.Revive(50f, 100f), HapticEventKind.Revive, 0, 0f, 50f, 100f, 0, false),
                (HapticEvent.NativeRumble(0.2f, 0.6f, 1.5f), HapticEventKind.NativeRumble, 0, 0.2f, 0.6f, 1.5f, 0, false),
                (HapticEvent.NativeRumbleStop(), HapticEventKind.NativeRumbleStop, 0, 0f, 0f, 0f, 0, false),
                (HapticEvent.Suspend(SuspendReason.SceneChange), HapticEventKind.Suspend, 0, 0f, 0f, 0f, 3, false),
                (HapticEvent.Resume(70f, 100f), HapticEventKind.Resume, 0, 0f, 70f, 100f, 0, false),
                (HapticEvent.DemoBegin(), HapticEventKind.DemoBegin, 0, 0f, 0f, 0f, 0, true),
                (HapticEvent.DemoEnd(), HapticEventKind.DemoEnd, 0, 0f, 0f, 0f, 0, true),
            };

            foreach (var x in expected)
            {
                Assert.Equal((x.Kind, x.Contact, x.A, x.B, x.C, x.Arg, x.Sim),
                    (x.E.Kind, x.E.ContactId, x.E.A, x.E.B, x.E.C, x.E.Arg, x.E.Simulated));
            }

            // The table above is complete: one row per kind, and one factory per kind with the kind's own name.
            string[] kinds = Enum.GetNames<HapticEventKind>().Where(n => n != "None").OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Assert.Equal(kinds, expected.Select(x => x.Kind.ToString()).OrderBy(n => n, StringComparer.Ordinal).ToArray());
            string[] factories = typeof(HapticEvent).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(m => m.ReturnType == typeof(HapticEvent)).Select(m => m.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Assert.Equal(kinds, factories);
        }

        [Fact]
        public void Factories_SayUnknown_WhenTheAdapterDoesNotKnow()
        {
            Assert.Equal(0L, HapticEvent.ParryPerfect().ContactId);
            Assert.Equal(0L, HapticEvent.Damage(1f, 1f, 1f).ContactId);
            Assert.Equal(-1, HapticEvent.ChargeProgress(null, 0.5f).Arg);                 // on a face button: no trigger at all
            Assert.Equal(0, HapticEvent.ChargeProgress(TriggerSide.Left, 0.5f).Arg);
            Assert.True(HapticEvent.TalismanPrepare().A < 0f, "no real progress: ramp by time");
            Assert.True(HapticEvent.Revive().B < 0f && HapticEvent.Revive().C < 0f);
            Assert.True(HapticEvent.Resume().B < 0f && HapticEvent.Resume().C < 0f);
        }

        [Fact]
        public void AsSimulated_MarksACopy_AndLeavesTheOriginalReal()
        {
            HapticEvent real = HapticEvent.Damage(12f, 88f, 100f, 11);
            HapticEvent simulated = real.AsSimulated();

            Assert.False(real.Simulated);
            Assert.True(simulated.Simulated);
            simulated.Simulated = false;
            Assert.Equal(real, simulated);
        }

        /// <summary>Old logs must stay readable: a renamed or renumbered value breaks every recorded session.</summary>
        [Fact]
        public void NamesAndNumbersWrittenToLogs_AreStable()
        {
            Assert.Equal(
                "None=0 ParryPerfect=1 ParryImprecise=2 ParryableImpact=3 ParryPressed=4 Damage=5 Health=6 ChargeProgress=7 ChargeEnded=8 "
                + "TalismanPrepare=9 TalismanDetonated=10 TalismanCancelled=11 Death=12 Revive=13 NativeRumble=14 NativeRumbleStop=15 "
                + "Suspend=16 Resume=17 DemoBegin=18 DemoEnd=19 ParryLate=20 HealthUnknown=21 ParryPressStatus=22",
                Numbered<HapticEventKind>());
            Assert.Equal(
                "None=0 ParryPerfect=1 ParryImprecise=2 ParryLate=3 Damage=4 TalismanPrepare=5 TalismanDetonation=6 Death=7 Native=8",
                Numbered<EffectKind>());
            Assert.Equal("Unknown=0 Paused=1 FocusLost=2 SceneChange=3 Disconnected=4 Disabled=5 Quit=6", Numbered<SuspendReason>());
            Assert.Equal("Held=0 Unused=1 Used=2", Numbered<PressStatus>());
            Assert.Equal("None=0 Parryable=1 FacingOk=2 Chained=4", Numbered<ImpactFlags>());
            Assert.Equal("Left=0 Right=1", Numbered<TriggerSide>());
            Assert.Equal("Sent=0 Unsupported=1 Unavailable=2 Failed=3", Numbered<OutputStatus>());
        }

        private static string Numbered<T>() where T : struct, Enum
        {
            return string.Join(" ", Enum.GetValues<T>()
                .OrderBy(v => Convert.ToInt32(v, CultureInfo.InvariantCulture))
                .Select(v => v + "=" + Convert.ToInt32(v, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)));
        }
    }

    // =====================================================================================
    //  Settings: every default and every bound, found by reflection so that none is forgotten
    // =====================================================================================

    public class CoverageGapSettingsTests
    {
        private struct Bound
        {
            public string Path;
            public double Default;
            public double Min;
            public double Max;
        }

        private static Bound B(string path, double def, double min, double max)
        {
            return new Bound { Path = path, Default = def, Min = min, Max = max };
        }

        /// <summary>
        /// Default and accepted range of every number, with the other settings at their defaults
        /// (a maximum that depends on another setting shows the value that setting has by default).
        /// </summary>
        private static readonly Bound[] Bounds =
        {
            B("MasterIntensity", 1.0, 0, 2), B("MaxRumble", 1.0, 0, 1), B("MaxEffectMs", 1500, 50, 5000),
            B("DuplicateWindowMs", 30, 0, 500), B("CoalesceWindowMs", 80, 0, 1000), B("RetriggerGapMs", 45, 0, 200),
            B("RumbleKeepAliveMs", 0, 0, 5000), B("ZeroConfirmMs", 120, 0, 2000),

            B("ParryPerfect.DurationMs", 100, 10, 1500), B("ParryPerfect.Low", 1.0, 0, 1), B("ParryPerfect.High", 1.0, 0, 1),
            B("ParryPerfect.TextureHz", 0, 0, 60), B("ParryPerfect.TextureDepth", 0, 0, 1), B("ParryPerfect.FadeFraction", 0, 0, 1),

            B("ParryImprecise.DurationMs", 380, 10, 1500), B("ParryImprecise.Low", 1.0, 0, 1), B("ParryImprecise.High", 0.50, 0, 1),
            B("ParryImprecise.TextureHz", 10, 0, 60), B("ParryImprecise.TextureDepth", 0.8, 0, 1), B("ParryImprecise.FadeFraction", 0.2, 0, 1),

            B("ParryLate.PulseMs", 70, 10, 200), B("ParryLate.GapMs", 110, 20, 400), B("ParryLate.Low", 0.90, 0, 1), B("ParryLate.High", 1.0, 0, 1),
            B("ParryLate.WindowMs", 180, 20, 1000), B("ParryLate.MinDelayMs", 1, 0, 180), B("ParryLate.PrePressGuardMs", 450, 0, 5000),
            B("ParryLate.AmbiguityWindowMs", 250, 0, 5000), B("ParryLate.CooldownMs", 400, 0, 10000),
            B("ParryLate.ConfirmMs", 0, 0, 1000), B("ParryLate.ConfirmMaxMs", 1000, 100, 5000),

            B("ParryPerfect.Strength", 1.0, 0, 1), B("ParryImprecise.Strength", 1.0, 0, 1), B("ParryLate.Strength", 1.0, 0, 1),
            B("Damage.Strength", 1.0, 0, 1), B("Talisman.Strength", 1.0, 0, 1), B("Death.Strength", 1.0, 0, 1),

            B("Damage.MinIntensity", 0.45, 0, 1), B("Damage.MaxIntensity", 1.0, 0.45, 1), B("Damage.MinMs", 160, 20, 1500),
            B("Damage.MaxMs", 500, 160, 1500), B("Damage.FullScaleFraction", 0.25, 0.01, 1), B("Damage.HighRatio", 0.90, 0, 1), B("Damage.FadeFraction", 0.35, 0, 1),
            B("Damage.CombineWindowMs", 80, 0, 1000),

            B("LowHealth.EnterFraction", 0.25, 0.01, 0.95), B("LowHealth.ExitFraction", 0.30, 0.25, 1), B("LowHealth.BeatsPerMinute", 75, 30, 180),
            B("LowHealth.Red", 255, 0, 255), B("LowHealth.Green", 0, 0, 255), B("LowHealth.Blue", 0, 0, 255),
            B("LowHealth.FloorBrightness", 0.04, 0, 0.9), B("LowHealth.UpdateHz", 30, 5, 60),

            B("Charge.StartPosition", 0.10, 0, 0.9), B("Charge.MinStrength", 0.15, 0, 1), B("Charge.MaxStrength", 0.85, 0.15, 1),
            B("Charge.StaleMs", 350, 150, 5000), B("Charge.UpdateHz", 20, 2, 60),

            B("Talisman.PrepareStartIntensity", 0.25, 0, 1), B("Talisman.PrepareEndIntensity", 0.80, 0, 1), B("Talisman.PrepareRampMs", 1200, 50, 20000),
            B("Talisman.PrepareMaxMs", 8000, 200, 30000), B("Talisman.PrepareHighRatio", 0.6, 0, 1), B("Talisman.StaleMs", 350, 150, 5000),
            B("Talisman.DetonationMs", 350, 20, 1500), B("Talisman.DetonationLow", 1.0, 0, 1), B("Talisman.DetonationHigh", 1.0, 0, 1),
            B("Talisman.DetonationFadeFraction", 0.35, 0, 1),

            B("Death.DurationMs", 1000, 50, 1500), B("Death.StartIntensity", 1.0, 0, 1), B("Death.HighRatio", 0.7, 0, 1),
            B("Death.ImplicitReviveMs", 2000, 0, 60000),

            B("Native.Intensity", 1.0, 0, 1), B("Native.ReplaceWindowMs", 120, 0, 2000), B("Native.SuppressAfterMs", 150, 0, 5000),
            B("Native.MaxSeconds", 30, 1, 30),
        };

        private static bool IsNumber(Type t)
        {
            return t == typeof(int) || t == typeof(float);
        }

        /// <summary>Paths of all public fields of the wanted kind: "MaxRumble", "Damage.MinMs"...</summary>
        private static List<string> Paths(Func<Type, bool> wanted)
        {
            var paths = new List<string>();
            foreach (FieldInfo f in typeof(HapticSettings).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (wanted(f.FieldType)) paths.Add(f.Name);
                else if (f.FieldType.IsClass)
                {
                    paths.AddRange(f.FieldType.GetFields(BindingFlags.Public | BindingFlags.Instance)
                        .Where(n => wanted(n.FieldType)).Select(n => f.Name + "." + n.Name));
                }
            }
            return paths;
        }

        private static object Owner(HapticSettings s, string path, out FieldInfo field)
        {
            string[] parts = path.Split('.');
            FieldInfo first = typeof(HapticSettings).GetField(parts[0])!;
            if (parts.Length == 1)
            {
                field = first;
                return s;
            }
            field = first.FieldType.GetField(parts[1])!;
            return first.GetValue(s)!;
        }

        private static object Get(HapticSettings s, string path)
        {
            object owner = Owner(s, path, out FieldInfo field);
            return field.GetValue(owner)!;
        }

        private static void Set(HapticSettings s, string path, double value)
        {
            object owner = Owner(s, path, out FieldInfo field);
            if (field.FieldType == typeof(int))
            {
                field.SetValue(owner, value <= int.MinValue ? int.MinValue : value >= int.MaxValue ? int.MaxValue : (int)value);
            }
            else
            {
                field.SetValue(owner, (float)value);
            }
        }

        private static bool IsInteger(HapticSettings s, string path)
        {
            return Get(s, path) is int;
        }

        private static double Number(HapticSettings s, string path)
        {
            object v = Get(s, path);
            return v is int i ? i : (float)v;
        }

        /// <summary>The value as the field stores it (0.9 is not 0.9f).</summary>
        private static double Stored(HapticSettings s, string path, double value)
        {
            return IsInteger(s, path) ? value : (float)value;
        }

        private static string Snapshot(HapticSettings s)
        {
            return string.Join("\n", Paths(t => IsNumber(t) || t == typeof(bool))
                .Select(p => p + "=" + Convert.ToString(Get(s, p), CultureInfo.InvariantCulture)));
        }

        [Fact]
        public void EveryNumericSetting_HasAKnownDefaultAndRange_AndEverySwitchStartsOn()
        {
            Assert.Equal(
                Paths(IsNumber).OrderBy(p => p, StringComparer.Ordinal),
                Bounds.Select(b => b.Path).OrderBy(p => p, StringComparer.Ordinal));

            var s = new HapticSettings();
            foreach (Bound b in Bounds)
            {
                Assert.True(Number(s, b.Path) == Stored(s, b.Path, b.Default), b.Path + " starts at " + CoverageGapKit.Inv(Number(s, b.Path)));
                Assert.InRange(b.Default, b.Min, b.Max);
            }
            List<string> switches = Paths(t => t == typeof(bool));
            Assert.Equal(10, switches.Count);
            Assert.All(switches, p => Assert.True((bool)Get(s, p), p + " should start on"));
        }

        [Fact]
        public void Defaults_FollowTheBrief()
        {
            var s = new HapticSettings();

            // Low health: in at 25 %, out above 30 %, a calm heartbeat, red and nothing else.
            Assert.Equal(0.25f, s.LowHealth.EnterFraction);
            Assert.Equal(0.30f, s.LowHealth.ExitFraction);
            Assert.InRange(s.LowHealth.BeatsPerMinute, 50f, 110f);
            // The trigger never gets fully blocked, and its resistance grows.
            Assert.True(s.Charge.MinStrength < s.Charge.MaxStrength && s.Charge.MaxStrength < 1f);
            // The preparation grows, and stays clearly below the impact that confirms it.
            Assert.True(s.Talisman.PrepareStartIntensity < s.Talisman.PrepareEndIntensity);
            Assert.True(s.Talisman.PrepareEndIntensity < s.Talisman.DetonationLow);
            // Damage grows with the loss and has a limit in strength and length; death is short.
            Assert.True(s.Damage.MinIntensity < s.Damage.MaxIntensity && s.Damage.MinMs < s.Damage.MaxMs);
            Assert.True(s.Damage.MaxIntensity <= 1f && s.Damage.MaxMs <= 500);
            Assert.InRange(s.Death.DurationMs, 200, 1000);
            Assert.True(s.Death.DurationMs <= s.MaxEffectMs);
            // The game's own vibration is kept, at its own strength.
            Assert.True(s.Native.PassThrough);
            Assert.Equal(1f, s.Native.Intensity);
        }

        [Fact]
        public void Sanitize_ChangesNothing_InTheDefaults()
        {
            var s = new HapticSettings();
            string before = Snapshot(s);
            s.Sanitize();
            Assert.Equal(before, Snapshot(s));
        }

        [Fact]
        public void Sanitize_ClampsEveryNumber_ToItsRange()
        {
            double[] tries =
            {
                0, -1, 1, 0.5, 100, -0.0001, 1e9, -1e9, int.MinValue, int.MaxValue,
                double.NegativeInfinity, double.PositiveInfinity, float.MaxValue, float.MinValue,
            };
            foreach (Bound b in Bounds)
            {
                foreach (double wanted in tries.Concat(new[] { b.Min, b.Max, b.Min - 1, b.Max + 1 }))
                {
                    var s = new HapticSettings();
                    Set(s, b.Path, wanted);
                    double given = Number(s, b.Path);
                    double min = Stored(s, b.Path, b.Min), max = Stored(s, b.Path, b.Max);
                    s.Sanitize();
                    double expected = given < min ? min : given > max ? max : given;
                    Assert.True(Number(s, b.Path) == expected,
                        b.Path + " = " + CoverageGapKit.Inv(given) + " became " + CoverageGapKit.Inv(Number(s, b.Path)) + ", expected " + CoverageGapKit.Inv(expected));
                }
                var nan = new HapticSettings();
                if (IsInteger(nan, b.Path)) continue;
                Set(nan, b.Path, double.NaN);
                nan.Sanitize();
                Assert.True(Number(nan, b.Path) == Stored(nan, b.Path, b.Min), b.Path + " = NaN must fall to its minimum");
            }
        }

        [Fact]
        public void Sanitize_OfAnyGarbage_IsStable_KeepsTheSwitches_AndLimitsEveryEffect()
        {
            var random = new Random(20260104);
            double[] nasty = { 0, -1, 1, 2, 15, 50, 60, 199, 200, 999, 5000, -5000, 1e9, -1e9, 0.01, 0.5, 0.99, double.NaN, double.PositiveInfinity, double.NegativeInfinity };
            List<string> switches = Paths(t => t == typeof(bool));
            for (int round = 0; round < 400; round++)
            {
                var s = new HapticSettings();
                foreach (Bound b in Bounds)
                {
                    double v = nasty[random.Next(nasty.Length)];
                    if (double.IsNaN(v) && IsInteger(s, b.Path)) v = 0;
                    Set(s, b.Path, v);
                }
                var wanted = new Dictionary<string, bool>();
                foreach (string p in switches)
                {
                    object owner = Owner(s, p, out FieldInfo field);
                    wanted[p] = random.Next(2) == 0;
                    field.SetValue(owner, wanted[p]);
                }

                s.Sanitize();
                string once = Snapshot(s);
                s.Sanitize();
                Assert.Equal(once, Snapshot(s));                                         // nothing left to fix
                Assert.All(switches, p => Assert.Equal(wanted[p], (bool)Get(s, p)));     // a switch is the user's, never "corrected"
                Assert.All(Bounds, b => Assert.True(double.IsFinite(Number(s, b.Path)), b.Path));
                Assert.True(s.Damage.MinIntensity <= s.Damage.MaxIntensity && s.Damage.MinMs <= s.Damage.MaxMs);
                Assert.True(s.LowHealth.EnterFraction <= s.LowHealth.ExitFraction);
                Assert.True(s.Charge.MinStrength <= s.Charge.MaxStrength);

                double limit = s.MaxEffectMs / 1000.0 + 1e-9;
                RumblePattern[] finite =
                {
                    EffectPatterns.ParryPerfect(s), EffectPatterns.ParryImprecise(s), EffectPatterns.ParryLate(s),
                    EffectPatterns.Damage(s, 50f, 100f), EffectPatterns.TalismanDetonation(s), EffectPatterns.Death(s),
                };
                Assert.All(finite, p => Assert.InRange(p.TotalSeconds, 0.0, limit));
            }
        }
    }

    // =====================================================================================
    //  RumblePattern / RumbleSegment on their own
    // =====================================================================================

    public class CoverageGapPatternTests
    {
        private static (bool Playing, float Low, float High) At(RumblePattern p, double t)
        {
            bool playing = p.Evaluate(t, out float low, out float high);
            return (playing, low, high);
        }

        [Fact]
        public void Segments_PlayInOrder_RampsAreLinear_AndThePatternEndsExactlyAtItsLength()
        {
            var p = new RumblePattern(new[]
            {
                RumbleSegment.Constant(0.1, 0.8f, 0.4f),
                RumbleSegment.Silence(0.2),
                RumbleSegment.Ramp(0.2, 0f, 1f, 1f, 0f),
            });
            Assert.Equal(3, p.SegmentCount);
            Assert.Equal(0.5, p.TotalSeconds, 9);

            Assert.Equal((true, 0f, 0f), At(p, -0.001));        // scheduled, not started: silent but not over
            Assert.Equal((true, 0.8f, 0.4f), At(p, 0.0));
            Assert.Equal((true, 0.8f, 0.4f), At(p, 0.099));
            Assert.Equal((true, 0f, 0f), At(p, 0.2));
            var middle = At(p, 0.4);
            Assert.True(middle.Playing);
            CoverageGapKit.Near(0.5, middle.Low, 1e-4, "low motor half way up the ramp");
            CoverageGapKit.Near(0.5, middle.High, 1e-4, "high motor half way down the ramp");
            Assert.Equal((false, 0f, 0f), At(p, 0.5));
            Assert.Equal((false, 0f, 0f), At(p, 100.0));
        }

        [Fact]
        public void BrokenSegments_AreSkipped_AndAnEmptyPatternIsAlreadyOver()
        {
            var p = new RumblePattern(new[]
            {
                RumbleSegment.Constant(-5.0, 1f, 1f),
                RumbleSegment.Constant(double.NaN, 1f, 1f),
                RumbleSegment.Constant(0.0, 1f, 1f),
                RumbleSegment.Constant(0.1, 0.3f, 0.2f),
            });
            Assert.Equal(0.1, p.TotalSeconds, 9);
            Assert.Equal((true, 0.3f, 0.2f), At(p, 0.0));
            Assert.Equal((false, 0f, 0f), At(p, 0.1));

            foreach (RumblePattern empty in new[] { new RumblePattern(new RumbleSegment[0]), new RumblePattern(null!) })
            {
                Assert.Equal(0, empty.SegmentCount);
                Assert.Equal(0.0, empty.TotalSeconds);
                Assert.Equal((false, 0f, 0f), At(empty, 0.0));
            }
        }

        [Fact]
        public void Texture_DimsTheSecondHalfOfEachCycle_AndUnusableTexturesAreOff()
        {
            var steady = new[] { RumbleSegment.Constant(1.0, 1f, 0.5f) };
            var p = new RumblePattern(steady, 10.0, 0.75f);
            foreach (double cycle in new[] { 0.0, 0.1, 0.5, 0.9 })
            {
                Assert.Equal((true, 1f, 0.5f), At(p, cycle + 0.02));
                Assert.Equal((true, 0.25f, 0.125f), At(p, cycle + 0.07));
            }

            Assert.Equal(1f, new RumblePattern(steady, 10.0, 5f).TextureDepth);
            foreach (RumblePattern plain in new[]
                     {
                         new RumblePattern(steady, -10.0, 1f), new RumblePattern(steady, double.NaN, 1f),
                         new RumblePattern(steady, 10.0, -1f), new RumblePattern(steady, 10.0, float.NaN),
                     })
            {
                for (double t = 0.0; t < 1.0; t += 0.01) Assert.Equal((true, 1f, 0.5f), At(plain, t));
            }
        }
    }

    // =====================================================================================
    //  One line of the log: writing and reading back
    // =====================================================================================

    public class CoverageGapJsonTests
    {
        private static Dictionary<string, object?> Parsed(string line)
        {
            Dictionary<string, object?>? d = JsonLine.Parse(line);
            Assert.True(d != null, "not accepted: " + line);
            return d!;
        }

        [Fact]
        public void AnyText_SurvivesTheLog_OnOneLine_AsStandardJson()
        {
            string[] texts =
            {
                "", " ", "plain", "a\"b\\c/d", "\r\n\t\b\f\0\u001f", "ação à noite", "漢字 \U0001F3AE", "\u2028\u2029", "{\"t\":1,\"type\":\"event\"}", "\\u0041", "1,5",
            };
            foreach (string text in texts)
            {
                var rec = new HapticLogRecord { T = 1.5, Type = HapticLogRecord.TypeError, Name = text, Text = text, Status = text };
                string json = rec.ToJson();

                Assert.DoesNotContain(json, c => c < ' ');           // one record is always exactly one line
                using (JsonDocument other = JsonDocument.Parse(json))   // and any other tool can read it
                {
                    Assert.Equal(text, other.RootElement.GetProperty("text").GetString());
                    Assert.Equal(text, other.RootElement.GetProperty("name").GetString());
                }
                Assert.True(HapticLogRecord.TryParse(json, out HapticLogRecord back));
                Assert.Equal(rec, back);
            }
        }

        [Fact]
        public void Parse_AcceptsFlatObjects_WrittenByOtherTools()
        {
            Dictionary<string, object?> d = Parsed(" \t{ \"n\" : -1.5e2 ,\r\n \"yes\":true,\"no\" : false , \"nil\":null, \"s\" : \"\\/\\b\\f\\u00e7\\n\" } ");
            Assert.Equal(5, d.Count);
            Assert.Equal(-150.0, d["n"]);
            Assert.Equal(true, d["yes"]);
            Assert.Equal(false, d["no"]);
            Assert.Null(d["nil"]);
            Assert.Equal("/\b\f\u00e7\n", d["s"]);
            Assert.Empty(Parsed("{}"));
            Assert.Empty(Parsed(" { } "));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("[]")]
        [InlineData("event")]
        [InlineData("{")]
        [InlineData("{\"a\"}")]
        [InlineData("{\"a\":}")]
        [InlineData("{\"a\":1")]               // the last line of a session that was cut off
        [InlineData("{\"a\":\"x")]
        [InlineData("{\"a\":1,}")]
        [InlineData("{\"a\":1,5}")]            // a decimal comma is not a number
        [InlineData("{\"a\":1 \"b\":2}")]
        [InlineData("{\"a\":--}")]
        [InlineData("{\"a\":tru}")]
        [InlineData("{\"a\":{}}")]             // flat objects only
        [InlineData("{\"a\":[1]}")]
        [InlineData("{a:1}")]
        [InlineData("{'a':1}")]
        [InlineData("{\"a\":\"\\x\"}")]
        [InlineData("{\"a\":\"\\u12\"}")]
        [InlineData("{\"a\":\"\\uZZZZ\"}")]
        [InlineData("{\"a\":\"\\")]
        public void Parse_RejectsAnythingElse_WithoutThrowing(string? line)
        {
            Assert.Null(JsonLine.Parse(line));
            Assert.False(HapticLogRecord.TryParse(line!, out HapticLogRecord rec));
            Assert.Equal(default(HapticLogRecord), rec);
        }

        [Fact]
        public void Record_WritesOnlyWhatItHolds_AndReadsBackTheSame()
        {
            Assert.Equal("{\"t\":0,\"type\":\"event\",\"name\":\"Death\"}",
                new HapticLogRecord { Type = HapticLogRecord.TypeEvent, Name = "Death" }.ToJson());
            Assert.Equal("{\"t\":0,\"type\":\"\",\"name\":\"\"}", default(HapticLogRecord).ToJson());

            var full = new HapticLogRecord
            {
                T = 12.3456, Type = HapticLogRecord.TypeEvent, Name = "Damage", Status = "ok", Text = "note",
                Contact = -42, A = 12.5f, B = 87.5f, C = 100f, Arg = -1, Sim = true,
            };
            Assert.Equal(
                "{\"t\":12.3456,\"type\":\"event\",\"name\":\"Damage\",\"status\":\"ok\",\"contact\":-42,\"a\":12.5,\"b\":87.5,\"c\":100,\"arg\":-1,\"sim\":true,\"text\":\"note\"}",
                full.ToJson());
            Assert.True(HapticLogRecord.TryParse(full.ToJson(), out HapticLogRecord back));
            Assert.Equal(full, back);
        }

        [Fact]
        public void Record_WithNumbersThatAreNotNumbers_IsStillValidJson()
        {
            var rec = new HapticLogRecord { Type = HapticLogRecord.TypeEvent, Name = "Health", A = float.NaN, B = float.PositiveInfinity, C = float.NegativeInfinity };
            using (JsonDocument other = JsonDocument.Parse(rec.ToJson()))
            {
                Assert.Equal(0.0, other.RootElement.GetProperty("a").GetDouble());
                Assert.Equal(0.0, other.RootElement.GetProperty("b").GetDouble());
                Assert.Equal(0.0, other.RootElement.GetProperty("c").GetDouble());
            }
        }

        [Fact]
        public void TryParse_NeedsAType_AndIgnoresFieldsOfTheWrongKind()
        {
            Assert.False(HapticLogRecord.TryParse("{}", out _));
            Assert.False(HapticLogRecord.TryParse("{\"t\":1,\"name\":\"Death\"}", out _));
            Assert.False(HapticLogRecord.TryParse("{\"type\":5,\"name\":\"Death\"}", out _));

            Assert.True(HapticLogRecord.TryParse(
                "{\"type\":\"event\",\"name\":7,\"t\":\"1\",\"a\":\"2\",\"b\":true,\"c\":null,\"contact\":\"9\",\"arg\":\"1\",\"sim\":1,\"text\":4,\"status\":false,\"future\":\"field\"}",
                out HapticLogRecord rec));
            Assert.Equal(new HapticLogRecord { Type = "event", Name = "" }, rec);
        }

        /// <summary>The player's Windows decides the culture: decimal commas, other minus signs, other digits.</summary>
        [Theory]
        [InlineData("pt-BR")]
        [InlineData("de-CH")]
        [InlineData("sv-SE")]
        [InlineData("fa-IR")]
        [InlineData("ar-SA")]
        public void LogAndReplay_DoNotDependOnTheMachinesCulture(string culture)
        {
            List<string> lines = CoverageGapKit.Lines(LifecycleUtil.ScriptedSession().Log.Records);
            string expected = CoverageGapKit.Dump(HapticReplay.Run(lines, Reference.Settings()).Calls);
            string text = new OutputCall { Time = 1.5, Kind = OutputCallKind.Rumble, A = 0.25f, B = 0.5f }.ToString();
            Assert.Equal("1.500 Rumble 0.25 0.5 0 Sent", text);

            CoverageGapKit.WithCulture(culture, () =>
            {
                Assert.Equal(lines, CoverageGapKit.Lines(LifecycleUtil.ScriptedSession().Log.Records));
                Assert.Equal(expected, CoverageGapKit.Dump(HapticReplay.Run(lines, Reference.Settings()).Calls));
                Assert.Equal(text, new OutputCall { Time = 1.5, Kind = OutputCallKind.Rumble, A = 0.25f, B = 0.5f }.ToString());
            });
        }

        [Fact]
        public void ContactIds_UpToFiftyThreeBits_ReadBackExactly()
        {
            foreach (long id in new[] { 1L, -1L, int.MaxValue, int.MinValue, (1L << 53) - 1, -((1L << 53) - 1), (12345L << 32) | 678901L })
            {
                var rec = new HapticLogRecord { Type = HapticLogRecord.TypeEvent, Name = "Damage", Contact = id };
                Assert.True(HapticLogRecord.TryParse(rec.ToJson(), out HapticLogRecord back));
                Assert.Equal(id, back.Contact);
            }
        }

        [Fact]
        public void ContactIds_OfAnySize_ReadBackExactly()
        {
            // Contact ids are 64-bit values "only compared for equality". An adapter may pack two 32-bit numbers in one
            // (which object, on which frame), so neighbouring frames differ in the lowest bits only.
            foreach (long id in new[] { (3000001L << 32) | 1000001L, (3000001L << 32) | 1000002L, (3000001L << 32) | 1000003L, long.MaxValue - 1, long.MinValue + 1 })
            {
                var rec = new HapticLogRecord { Type = HapticLogRecord.TypeEvent, Name = "Damage", Contact = id };
                Assert.True(HapticLogRecord.TryParse(rec.ToJson(), out HapticLogRecord back));
                Assert.Equal(id, back.Contact);
            }
        }
    }

    // =====================================================================================
    //  The log on disk
    // =====================================================================================

    public class CoverageGapJsonlLogTests
    {
        private static HapticLogRecord Note(double t, string text)
        {
            return new HapticLogRecord { T = t, Type = HapticLogRecord.TypeState, Name = "note", Text = text };
        }

        [Fact]
        public void EveryRecord_IsOneLine_InOrder()
        {
            var writer = new CoverageGapWriter();
            var log = new JsonlHapticLog(writer);
            Assert.True(log.Enabled);
            for (int i = 0; i < 50; i++) log.Write(Note(i * 0.01, "line\n" + i.ToString(CultureInfo.InvariantCulture)));

            List<string> lines = writer.Lines;
            Assert.Equal(50, lines.Count);
            for (int i = 0; i < 50; i++)
            {
                Assert.True(HapticLogRecord.TryParse(lines[i], out HapticLogRecord rec));
                Assert.Equal("line\n" + i.ToString(CultureInfo.InvariantCulture), rec.Text);
            }
        }

        [Fact]
        public void WritingIsBuffered_TheDiskIsTouchedOnlyEveryTwoSecondsOfLoggedTime()
        {
            var writer = new CoverageGapWriter();
            var log = new JsonlHapticLog(writer);
            for (double t = 0.0; t < 1.995; t += 0.01) log.Write(Note(t, "x"));
            Assert.Equal(0, writer.Flushes);

            log.Write(Note(2.0, "x"));
            Assert.Equal(1, writer.Flushes);
            Assert.Equal(writer.Length, writer.FlushedLength);
            log.Write(Note(3.9, "x"));
            Assert.Equal(1, writer.Flushes);
            log.Write(Note(4.0, "x"));
            Assert.Equal(2, writer.Flushes);
        }

        [Fact]
        public void Flush_WritesWhatIsPending_AndCostsNothingOtherwise()
        {
            var writer = new CoverageGapWriter();
            var log = new JsonlHapticLog(writer);
            log.Flush();
            Assert.Equal(0, writer.Flushes);

            log.Write(Note(0.1, "x"));
            log.Flush();
            log.Flush();
            log.Flush();
            Assert.Equal(1, writer.Flushes);
            Assert.Equal(writer.Length, writer.FlushedLength);
        }

        [Fact]
        public void SizeLimit_StopsTheLog_WithOneFinalNotice()
        {
            var writer = new CoverageGapWriter();
            var log = new JsonlHapticLog(writer, 10);       // absurdly small: raised to the 1024 minimum
            for (int i = 0; i < 500; i++) log.Write(Note(0.001 * i, "0123456789"));

            List<string> lines = writer.Lines;
            int ordinary = lines.Count(l => l.Contains("0123456789"));
            Assert.InRange(ordinary, 10, 499);
            Assert.Equal(ordinary + 1, lines.Count);
            Assert.True(HapticLogRecord.TryParse(lines.Last(), out HapticLogRecord end));
            Assert.Equal("log", end.Name);
            Assert.Equal("size limit reached; logging stopped", end.Text);
            Assert.InRange(writer.Length, 1024 - lines[0].Length, 1024 + 2 * lines[0].Length + lines.Last().Length);
            Assert.Equal(writer.Length, writer.FlushedLength);      // the notice itself reaches the disk
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ABrokenDisk_NeverThrows_AndTurnsTheLogOff(bool failsOnWrite)
        {
            var writer = new CoverageGapWriter();
            var log = new JsonlHapticLog(writer);
            log.Write(Note(0.1, "fine"));
            writer.FailWrites = failsOnWrite;
            writer.FailFlushes = !failsOnWrite;

            Assert.Null(Record.Exception(() =>
            {
                log.Write(Note(5.0, "write, then the periodic flush"));
                log.Flush();
            }));
            Assert.False(log.Enabled);
            Assert.Equal(1, writer.Disposals);

            int attempts = writer.WriteAttempts;
            Assert.Null(Record.Exception(() =>
            {
                log.Write(Note(6.0, "after"));
                log.Flush();
                log.Dispose();
            }));
            Assert.Equal(attempts, writer.WriteAttempts);      // a broken log is left alone
        }

        [Fact]
        public void Dispose_WritesTheRest_ClosesOnce_AndLaterRecordsAreIgnored()
        {
            var writer = new CoverageGapWriter();
            var log = new JsonlHapticLog(writer);
            log.Write(Note(0.1, "last words"));
            log.Dispose();
            Assert.Equal(writer.Length, writer.FlushedLength);
            Assert.False(log.Enabled);

            log.Dispose();
            log.Write(Note(0.2, "ignored"));
            log.Flush();
            Assert.Equal(1, writer.Disposals);
            Assert.Single(writer.Lines);
        }

        [Fact]
        public void File_IsPlainUtf8_ReadableWhileOpen_AndThePreviousSessionIsKeptOnce()
        {
            string dir = CoverageGapKit.Scratch("rotation");
            string path = Path.Combine(dir, "not", "there", "yet", "haptics.jsonl");
            for (int session = 1; session <= 3; session++)
            {
                JsonlHapticLog? log = JsonlHapticLog.TryCreateFile(path);
                Assert.NotNull(log);
                log!.Write(Note(0.1, "sessão " + session.ToString(CultureInfo.InvariantCulture)));
                log.Flush();

                // The player can open the file during the game.
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(stream))
                {
                    Assert.Contains("sessão " + session.ToString(CultureInfo.InvariantCulture), reader.ReadToEnd());
                }
                log.Dispose();
            }

            Assert.Equal((byte)'{', File.ReadAllBytes(path)[0]);        // no byte order mark in front of the first record
            Assert.Contains("sessão 3", Assert.Single(File.ReadAllLines(path)));
            Assert.Contains("sessão 2", Assert.Single(File.ReadAllLines(path + ".prev")));
            Assert.Equal(2, Directory.GetFiles(Path.GetDirectoryName(path)!).Length);
            Directory.Delete(dir, true);
        }

        [Fact]
        public void File_ThatCannotBeCreated_MeansNoLog_NotACrash()
        {
            string dir = CoverageGapKit.Scratch("unusable");
            Directory.CreateDirectory(dir);
            Assert.Null(JsonlHapticLog.TryCreateFile(dir));             // a folder is in the way
            Assert.Null(JsonlHapticLog.TryCreateFile(""));
            Assert.Null(JsonlHapticLog.TryCreateFile(null!));
            Directory.Delete(dir, true);
        }

        [Fact]
        public void Engine_PushesTheLogToTheDisk_WhenItSuspendsAndWhenItShutsDown()
        {
            var writer = new CoverageGapWriter();
            var clock = new ManualClock();
            var engine = new HapticEngine(clock, new RecordingOutput(clock), Reference.Settings(), new JsonlHapticLog(writer));
            engine.Tick();
            engine.Submit(HapticEvent.ParryPerfect(1));
            clock.Advance(0.01);
            engine.Tick();
            Assert.Equal(0, writer.Flushes);                            // nothing waits for the disk while playing

            engine.Submit(HapticEvent.Suspend(SuspendReason.Paused));
            Assert.Equal(1, writer.Flushes);
            Assert.True(writer.FlushedLength > 0);

            engine.Submit(HapticEvent.Resume());
            engine.Submit(HapticEvent.ParryPerfect(2));
            engine.Shutdown(SuspendReason.Quit);
            Assert.Equal(writer.Length, writer.FlushedLength);          // the whole session is on the disk
            Assert.True(HapticLogRecord.TryParse(writer.Lines.Last(), out HapticLogRecord last));
            Assert.Equal(("shutdown", "Quit"), (last.Name, last.Text));
        }
    }

    // =====================================================================================
    //  What the engine writes, and how it behaves when something inside it fails
    // =====================================================================================

    public class CoverageGapEngineLogTests
    {
        [Fact]
        public void SessionHeader_SaysWhatProducedTheLog()
        {
            var rig = new TestRig();
            rig.Engine.WriteSessionHeader("some-game", "1.2.3", "hooks=all");
            rig.Engine.WriteSessionHeader(null!, "1.2.3");

            List<HapticLogRecord> headers = rig.Log.OfType(HapticLogRecord.TypeSession);
            Assert.Equal(2, headers.Count);
            Assert.Equal("some-game", headers[0].Name);
            Assert.Equal("mod=1.2.3;core=" + HapticEngine.CoreVersion + ";output=recording;caps=Rumble+Lightbar+Triggers;hooks=all", headers[0].Text);
            Assert.Equal("", headers[1].Name);
            Assert.EndsWith("caps=Rumble+Lightbar+Triggers", headers[1].Text);
        }

        [Fact]
        public void SessionHeader_IsWritten_EvenWhenTheOutputCannotDescribeItself()
        {
            var b = new LifecycleBench();
            b.Output.ThrowFromName = true;
            b.Output.ThrowFromCapabilities = true;
            b.Engine.WriteSessionHeader("some-game", "1.2.3");
            Assert.Equal("mod=1.2.3;core=" + HapticEngine.CoreVersion + ";output=;caps=None", Assert.Single(b.Log.OfType(HapticLogRecord.TypeSession)).Text);
        }

        [Fact]
        public void Times_AreRelativeToTheSession_NeverTheMachinesClock()
        {
            var b = new LifecycleBench(98765.4321);
            b.Engine.WriteSessionHeader("some-game", "1.0");
            b.Run(0.5);
            b.Send(HapticEvent.ParryPerfect(1));
            b.Run(0.5);

            Assert.Equal(0.0, b.Log.OfType(HapticLogRecord.TypeSession).Single().T, 9);
            CoverageGapKit.NearFrame(0.5, b.Log.OfType(HapticLogRecord.TypeEvent).Single().T, "time of the parry");
            Assert.All(b.Log.Records, r => Assert.InRange(r.T, 0.0, 1.0 + CoverageGapKit.Frame));
            Assert.DoesNotContain(CoverageGapKit.Lines(b.Log.Records), l => l.Contains("9876"));
        }

        /// <summary>Privacy: the log can only hold the documented fields, about the documented things.</summary>
        [Fact]
        public void Log_HoldsOnlyTheDocumentedFields_AndTheOnlyInputInItIsTheParryPress()
        {
            var b = new LifecycleBench();
            b.Engine.WriteSessionHeader("some-game", "1.0");
            b.Storyboard();
            b.Output.Throws = c => c.Kind == OutputCallKind.Rumble;
            b.Send(HapticEvent.ParryPressed());
            b.Send(HapticEvent.ParryPerfect(77));
            b.Run(0.2);
            b.Engine.Shutdown();

            string[] keys = { "t", "type", "name", "status", "contact", "a", "b", "c", "arg", "sim", "text" };
            string[] types = { "session", "event", "effect", "output", "state", "error" };
            var seen = new HashSet<string>();
            foreach (string line in CoverageGapKit.Lines(b.Log.Records))
            {
                using (JsonDocument json = JsonDocument.Parse(line))
                {
                    Assert.All(json.RootElement.EnumerateObject(), p => Assert.Contains(p.Name, keys));
                }
                Assert.True(HapticLogRecord.TryParse(line, out HapticLogRecord rec));
                seen.Add(rec.Type);
                if (rec.Type == HapticLogRecord.TypeEvent) Assert.True(Enum.TryParse(rec.Name, out HapticEventKind _), rec.Name);
                if (rec.Type == HapticLogRecord.TypeEffect) Assert.True(Enum.TryParse(rec.Name, out EffectKind _), rec.Name);
                if (rec.Type == HapticLogRecord.TypeOutput)
                {
                    Assert.Contains(rec.Name, new[] { "rumble", "lightbar", "lightbar-restore", "trigger", "trigger-clear" });
                    Assert.Equal("scripted", rec.Text);
                    Assert.True(Enum.TryParse(rec.Status, out OutputStatus _), rec.Status);
                }
            }
            Assert.Equal(types.OrderBy(t => t), seen.OrderBy(t => t));     // every kind of record appeared, and no other
            Assert.Equal(new[] { "ParryPressStatus", "ParryPressed" }, Enum.GetNames<HapticEventKind>().Where(n => n.Contains("Press")).OrderBy(n => n, StringComparer.Ordinal));
        }

        [Fact]
        public void Logging_NeverChangesWhatThePlayerFeels()
        {
            string Play(IHapticLog? log)
            {
                var clock = new ManualClock();
                var output = new RecordingOutput(clock);
                var engine = new HapticEngine(clock, output, Reference.Settings(), log);
                Action<double> run = seconds =>
                {
                    for (int i = 0; i < (int)Math.Round(seconds / CoverageGapKit.Frame); i++)
                    {
                        clock.Advance(CoverageGapKit.Frame);
                        engine.Tick();
                    }
                };
                engine.Submit(HapticEvent.Health(20f, 100f));
                engine.Submit(HapticEvent.ParryImprecise(1));
                engine.Submit(HapticEvent.ChargeProgress(TriggerSide.Right, 0.5f));
                run(0.5);
                engine.Submit(HapticEvent.Damage(10f, 10f, 100f, 2));
                run(0.5);
                engine.Submit(HapticEvent.ParryableImpact(3, CoverageGapKit.Clean));
                run(0.1);
                engine.Submit(HapticEvent.ParryPressed());
                run(3.0);
                engine.Submit(HapticEvent.Death());
                run(1.0);
                engine.Shutdown();
                return CoverageGapKit.Dump(output.Calls);
            }

            var full = new CoverageGapWriter();
            var broken = new CoverageGapWriter { FailWrites = true };
            string expected = Play(new MemoryHapticLog());
            Assert.Contains("Lightbar", expected);
            Assert.Contains("Trigger", expected);
            Assert.Equal(expected, Play(null));
            Assert.Equal(expected, Play(NullHapticLog.Instance));
            Assert.Equal(expected, Play(new JsonlHapticLog(full, 1024)));      // runs into the size limit on the way
            Assert.Equal(expected, Play(new JsonlHapticLog(broken)));
            Assert.Contains("size limit", full.Lines.Last());
            Assert.Equal(1, broken.WriteAttempts);
        }

        [Fact]
        public void AdapterErrors_AreCappedPerSession_WithoutSilencingTheRestOfTheLog()
        {
            var rig = new TestRig();
            for (int i = 0; i < 200; i++) rig.Engine.LogError("hook", "same failure every frame");
            Assert.Equal(50, rig.Log.OfType(HapticLogRecord.TypeError).Count);

            rig.Engine.LogState("attack", "is on a face button");
            rig.Send(HapticEvent.ParryPerfect(1));
            rig.Run(0.1);
            HapticLogRecord note = rig.Log.Records.Single(r => r.Type == HapticLogRecord.TypeState && r.Name == "attack");
            Assert.Equal("is on a face button", note.Text);
            Assert.Equal(new[] { "ok" }, CoverageGapKit.Statuses(rig, HapticEventKind.ParryPerfect));
            Assert.Single(rig.RumbleBursts());
        }

        [Fact]
        public void AnInternalErrorInSubmit_IsLogged_SilencesTheMotors_AndTheNextEventWorks()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.ParryImprecise(1));
            rig.Run(0.05);
            Assert.True(rig.Output.IsRumbling);

            rig.Settings.Damage = null!;        // edited while the game runs, without calling Sanitize
            Assert.Null(Record.Exception(() => rig.Send(HapticEvent.Damage(30f, 70f, 100f, 2))));
            Assert.False(rig.Output.IsRumbling);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            Assert.Equal(new[] { "error" }, CoverageGapKit.Statuses(rig, HapticEventKind.Damage));
            HapticLogRecord error = Assert.Single(rig.Log.OfType(HapticLogRecord.TypeError));
            Assert.Equal("submit:Damage", error.Name);
            Assert.StartsWith("NullReferenceException", error.Text);

            rig.Settings.Sanitize();
            double t = rig.Clock.Now;
            rig.Send(HapticEvent.Damage(30f, 40f, 100f, 3));
            rig.Run(0.5);
            CoverageGapKit.Near(0.90, rig.PeakLow(t, t + 0.5), CoverageGapKit.Level, "the next hit");
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void AnInternalErrorInTick_NeverReachesTheGame_AndEverythingIsStillGivenBack()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(10f, 100f));
            rig.Send(HapticEvent.ParryImprecise(1));
            rig.Run(0.05);
            Assert.True(rig.Output.IsRumbling);
            Assert.True(rig.Output.LightbarOverridden);

            rig.Settings.LowHealth = null!;     // makes every tick fail while the alert is on
            Assert.Null(Record.Exception(() => rig.Run(2.0)));
            Assert.False(rig.Output.IsRumbling);
            List<HapticLogRecord> errors = rig.Log.OfType(HapticLogRecord.TypeError);
            Assert.All(errors, e => Assert.Equal("tick", e.Name));
            Assert.Equal(50, errors.Count);     // 240 failing frames do not fill the disk

            Assert.Null(Record.Exception(() => rig.Engine.Shutdown(SuspendReason.Quit)));
            Assert.True(rig.Output.IsNeutral);  // the user's colour came back all the same
        }

        [Fact]
        public void ALogThatThrows_NeverBreaksTheGameLoop()
        {
            var clock = new ManualClock();
            var output = new RecordingOutput(clock);
            var engine = new HapticEngine(clock, output, Reference.Settings(), new CoverageGapThrowingLog());

            Assert.Null(Record.Exception(() => engine.Submit(HapticEvent.ParryPerfect(1))));
            clock.Advance(CoverageGapKit.Frame);
            Assert.Null(Record.Exception(() => engine.Tick()));
            Assert.Null(Record.Exception(() => engine.Shutdown()));
            Assert.True(output.IsNeutral);
        }
    }

    // =====================================================================================
    //  Replay of a recorded log
    // =====================================================================================

    public class CoverageGapReplayTests
    {
        private static string Line(double t, HapticEvent e)
        {
            return new HapticLogRecord
            {
                T = t, Type = HapticLogRecord.TypeEvent, Name = e.Kind.ToString(), Status = "ok", Contact = e.ContactId,
                A = e.A, B = e.B, C = e.C, Arg = e.Arg, Sim = e.Simulated,
            }.ToJson();
        }

        private static void SameBursts(List<(double Start, double End)> expected, List<(double Start, double End)> actual)
        {
            Assert.Equal(expected.Count, actual.Count);
            for (int i = 0; i < expected.Count; i++)
            {
                CoverageGapKit.NearFrame(expected[i].Start, actual[i].Start, "start of burst " + i.ToString(CultureInfo.InvariantCulture));
                CoverageGapKit.NearFrame(expected[i].End, actual[i].End, "end of burst " + i.ToString(CultureInfo.InvariantCulture));
            }
        }

        [Fact]
        public void AWholeSession_WrittenToAFileAndReadBack_ReplaysToTheSameEffects()
        {
            TestRig live = LifecycleUtil.ScriptedSession();
            string dir = CoverageGapKit.Scratch("session");
            string path = Path.Combine(dir, "haptics.jsonl");
            using (JsonlHapticLog log = JsonlHapticLog.TryCreateFile(path)!)
            {
                foreach (HapticLogRecord r in live.Log.Records) log.Write(r);
            }

            ReplayResult replay = HapticReplay.Run(File.ReadLines(path), Reference.Settings());
            Directory.Delete(dir, true);

            Assert.Equal(0, replay.LinesIgnored);
            Assert.Equal(live.Log.OfType(HapticLogRecord.TypeEvent).Count, replay.EventsReplayed);
            Assert.True(replay.EndedNeutral);
            Assert.DoesNotContain(replay.Log, r => r.Type == HapticLogRecord.TypeError);
            List<string> starts = LifecycleUtil.EffectStarts(live.Log.Records);
            Assert.Equal(8, starts.Distinct().Count());         // the session used every effect, the game's own vibration included
            Assert.Equal(starts, LifecycleUtil.EffectStarts(replay.Log));
            SameBursts(live.RumbleBursts(), LifecycleUtil.BurstsOf(replay.Calls));
            Assert.Contains(replay.Calls, c => c.Kind == OutputCallKind.Lightbar);
            Assert.Contains(replay.Calls, c => c.Kind == OutputCallKind.Trigger && c.Side == TriggerSide.Right);
        }

        [Fact]
        public void ARecordedDemonstration_ReplaysToTheSameEffects_AndStaysMarkedAsSimulated()
        {
            var run = new CoverageGapDemo();
            Assert.True(run.Demo.StartAll());
            run.RunToTheEnd();
            ReplayResult replay = HapticReplay.Run(CoverageGapKit.Lines(run.Rig.Log.Records), Reference.Settings());

            Assert.True(replay.EndedNeutral);
            Assert.Equal(LifecycleUtil.EffectStarts(run.Rig.Log.Records), LifecycleUtil.EffectStarts(replay.Log));
            SameBursts(run.Rig.RumbleBursts(), LifecycleUtil.BurstsOf(replay.Calls));
            Assert.All(replay.Log.Where(r => r.Type == HapticLogRecord.TypeEffect), r => Assert.True(r.Sim));
        }

        [Fact]
        public void LinesThatAreNotEvents_AreSkipped_AndOnlyUnreadableOnesAreCounted()
        {
            var lines = new List<string>
            {
                "", "   ", "\t",                                                                    // blank: nothing to say about them
                new HapticLogRecord { Type = HapticLogRecord.TypeSession, Name = "game" }.ToJson(),  // records of other kinds are not input
                new HapticLogRecord { Type = HapticLogRecord.TypeEffect, Name = "Damage", Text = "start" }.ToJson(),
                new HapticLogRecord { Type = HapticLogRecord.TypeOutput, Name = "rumble", A = 1f, B = 1f }.ToJson(),
                new HapticLogRecord { Type = HapticLogRecord.TypeState, Name = "low-health", Text = "on" }.ToJson(),
                new HapticLogRecord { Type = HapticLogRecord.TypeError, Name = "tick" }.ToJson(),
                Line(0.1, HapticEvent.ParryPerfect(1)),
                "garbage",
                "{\"t\":0.2}",
                "{\"t\":0.2,\"type\":\"event\"}",
                "{\"t\":0.2,\"type\":\"event\",\"name\":\"None\"}",
                "{\"t\":0.2,\"type\":\"event\",\"name\":\"FromANewerVersion\"}",
                Line(0.3, HapticEvent.Death()).Substring(0, 20),                                    // cut off while being written
            };
            ReplayResult replay = HapticReplay.Run(lines, Reference.Settings());
            Assert.Equal(1, replay.EventsReplayed);
            Assert.Equal(6, replay.LinesIgnored);
            Assert.Equal(new[] { "ParryPerfect" }, LifecycleUtil.EffectStarts(replay.Log));
            Assert.Single(LifecycleUtil.BurstsOf(replay.Calls));
        }

        [Fact]
        public void LinesOutOfOrder_AreReplayedInTimeOrder()
        {
            string[] ordered =
            {
                Line(0.2, HapticEvent.ParryPerfect(1)), Line(0.6, HapticEvent.Damage(30f, 70f, 100f, 2)), Line(1.2, HapticEvent.ParryImprecise(3)),
            };
            ReplayResult expected = HapticReplay.Run(ordered, Reference.Settings());
            ReplayResult actual = HapticReplay.Run(new[] { ordered[2], ordered[0], ordered[1] }, Reference.Settings());
            Assert.Equal(new[] { "ParryPerfect", "Damage", "ParryImprecise" }, LifecycleUtil.EffectStarts(actual.Log));
            Assert.Equal(CoverageGapKit.Dump(expected.Calls), CoverageGapKit.Dump(actual.Calls));
        }

        [Theory]
        [InlineData(1.0 / 60.0, 1.0 / 60.0)]
        [InlineData(0.0, 1.0 / 120.0)]             // unusable steps fall back to 120 fps
        [InlineData(-1.0, 1.0 / 120.0)]
        [InlineData(double.NaN, 1.0 / 120.0)]
        [InlineData(30.0, 0.1)]                    // and huge ones are limited
        public void StepAndTail_AreMadeUsable_AndTheReplayAlwaysEnds(double step, double effectiveStep)
        {
            string[] lines = { Line(0.5, HapticEvent.ParryPerfect(1)) };
            ReplayResult replay = HapticReplay.Run(lines, Reference.Settings(), step, 1.0);
            Assert.Equal(1, replay.EventsReplayed);
            Assert.InRange(replay.DurationSeconds, 1.5 - 1e-6, 1.5 + effectiveStep + 1e-6);
            Assert.Single(replay.Calls, CoverageGapKit.IsOn);
            Assert.True(replay.EndedNeutral);
        }

        [Fact]
        public void Tail_DecidesHowLongTheLastEffectMayPlay()
        {
            string[] lines = { Line(0.5, HapticEvent.ParryImprecise(1)) };
            foreach (double none in new[] { 0.0, -5.0 })
            {
                ReplayResult cut = HapticReplay.Run(lines, Reference.Settings(), CoverageGapKit.Frame, none);
                CoverageGapKit.NearFrame(0.5, cut.DurationSeconds, "end of a replay without a tail");
                Assert.False(cut.EndedNeutral, "the replay stopped in the middle of the vibration and must say so");
            }
            Assert.True(HapticReplay.Run(lines, Reference.Settings(), CoverageGapKit.Frame, 0.5).EndedNeutral);
        }

        [Fact]
        public void AnEmptyLog_IsAQuietReplay_AndNoLogIsAnError()
        {
            ReplayResult replay = HapticReplay.Run(new string[0], Reference.Settings(), CoverageGapKit.Frame, 1.0);
            Assert.Equal((0, 0), (replay.EventsReplayed, replay.LinesIgnored));
            Assert.True(replay.EndedNeutral);
            Assert.DoesNotContain(replay.Calls, CoverageGapKit.IsActive);
            CoverageGapKit.NearFrame(1.0, replay.DurationSeconds, "tail");
            Assert.Throws<ArgumentNullException>(() => HapticReplay.Run(null!));
        }

        /// <summary>
        /// One damaged line must not cost the whole replay. While the engine has this problem the call never
        /// returns, so do not simply remove the Skip: fix Replay.cs first.
        /// </summary>
        [Fact]
        public void AnAbsurdTimeOrTail_DoesNotMakeTheReplayEndless()
        {
            string good = Line(0.5, HapticEvent.ParryPerfect(1));
            foreach (string time in new[] { "1e300", "1e999" })
            {
                ReplayResult replay = HapticReplay.Run(new[] { good, "{\"t\":" + time + ",\"type\":\"event\",\"name\":\"Death\"}" }, Reference.Settings());
                Assert.InRange(replay.DurationSeconds, 0.5, 7 * 24 * 3600.0);
                Assert.Contains("ParryPerfect", LifecycleUtil.EffectStarts(replay.Log));
            }
            Assert.InRange(HapticReplay.Run(new[] { good }, Reference.Settings(), CoverageGapKit.Frame, double.NaN).DurationSeconds, 0.5, 60.0);
        }

        /// <summary>
        /// Two hits of one attacker on consecutive frames, with ids packed as "which object, on which frame":
        /// two hits in the game must be two hits in the replay.
        /// </summary>
        [Fact]
        public void TwoHitsWithNeighbouringContactIds_AreStillTwoHitsInTheReplay()
        {
            const long attacker = 40000000L << 32;
            var live = new TestRig();
            live.Send(HapticEvent.Health(100f, 100f));
            live.Run(0.5);
            live.Send(HapticEvent.Damage(6f, 94f, 100f, attacker | 1000001L));
            live.Run(CoverageGapKit.Frame);
            live.Send(HapticEvent.Damage(24f, 70f, 100f, attacker | 1000002L));
            live.Run(1.0);
            Assert.Equal(new[] { "ok", "ok" }, CoverageGapKit.Statuses(live, HapticEventKind.Damage));
            CoverageGapKit.Near(0.90, live.PeakLow(0.0, 2.0), CoverageGapKit.Level, "both hits together, live");

            ReplayResult replay = HapticReplay.Run(CoverageGapKit.Lines(live.Log.Records), Reference.Settings());
            Assert.Equal(new[] { "ok", "ok" }, replay.Log.Where(r => r.Type == HapticLogRecord.TypeEvent && r.Name == "Damage").Select(r => r.Status));
            CoverageGapKit.Near(0.90, replay.Calls.Where(c => c.Kind == OutputCallKind.Rumble).Max(c => c.A), CoverageGapKit.Level, "both hits together, replayed");
        }

        /// <summary>
        /// Hooks submit events at their own time, between two frames of the engine. A replay must keep that
        /// time: an impact and a press five milliseconds later are "late", not "at the same instant".
        /// </summary>
        [Fact]
        public void EventsBetweenTwoFrames_KeepTheirRecordedDistance()
        {
            var live = new TestRig();
            live.Run(0.5);
            live.Clock.Set(0.501);
            live.Send(HapticEvent.ParryableImpact(9, CoverageGapKit.Clean));
            live.Clock.Set(0.506);
            live.Send(HapticEvent.ParryPressed());
            live.Run(1.0);
            Assert.Equal(new[] { "ParryLate" }, LifecycleUtil.EffectStarts(live.Log.Records));
            Assert.Equal(2, live.RumbleBursts().Count);

            ReplayResult replay = HapticReplay.Run(CoverageGapKit.Lines(live.Log.Records), Reference.Settings());
            Assert.Equal(new[] { "ParryLate" }, LifecycleUtil.EffectStarts(replay.Log));
            Assert.Equal(2, LifecycleUtil.BurstsOf(replay.Calls).Count);
        }
    }

    // =====================================================================================
    //  The demonstration: controls, names, timing, and the steps no other test looks at
    // =====================================================================================

    /// <summary>A rig that runs a demonstration the way the game does: demo first, engine right after, every frame.</summary>
    internal sealed class CoverageGapDemo
    {
        public readonly TestRig Rig;
        public readonly HapticDemo Demo;
        /// <summary>(step, phase) after every frame, without repetitions.</summary>
        public readonly List<(int Index, DemoPhase Phase, double Since)> Phases = new List<(int, DemoPhase, double)>();

        public CoverageGapDemo(TestRig? rig = null)
        {
            Rig = rig ?? new TestRig();
            Demo = new HapticDemo(Rig.Engine, Rig.Clock);
            Rig.EveryFrame = now =>
            {
                Demo.Tick();
                if (Phases.Count == 0 || Phases[Phases.Count - 1].Index != Demo.CurrentIndex || Phases[Phases.Count - 1].Phase != Demo.Phase)
                {
                    Phases.Add((Demo.CurrentIndex, Demo.Phase, now));
                }
            };
        }

        public DemoStep Step(string id)
        {
            return Demo.Steps.Single(s => s.Id == id);
        }

        /// <summary>Starts one step and runs through its lead. Returns the simulated time at which it began to play.</summary>
        public double Play(string id)
        {
            Assert.True(Demo.StartSingle(Demo.Steps.IndexOf(Step(id))));
            RunToPlaying();
            return Rig.Clock.Now;
        }

        public void RunToPlaying()
        {
            for (int guard = 0; Demo.Phase == DemoPhase.Lead && guard < 120 * 60; guard++) Rig.Run(CoverageGapKit.Frame);
            Assert.Equal(DemoPhase.Playing, Demo.Phase);
        }

        public void RunToTheEnd()
        {
            for (int guard = 0; Demo.IsRunning && guard < 120 * 600; guard++) Rig.Run(CoverageGapKit.Frame);
            Assert.False(Demo.IsRunning);
            Rig.Run(1.0);
        }
    }

    public class CoverageGapDemoTests
    {
        private const double Frame = CoverageGapKit.Frame;

        private static readonly string[] Ids =
        {
            "parry-perfect", "parry-imprecise", "parry-late", "damage", "low-health", "trigger-charge", "talisman", "death-revive",
        };

        private static List<string> Starts(TestRig rig)
        {
            return LifecycleUtil.EffectStarts(rig.Log.Records);
        }

        [Fact]
        public void EveryStep_IsNamedAndExplained_InBothLanguages()
        {
            var demo = new CoverageGapDemo().Demo;
            Assert.Equal(Ids, demo.Steps.Select(s => s.Id));
            foreach (Func<DemoStep, string> text in new Func<DemoStep, string>[] { s => s.TitlePt, s => s.TitleEn, s => s.NotePt, s => s.NoteEn })
            {
                Assert.All(demo.Steps, s => Assert.False(string.IsNullOrWhiteSpace(text(s)), s.Id));
                Assert.Equal(Ids.Length, demo.Steps.Select(text).Distinct().Count());
            }
            Assert.All(demo.Steps, s => Assert.True(s.LeadSeconds >= 1.5 && s.PlaySeconds > 0.0, s.Id));

            // The step that pushes back on the fingers says so, and leaves more time to get ready.
            DemoStep trigger = Assert.Single(demo.Steps, s => s.UsesTriggers);
            Assert.Equal("trigger-charge", trigger.Id);
            Assert.StartsWith("ATENÇÃO", trigger.NotePt);
            Assert.StartsWith("WARNING", trigger.NoteEn);
            Assert.All(demo.Steps.Where(s => !s.UsesTriggers), s => Assert.True(s.LeadSeconds < trigger.LeadSeconds, s.Id));
        }

        [Theory]
        [InlineData("parry-perfect", "Rumble")]
        [InlineData("parry-imprecise", "Rumble")]
        [InlineData("parry-late", "Rumble")]
        [InlineData("damage", "Rumble")]
        [InlineData("low-health", "Lightbar")]
        [InlineData("trigger-charge", "Trigger")]
        [InlineData("talisman", "Rumble")]
        [InlineData("death-revive", "Rumble")]
        public void EveryStep_IsAnnouncedBeforeItIsFelt_AndUsesOnlyItsOwnChannel(string id, string channel)
        {
            var run = new CoverageGapDemo();
            Assert.Null(run.Demo.Current);
            double asked = run.Rig.Clock.Now;
            double began = run.Play(id);
            Assert.Equal(id, run.Demo.Current!.Id);
            CoverageGapKit.NearFrame(run.Demo.Current.LeadSeconds, began - asked, "time to read the name");
            Assert.DoesNotContain(run.Rig.Output.Calls, c => CoverageGapKit.IsActive(c) && c.Time < began - CoverageGapKit.Eps);

            run.RunToTheEnd();
            Assert.Equal(new[] { channel }, run.Rig.Output.Calls.Where(CoverageGapKit.IsActive).Select(c => c.Kind.ToString()).Distinct());
            Assert.True(run.Rig.Output.IsNeutral);
            Assert.DoesNotContain(run.Rig.Log.Records, r => r.Type == HapticLogRecord.TypeError);
            Assert.All(run.Rig.Log.OfType(HapticLogRecord.TypeEvent), r => Assert.True(r.Sim, r.Name));
        }

        [Fact]
        public void PlayingEverything_ShowsEachStepOnce_InOrder_AndEveryEffectOfTheMod()
        {
            var run = new CoverageGapDemo();
            Assert.True(run.Demo.StartAll());
            run.RunToTheEnd();

            var expected = new List<(int, DemoPhase)>();
            for (int i = 0; i < Ids.Length; i++)
            {
                expected.Add((i, DemoPhase.Lead));
                expected.Add((i, DemoPhase.Playing));
            }
            expected.Add((Ids.Length - 1, DemoPhase.Idle));
            Assert.Equal(expected, run.Phases.Select(p => (p.Index, p.Phase)));
            for (int i = 0; i + 1 < run.Phases.Count; i++)
            {
                DemoStep step = run.Demo.Steps[run.Phases[i].Index];
                double planned = run.Phases[i].Phase == DemoPhase.Lead ? step.LeadSeconds : step.PlaySeconds;
                CoverageGapKit.NearFrame(planned, run.Phases[i + 1].Since - run.Phases[i].Since, step.Id + " " + run.Phases[i].Phase);
            }

            string[] effects = Enum.GetNames<EffectKind>().Where(n => n != "None" && n != "Native").OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Assert.Equal(effects, Starts(run.Rig).Distinct().OrderBy(n => n, StringComparer.Ordinal));
            Assert.Contains(run.Rig.Log.Records, r => r.Name == "low-health" && r.Text == "on");
        }

        [Fact]
        public void NextPreviousAndRepeat_PlayOneStep_AndWrapAround()
        {
            var run = new CoverageGapDemo();
            HapticDemo demo = run.Demo;
            int last = demo.Steps.Count - 1;
            Assert.Equal(-1, demo.CurrentIndex);

            void Expect(Func<bool> start, int index)
            {
                Assert.True(start());
                Assert.Equal((index, DemoPhase.Lead, true), (demo.CurrentIndex, demo.Phase, demo.IsRunning));
                Assert.Same(demo.Steps[index], demo.Current);
            }

            Expect(demo.PlayNext, 0);
            Expect(demo.PlayNext, 1);
            Expect(demo.RepeatCurrent, 1);
            Expect(demo.PlayPrevious, 0);
            Expect(demo.PlayPrevious, last);
            Expect(demo.PlayNext, 0);
            run.RunToTheEnd();                          // one step only, although it was not the last
            Assert.Equal(0, demo.CurrentIndex);
            Assert.Equal(3, Starts(run.Rig).Count);
            Expect(demo.RepeatCurrent, 0);              // and it can be felt again
            run.RunToTheEnd();
            Assert.Equal(6, Starts(run.Rig).Count);

            Assert.True(new CoverageGapDemo().Demo.RepeatCurrent());      // nothing chosen yet: the first one
            var fresh = new CoverageGapDemo().Demo;
            Assert.True(fresh.PlayPrevious());
            Assert.Equal(last, fresh.CurrentIndex);
        }

        [Fact]
        public void PhaseRemaining_CountsDown_ThroughTheLeadAndTheStep()
        {
            var run = new CoverageGapDemo();
            Assert.Equal(0.0, run.Demo.PhaseRemaining);
            DemoStep step = run.Step("damage");
            Assert.True(run.Demo.StartSingle(run.Demo.Steps.IndexOf(step)));
            Assert.Equal(step.LeadSeconds, run.Demo.PhaseRemaining, 9);
            run.Rig.Run(0.5);
            CoverageGapKit.NearFrame(step.LeadSeconds - 0.5, run.Demo.PhaseRemaining, "half a second into the lead");
            run.RunToPlaying();
            Assert.Equal(step.PlaySeconds, run.Demo.PhaseRemaining, 9);
            run.Rig.Run(1.0);
            CoverageGapKit.NearFrame(step.PlaySeconds - 1.0, run.Demo.PhaseRemaining, "one second into the step");
            run.RunToTheEnd();
            Assert.Equal(0.0, run.Demo.PhaseRemaining);
        }

        [Fact]
        public void AStepThatDoesNotExist_IsRefused_WithoutDisturbingTheOneThatPlays()
        {
            var run = new CoverageGapDemo();
            Assert.False(run.Demo.StartSingle(-1));
            Assert.False(run.Demo.StartSingle(run.Demo.Steps.Count));
            Assert.False(run.Rig.Engine.IsDemoActive);
            Assert.Empty(run.Rig.Log.OfType(HapticLogRecord.TypeEvent));

            run.Play("parry-imprecise");
            run.Rig.Run(0.05);
            Assert.False(run.Demo.StartSingle(99));
            Assert.True(run.Demo.IsRunning);
            Assert.True(run.Rig.Output.IsRumbling);
            Assert.Equal("parry-imprecise", run.Demo.Current!.Id);

            Assert.Throws<ArgumentNullException>(() => new HapticDemo(null!, run.Rig.Clock));
            Assert.Throws<ArgumentNullException>(() => new HapticDemo(run.Rig.Engine, null!));
        }

        /// <summary>"Stop now" means now: before the next frame, whatever the step was doing.</summary>
        [Theory]
        [InlineData("parry-perfect", 0.02)]
        [InlineData("parry-imprecise", 0.1)]
        [InlineData("parry-late", 0.22)]
        [InlineData("damage", 0.25)]
        [InlineData("low-health", 2.0)]
        [InlineData("trigger-charge", 2.0)]
        [InlineData("trigger-charge", 6.0)]
        [InlineData("talisman", 1.0)]
        [InlineData("death-revive", 0.4)]
        public void Stop_InTheMiddleOfAStep_GivesEverythingBackAtOnce(string id, double after)
        {
            var run = new CoverageGapDemo();
            run.Play(id);
            run.Rig.Run(after);
            Assert.False(run.Rig.Output.IsNeutral, "the step should be felt at this point");

            int before = run.Rig.Output.Calls.Count;
            run.Demo.Stop();
            Assert.True(run.Rig.Output.IsNeutral);
            Assert.Equal((DemoPhase.Idle, false, false), (run.Demo.Phase, run.Demo.IsRunning, run.Rig.Engine.IsDemoActive));

            run.Demo.Stop();        // pressing it twice is harmless
            run.Rig.Run(12.0);
            Assert.DoesNotContain(run.Rig.Output.Calls.Skip(before), CoverageGapKit.IsActive);
            Assert.Single(run.Rig.Events("DemoEnd"));
        }

        [Fact]
        public void Stop_DuringTheAnnouncement_MeansNothingIsEverFelt()
        {
            var run = new CoverageGapDemo();
            Assert.True(run.Demo.StartAll());
            run.Rig.Run(1.0);
            run.Demo.Stop();
            run.Rig.Run(30.0);
            Assert.DoesNotContain(run.Rig.Output.Calls, CoverageGapKit.IsActive);
            Assert.Empty(Starts(run.Rig));
        }

        [Fact]
        public void AnotherStep_WhileOnePlays_EndsItAtOnce_AndIsAnnouncedFirst()
        {
            var run = new CoverageGapDemo();
            run.Play("death-revive");
            run.Rig.Run(0.4);
            Assert.True(run.Rig.Output.IsRumbling);

            Assert.True(run.Demo.PlayPrevious());                   // to the talisman
            Assert.True(run.Rig.Output.IsNeutral);
            double t = run.Rig.Clock.Now;
            run.RunToPlaying();
            Assert.DoesNotContain(run.Rig.Output.Calls, c => c.Time > t && c.Time < run.Rig.Clock.Now - Frame / 2 && CoverageGapKit.IsActive(c));
            run.Rig.Run(0.5);
            Assert.Equal(EffectKind.TalismanPrepare, run.Rig.Engine.CurrentEffect);     // the simulated death was forgotten too
        }

        [Fact]
        public void WhileSuspended_NothingCanBeStarted()
        {
            var run = new CoverageGapDemo();
            run.Rig.Send(HapticEvent.Suspend(SuspendReason.FocusLost));
            Func<bool>[] starts = { run.Demo.StartAll, () => run.Demo.StartSingle(2), run.Demo.PlayNext, run.Demo.PlayPrevious, run.Demo.RepeatCurrent };
            Assert.All(starts, s => Assert.False(s()));
            Assert.False(run.Demo.IsRunning);
            run.Rig.Send(HapticEvent.DemoBegin());                  // not even directly
            Assert.Equal(new[] { "suspended" }, CoverageGapKit.Statuses(run.Rig, HapticEventKind.DemoBegin));
            run.Rig.Run(5.0);
            Assert.DoesNotContain(run.Rig.Output.Calls, CoverageGapKit.IsActive);
        }

        [Theory]
        [InlineData(SuspendReason.Paused)]
        [InlineData(SuspendReason.FocusLost)]
        [InlineData(SuspendReason.Disconnected)]
        public void Suspension_EndsTheDemonstration_WhichDoesNotContinueByItself(SuspendReason reason)
        {
            var run = new CoverageGapDemo();
            Assert.True(run.Demo.StartAll());
            run.RunToPlaying();
            run.Rig.Run(0.02);
            Assert.True(run.Rig.Output.IsRumbling);

            run.Rig.Send(HapticEvent.Suspend(reason));
            Assert.True(run.Rig.Output.IsNeutral);
            Assert.False(run.Rig.Engine.IsDemoActive);
            run.Rig.Run(0.1);
            Assert.False(run.Demo.IsRunning);
            int before = run.Rig.Output.Calls.Count;
            run.Rig.Send(HapticEvent.Resume(100f, 100f));
            run.Rig.Run(20.0);
            Assert.DoesNotContain(run.Rig.Output.Calls.Skip(before), CoverageGapKit.IsActive);

            Assert.True(run.Demo.RepeatCurrent());                  // the player asks again: the same step, from its announcement
            Assert.Equal((0, DemoPhase.Lead), (run.Demo.CurrentIndex, run.Demo.Phase));
        }

        [Fact]
        public void ALongFrame_DuringTheAnnouncement_DoesNotSwallowTheStep()
        {
            var run = new CoverageGapDemo();
            Assert.True(run.Demo.StartSingle(0));
            run.Rig.Clock.Advance(30.0);                            // the game froze for half a minute
            double woke = run.Rig.Clock.Now;
            run.RunToTheEnd();
            var bursts = run.Rig.RumbleBursts();
            Assert.Equal(3, bursts.Count);
            Assert.True(bursts[0].Start >= woke);
            CoverageGapKit.NearFrame(2.0, bursts[2].Start - bursts[0].Start, "the three pulses keep their distance");
        }

        [Fact]
        public void DemoEvents_OutOfPlace_AreRefused()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.DemoEnd());
            rig.Send(HapticEvent.DemoBegin());
            rig.Send(HapticEvent.DemoBegin());
            rig.Send(HapticEvent.DemoEnd());
            rig.Send(HapticEvent.DemoEnd());
            Assert.Equal(new[] { "ok", "demo already running" }, CoverageGapKit.Statuses(rig, HapticEventKind.DemoBegin));
            Assert.Equal(new[] { "no demo running", "ok", "no demo running" }, CoverageGapKit.Statuses(rig, HapticEventKind.DemoEnd));
        }

        // ------------------------------------------------------------- what each step feels like

        [Fact]
        public void DamageStep_IsThreeImpacts_EachStrongerAndLongerThanTheLast()
        {
            var run = new CoverageGapDemo();
            double t = run.Play("damage");
            run.RunToTheEnd();

            var bursts = run.Rig.RumbleBursts();
            Assert.Equal(3, bursts.Count);
            double[] at = { 0.2, 1.5, 2.8 }, seconds = { 0.138, 0.208, 0.320 }, level = { 0.38, 0.58, 0.90 };
            for (int i = 0; i < 3; i++)
            {
                CoverageGapKit.NearFrame(t + at[i], bursts[i].Start, "impact");
                CoverageGapKit.NearFrame(seconds[i], bursts[i].End - bursts[i].Start, "length of the impact");
                CoverageGapKit.Near(level[i], run.Rig.PeakLow(bursts[i].Start, bursts[i].End), CoverageGapKit.Level, "strength of the impact");
            }
        }

        [Fact]
        public void LowHealthStep_LightsTheBar_KeepsItInsideTheBand_AndGivesTheColourBackBeforeItEnds()
        {
            var run = new CoverageGapDemo();
            double t = run.Play("low-health");
            run.RunToTheEnd();

            List<OutputCall> light = run.Rig.Output.CallsOf(OutputCallKind.Lightbar);
            CoverageGapKit.NearFrame(t + 1.0, light.First().Time, "first red");
            Assert.Contains(light, c => c.Time > t + 7.0);          // 27 % is above the way in but not above the way out
            Assert.All(light, c => Assert.True(c.B == 0f && c.C == 0f, "only red"));
            Assert.True(light.Max(c => c.A) > 200f && light.Min(c => c.A) < 40f, "it pulses");
            OutputCall restore = Assert.Single(run.Rig.Output.CallsOf(OutputCallKind.LightbarRestore));
            CoverageGapKit.NearFrame(t + 8.0, restore.Time, "the user's colour comes back");
            Assert.True(light.Last().Time <= restore.Time);
        }

        [Fact]
        public void TriggerStep_ResistsLightly_OneSideAtATime_LeftThenRight()
        {
            var run = new CoverageGapDemo();
            double t = run.Play("trigger-charge");
            run.RunToTheEnd();

            List<OutputCall> sets = run.Rig.Output.CallsOf(OutputCallKind.Trigger);
            List<OutputCall> clears = run.Rig.Output.CallsOf(OutputCallKind.TriggerClear);
            Assert.Equal(new[] { TriggerSide.Left, TriggerSide.Right }, clears.Select(c => c.Side));
            foreach (TriggerSide side in new[] { TriggerSide.Left, TriggerSide.Right })
            {
                List<OutputCall> own = sets.Where(c => c.Side == side).ToList();
                Assert.True(own.Count >= 5, "it should grow in steps");
                for (int i = 1; i < own.Count; i++) Assert.True(own[i].B > own[i - 1].B, "it only grows");
                CoverageGapKit.Near(0.15, own.First().B, 0.02, "it starts at the lightest resistance");
                Assert.InRange(own.Last().B, 0.52f, 0.5701f);       // 60 % of the way: light on purpose
            }
            CoverageGapKit.NearFrame(t + 4.2, clears[0].Time, "left released");
            CoverageGapKit.NearFrame(t + 4.5, sets.First(c => c.Side == TriggerSide.Right).Time, "right begins");
            CoverageGapKit.NearFrame(t + 8.7, clears[1].Time, "right released");
            Assert.True(sets.Last(c => c.Side == TriggerSide.Left).Time < clears[0].Time);
        }

        [Fact]
        public void TalismanStep_GrowsIntoOneImpact_ThenShowsAnInterruptedOneWithoutImpact()
        {
            var run = new CoverageGapDemo();
            double t = run.Play("talisman");
            run.RunToTheEnd();

            Assert.Equal(new[] { "TalismanPrepare", "TalismanDetonation", "TalismanPrepare" }, Starts(run.Rig));
            var bursts = run.Rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            CoverageGapKit.NearFrame(t, bursts[0].Start, "first preparation");
            double impact = run.Rig.Effects("TalismanDetonation").First(r => r.Text == "start").T;
            CoverageGapKit.NearFrame(t + 2.0, impact, "the impact");
            CoverageGapKit.NearFrame(impact + 0.16, bursts[0].End, "end of the impact");
            CoverageGapKit.NearFrame(t + 3.3, bursts[1].Start, "second preparation");
            CoverageGapKit.NearFrame(t + 4.8, bursts[1].End, "interruption");

            foreach ((double from, double to) in new[] { (t, t + 2.0 - 2 * Frame), (t + 3.3, t + 4.8 - 2 * Frame) })
            {
                List<OutputCall> ramp = run.Rig.Rumble.Where(c => c.Time >= from && c.Time <= to).ToList();
                for (int i = 1; i < ramp.Count; i++) Assert.True(ramp[i].A >= ramp[i - 1].A, "the preparation only grows");
                CoverageGapKit.Near(0.06, ramp.First().A, 0.0101, "it begins softly");
                CoverageGapKit.Near(0.50, ramp.Last().A, CoverageGapKit.Level, "top of the preparation");
            }
            CoverageGapKit.Near(0.90, run.Rig.PeakLow(t, bursts[0].End), CoverageGapKit.Level, "the impact");
            CoverageGapKit.Near(0.50, run.Rig.PeakLow(bursts[1].Start, bursts[1].End), CoverageGapKit.Level, "no impact when interrupted");
        }

        [Fact]
        public void DeathStep_FadesToNothing_AndTheRevivalAddsNothing()
        {
            var run = new CoverageGapDemo();
            double t = run.Play("death-revive");
            run.RunToTheEnd();

            var burst = Assert.Single(run.Rig.RumbleBursts());
            CoverageGapKit.NearFrame(t + 0.2, burst.Start, "death");
            CoverageGapKit.NearFrame(0.65, burst.End - burst.Start, "length");
            LifecycleUtil.AssertNonIncreasing(LifecycleUtil.OnCalls(run.Rig));
            Assert.Contains(run.Rig.Log.Records, r => r.Name == "life" && r.Text == "revive" && r.Sim);
        }

        /// <summary>Same generators and same output: the demonstration is not a second implementation of the effects.</summary>
        [Theory]
        [InlineData("damage")]
        [InlineData("low-health")]
        [InlineData("death-revive")]
        public void TheSameEventsInTheRealGame_GiveExactlyTheSameCommands(string id)
        {
            var run = new CoverageGapDemo();
            run.Play(id);
            run.RunToTheEnd();
            List<HapticLogRecord> events = run.Rig.Log.OfType(HapticLogRecord.TypeEvent).Where(r => r.Name != "DemoBegin" && r.Name != "DemoEnd").ToList();

            var real = new TestRig();
            int next = 0;
            real.EveryFrame = now =>
            {
                for (; next < events.Count && events[next].T <= now; next++)
                {
                    Assert.True(HapticReplay.TryToEvent(events[next], out HapticEvent e));
                    e.Simulated = false;
                    real.Send(e);
                }
            };
            real.Run(run.Rig.Clock.Now);
            Assert.Equal(events.Count, next);
            Assert.Equal(CoverageGapKit.Dump(real.Output.Calls), CoverageGapKit.Dump(run.Rig.Output.Calls));
        }

        // ------------------------------------------------------------- the real game underneath

        [Fact]
        public void RealLowHealth_NeverShinesThroughTheDemonstration_NotEvenBetweenTwoSteps()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(10f, 100f));
            rig.Run(0.3);
            Assert.True(rig.Output.LightbarOverridden);

            var run = new CoverageGapDemo(rig);
            Assert.True(run.Demo.StartAll());
            Assert.False(rig.Output.LightbarOverridden);
            int seen = rig.Output.CallsOf(OutputCallKind.Lightbar).Count;
            int own = 0;
            for (int guard = 0; guard < 120 * 600; guard++)
            {
                rig.Run(Frame);
                if (!run.Demo.IsRunning) break;
                int count = rig.Output.CallsOf(OutputCallKind.Lightbar).Count;
                if (count == seen) continue;
                own += count - seen;
                seen = count;
                Assert.Equal(("low-health", DemoPhase.Playing), (run.Demo.Current!.Id, run.Demo.Phase));
            }
            Assert.False(run.Demo.IsRunning);
            Assert.True(own > 50, "the low-health step itself should have used the lightbar");

            rig.Run(0.2);
            Assert.True(rig.Engine.IsLowHealthAlertActive);         // back in the game: still at 10 %
            Assert.True(rig.Output.LightbarOverridden);
        }

        [Fact]
        public void ASimulatedDeath_NeverKillsTheRealPlayer()
        {
            var run = new CoverageGapDemo();
            run.Rig.Send(HapticEvent.Health(80f, 100f));
            run.Play("death-revive");
            run.Rig.Run(0.4);
            run.Demo.Stop();                                        // before the simulated revival
            run.Rig.Send(HapticEvent.Damage(20f, 60f, 100f, 1));
            Assert.Equal("ok", CoverageGapKit.Statuses(run.Rig, HapticEventKind.Damage).Last());
            run.Rig.Run(0.02);
            Assert.True(run.Rig.Output.IsRumbling);
        }

        [Fact]
        public void ARealDeathDuringTheDemonstration_IsRemembered_AndNotPlayedLate()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(80f, 100f));
            rig.Send(HapticEvent.DemoBegin());
            rig.Send(HapticEvent.Death());
            rig.Run(0.1);
            Assert.Equal(new[] { "demo running" }, CoverageGapKit.Statuses(rig, HapticEventKind.Death));
            rig.Send(HapticEvent.Revive(100f, 100f).AsSimulated());     // a simulated revival is not the player's
            rig.Send(HapticEvent.DemoEnd());

            rig.Send(HapticEvent.ParryPerfect(1));
            Assert.Equal(new[] { "dead" }, CoverageGapKit.Statuses(rig, HapticEventKind.ParryPerfect));
            rig.Run(1.0);
            Assert.DoesNotContain(rig.Output.Calls, CoverageGapKit.IsActive);
            rig.Send(HapticEvent.Revive(100f, 100f));
            rig.Send(HapticEvent.ParryPerfect(2));
            Assert.Equal("ok", CoverageGapKit.Statuses(rig, HapticEventKind.ParryPerfect).Last());
        }

        /// <summary>
        /// A health value above zero right after a death does not mean a revival: that is what ImplicitReviveMs is for.
        /// It must hold for a death seen while the demonstration ran or while the engine was suspended too.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ADeathSeenDuringADemoOrASuspension_AlsoWaitsForTheImplicitRevive(bool demo)
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(80f, 100f));
            rig.Run(10.0);
            rig.Send(demo ? HapticEvent.DemoBegin() : HapticEvent.Suspend(SuspendReason.FocusLost));
            rig.Send(HapticEvent.Death());
            rig.Run(0.1);
            rig.Send(demo ? HapticEvent.DemoEnd() : HapticEvent.Resume());

            rig.Send(HapticEvent.Health(80f, 100f));                // 0.1 s after the death; the limit is 2 s
            rig.Send(HapticEvent.ParryPerfect(1));
            Assert.Equal("dead", CoverageGapKit.Statuses(rig, HapticEventKind.ParryPerfect).Last());

            rig.Run(2.0);
            rig.Send(HapticEvent.Health(80f, 100f));
            rig.Send(HapticEvent.ParryPerfect(2));
            Assert.Equal("ok", CoverageGapKit.Statuses(rig, HapticEventKind.ParryPerfect).Last());
        }
    }

    // =====================================================================================
    //  Situations of the owner's list that no other test reproduces
    // =====================================================================================

    public class CoverageGapSituationTests
    {
        [Fact]
        public void LosingOrGainingMaximumHealth_ReEvaluatesTheAlert()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(40f, 100f));
            rig.Run(0.2);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            rig.Send(HapticEvent.Health(40f, 200f));                // same health, now 20 % of the maximum
            rig.Run(0.2);
            Assert.True(rig.Output.LightbarOverridden);
            rig.Send(HapticEvent.Health(40f, 100f));
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.False(rig.Output.LightbarOverridden);
        }

        [Fact]
        public void TheAlertSwitchedOffOrOnInThePauseMenu_IsRespectedOnResume()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.Health(10f, 100f));
            rig.Run(0.3);
            Assert.True(rig.Output.LightbarOverridden);

            rig.Send(HapticEvent.Suspend(SuspendReason.Paused));
            rig.Settings.LowHealth.Enabled = false;
            int before = rig.Output.Calls.Count;
            rig.Send(HapticEvent.Resume(10f, 100f));
            rig.Run(1.0);
            Assert.False(rig.Engine.IsLowHealthAlertActive);
            Assert.DoesNotContain(rig.Output.Calls.Skip(before), CoverageGapKit.IsActive);

            rig.Send(HapticEvent.Suspend(SuspendReason.Paused));
            rig.Settings.LowHealth.Enabled = true;
            rig.Send(HapticEvent.Resume(10f, 100f));
            rig.Run(0.3);
            Assert.True(rig.Output.LightbarOverridden);
        }

        [Fact]
        public void AnOutputThatCannotRumbleForAWhile_DoesNotGetTheOldPulseWhenItCanAgain()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.ParryImprecise(1));
            rig.Run(0.05);
            Assert.True(rig.Output.IsRumbling);
            rig.Output.Capabilities = OutputCapabilities.Lightbar;
            rig.Run(1.0);
            rig.Output.Capabilities = OutputCapabilities.Rumble | OutputCapabilities.Lightbar;
            double back = rig.Clock.Now;
            rig.Run(1.0);
            Assert.DoesNotContain(rig.Rumble, c => c.Time >= back && CoverageGapKit.IsOn(c));

            double t = rig.Clock.Now;
            rig.Send(HapticEvent.ParryPerfect(2));
            rig.Run(0.5);
            Assert.Single(rig.Rumble, c => c.Time > t && CoverageGapKit.IsOn(c));
            Assert.False(rig.Output.IsRumbling);
        }

        [Fact]
        public void CurrentEffect_NamesTheOwnerOfTheMotors_AsTimePasses_WithoutWaitingForATick()
        {
            var rig = new TestRig();
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            rig.Send(HapticEvent.Damage(30f, 70f, 100f, 1));
            Assert.Equal(EffectKind.Damage, rig.Engine.CurrentEffect);
            rig.Send(HapticEvent.ParryPerfect(2));
            Assert.Equal(EffectKind.ParryPerfect, rig.Engine.CurrentEffect);
            rig.Clock.Advance(0.1);                                 // the pulse is over, the impact behind it is not
            Assert.Equal(EffectKind.Damage, rig.Engine.CurrentEffect);
            rig.Clock.Advance(1.0);
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
        }
    }

    // =====================================================================================
    //  Test doubles that ship with the core, and the shape of the core itself
    // =====================================================================================

    public class CoverageGapSurfaceTests
    {
        [Fact]
        public void ManualClock_NeverGoesBack()
        {
            var clock = new ManualClock(5.0);
            clock.Advance(-1.0);
            clock.Advance(double.NaN);
            clock.Set(4.0);
            clock.Set(double.NaN);
            Assert.Equal(5.0, clock.Now);
            clock.Advance(0.5);
            clock.Set(7.0);
            Assert.Equal(7.0, clock.Now);
            Assert.Equal(0.0, new ManualClock().Now);
        }

        [Fact]
        public void RecordingOutput_ChangesStateOnlyForAcceptedCalls_AndRecordsAllOfThem()
        {
            var clock = new ManualClock(2.0);
            var output = new RecordingOutput(clock, OutputCapabilities.Rumble | OutputCapabilities.Triggers);
            Assert.True(output.IsNeutral);
            Assert.Equal(OutputStatus.Unsupported, output.SetLightbar(1, 2, 3));
            Assert.Equal(OutputStatus.Unsupported, output.RestoreLightbar());
            Assert.Equal(OutputStatus.Sent, output.SetTriggerResistance(TriggerSide.Left, 0.1f, 0.5f));
            Assert.Equal((0.5f, 0f), (output.LeftTriggerStrength, output.RightTriggerStrength));
            Assert.False(output.IsNeutral);

            output.ForcedStatus = OutputStatus.Unavailable;
            Assert.Equal(OutputStatus.Unavailable, output.ClearTrigger(TriggerSide.Left));
            Assert.Equal(OutputStatus.Unavailable, output.SetRumble(1f, 1f));
            Assert.Equal(0.5f, output.LeftTriggerStrength);         // a refused clear leaves the resistance on
            Assert.False(output.IsRumbling);
            output.ForcedStatus = null;
            Assert.Equal(OutputStatus.Sent, output.ClearTrigger(TriggerSide.Left));
            output.Capabilities = OutputCapabilities.Lightbar;
            Assert.Equal(OutputStatus.Sent, output.SetLightbar(1, 2, 3));
            Assert.Equal((true, 1, 2, 3), (output.LightbarOverridden, (int)output.Red, (int)output.Green, (int)output.Blue));
            output.RestoreLightbar();
            Assert.True(output.IsNeutral);

            Assert.Equal(8, output.Calls.Count);
            Assert.All(output.Calls, c => Assert.Equal(2.0, c.Time));
            Assert.Equal("2.000 Trigger 0.1 0.5 0 Left Sent", output.CallsOf(OutputCallKind.Trigger).Single().ToString());
        }

        [Fact]
        public void NullLog_IsOff_AndMemoryLog_SortsByType()
        {
            Assert.False(NullHapticLog.Instance.Enabled);
            NullHapticLog.Instance.Write(default(HapticLogRecord));
            NullHapticLog.Instance.Flush();

            var log = new MemoryHapticLog();
            Assert.True(log.Enabled);
            foreach (string type in new[] { "event", "state", "event" }) log.Write(new HapticLogRecord { Type = type, T = log.Records.Count });
            log.Flush();
            Assert.Equal(new[] { 0.0, 2.0 }, log.OfType("event").Select(r => r.T));
            Assert.Empty(log.OfType("error"));
        }

        /// <summary>No player LEDs, no microphone LED, no rebinding: the transport has no way to say it.</summary>
        [Fact]
        public void TheOutput_CanOnlyRumble_LightTheBar_AndResistOnATrigger()
        {
            Assert.Equal(
                new[] { "ClearTrigger", "RestoreLightbar", "SetLightbar", "SetRumble", "SetTriggerResistance", "get_Capabilities", "get_Name" },
                typeof(IHapticOutput).GetMethods().Select(m => m.Name).OrderBy(n => n, StringComparer.Ordinal));
            Assert.Equal(new[] { "None", "Rumble", "Lightbar", "Triggers" }, Enum.GetNames<OutputCapabilities>());
        }

        /// <summary>The claim of the README: the core and its tests need no file of any game.</summary>
        [Fact]
        public void TheCoreAndItsTests_ReferenceNothingOfAnyGame()
        {
            Assert.Equal(new[] { "netstandard" }, typeof(HapticEngine).Assembly.GetReferencedAssemblies().Select(a => a.Name));

            string[] allowed = { "System.", "xunit.", "Microsoft." };
            Assert.All(typeof(CoverageGapSurfaceTests).Assembly.GetReferencedAssemblies(), a =>
                Assert.True(a.Name == "DualSenseHaptics.Core" || allowed.Any(p => a.Name!.StartsWith(p, StringComparison.Ordinal)), "unexpected reference: " + a.Name));
        }
    }
}
