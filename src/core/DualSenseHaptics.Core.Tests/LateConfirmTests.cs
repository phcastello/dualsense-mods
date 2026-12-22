using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DualSenseHaptics.Core;
using Xunit;

namespace DualSenseHaptics.Core.Tests
{
    /// <summary>The exact words the engine writes in the log about a late verdict, and shared assertions.</summary>
    internal static class LateConfirmKit
    {
        public const double Frame = ParryKit.Frame;
        public const double Slack = ParryKit.Slack;

        // Status of the ParryPressed event.
        public const string Waiting = "late: waiting for confirmation";
        public const string NoCandidate = "no candidate";
        // Status of the ParryPressStatus event.
        public const string UsedByTheGame = "late signal cancelled: the game used the press";
        // State records named "late".
        public const string Confirmed = "confirmed";
        public const string CancelledByParry = "cancelled: a parry succeeded";
        public const string CancelledByImpact = "cancelled: another impact before confirmation";
        public const string DroppedByTime = "discarded: not resolved in time";
        // Status of the Damage event.
        public const string Absorbed = "replaced by ParryLate";

        public const float LateLow = 0.15f;
        public const float LateHigh = 0.85f;

        public static HapticEvent Status(PressStatus status)
        {
            return HapticEvent.ParryPressStatus(status);
        }

        /// <summary>What the engine noted about waiting verdicts, in order.</summary>
        public static string[] LateNotes(IEnumerable<HapticLogRecord> log)
        {
            return log.Where(r => r.Type == HapticLogRecord.TypeState && r.Name == "late").Select(r => r.Text ?? "").ToArray();
        }

        public static HapticLogRecord LateNote(TestRig rig, string text)
        {
            return Assert.Single(rig.Log.Records, r => r.Type == HapticLogRecord.TypeState && r.Name == "late" && r.Text == text);
        }

        public static string[] Presses(TestRig rig)
        {
            return ParryKit.Statuses(rig, HapticEventKind.ParryPressed);
        }

        public static string[] Impacts(TestRig rig)
        {
            return ParryKit.Statuses(rig, HapticEventKind.ParryableImpact);
        }

        public static string[] PressStatuses(TestRig rig)
        {
            return ParryKit.Statuses(rig, HapticEventKind.ParryPressStatus);
        }

        public static int LateStarts(TestRig rig)
        {
            return ParryKit.Starts(rig, EffectKind.ParryLate);
        }

        /// <summary>The late signal was never chosen and the motors never moved.</summary>
        public static void NothingWasFelt(TestRig rig)
        {
            Assert.Empty(rig.Effects("ParryLate"));
            Assert.True(ParryKit.On(rig).Count == 0, "something was felt:\n" + ParryKit.Dump(rig));
            ParryKit.NoErrors(rig);
        }

        /// <summary>
        /// The whole session is one double pulse per given moment and nothing else: two pulses of the
        /// configured level and length, the silence between them, one effect started and finished.
        /// Each one starts at the first tick at or after its moment.
        /// </summary>
        public static void OnlyDoublePulses(TestRig rig, params double[] moments)
        {
            LateParrySettings late = rig.Settings.ParryLate;
            var bursts = rig.RumbleBursts();
            Assert.True(bursts.Count == 2 * moments.Length, "expected " + moments.Length + " double pulse(s):\n" + ParryKit.Dump(rig));
            Assert.All(ParryKit.On(rig), c => ParryKit.Level(late.Low, late.High, c));
            for (int i = 0; i < moments.Length; i++)
            {
                var first = bursts[2 * i];
                var second = bursts[2 * i + 1];
                ParryKit.StartsRightAfter(moments[i], first);
                ParryKit.Lasts(late.PulseMs / 1000.0, first);
                ParryKit.About(late.GapMs / 1000.0, second.Start - first.End);
                ParryKit.Lasts(late.PulseMs / 1000.0, second);
            }
            Assert.Equal(
                Enumerable.Range(0, moments.Length).SelectMany(_ => new[] { "start", "end: finished" }).ToArray(),
                ParryKit.Texts(rig, EffectKind.ParryLate));
            ParryKit.SilentFrom(rig, bursts[bursts.Count - 1].End);
            ParryKit.NoErrors(rig);
        }

        /// <summary>
        /// From <paramref name="t"/> on, the first three commands are the double pulse (on, off, on) with
        /// nothing mixed in, and the fourth closes it. Returns the commands after <paramref name="t"/>.
        /// </summary>
        public static List<OutputCall> DoublePulseOwnsTheMotorsAfter(TestRig rig, double t)
        {
            List<OutputCall> after = ParryKit.After(rig, t);
            Assert.True(after.Count >= 4, ParryKit.Dump(rig));
            Assert.InRange(after[0].Time, t, t + Frame + Slack);
            ParryKit.Level(LateLow, LateHigh, after[0]);
            ParryKit.Off(after[1]);
            ParryKit.Level(LateLow, LateHigh, after[2]);
            ParryKit.About(0.040, after[1].Time - after[0].Time);
            ParryKit.About(0.080, after[2].Time - after[1].Time);
            ParryKit.About(0.040, after[3].Time - after[2].Time);
            return after;
        }
    }

    /// <summary>
    /// A small game that tells the engine about parry presses the way an input-buffering adapter does.
    /// Every call runs the simulated game to the given time and then reports the events, with no tick
    /// between events of the same call or of the same time.
    /// </summary>
    internal sealed class LateConfirmGame
    {
        public readonly TestRig Rig = new TestRig();
        /// <summary>Events for which this answers false are not sent (time still passes): the control run.</summary>
        public Func<HapticEvent, bool>? Reports;

        public LateConfirmGame(Action<HapticSettings>? tune = null)
        {
            if (tune != null)
            {
                tune(Rig.Settings);
                Rig.Settings.Sanitize();
            }
        }

        public LateConfirmGame Send(double t, params HapticEvent[] events)
        {
            ParryKit.RunTo(Rig, t);
            foreach (HapticEvent e in events)
            {
                if (Reports == null || Reports(e)) Rig.Send(e);
            }
            return this;
        }

        public LateConfirmGame Impact(double t, long contact, ImpactFlags flags = ParryKit.Clean)
        {
            return Send(t, HapticEvent.ParryableImpact(contact, flags));
        }

        public LateConfirmGame Press(double t)
        {
            return Send(t, HapticEvent.ParryPressed());
        }

        /// <summary>A press the game puts in its input buffer: Held first, then the press, in the same frame.</summary>
        public LateConfirmGame HeldPress(double t)
        {
            return Send(t, LateConfirmKit.Status(PressStatus.Held), HapticEvent.ParryPressed());
        }

        public LateConfirmGame Unused(double t)
        {
            return Send(t, LateConfirmKit.Status(PressStatus.Unused));
        }

        public LateConfirmGame Used(double t)
        {
            return Send(t, LateConfirmKit.Status(PressStatus.Used));
        }

        public LateConfirmGame Then(Action<TestRig> action)
        {
            action(Rig);
            return this;
        }

        /// <summary>Lets everything finish and hands back the rig for assertions.</summary>
        public TestRig Finish(double seconds = 2.5)
        {
            Rig.Run(seconds);
            return Rig;
        }
    }

    // ====================================================================== the game holds the press (C1, C2)

    public class LateConfirmHeldPressTests
    {
        private const double Frame = LateConfirmKit.Frame;
        private const double Slack = LateConfirmKit.Slack;

        [Fact]
        public void HeldPress_AfterACleanImpact_PlaysNothingYet_AndSaysItIsWaiting()
        {
            // The game never says what became of the press.
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58).Finish(0.9);

            Assert.Equal(new[] { "ok" }, LateConfirmKit.PressStatuses(rig));
            Assert.Equal(new[] { LateConfirmKit.Waiting }, LateConfirmKit.Presses(rig));
            Assert.Empty(LateConfirmKit.LateNotes(rig.Log.Records));
            Assert.Equal(EffectKind.None, rig.Engine.CurrentEffect);
            LateConfirmKit.NothingWasFelt(rig);
        }

        [Theory]
        [InlineData(20)]
        [InlineData(500)]    // the usual life of a buffered press
        [InlineData(990)]    // just inside ConfirmMaxMs
        public void Unused_PlaysExactlyTwoPulses_AtTheNextTick(int heldMs)
        {
            double unused = 0.58 + heldMs / 1000.0;
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58).Unused(unused).Finish();

            LateConfirmKit.OnlyDoublePulses(rig, unused);
            Assert.Equal(unused + Frame, rig.RumbleBursts()[0].Start, 9);
            Assert.Equal(new[] { LateConfirmKit.Confirmed }, LateConfirmKit.LateNotes(rig.Log.Records));
            Assert.Equal(unused + Frame, LateConfirmKit.LateNote(rig, LateConfirmKit.Confirmed).T, 9);
            Assert.Equal(new[] { "ok", "ok" }, LateConfirmKit.PressStatuses(rig));
        }

        [Fact]
        public void Unused_InTheSameTickAsThePress_StillGivesOneDoublePulse()
        {
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58).Unused(0.58).Finish();

            LateConfirmKit.OnlyDoublePulses(rig, 0.58);
            Assert.Equal(new[] { LateConfirmKit.Confirmed }, LateConfirmKit.LateNotes(rig.Log.Records));
        }

        [Fact]
        public void Used_CancelsForGood_AndTheEventSaysSo()
        {
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58).Used(0.70).Unused(0.80).Finish();

            LateConfirmKit.NothingWasFelt(rig);
            Assert.Equal(new[] { "ok", LateConfirmKit.UsedByTheGame, "ok" }, LateConfirmKit.PressStatuses(rig));
            Assert.Empty(LateConfirmKit.LateNotes(rig.Log.Records));
        }

        [Theory]
        [InlineData(PressStatus.Unused, PressStatus.Used)]
        [InlineData(PressStatus.Used, PressStatus.Unused)]
        public void UnusedAndUsed_InTheSameFrame_AreAmbiguous_AndNothingIsPlayed(PressStatus first, PressStatus second)
        {
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58)
                .Send(0.70, LateConfirmKit.Status(first), LateConfirmKit.Status(second)).Finish();

            LateConfirmKit.NothingWasFelt(rig);
            Assert.Contains(LateConfirmKit.UsedByTheGame, LateConfirmKit.PressStatuses(rig));
        }

        [Theory]
        [InlineData(HapticEventKind.ParryPerfect, true)]
        [InlineData(HapticEventKind.ParryImprecise, true)]
        [InlineData(HapticEventKind.ParryPerfect, false)]
        [InlineData(HapticEventKind.ParryImprecise, false)]
        public void ParryBetweenThePressAndItsFate_CancelsTheSignal_AndPlaysItsOwnPulseUntouched(HapticEventKind kind, bool theGameSaysUsed)
        {
            HapticEvent parry = kind == HapticEventKind.ParryPerfect ? HapticEvent.ParryPerfect(10) : HapticEvent.ParryImprecise(10);
            PressStatus fate = theGameSaysUsed ? PressStatus.Used : PressStatus.Unused;
            Func<LateConfirmGame, TestRig> play = g => g.Impact(0.50, 9).HeldPress(0.58)
                .Send(0.80, parry).Send(0.90, LateConfirmKit.Status(fate)).Finish();

            TestRig rig = play(new LateConfirmGame());
            // The same game without the late machinery: only the parry is reported.
            TestRig control = play(new LateConfirmGame { Reports = e => e.Kind == kind });

            Assert.Empty(rig.Effects("ParryLate"));
            Assert.Equal(new[] { LateConfirmKit.CancelledByParry }, LateConfirmKit.LateNotes(rig.Log.Records));
            Assert.Equal(new[] { "ok" }, ParryKit.Statuses(rig, kind));
            Assert.Single(rig.RumbleBursts());
            ParryKit.SameRumble(control, rig);
            ParryKit.NoErrors(rig);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ParryInTheVeryFrameThePressIsDropped_StillCancels(bool parryReportedFirst)
        {
            HapticEvent parry = HapticEvent.ParryPerfect(10);
            HapticEvent unused = LateConfirmKit.Status(PressStatus.Unused);
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58)
                .Send(0.80, parryReportedFirst ? parry : unused, parryReportedFirst ? unused : parry).Finish();

            Assert.Empty(rig.Effects("ParryLate"));
            Assert.Equal(new[] { LateConfirmKit.CancelledByParry }, LateConfirmKit.LateNotes(rig.Log.Records));
            ParryKit.Lasts(0.045, Assert.Single(rig.RumbleBursts()));
        }

        [Fact]
        public void ParryWhosePulseIsSwitchedOff_StillCancels()
        {
            TestRig rig = new LateConfirmGame(s => s.ParryPerfect.Enabled = false)
                .Impact(0.50, 9).HeldPress(0.58).Send(0.80, HapticEvent.ParryPerfect(10)).Unused(0.90).Finish();

            LateConfirmKit.NothingWasFelt(rig);
            Assert.Equal(new[] { LateConfirmKit.CancelledByParry }, LateConfirmKit.LateNotes(rig.Log.Records));
        }

        [Theory]
        [InlineData(ParryKit.Clean)]
        [InlineData(ImpactFlags.None)]
        [InlineData(ImpactFlags.Parryable)]
        [InlineData(ParryKit.Clean | ImpactFlags.Chained)]
        public void AnyOtherImpactWhileWaiting_CancelsTheSignal(ImpactFlags flags)
        {
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58).Impact(0.85, 10, flags).Unused(1.08).Finish();

            LateConfirmKit.NothingWasFelt(rig);
            Assert.Equal(new[] { LateConfirmKit.CancelledByImpact }, LateConfirmKit.LateNotes(rig.Log.Records));
        }

        [Fact]
        public void ImpactInTheVeryFrameThePressIsDropped_StillCancels()
        {
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58)
                .Send(1.08, LateConfirmKit.Status(PressStatus.Unused), HapticEvent.ParryableImpact(10, ParryKit.Clean)).Finish();

            LateConfirmKit.NothingWasFelt(rig);
            Assert.Equal(new[] { LateConfirmKit.CancelledByImpact }, LateConfirmKit.LateNotes(rig.Log.Records));
        }

        [Fact]
        public void ImpactThatCancelled_ShortlyAfterThePress_IsNoCandidateItself()
        {
            // The first press (0.58) was still fresh when the second hit landed (0.85): whatever the player does
            // next, that hit was not simply "pressed too late".
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58)
                .Impact(0.85, 10).Press(0.92).Unused(1.08).Unused(1.42).Finish();

            LateConfirmKit.NothingWasFelt(rig);
            Assert.Equal(new[] { "ok", "discarded: parry was pressed before the impact" }, LateConfirmKit.Impacts(rig));
            Assert.Equal(new[] { LateConfirmKit.Waiting, LateConfirmKit.NoCandidate }, LateConfirmKit.Presses(rig));
        }

        [Fact]
        public void ImpactThatCancelled_InsideTheAmbiguityWindow_LeavesNeitherHitAsACandidate()
        {
            TestRig rig = new LateConfirmGame(s => s.ParryLate.PrePressGuardMs = 0)
                .Impact(0.50, 9).HeldPress(0.58).Impact(0.70, 10).Press(0.78).Unused(1.28).Finish();

            LateConfirmKit.NothingWasFelt(rig);
            Assert.Equal(new[] { "ok", "discarded: impacts too close together" }, LateConfirmKit.Impacts(rig));
            Assert.Equal(new[] { LateConfirmKit.CancelledByImpact }, LateConfirmKit.LateNotes(rig.Log.Records));
        }

        [Fact]
        public void ImpactThatCancelled_LongAfterThePress_CanBecomeALateCaseOfItsOwn()
        {
            // 0.48 s after the first press: outside the pre-press guard (450 ms), so the second hit is a clean one.
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58)
                .Impact(1.06, 10).Press(1.14).Unused(1.64).Finish();

            // One double pulse, for the second hit only.
            LateConfirmKit.OnlyDoublePulses(rig, 1.64);
            Assert.Equal(new[] { "ok", "ok" }, LateConfirmKit.Impacts(rig));
            Assert.Equal(new[] { LateConfirmKit.Waiting, LateConfirmKit.Waiting }, LateConfirmKit.Presses(rig));
            Assert.Equal(new[] { LateConfirmKit.CancelledByImpact, LateConfirmKit.Confirmed }, LateConfirmKit.LateNotes(rig.Log.Records));
        }

        [Fact]
        public void MashingWhileTheVerdictWaits_AddsNothing()
        {
            // The game holds the later presses too and reports one change when it has dropped them all.
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58).Press(0.66).Press(0.74).Press(0.90).Unused(1.40).Finish();

            LateConfirmKit.OnlyDoublePulses(rig, 1.40);
            Assert.Equal(
                new[] { LateConfirmKit.Waiting, LateConfirmKit.NoCandidate, LateConfirmKit.NoCandidate, LateConfirmKit.NoCandidate },
                LateConfirmKit.Presses(rig));
        }

        [Fact]
        public void HeldLongerThanTheLimit_IsDroppedWithItsLogLine_AndNeverPlayedLater()
        {
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58).Unused(2.00).Finish();

            LateConfirmKit.NothingWasFelt(rig);
            Assert.Equal(new[] { LateConfirmKit.DroppedByTime }, LateConfirmKit.LateNotes(rig.Log.Records));
            Assert.InRange(LateConfirmKit.LateNote(rig, LateConfirmKit.DroppedByTime).T, 1.58, 1.58 + Frame + Slack);
            Assert.Equal(new[] { "ok", "ok" }, LateConfirmKit.PressStatuses(rig));
        }

        [Theory]
        [InlineData(190, true)]
        [InlineData(230, false)]
        public void TheLimit_FollowsTheSettings(int heldMs, bool played)
        {
            double unused = 0.58 + heldMs / 1000.0;
            TestRig rig = new LateConfirmGame(s => s.ParryLate.ConfirmMaxMs = 200).Impact(0.50, 9).HeldPress(0.58).Unused(unused).Finish();

            if (played) LateConfirmKit.OnlyDoublePulses(rig, unused);
            else LateConfirmKit.NothingWasFelt(rig);
            Assert.Equal(new[] { played ? LateConfirmKit.Confirmed : LateConfirmKit.DroppedByTime }, LateConfirmKit.LateNotes(rig.Log.Records));
        }

        [Fact]
        public void AfterADroppedVerdict_TheNextCleanAttemptWorks()
        {
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58).Unused(2.00)
                .Impact(2.50, 10).HeldPress(2.58).Unused(3.08).Finish();

            LateConfirmKit.OnlyDoublePulses(rig, 3.08);
            Assert.Equal(new[] { LateConfirmKit.DroppedByTime, LateConfirmKit.Confirmed }, LateConfirmKit.LateNotes(rig.Log.Records));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void HeldPress_WithoutACleanImpact_IsNeverLate(bool wasHit)
        {
            // Being hit, holding a press and the game dropping it is still not evidence of lateness.
            var game = new LateConfirmGame().Send(0.10, HapticEvent.Health(100f, 100f));
            if (wasHit) game.Send(0.50, HapticEvent.Damage(10f, 90f, 100f, 9));
            TestRig rig = game.HeldPress(0.58).Unused(1.08).Finish();

            Assert.Empty(rig.Effects("ParryLate"));
            Assert.Empty(LateConfirmKit.LateNotes(rig.Log.Records));
            Assert.Equal(new[] { LateConfirmKit.NoCandidate }, LateConfirmKit.Presses(rig));
            Assert.Equal(wasHit ? new[] { "start", "end: finished" } : new string[0], ParryKit.Texts(rig, EffectKind.Damage));
            Assert.Equal(wasHit ? 1 : 0, rig.RumbleBursts().Count);
        }

        [Theory]
        [InlineData(ImpactFlags.None, "discarded: attack not parryable")]
        [InlineData(ImpactFlags.Parryable, "discarded: wrong facing")]
        [InlineData(ParryKit.Clean | ImpactFlags.Chained, "discarded: chained hit without reliable identity")]
        public void HeldPress_AfterAWeakImpact_IsNeverLate(ImpactFlags flags, string decision)
        {
            TestRig rig = new LateConfirmGame().Impact(0.50, 9, flags).HeldPress(0.58).Unused(1.08).Finish();

            LateConfirmKit.NothingWasFelt(rig);
            Assert.Equal(new[] { decision }, LateConfirmKit.Impacts(rig));
            Assert.Equal(new[] { LateConfirmKit.NoCandidate }, LateConfirmKit.Presses(rig));
        }

        [Fact]
        public void DirectLateEvent_IsNeverHeldBack()
        {
            // The adapter is already sure: neither a held press nor ConfirmMs delays it.
            TestRig rig = new LateConfirmGame(s => s.ParryLate.ConfirmMs = 300)
                .Send(0.50, LateConfirmKit.Status(PressStatus.Held), HapticEvent.ParryLate(5)).Unused(1.00).Finish();

            LateConfirmKit.OnlyDoublePulses(rig, 0.50);
            Assert.Empty(LateConfirmKit.LateNotes(rig.Log.Records));
        }

        [Fact]
        public void DirectLateEventForTheHitThatIsWaiting_IsTheOnlySignalOfThatHit()
        {
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58)
                .Send(0.70, HapticEvent.ParryLate(9)).Unused(1.08).Finish();

            Assert.Equal(1, LateConfirmKit.LateStarts(rig));
            LateConfirmKit.OnlyDoublePulses(rig, 0.70);
        }

        [Fact]
        public void UnknownStatus_IsNotTakenAsUnused()
        {
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58)
                .Send(0.70, LateConfirmKit.Status((PressStatus)99)).Finish();

            Assert.Equal(new[] { "ok", "unknown status" }, LateConfirmKit.PressStatuses(rig));
            LateConfirmKit.NothingWasFelt(rig);
        }

        [Fact]
        public void UnusedReportedAfterOneVeryLongFrame_IsTooOldToBePlayed()
        {
            var game = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58);
            TestRig rig = game.Rig;
            // The game freezes for two seconds: no tick could drop the verdict in the meantime.
            rig.Clock.Advance(2.0);
            rig.Send(LateConfirmKit.Status(PressStatus.Unused));
            rig.Engine.Tick();
            game.Finish();

            LateConfirmKit.NothingWasFelt(rig);
        }

        [Fact]
        public void ConfirmedPulses_AreNotStartedAgainByTheNextLongFrame()
        {
            // Confirmed and sent to the motors at 0.70; the next frame takes 200 ms (longer than the whole effect).
            var game = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58).Unused(0.70);
            TestRig rig = game.Rig;
            rig.Engine.Tick();
            Assert.True(rig.Output.IsRumbling);
            rig.Clock.Advance(0.200);
            rig.Engine.Tick();
            Assert.False(rig.Output.IsRumbling);
            game.Finish();

            Assert.Equal(new[] { "start", "end: finished" }, ParryKit.Texts(rig, EffectKind.ParryLate));
            Assert.Equal(0.90, Assert.Single(rig.RumbleBursts()).End, 6);
        }

        [Fact]
        public void ImmediatePulses_AreNotStartedAgainByTheNextLongFrame()
        {
            // The reference for the test above: the same frames, without a waiting verdict.
            var game = new LateConfirmGame().Impact(0.60, 9).Press(0.70);
            TestRig rig = game.Rig;
            rig.Engine.Tick();
            Assert.True(rig.Output.IsRumbling);
            rig.Clock.Advance(0.200);
            rig.Engine.Tick();
            Assert.False(rig.Output.IsRumbling);
            game.Finish();

            Assert.Equal(new[] { "start", "end: finished" }, ParryKit.Texts(rig, EffectKind.ParryLate));
            Assert.Equal(0.90, Assert.Single(rig.RumbleBursts()).End, 6);
        }
    }

    // ====================================================================== status events on their own

    public class LateConfirmStatusOnlyTests
    {
        private static PressStatus Parse(char c)
        {
            return c == 'H' ? PressStatus.Held : (c == 'U' ? PressStatus.Unused : PressStatus.Used);
        }

        /// <summary>H = Held, U = Unused, X = Used, 30 ms apart.</summary>
        [Theory]
        [InlineData("H")]
        [InlineData("U")]
        [InlineData("X")]
        [InlineData("HHH")]
        [InlineData("UUU")]
        [InlineData("XXX")]
        [InlineData("XU")]
        [InlineData("UX")]
        [InlineData("HUX")]
        [InlineData("HXU")]
        [InlineData("HUHU")]
        [InlineData("UHXH")]
        public void StatusesWithoutAVerdict_AreHarmless_AndOnlyTheLastOneMattersAfterwards(string order)
        {
            var game = new LateConfirmGame();
            for (int i = 0; i < order.Length; i++) game.Send(0.20 + i * 0.03, LateConfirmKit.Status(Parse(order[i])));
            ParryKit.RunTo(game.Rig, 1.40);
            LateConfirmKit.NothingWasFelt(game.Rig);
            Assert.Equal(Enumerable.Repeat("ok", order.Length).ToArray(), LateConfirmKit.PressStatuses(game.Rig));
            Assert.Empty(LateConfirmKit.LateNotes(game.Rig.Log.Records));

            // A clean late attempt afterwards: said at once, unless the game still holds a press.
            bool held = order[order.Length - 1] == 'H';
            game.Impact(1.50, 9).Press(1.58);
            Assert.Equal(new[] { held ? LateConfirmKit.Waiting : "ok" }, LateConfirmKit.Presses(game.Rig));
            TestRig rig = game.Unused(1.90).Finish();
            LateConfirmKit.OnlyDoublePulses(rig, held ? 1.90 : 1.58);
        }

        [Theory]
        [InlineData(PressStatus.Unused)]
        [InlineData(PressStatus.Used)]
        public void StatusBetweenTheImpactAndThePress_IsAboutAnOlderPress_AndChangesNothing(PressStatus status)
        {
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).Send(0.54, LateConfirmKit.Status(status)).Press(0.58).Finish();

            Assert.Equal(new[] { "ok" }, LateConfirmKit.PressStatuses(rig));
            LateConfirmKit.OnlyDoublePulses(rig, 0.58);
        }

        [Fact]
        public void StatusesAfterThePulses_DoNotPlayThemAgain_NorCutThem()
        {
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58).Unused(0.70)
                .Unused(0.74).Used(0.78).Send(0.82, LateConfirmKit.Status(PressStatus.Held)).Unused(1.30).Finish();

            LateConfirmKit.OnlyDoublePulses(rig, 0.70);
            Assert.All(LateConfirmKit.PressStatuses(rig), s => Assert.Equal("ok", s));
        }

        [Fact]
        public void StatusAlone_NeverTouchesAnyOutput()
        {
            var rig = new TestRig();
            int before = rig.Output.Calls.Count;
            foreach (PressStatus s in new[] { PressStatus.Held, PressStatus.Used, PressStatus.Held, PressStatus.Unused })
            {
                rig.Send(LateConfirmKit.Status(s));
                rig.Run(0.3);
            }
            Assert.Equal(before, rig.Output.Calls.Count);
        }
    }

    // ====================================================================== a fixed confirmation time (C2)

    public class LateConfirmFixedTimeTests
    {
        private const double Frame = LateConfirmKit.Frame;
        private const double Slack = LateConfirmKit.Slack;

        [Fact]
        public void Defaults_DoNotWaitByThemselves_AndGiveUpAfterOneSecond()
        {
            var s = Reference.Settings();
            Assert.Equal(0, s.ParryLate.ConfirmMs);
            Assert.Equal(1000, s.ParryLate.ConfirmMaxMs);
            s.Sanitize();
            Assert.Equal(0, s.ParryLate.ConfirmMs);
            Assert.Equal(1000, s.ParryLate.ConfirmMaxMs);
        }

        [Fact]
        public void ConfirmMsZero_WithoutStatuses_IsSaidAtThePress()
        {
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).Press(0.58).Finish();

            LateConfirmKit.OnlyDoublePulses(rig, 0.58);
            Assert.Equal(new[] { "ok" }, LateConfirmKit.Presses(rig));
            Assert.Equal(0.58, rig.Effects("ParryLate").First().T, 9);
            Assert.Empty(LateConfirmKit.LateNotes(rig.Log.Records));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(50)]
        [InlineData(100)]
        [InlineData(333)]
        [InlineData(1000)]    // the largest value Sanitize allows, equal to ConfirmMaxMs
        public void ConfirmMs_WithoutStatuses_PlaysThatLongAfterThePress_NeverSooner(int confirmMs)
        {
            TestRig rig = new LateConfirmGame(s => s.ParryLate.ConfirmMs = confirmMs).Impact(0.50, 9).Press(0.58).Finish();

            double due = 0.58 + confirmMs / 1000.0;
            LateConfirmKit.OnlyDoublePulses(rig, due);
            Assert.True(rig.RumbleBursts()[0].Start >= due - 1e-9, "played before the confirmation time");
            Assert.Equal(new[] { LateConfirmKit.Waiting }, LateConfirmKit.Presses(rig));
            Assert.Equal(new[] { LateConfirmKit.Confirmed }, LateConfirmKit.LateNotes(rig.Log.Records));
        }

        [Theory]
        [InlineData(HapticEventKind.ParryPerfect)]
        [InlineData(HapticEventKind.ParryImprecise)]
        [InlineData(HapticEventKind.ParryableImpact)]
        public void ConfirmMs_AParryOrAnImpactInsideIt_Cancels(HapticEventKind kind)
        {
            bool impact = kind == HapticEventKind.ParryableImpact;
            HapticEvent second = impact ? HapticEvent.ParryableImpact(10, ParryKit.Clean) : new HapticEvent { Kind = kind, ContactId = 10 };
            TestRig rig = new LateConfirmGame(s => s.ParryLate.ConfirmMs = 300).Impact(0.50, 9).Press(0.58).Send(0.85, second).Finish();

            Assert.Empty(rig.Effects("ParryLate"));
            Assert.Equal(
                new[] { impact ? LateConfirmKit.CancelledByImpact : LateConfirmKit.CancelledByParry },
                LateConfirmKit.LateNotes(rig.Log.Records));
            Assert.Equal(impact ? 0 : 1, rig.RumbleBursts().Count);
        }

        [Fact]
        public void ConfirmMs_AParryAfterIt_DoesNotUndoThePulsesAlreadyPlayed()
        {
            TestRig rig = new LateConfirmGame(s => s.ParryLate.ConfirmMs = 100).Impact(0.50, 9).Press(0.58)
                .Send(1.10, HapticEvent.ParryPerfect(10)).Finish();

            var bursts = rig.RumbleBursts();
            Assert.Equal(3, bursts.Count);
            ParryKit.StartsRightAfter(0.68, bursts[0]);
            ParryKit.Lasts(0.040, bursts[0]);
            ParryKit.Lasts(0.040, bursts[1]);
            ParryKit.StartsRightAfter(1.10, bursts[2]);
            ParryKit.Lasts(0.045, bursts[2]);
        }

        [Theory]
        [InlineData(0.62, 0.88)]    // dropped before ConfirmMs passed: ConfirmMs decides
        [InlineData(1.08, 1.08)]    // dropped after it: the game decides
        public void ConfirmMsAndHeld_BothMustBeOver(double unusedAt, double playedAt)
        {
            TestRig rig = new LateConfirmGame(s => s.ParryLate.ConfirmMs = 300).Impact(0.50, 9).HeldPress(0.58).Unused(unusedAt).Finish();

            LateConfirmKit.OnlyDoublePulses(rig, playedAt);
            Assert.True(rig.RumbleBursts()[0].Start >= playedAt - 1e-9);
        }

        [Fact]
        public void ConfirmMs_APressHeldAgainBeforeItIsOver_KeepsTheVerdictWaiting()
        {
            TestRig rig = new LateConfirmGame(s => s.ParryLate.ConfirmMs = 300)
                .Impact(0.50, 9).HeldPress(0.58).Unused(0.70).HeldPress(0.76).Unused(1.26).Finish();

            LateConfirmKit.OnlyDoublePulses(rig, 1.26);
        }

        [Fact]
        public void ConfirmMs_UsedWithoutAnyHeld_StillCancels()
        {
            TestRig rig = new LateConfirmGame(s => s.ParryLate.ConfirmMs = 300).Impact(0.50, 9).Press(0.58).Used(0.70).Finish();

            LateConfirmKit.NothingWasFelt(rig);
            Assert.Equal(new[] { LateConfirmKit.UsedByTheGame }, LateConfirmKit.PressStatuses(rig));
        }

        [Fact]
        public void ConfirmMs_EndingInsideOneVeryLongFrame_IsTooOldToBePlayed()
        {
            var game = new LateConfirmGame(s => s.ParryLate.ConfirmMs = 100).Impact(0.50, 9).Press(0.58);
            game.Rig.Clock.Advance(3.0);
            game.Rig.Engine.Tick();

            LateConfirmKit.NothingWasFelt(game.Finish());
        }

        [Theory]
        [InlineData(0, 1000, 0, 1000)]
        [InlineData(-5, -5, 0, 100)]
        [InlineData(int.MinValue, int.MinValue, 0, 100)]
        [InlineData(int.MaxValue, int.MaxValue, 1000, 5000)]
        [InlineData(1001, 5001, 1000, 5000)]
        [InlineData(700, 300, 700, 700)]          // the limit may never end before the wait
        [InlineData(int.MaxValue, 0, 1000, 1000)]
        [InlineData(50, 0, 50, 100)]
        public void Sanitize_BoundsBothTimes(int confirm, int max, int expectedConfirm, int expectedMax)
        {
            var s = Reference.Settings();
            s.ParryLate.ConfirmMs = confirm;
            s.ParryLate.ConfirmMaxMs = max;
            for (int i = 0; i < 2; i++)
            {
                s.Sanitize();
                Assert.Equal(expectedConfirm, s.ParryLate.ConfirmMs);
                Assert.Equal(expectedMax, s.ParryLate.ConfirmMaxMs);
            }
        }
    }

    // ====================================================================== switching off, cooldown

    public class LateConfirmSettingsTests
    {
        [Fact]
        public void EffectSwitchedOffWhileWaiting_IsNotPlayed_AndTheLogSaysWhy()
        {
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58)
                .Then(r => r.Settings.ParryLate.Enabled = false).Unused(1.08)
                .Send(1.20, HapticEvent.ParryPressed())
                .Then(r => r.Settings.ParryLate.Enabled = true).Unused(1.30).Finish();

            LateConfirmKit.NothingWasFelt(rig);
            Assert.Equal(new[] { "cancelled: heuristic switched off" }, LateConfirmKit.LateNotes(rig.Log.Records));
            Assert.Equal(new[] { LateConfirmKit.Waiting, "late heuristic disabled" }, LateConfirmKit.Presses(rig));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]     // and with the heuristic off, another hit no longer cancels it either
        public void HeuristicSwitchedOffWhileWaiting_IsNotPlayed(bool anotherHitFollows)
        {
            // "Off = only direct ParryLate events": a verdict the engine inferred may no longer be said.
            var game = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58)
                .Then(r => r.Settings.ParryLate.HeuristicEnabled = false);
            if (anotherHitFollows) game.Impact(0.90, 10);
            TestRig rig = game.Unused(1.08).Finish();

            LateConfirmKit.NothingWasFelt(rig);
        }

        [Fact]
        public void StatusesAreFollowed_EvenWhileTheHeuristicIsOff()
        {
            TestRig rig = new LateConfirmGame(s => s.ParryLate.HeuristicEnabled = false)
                .Send(0.20, LateConfirmKit.Status(PressStatus.Held))
                .Then(r => r.Settings.ParryLate.HeuristicEnabled = true)
                .Impact(0.50, 9).Press(0.58).Unused(0.80).Finish();

            Assert.Equal(new[] { LateConfirmKit.Waiting }, LateConfirmKit.Presses(rig));
            LateConfirmKit.OnlyDoublePulses(rig, 0.80);
        }

        [Fact]
        public void Cooldown_CountsFromTheMomentThePulsesArePlayed_NotFromThePress()
        {
            // First press at 0.58, played at 0.90. The second press comes 570 ms after the first PRESS but only
            // 250 ms after the first SIGNAL (cooldown: 400 ms); the third one comes 500 ms after the signal.
            TestRig rig = new LateConfirmGame(s => s.ParryLate.PrePressGuardMs = 0)
                .Impact(0.50, 1).HeldPress(0.58).Unused(0.90)
                .Impact(1.09, 2).Press(1.15)
                .Impact(1.36, 3).Press(1.41).Finish();

            Assert.Equal(new[] { LateConfirmKit.Waiting, "discarded: cooldown", "ok" }, LateConfirmKit.Presses(rig));
            LateConfirmKit.OnlyDoublePulses(rig, 0.90, 1.41);
        }

        [Fact]
        public void Cooldown_IsNotStartedByAVerdictThatWasCancelled()
        {
            TestRig rig = new LateConfirmGame(s => { s.ParryLate.PrePressGuardMs = 0; s.ParryLate.CooldownMs = 5000; })
                .Impact(0.50, 1).HeldPress(0.58).Used(0.62)
                .Impact(0.90, 2).HeldPress(0.96).Unused(1.10).Finish();

            LateConfirmKit.OnlyDoublePulses(rig, 1.10);
        }

        [Fact]
        public void NewSettingsObjectWhileWaiting_IsUsedForThePulses()
        {
            var game = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58);
            TestRig rig = game.Rig;
            var tuned = Reference.Settings();
            tuned.ParryLate.PulseMs = 60;
            tuned.ParryLate.GapMs = 120;
            tuned.ParryLate.Low = 0.40f;
            tuned.ParryLate.High = 0.60f;
            rig.Engine.Settings = tuned;
            game.Unused(1.08).Finish();

            var bursts = rig.RumbleBursts();
            Assert.Equal(2, bursts.Count);
            ParryKit.StartsRightAfter(1.08, bursts[0]);
            ParryKit.Lasts(0.060, bursts[0]);
            ParryKit.About(0.120, bursts[1].Start - bursts[0].End);
            ParryKit.Lasts(0.060, bursts[1]);
            Assert.All(ParryKit.On(rig), c => ParryKit.Level(0.40f, 0.60f, c));
        }
    }

    // ====================================================================== death, pauses, demo

    public class LateConfirmLifecycleTests
    {
        private const double Frame = LateConfirmKit.Frame;

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void DeathWhileWaiting_Cancels_OnlyTheDeathVibrationIsFelt(bool deathEffect)
        {
            TestRig rig = new LateConfirmGame(s => s.Death.Enabled = deathEffect)
                .Impact(0.50, 9).HeldPress(0.58).Send(0.80, HapticEvent.Death()).Unused(1.08)
                .Send(2.00, HapticEvent.Revive(100f, 100f)).Unused(2.10).Finish();

            Assert.Empty(rig.Effects("ParryLate"));
            Assert.Empty(LateConfirmKit.LateNotes(rig.Log.Records));
            var bursts = rig.RumbleBursts();
            Assert.Equal(deathEffect ? 1 : 0, bursts.Count);
            if (deathEffect) ParryKit.StartsRightAfter(0.80, bursts[0]);
            ParryKit.SilentFrom(rig, 0.80 + 0.650 + Frame);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void PressWhileDead_IsAnsweredDead_AndNothingWaitsForTheRevival(bool heldByTheGame)
        {
            var game = new LateConfirmGame(s => s.Death.Enabled = false).Send(0.20, HapticEvent.Death()).Impact(1.00, 9);
            if (heldByTheGame) game.HeldPress(1.08); else game.Press(1.08);
            TestRig rig = game.Send(1.20, HapticEvent.Revive(100f, 100f)).Unused(1.40).Finish();

            Assert.Equal(new[] { "dead" }, LateConfirmKit.Presses(rig));
            LateConfirmKit.NothingWasFelt(rig);
        }

        [Fact]
        public void ReviveWhileWaiting_Cancels()
        {
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58)
                .Send(0.80, HapticEvent.Revive(100f, 100f)).Unused(1.08).Finish();

            LateConfirmKit.NothingWasFelt(rig);
        }

        [Theory]
        [InlineData(SuspendReason.Paused, 0)]
        [InlineData(SuspendReason.FocusLost, 0)]
        [InlineData(SuspendReason.SceneChange, 0)]
        [InlineData(SuspendReason.Disconnected, 0)]
        [InlineData(SuspendReason.Paused, 300)]
        [InlineData(SuspendReason.Disconnected, 300)]
        public void SuspensionWhileWaiting_ForgetsThePress_AnOldPulseIsNeverPlayedAfterTheResume(SuspendReason reason, int confirmMs)
        {
            TestRig rig = new LateConfirmGame(s => s.ParryLate.ConfirmMs = confirmMs).Impact(0.50, 9).HeldPress(0.58)
                .Send(0.70, HapticEvent.Suspend(reason)).Send(0.78, HapticEvent.Resume()).Unused(0.84).Finish();

            LateConfirmKit.NothingWasFelt(rig);
            Assert.False(rig.Engine.IsSuspended);
        }

        [Theory]
        [InlineData(true)]     // dropped by the game, and the pause begins before the next tick
        [InlineData(false)]    // dropped by the game during the pause
        public void UnusedJustBeforeOrDuringAPause_IsNotPlayed(bool sameFrame)
        {
            var game = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58);
            if (sameFrame) game.Send(0.70, LateConfirmKit.Status(PressStatus.Unused), HapticEvent.Suspend(SuspendReason.Paused));
            else game.Send(0.70, HapticEvent.Suspend(SuspendReason.Paused)).Unused(0.75);
            TestRig rig = game.Send(0.80, HapticEvent.Resume()).Finish();

            LateConfirmKit.NothingWasFelt(rig);
            Assert.Equal(new[] { "ok", sameFrame ? "ok" : "suspended" }, LateConfirmKit.PressStatuses(rig));
        }

        [Theory]
        [InlineData(PressStatus.Unused, false)]
        [InlineData(PressStatus.Used, false)]
        [InlineData(PressStatus.Held, true)]
        public void StatusReportedDuringAPause_IsStillKnownAfterIt(PressStatus duringThePause, bool waits)
        {
            // Changes only are reported, so one that happens during the pause must not be lost.
            PressStatus before = waits ? PressStatus.Unused : PressStatus.Held;
            TestRig rig = new LateConfirmGame().Send(0.20, LateConfirmKit.Status(before))
                .Send(0.30, HapticEvent.Suspend(SuspendReason.Paused))
                .Send(0.40, LateConfirmKit.Status(duringThePause)).Send(0.60, HapticEvent.Resume())
                .Impact(1.50, 9).Press(1.58).Unused(1.90).Finish();

            Assert.Equal(new[] { waits ? LateConfirmKit.Waiting : "ok" }, LateConfirmKit.Presses(rig));
            LateConfirmKit.OnlyDoublePulses(rig, waits ? 1.90 : 1.58);
        }

        [Fact]
        public void ShutdownWhileWaiting_NothingIsEverPlayed()
        {
            var game = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58);
            game.Rig.Engine.Shutdown(SuspendReason.Quit);
            TestRig rig = game.Unused(0.70).Finish();

            LateConfirmKit.NothingWasFelt(rig);
        }

        [Fact]
        public void HealthNewsWhileWaiting_IsNoneOfItsBusiness()
        {
            // Health snapshots, and even "health unknown", say nothing about the press. A scene that really ends
            // is announced by Suspend or by Used, which do cancel (tests above).
            TestRig rig = new LateConfirmGame().Send(0.10, HapticEvent.Health(80f, 100f)).Impact(0.50, 9).HeldPress(0.58)
                .Send(0.70, HapticEvent.Health(70f, 100f)).Send(0.80, HapticEvent.HealthUnknown()).Unused(1.08).Finish();

            LateConfirmKit.OnlyDoublePulses(rig, 1.08);
        }

        // ------------------------------------------------------------ demo

        [Theory]
        [InlineData(true)]     // the game drops the press while the demo runs
        [InlineData(false)]    // the game drops it after the demo
        public void DemoStartedWhileWaiting_ForgetsTheRealPress(bool unusedDuringTheDemo)
        {
            var game = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58).Send(0.70, HapticEvent.DemoBegin());
            if (unusedDuringTheDemo) game.Unused(0.75).Send(0.80, HapticEvent.DemoEnd());
            else game.Send(0.80, HapticEvent.DemoEnd()).Unused(0.85);
            TestRig rig = game.Finish();

            LateConfirmKit.NothingWasFelt(rig);
            Assert.False(rig.Engine.IsDemoActive);
            Assert.Equal(new[] { "ok", unusedDuringTheDemo ? "demo running" : "ok" }, LateConfirmKit.PressStatuses(rig));
        }

        [Fact]
        public void DemoEndedWhileItsVerdictWaits_LeavesNothingForRealPlay()
        {
            var game = new LateConfirmGame().Send(0.20, HapticEvent.DemoBegin())
                .Send(0.50, HapticEvent.ParryableImpact(9, ParryKit.Clean).AsSimulated())
                .Send(0.58, LateConfirmKit.Status(PressStatus.Held).AsSimulated(), HapticEvent.ParryPressed().AsSimulated())
                .Send(0.70, HapticEvent.DemoEnd()).Unused(0.80);
            LateConfirmKit.NothingWasFelt(game.Finish());
            Assert.Equal(new[] { LateConfirmKit.Waiting }, LateConfirmKit.Presses(game.Rig));
        }

        [Fact]
        public void PressHeldInsideADemo_DoesNotDelayRealPlayAfterIt()
        {
            // The demo ends while its simulated press is still "held"; the real game never reported anything.
            TestRig rig = new LateConfirmGame().Send(0.20, HapticEvent.DemoBegin())
                .Send(0.30, LateConfirmKit.Status(PressStatus.Held).AsSimulated()).Send(0.50, HapticEvent.DemoEnd())
                .Impact(1.50, 9).Press(1.58).Finish();

            Assert.Equal(new[] { "ok" }, LateConfirmKit.Presses(rig));
            LateConfirmKit.OnlyDoublePulses(rig, 1.58);
        }

        [Fact]
        public void RealHeldPress_DoesNotDelayTheDemo()
        {
            TestRig rig = new LateConfirmGame().Send(0.10, LateConfirmKit.Status(PressStatus.Held)).Send(0.20, HapticEvent.DemoBegin())
                .Send(0.50, HapticEvent.ParryableImpact(9, ParryKit.Clean).AsSimulated())
                .Send(0.58, HapticEvent.ParryPressed().AsSimulated())
                .Send(1.50, HapticEvent.DemoEnd()).Finish();

            LateConfirmKit.OnlyDoublePulses(rig, 0.58);
        }

        [Fact]
        public void InsideADemo_OnlySimulatedStatusesDecideASimulatedVerdict()
        {
            var game = new LateConfirmGame().Send(0.20, HapticEvent.DemoBegin())
                .Send(0.50, HapticEvent.ParryableImpact(9, ParryKit.Clean).AsSimulated())
                .Send(0.58, LateConfirmKit.Status(PressStatus.Held).AsSimulated(), HapticEvent.ParryPressed().AsSimulated());
            game.Unused(0.70).Used(0.80);    // the real game goes on underneath
            ParryKit.RunTo(game.Rig, 1.00);
            LateConfirmKit.NothingWasFelt(game.Rig);

            TestRig rig = game.Send(1.00, LateConfirmKit.Status(PressStatus.Unused).AsSimulated()).Send(1.80, HapticEvent.DemoEnd()).Finish();
            LateConfirmKit.OnlyDoublePulses(rig, 1.00);
            Assert.Equal(new[] { "ok", "demo running", "demo running", "ok" }, LateConfirmKit.PressStatuses(rig));
            Assert.All(rig.Log.Records.Where(r => r.Name == "late" || r.Name == "ParryLate"), r => Assert.True(r.Sim));
        }

        [Fact]
        public void RealStatusDuringADemo_IsRememberedForRealPlay()
        {
            TestRig rig = new LateConfirmGame().Send(0.20, HapticEvent.DemoBegin())
                .Send(0.30, LateConfirmKit.Status(PressStatus.Held)).Send(0.50, HapticEvent.DemoEnd())
                .Impact(1.50, 9).Press(1.58).Unused(1.90).Finish();

            Assert.Equal(new[] { LateConfirmKit.Waiting }, LateConfirmKit.Presses(rig));
            LateConfirmKit.OnlyDoublePulses(rig, 1.90);
        }

        [Fact]
        public void SimulatedStatusWithoutADemo_IsIgnored()
        {
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.58)
                .Send(0.70, LateConfirmKit.Status(PressStatus.Unused).AsSimulated())
                .Send(0.75, LateConfirmKit.Status(PressStatus.Used).AsSimulated()).Unused(1.08).Finish();

            LateConfirmKit.OnlyDoublePulses(rig, 1.08);
            Assert.Equal(new[] { "ok", "no demo running", "no demo running", "ok" }, LateConfirmKit.PressStatuses(rig));
        }
    }

    // ====================================================================== the damage of the same hit (C4), exclusivity

    public class LateConfirmDamageTests
    {
        private const double Frame = LateConfirmKit.Frame;
        private const double Slack = LateConfirmKit.Slack;

        /// <summary>30% of the health: the strongest and longest impact (320 ms when left alone).</summary>
        private static HapticEvent Hit(long contact)
        {
            return HapticEvent.Damage(30f, 70f, 100f, contact);
        }

        private static LateConfirmGame Healthy(Action<HapticSettings>? tune = null)
        {
            return new LateConfirmGame(tune).Send(0.10, HapticEvent.Health(100f, 100f));
        }

        [Theory]
        [InlineData(0.50)]    // together with the impact, as games usually report it
        [InlineData(0.55)]    // while the verdict already waits
        public void DamageStillPlayingWhenTheVerdictIsConfirmed_IsReplaced_WithoutATail(double damageAt)
        {
            var game = Healthy();
            if (damageAt <= 0.50) game.Send(0.50, Hit(9), HapticEvent.ParryableImpact(9, ParryKit.Clean)).HeldPress(0.53);
            else game.Impact(0.50, 9).HeldPress(0.53).Send(damageAt, Hit(9));
            TestRig rig = game.Unused(0.62).Finish();

            Assert.Equal(new[] { "start", "end: replaced by ParryLate" }, ParryKit.Texts(rig, EffectKind.Damage));
            Assert.All(ParryKit.On(rig, 0.0, 0.62), c => Assert.True(c.A > 0.3f, "the ordinary impact is felt until then: " + c));
            List<OutputCall> after = LateConfirmKit.DoublePulseOwnsTheMotorsAfter(rig, 0.62);
            Assert.All(after.Skip(3), ParryKit.Off);
            Assert.Equal(1, LateConfirmKit.LateStarts(rig));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(30)]
        [InlineData(140)]
        public void DamageOfTheSameHitAfterTheConfirmation_IsAbsorbed_ButTheHealthIsKnown(int afterMs)
        {
            // Lost 30%, 20% left: below the low-health limit.
            HapticEvent damage = HapticEvent.Damage(30f, 20f, 100f, 9);
            TestRig rig = Healthy().Impact(0.50, 9).HeldPress(0.53).Unused(0.62)
                .Send(0.62 + Frame + afterMs / 1000.0, damage).Finish();

            Assert.Equal(new[] { LateConfirmKit.Absorbed }, ParryKit.Statuses(rig, HapticEventKind.Damage));
            Assert.Empty(rig.Effects("Damage"));
            LateConfirmKit.OnlyDoublePulses(rig, 0.62);
            Assert.True(rig.Engine.IsLowHealthAlertActive);
        }

        [Fact]
        public void DamageOfTheSameHitAfterAnImmediateSignal_IsAbsorbedToo()
        {
            TestRig rig = Healthy().Impact(0.50, 9).Press(0.53).Send(0.56, Hit(9)).Finish();

            Assert.Equal(new[] { LateConfirmKit.Absorbed }, ParryKit.Statuses(rig, HapticEventKind.Damage));
            LateConfirmKit.OnlyDoublePulses(rig, 0.53);
        }

        [Fact]
        public void DamageOfAnotherHitDuringThePulses_IsNotAbsorbed_ItWaitsUnderThem()
        {
            TestRig rig = Healthy().Impact(0.50, 9).HeldPress(0.53).Unused(0.62).Send(0.65, Hit(10)).Finish();

            Assert.Equal(new[] { "ok" }, ParryKit.Statuses(rig, HapticEventKind.Damage));
            Assert.Equal(new[] { "start", "end: finished" }, ParryKit.Texts(rig, EffectKind.Damage));
            // Never mixed into the pulses or their silence; what is left of it is felt afterwards.
            List<OutputCall> after = LateConfirmKit.DoublePulseOwnsTheMotorsAfter(rig, 0.62);
            Assert.True(after[3].A > 0.3f, "the rest of the unrelated impact is missing: " + after[3]);
            Assert.InRange(rig.RumbleBursts().Last().End, 0.65 + 0.320 - Frame - Slack, 0.65 + 0.320 + Frame + Slack);
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(45, 0)]
        [InlineData(0, 5)]
        [InlineData(45, 5)]
        public void DirectLateEvent_AbsorbsDamageReportedWithin50Ms_EvenWithoutAnIdentity(int afterMs, long lateContact)
        {
            TestRig rig = Healthy().Send(0.50, HapticEvent.ParryLate(lateContact)).Send(0.50 + afterMs / 1000.0, Hit(0)).Finish();

            Assert.Equal(new[] { LateConfirmKit.Absorbed }, ParryKit.Statuses(rig, HapticEventKind.Damage));
            LateConfirmKit.OnlyDoublePulses(rig, 0.50);
        }

        [Fact]
        public void DirectLateEvent_AbsorbsTheSameContactForAsLongAsItPlays()
        {
            TestRig rig = Healthy().Send(0.50, HapticEvent.ParryLate(5)).Send(0.64, Hit(5)).Finish();

            Assert.Equal(new[] { LateConfirmKit.Absorbed }, ParryKit.Statuses(rig, HapticEventKind.Damage));
            LateConfirmKit.OnlyDoublePulses(rig, 0.50);
        }

        [Theory]
        [InlineData(5, 0)]
        [InlineData(5, 6)]
        [InlineData(0, 0)]
        public void DirectLateEvent_DoesNotAbsorbUnrelatedDamageMoreThan50MsLater(long lateContact, long damageContact)
        {
            TestRig rig = Healthy().Send(0.50, HapticEvent.ParryLate(lateContact)).Send(0.56, Hit(damageContact)).Finish();

            Assert.Equal(new[] { "ok" }, ParryKit.Statuses(rig, HapticEventKind.Damage));
            Assert.Equal(new[] { "start", "end: finished" }, ParryKit.Texts(rig, EffectKind.Damage));
            List<OutputCall> after = LateConfirmKit.DoublePulseOwnsTheMotorsAfter(rig, 0.50);
            Assert.True(after[3].A > 0.3f, "the rest of the impact is missing: " + after[3]);
        }

        [Fact]
        public void DamageAfterThePulsesAreOver_IsAnOrdinaryImpact_EvenWithTheSameContact()
        {
            // A contact id may be used again by the same attacker: nothing overlaps, so nothing is replaced.
            TestRig rig = Healthy().Impact(0.50, 9).HeldPress(0.53).Unused(0.62).Send(1.20, Hit(9)).Finish();

            Assert.Equal(new[] { "ok" }, ParryKit.Statuses(rig, HapticEventKind.Damage));
            var bursts = rig.RumbleBursts();
            Assert.Equal(3, bursts.Count);
            ParryKit.StartsRightAfter(1.20, bursts[2]);
            ParryKit.Lasts(0.320, bursts[2]);
        }

        [Fact]
        public void CancelledVerdict_LeavesTheOrdinaryImpactWhole()
        {
            Func<LateConfirmGame, TestRig> play = g => g
                .Send(0.50, Hit(9), HapticEvent.ParryableImpact(9, ParryKit.Clean)).HeldPress(0.53).Used(0.62).Finish();
            TestRig rig = play(Healthy());
            LateConfirmGame quiet = Healthy();
            quiet.Reports = e => e.Kind == HapticEventKind.Damage;
            TestRig control = play(quiet);

            ParryKit.Lasts(0.320, Assert.Single(rig.RumbleBursts()));
            ParryKit.SameRumble(control, rig);
        }

        [Theory]
        [InlineData(77)]    // another attacker
        [InlineData(0)]     // damage over time: no identity, and far too late to belong to the hit
        public void UnrelatedDamageJustBeforeTheConfirmation_IsNotThrownAway(long contact)
        {
            // The hit was at 0.50; the other damage comes 480 ms later, 50 ms before the press is dropped.
            TestRig rig = Healthy().Impact(0.50, 9).HeldPress(0.53).Send(0.98, Hit(contact)).Unused(1.03).Finish();

            // Whether the late signal plays over it or is given up as ambiguous, the damage is not cut for good.
            Assert.Equal(new[] { "start", "end: finished" }, ParryKit.Texts(rig, EffectKind.Damage));
            Assert.InRange(rig.RumbleBursts().Last().End, 0.98 + 0.320 - Frame - Slack, 0.98 + 0.320 + Frame + Slack);
        }

        [Fact]
        public void ConfirmedDuringAPreparation_ThePulsesStandAlone_AndTheRampComesBack()
        {
            var game = new LateConfirmGame();
            game.Rig.EveryFrame = _ => game.Rig.Send(HapticEvent.TalismanPrepare(0.5f));
            TestRig rig = game.Impact(0.50, 9).HeldPress(0.58).Unused(0.90).Finish(1.0);

            // The silence between the pulses is real silence, not the ramp showing through.
            List<OutputCall> after = LateConfirmKit.DoublePulseOwnsTheMotorsAfter(rig, 0.90);
            ParryKit.Level(0.28f, 0.168f, after[3]);
        }

        [Fact]
        public void ConfirmedDuringTheGamesOwnVibration_ThePulsesStandAlone_AndItComesBack()
        {
            TestRig rig = new LateConfirmGame().Send(0.20, HapticEvent.NativeRumble(0.4f, 0.4f, 3f))
                .Impact(0.50, 9).HeldPress(0.58).Unused(0.90).Finish(1.0);

            // Waiting for the verdict takes nothing away from the game.
            Assert.Equal(EffectKind.Native.ToString(), rig.Effects("Native").First().Name);
            Assert.All(ParryKit.On(rig, 0.2, 0.90), c => ParryKit.Level(0.4f, 0.4f, c));
            List<OutputCall> after = LateConfirmKit.DoublePulseOwnsTheMotorsAfter(rig, 0.90);
            ParryKit.Level(0.4f, 0.4f, after[3]);
        }
    }

    // ====================================================================== the same impact reported twice (C3)

    public class LateConfirmDuplicateImpactTests
    {
        [Theory]
        [InlineData(0)]
        [InlineData(15)]
        [InlineData(29)]
        public void SameContactReportedTwice_IsOneCandidate(int againMs)
        {
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).Impact(0.50 + againMs / 1000.0, 9).HeldPress(0.58).Unused(0.90).Finish();

            Assert.Equal(new[] { "ok", "duplicate" }, LateConfirmKit.Impacts(rig));
            LateConfirmKit.OnlyDoublePulses(rig, 0.90);
        }

        [Fact]
        public void SameContactReportedAgain_WhileTheVerdictWaits_DoesNotCancelIt()
        {
            TestRig rig = new LateConfirmGame().Impact(0.50, 9).HeldPress(0.51).Impact(0.52, 9).Unused(0.90).Finish();

            Assert.Equal(new[] { "ok", "duplicate" }, LateConfirmKit.Impacts(rig));
            LateConfirmKit.OnlyDoublePulses(rig, 0.90);
        }

        [Theory]
        [InlineData(9, 40)]    // the same contact, after the duplicate window: a second hit
        [InlineData(0, 10)]    // no identity: cannot be recognised as the same one
        public void NotRecognisablyTheSameImpact_IsAmbiguous(long contact, int againMs)
        {
            TestRig rig = new LateConfirmGame().Impact(0.50, contact).Impact(0.50 + againMs / 1000.0, contact).HeldPress(0.58).Unused(0.90).Finish();

            Assert.Equal(new[] { "ok", "discarded: impacts too close together" }, LateConfirmKit.Impacts(rig));
            LateConfirmKit.NothingWasFelt(rig);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(5)]
        public void TwoContactsReportedTwice_Interleaved_AreTwoImpacts_AndAmbiguous(int stepMs)
        {
            double d = stepMs / 1000.0;
            TestRig rig = new LateConfirmGame().Impact(0.50, 1).Impact(0.50 + d, 2).Impact(0.50 + 2 * d, 1).Impact(0.50 + 3 * d, 2)
                .HeldPress(0.58).Unused(0.90).Finish();

            Assert.Equal(new[] { "ok", "discarded: impacts too close together", "duplicate", "duplicate" }, LateConfirmKit.Impacts(rig));
            LateConfirmKit.NothingWasFelt(rig);
        }

        [Fact]
        public void TwoContactsInterleaved_WithTheAmbiguityRuleOff_TheVerdictIsAboutTheLatestOne()
        {
            // A repeated report of the first contact must not take the place of the second one.
            TestRig rig = new LateConfirmGame(s => s.ParryLate.AmbiguityWindowMs = 0).Send(0.10, HapticEvent.Health(100f, 100f))
                .Send(0.50, HapticEvent.ParryableImpact(1, ParryKit.Clean), HapticEvent.ParryableImpact(2, ParryKit.Clean),
                            HapticEvent.ParryableImpact(1, ParryKit.Clean), HapticEvent.ParryableImpact(2, ParryKit.Clean))
                .HeldPress(0.58).Unused(0.70)
                .Send(0.74, HapticEvent.Damage(5f, 95f, 100f, 2), HapticEvent.Damage(5f, 90f, 100f, 1)).Finish();

            Assert.Equal(new[] { "ok", "ok", "duplicate", "duplicate" }, LateConfirmKit.Impacts(rig));
            Assert.Equal(1, LateConfirmKit.LateStarts(rig));
            Assert.Equal(new[] { LateConfirmKit.Absorbed, "ok" }, ParryKit.Statuses(rig, HapticEventKind.Damage));
        }
    }

    // ====================================================================== the double pulse fits its limit (C5)

    public class LateConfirmPulseFitTests
    {
        private static readonly int[] Pulses = { -3, 10, 25, 40, 80, 150, 200, 900 };
        private static readonly int[] Gaps = { 0, 20, 45, 80, 200, 400, 5000 };
        private static readonly int[] Limits = { 0, 50, 51, 60, 99, 100, 160, 161, 300, 450, 1500, 9000 };

        private static int Clamp(int v, int min, int max)
        {
            return Math.Min(Math.Max(v, min), max);
        }

        private static IEnumerable<(int Pulse, int Gap, int Limit, string What)> Grid()
        {
            foreach (int p in Pulses)
                foreach (int g in Gaps)
                    foreach (int m in Limits)
                        yield return (p, g, m, FormattableString.Invariant($"PulseMs={p} GapMs={g} MaxEffectMs={m}"));
        }

        private static HapticSettings Tuned(int pulse, int gap, int limit)
        {
            var s = Reference.Settings(x => x.MaxEffectMs = limit);
            s.ParryLate.PulseMs = pulse;
            s.ParryLate.GapMs = gap;
            s.Sanitize();
            return s;
        }

        [Fact]
        public void Sanitize_MakesTheWholeEffectFit_TheSilenceGivesWayFirst()
        {
            foreach (var (pulse, gap, limit, what) in Grid())
            {
                HapticSettings s = Tuned(pulse, gap, limit);
                LateParrySettings late = s.ParryLate;
                int p = Clamp(pulse, 10, 200);
                int g = Clamp(gap, 20, 400);
                int m = Clamp(limit, 50, 5000);

                Assert.True(s.MaxEffectMs == m, what);
                Assert.True(2 * late.PulseMs + late.GapMs <= m, what + ": does not fit");
                Assert.True(late.PulseMs >= 10 && late.GapMs >= 20, what + ": no longer two separate pulses");
                Assert.True(late.PulseMs <= p && late.GapMs <= g, what + ": something grew");
                if (2 * p + g <= m) Assert.True(late.PulseMs == p && late.GapMs == g, what + ": changed without need");
                // The silence keeps 40 ms (one frame at 25 fps) when it was asked that long and the limit allows it.
                int floor = Math.Min(g, Math.Min(40, m - 20));
                Assert.True(late.GapMs >= floor, what + ": silence too short to separate the pulses");
                if (late.PulseMs < p) Assert.True(late.GapMs == floor, what + ": pulses shortened before the silence");
                // Nothing is wasted: at most one millisecond of rounding is left over when it had to shrink.
                if (2 * p + g > m) Assert.True(m - (2 * late.PulseMs + late.GapMs) <= 1, what + ": shrunk more than needed");
            }
        }

        [Fact]
        public void Sanitize_Twice_ChangesNothingMore()
        {
            foreach (var (pulse, gap, limit, what) in Grid())
            {
                HapticSettings s = Tuned(pulse, gap, limit);
                int p = s.ParryLate.PulseMs, g = s.ParryLate.GapMs;
                s.Sanitize();
                Assert.True(p == s.ParryLate.PulseMs && g == s.ParryLate.GapMs, what);
            }
        }

        [Fact]
        public void PlayedThroughTheEngine_ItIsAlwaysTwoSeparatePulses_InsideTheLimit()
        {
            foreach (var (pulse, gap, limit, what) in Grid())
            {
                TestRig rig = new LateConfirmGame(s =>
                {
                    s.MaxEffectMs = limit;
                    s.ParryLate.PulseMs = pulse;
                    s.ParryLate.GapMs = gap;
                }).Impact(0.50, 9).HeldPress(0.58).Unused(0.70).Finish(1.2);

                var bursts = rig.RumbleBursts();
                Assert.True(bursts.Count == 2, what + ":\n" + ParryKit.Dump(rig));
                LateConfirmKit.OnlyDoublePulses(rig, 0.70);
                Assert.True(
                    bursts[1].End - bursts[0].Start <= rig.Settings.MaxEffectMs / 1000.0 + LateConfirmKit.Frame + LateConfirmKit.Slack,
                    what + ": longer than the limit");
            }
        }
    }

    // ====================================================================== LateParryDetector on its own

    public class LateConfirmDetectorTests
    {
        private static LateParryDetector WithPendingVerdict(LateParrySettings s, bool held)
        {
            var d = new LateParryDetector();
            d.OnImpact(1.00, 9, ParryKit.Clean, s);
            Assert.False(d.OnPress(1.08, s, held, out _, out _));
            Assert.True(d.HasPending);
            Assert.False(d.HasCandidate);
            Assert.Equal(LateConfirmKit.Waiting, d.LastDecision);
            return d;
        }

        [Fact]
        public void PendingVerdict_IsHandedOutOnce_WithTheImpactItIsAbout()
        {
            var d = WithPendingVerdict(new LateParrySettings(), true);

            Assert.False(d.TryConfirm(1.50, new LateParrySettings(), true, out _, out _));
            Assert.True(d.TryConfirm(1.51, new LateParrySettings(), false, out long contact, out double impact));
            Assert.Equal(9L, contact);
            Assert.Equal(1.00, impact);
            Assert.Equal("late", d.LastDecision);
            Assert.False(d.HasPending);
            Assert.False(d.TryConfirm(1.52, new LateParrySettings(), false, out contact, out impact));
            Assert.Equal(0L, contact);
        }

        [Fact]
        public void OnPressWithoutTheHeldArgument_MeansNotHeld()
        {
            var s = new LateParrySettings();
            var d = new LateParryDetector();
            d.OnImpact(1.00, 9, ParryKit.Clean, s);
            Assert.True(d.OnPress(1.08, s, out long contact, out double impact));
            Assert.Equal(9L, contact);
            Assert.Equal(1.00, impact);
            Assert.False(d.HasPending);
        }

        [Fact]
        public void DropStale_NeedsAHeldPressOlderThanTheLimit()
        {
            var s = new LateParrySettings { ConfirmMaxMs = 500 };
            var d = WithPendingVerdict(s, true);

            Assert.False(d.DropStale(1.57, s, true));
            Assert.True(d.HasPending);
            Assert.True(d.DropStale(1.59, s, true));
            Assert.False(d.HasPending);
            Assert.Equal(LateConfirmKit.DroppedByTime, d.LastDecision);
            Assert.False(d.DropStale(1.60, s, true));
            Assert.False(d.TryConfirm(1.60, new LateParrySettings(), false, out _, out _));
        }

        [Fact]
        public void CancelPending_SaysWhetherThereWasOne_AndKeepsACandidate()
        {
            var s = new LateParrySettings();
            var d = WithPendingVerdict(s, true);
            Assert.True(d.CancelPending());
            Assert.False(d.CancelPending());
            Assert.False(d.TryConfirm(5.0, new LateParrySettings(), false, out _, out _));

            d.OnImpact(6.0, 10, ParryKit.Clean, s);
            Assert.True(d.HasCandidate);
            Assert.False(d.CancelPending());
            Assert.True(d.HasCandidate);
        }

        [Fact]
        public void ParrySuccessAndReset_DropAPendingVerdict_WhileExpireLeavesIt()
        {
            var s = new LateParrySettings();
            var d = WithPendingVerdict(s, true);
            d.Expire(9.0, s);
            Assert.True(d.HasPending);
            d.OnParrySuccess();
            Assert.False(d.HasPending);
            Assert.Equal("discarded: a parry succeeded", d.LastDecision);

            d = WithPendingVerdict(s, true);
            d.Reset();
            Assert.False(d.HasPending);
            Assert.False(d.TryConfirm(9.0, new LateParrySettings(), false, out _, out _));
        }
    }

    // ====================================================================== the whole protocol, many orders

    public class LateConfirmModelTests
    {
        /// <summary>
        /// Long random strings of hits, presses and answers (fixed seeds), checked against the rule itself:
        /// a signal comes either at a press the game does not hold, or at the first tick at which a waiting press
        /// is no longer held and ConfirmMs has passed; never after a contradiction, never twice, never missing.
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(120)]
        public void RandomStrings_FollowTheRule_InBothDirections(int confirmMs)
        {
            int atPress = 0, atTick = 0, cancelled = 0, dropped = 0;
            for (int seed = 1; seed <= 120; seed++)
            {
                var random = new Random(seed);
                var rig = new TestRig();
                LateParrySettings late = rig.Settings.ParryLate;
                late.ConfirmMs = confirmMs;
                late.ConfirmMaxMs = 700;
                rig.Settings.Sanitize();
                string where = FormattableString.Invariant($"seed {seed}, ConfirmMs {confirmMs}, t=");

                bool held = false;
                double waitingSince = double.NaN;
                double impactAt = double.NegativeInfinity;
                long contact = 100;
                foreach ((double time, HapticEvent[] events) in RandomScript(random, () => ++contact))
                {
                    while (rig.Clock.Now + TestRig.Frame <= time) Step();
                    foreach (HapticEvent e in events)
                    {
                        int before = LateConfirmKit.LateStarts(rig);
                        if (e.Kind == HapticEventKind.ParryPressStatus) held = e.Arg == (int)PressStatus.Held;
                        rig.Send(e);
                        bool started = LateConfirmKit.LateStarts(rig) > before;
                        string status = rig.Log.Records[rig.Log.Records.Count - 1].Status ?? "";
                        if (started)
                        {
                            Assert.True(e.Kind == HapticEventKind.ParryPressed && !held && confirmMs == 0, where + Inv(rig.Clock.Now) + ": started by " + e.Kind);
                            atPress++;
                        }
                        if (e.Kind == HapticEventKind.ParryPressed)
                        {
                            if (status == LateConfirmKit.Waiting)
                            {
                                Assert.True(held || confirmMs > 0, where + Inv(rig.Clock.Now) + ": waits for nothing");
                                waitingSince = rig.Clock.Now;
                            }
                        }
                        else if ((Contradicts(e) || OtherDamage(e, rig.Clock.Now - impactAt)) && !double.IsNaN(waitingSince))
                        {
                            waitingSince = double.NaN;
                            cancelled++;
                        }
                        if (e.Kind == HapticEventKind.ParryableImpact) impactAt = rig.Clock.Now;
                    }
                }
                double end = rig.Clock.Now + 2.0;
                while (rig.Clock.Now < end) Step();
                Assert.False(rig.Output.IsRumbling);
                ParryKit.NoErrors(rig);

                void Step()
                {
                    int before = LateConfirmKit.LateStarts(rig);
                    rig.Clock.Advance(TestRig.Frame);
                    rig.Engine.Tick();
                    int started = LateConfirmKit.LateStarts(rig) - before;
                    double age = rig.Clock.Now - waitingSince;    // NaN when nothing waits: every comparison is false
                    bool overLimit = age > late.ConfirmMaxMs / 1000.0;
                    bool tooOld = held && overLimit;
                    bool expected = !held && age >= confirmMs / 1000.0;
                    // Released between the last tick inside the limit and this one: playing and dropping are both right.
                    bool either = expected && overLimit && started == 0;
                    Assert.True(either || started == (expected ? 1 : 0), where + Inv(rig.Clock.Now) + (expected ? ": missing" : ": unexpected"));
                    if (started > 0) atTick++;
                    if (tooOld) dropped++;
                    if (expected || tooOld) waitingSince = double.NaN;
                }
            }

            // The strings really went through every outcome.
            Assert.True(atTick > 50 && cancelled > 50 && dropped > 10, atPress + " " + atTick + " " + cancelled + " " + dropped);
            Assert.True(confirmMs > 0 ? atPress == 0 : atPress > 20);
        }

        private static string Inv(double v)
        {
            return v.ToString("0.0000", CultureInfo.InvariantCulture);
        }

        /// <summary>Damage well after the impact belongs to something else (every contact of the script is new).</summary>
        private static bool OtherDamage(HapticEvent e, double sinceImpact)
        {
            return e.Kind == HapticEventKind.Damage && sinceImpact > 0.05;
        }

        private static bool Contradicts(HapticEvent e)
        {
            switch (e.Kind)
            {
                case HapticEventKind.ParryPerfect:
                case HapticEventKind.ParryImprecise:
                case HapticEventKind.ParryableImpact:
                case HapticEventKind.Death:
                case HapticEventKind.Revive:
                case HapticEventKind.Suspend:
                    return true;
                case HapticEventKind.ParryPressStatus:
                    return e.Arg == (int)PressStatus.Used;
                default:
                    return false;
            }
        }

        /// <summary>Attempts about a second apart, each with an answer (or none) and sometimes something in between.</summary>
        private static List<(double Time, HapticEvent[] Events)> RandomScript(Random random, Func<long> newContact)
        {
            var script = new List<(double Time, HapticEvent[] Events)>();
            double t = 0.3;
            for (int i = 0; i < 12; i++)
            {
                double impact = t;
                double press = impact + 0.02 + random.NextDouble() * 0.15;
                double answer = press + 0.05 + random.NextDouble() * 0.9;
                bool held = random.Next(4) != 0;
                script.Add((impact, new[] { HapticEvent.ParryableImpact(newContact(), ParryKit.Clean) }));
                script.Add((press, held
                    ? new[] { LateConfirmKit.Status(PressStatus.Held), HapticEvent.ParryPressed() }
                    : new[] { HapticEvent.ParryPressed() }));

                double between = press + random.NextDouble() * (answer - press);
                switch (random.Next(9))
                {
                    case 0: script.Add((between, new[] { HapticEvent.ParryPerfect(newContact()) })); break;
                    case 1: script.Add((between, new[] { HapticEvent.ParryImprecise(newContact()) })); break;
                    case 2: script.Add((between, new[] { HapticEvent.ParryableImpact(newContact(), (ImpactFlags)random.Next(8)) })); break;
                    case 3: script.Add((between, new[] { HapticEvent.Suspend(SuspendReason.Paused), HapticEvent.Resume() })); break;
                    case 4: script.Add((between, new[] { HapticEvent.Death(), HapticEvent.Revive(100f, 100f) })); break;
                    case 5: script.Add((between, new[] { HapticEvent.Damage(5f, 95f, 100f, newContact()) })); break;
                }
                if (held) script.Add((answer, new[] { LateConfirmKit.Status(random.Next(4) == 0 ? PressStatus.Used : PressStatus.Unused) }));
                t = answer + 0.5 + random.NextDouble() * 0.4;
            }
            return script;
        }
    }

    // ====================================================================== log and replay

    public class LateConfirmReplayTests
    {
        private const double Frame = LateConfirmKit.Frame;
        private const double Slack = LateConfirmKit.Slack;

        /// <summary>One attempt for every way a verdict can end, about two seconds apart.</summary>
        private static TestRig Record(Action<HapticSettings>? tune = null)
        {
            return new LateConfirmGame(tune).Send(0.10, HapticEvent.Health(1000f, 1000f))
                // 1: dropped by the game unused -> played.
                .Send(0.50, HapticEvent.Damage(100f, 900f, 1000f, 1), HapticEvent.ParryableImpact(1, ParryKit.Clean))
                .HeldPress(0.58).Unused(1.08)
                // 2: used by the game.
                .Impact(2.50, 2).HeldPress(2.58).Used(2.80)
                // 3: a parry succeeds with it.
                .Impact(4.50, 3).HeldPress(4.58).Send(4.80, HapticEvent.ParryPerfect(4), LateConfirmKit.Status(PressStatus.Used))
                // 4: another hit connects; the press is dropped afterwards.
                .Impact(6.50, 5).HeldPress(6.58).Impact(6.90, 6).Unused(7.08)
                // 5: held for too long.
                .Impact(8.50, 7).HeldPress(8.58).Unused(10.00)
                // 6: not held at all -> said at once; its damage comes afterwards.
                .Impact(10.80, 8).Press(10.88).Send(10.92, HapticEvent.Damage(100f, 800f, 1000f, 8))
                // 7: a pause.
                .Impact(12.50, 9).HeldPress(12.58).Send(12.70, HapticEvent.Suspend(SuspendReason.Paused))
                .Send(12.90, HapticEvent.Resume(800f, 1000f)).Unused(13.08)
                // 8: dropped unused once more -> played.
                .Impact(14.50, 10).HeldPress(14.58).Unused(15.08).Finish(1.5);
        }

        private static List<string> Lines(TestRig rig)
        {
            return rig.Log.Records.Select(r => r.ToJson()).ToList();
        }

        private static string[] Decisions(IEnumerable<HapticLogRecord> log)
        {
            return log.Where(r => r.Type == HapticLogRecord.TypeEvent).Select(r => r.Name + ": " + r.Status).ToArray();
        }

        private static List<HapticLogRecord> Starts(IEnumerable<HapticLogRecord> log)
        {
            return log.Where(r => r.Type == HapticLogRecord.TypeEffect && r.Text == "start").ToList();
        }

        [Fact]
        public void RecordedSession_NamesEveryDecision()
        {
            TestRig live = Record();

            Assert.Equal(
                new[]
                {
                    LateConfirmKit.Confirmed, LateConfirmKit.CancelledByParry, LateConfirmKit.CancelledByImpact,
                    LateConfirmKit.DroppedByTime, LateConfirmKit.Confirmed,
                },
                LateConfirmKit.LateNotes(live.Log.Records));
            Assert.Equal(
                new[] { "Damage", "ParryLate", "ParryPerfect", "ParryLate", "ParryLate" },
                Starts(live.Log.Records).Select(r => r.Name).ToArray());
            Assert.Equal(1, LateConfirmKit.PressStatuses(live).Count(s => s == LateConfirmKit.UsedByTheGame));
            Assert.Equal(new[] { "ok", LateConfirmKit.Absorbed }, ParryKit.Statuses(live, HapticEventKind.Damage));
            ParryKit.NoErrors(live);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(200)]
        public void RecordedSession_ReplaysToTheSameDecisionsAndEffectStarts(int confirmMs)
        {
            Action<HapticSettings> tune = s => s.ParryLate.ConfirmMs = confirmMs;
            TestRig live = Record(tune);
            var settings = Reference.Settings();
            tune(settings);
            ReplayResult replay = HapticReplay.Run(Lines(live), settings);

            Assert.Equal(0, replay.LinesIgnored);
            Assert.Equal(live.Log.OfType(HapticLogRecord.TypeEvent).Count, replay.EventsReplayed);
            Assert.Equal(Decisions(live.Log.Records), Decisions(replay.Log));
            Assert.Equal(LateConfirmKit.LateNotes(live.Log.Records), LateConfirmKit.LateNotes(replay.Log));
            Assert.True(replay.EndedNeutral);

            List<HapticLogRecord> expected = Starts(live.Log.Records);
            List<HapticLogRecord> actual = Starts(replay.Log);
            Assert.Equal(expected.Select(r => r.Name).ToArray(), actual.Select(r => r.Name).ToArray());
            for (int i = 0; i < expected.Count; i++)
            {
                Assert.InRange(actual[i].T, expected[i].T - Frame - Slack, expected[i].T + Frame + Slack);
            }
            Assert.Equal(live.RumbleBursts().Count, ParryKit.Bursts(replay.Calls).Count);
        }

        [Fact]
        public void LogWithoutTheStatuses_ReplaysAsAnAdapterThatDoesNotReportThem()
        {
            // The same presses, from a game that says nothing about its buffer: every clean late press is said at once.
            List<string> lines = Lines(Record()).Where(l => !l.Contains("ParryPressStatus")).ToList();
            ReplayResult replay = HapticReplay.Run(lines, Reference.Settings());

            Assert.Empty(LateConfirmKit.LateNotes(replay.Log));
            Assert.DoesNotContain(replay.Log, r => r.Status == LateConfirmKit.Waiting);
            Assert.Equal(8, Starts(replay.Log).Count(r => r.Name == "ParryLate"));
        }

        [Theory]
        [InlineData(PressStatus.Held, "{\"t\":0.25,\"type\":\"event\",\"name\":\"ParryPressStatus\",\"status\":\"ok\"}")]
        [InlineData(PressStatus.Unused, "{\"t\":0.25,\"type\":\"event\",\"name\":\"ParryPressStatus\",\"status\":\"ok\",\"arg\":1}")]
        [InlineData(PressStatus.Used, "{\"t\":0.25,\"type\":\"event\",\"name\":\"ParryPressStatus\",\"status\":\"ok\",\"arg\":2}")]
        public void StatusEvent_SurvivesTheLogLine_OnAMachineWithADecimalComma(PressStatus status, string json)
        {
            CultureInfo before = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pt-BR");
                TestRig rig = new LateConfirmGame().Send(0.25, LateConfirmKit.Status(status)).Rig;
                HapticLogRecord written = Assert.Single(rig.Events("ParryPressStatus"));
                Assert.Equal(json, written.ToJson());

                Assert.True(HapticLogRecord.TryParse(json, out HapticLogRecord read));
                Assert.True(HapticReplay.TryToEvent(read, out HapticEvent e));
                Assert.Equal(LateConfirmKit.Status(status), e);
                Assert.Equal(0.25, read.T);
                Assert.Equal(json, read.ToJson());
            }
            finally
            {
                CultureInfo.CurrentCulture = before;
            }
        }

        [Fact]
        public void EventAndStatusNumbers_AreFixed_BecauseLogsHoldThem()
        {
            Assert.Equal(22, (int)HapticEventKind.ParryPressStatus);
            Assert.Equal(0, (int)PressStatus.Held);
            Assert.Equal(1, (int)PressStatus.Unused);
            Assert.Equal(2, (int)PressStatus.Used);

            HapticEvent e = HapticEvent.ParryPressStatus(PressStatus.Used).AsSimulated();
            Assert.Equal(HapticEventKind.ParryPressStatus, e.Kind);
            Assert.Equal(2, e.Arg);
            Assert.True(e.Simulated);
            Assert.Equal(0L, e.ContactId);
        }
    }
}
