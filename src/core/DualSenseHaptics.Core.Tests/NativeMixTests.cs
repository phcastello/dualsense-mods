using System;
using System.Collections.Generic;
using System.Linq;
using DualSenseHaptics.Core;
using Xunit;
using Sample = DualSenseHaptics.Core.Tests.LifecycleUtil.Sample;

namespace DualSenseHaptics.Core.Tests
{
    // The game's own rumble next to the effects of the mod.
    //
    // Two rules, and nothing in between:
    //  - the talisman preparation is a quiet ramp: while it plays, each motor gets the STRONGER of the ramp
    //    and the game's rumble. Never the sum;
    //  - every other effect of the mod replaces the game's rumble while it plays.
    // Whatever the game turns off stays off.
    //
    // Most tests play the same script several times (the ramp alone, the game alone, both) and compare the
    // motors tick by tick, so "stronger of the two" and "exactly as if the other were not there" are exact.

    /// <summary>
    /// A script on <see cref="TestRig"/> written in frames (120 per second). S[n] is what the motors were doing
    /// right after the tick of frame n; what is scheduled for frame n is submitted just before that tick.
    /// </summary>
    internal sealed class NativeMixScene
    {
        public readonly TestRig Rig = new TestRig();
        public readonly List<Sample> S = new List<Sample>();

        private readonly List<(int Frame, Action<TestRig> Do)> _script = new List<(int, Action<TestRig>)>();
        private readonly List<(int From, int To, float Progress)> _preparations = new List<(int, int, float)>();

        public NativeMixScene(Action<HapticSettings>? tune = null)
        {
            if (tune != null)
            {
                tune(Rig.Settings);
                Rig.Settings.Sanitize();
            }
            S.Add(new Sample(0.0, 0f, 0f));
            Rig.EveryFrame = _ => BeforeTick(S.Count);
        }

        public NativeMixScene At(int frame, params HapticEvent[] events)
        {
            foreach (HapticEvent e in events)
            {
                HapticEvent copy = e;
                _script.Add((frame, rig => rig.Send(copy)));
            }
            return this;
        }

        public NativeMixScene Do(int frame, Action<TestRig> action)
        {
            _script.Add((frame, action));
            return this;
        }

        /// <summary>The game reports "still preparing" on every frame in [from, to). Without a progress the ramp follows time.</summary>
        public NativeMixScene Prepare(int from, int to, float progress = -1f)
        {
            _preparations.Add((from, to, progress));
            return this;
        }

        public NativeMixScene RunTo(int frame)
        {
            while (S.Count <= frame)
            {
                Rig.Run(TestRig.Frame);
                S.Add(new Sample(Rig.Clock.Now, Rig.Output.Low, Rig.Output.High));
            }
            return this;
        }

        private void BeforeTick(int frame)
        {
            foreach (var p in _preparations)
            {
                if (frame >= p.From && frame < p.To) Rig.Send(HapticEvent.TalismanPrepare(p.Progress));
            }
            foreach (var step in _script)
            {
                if (step.Frame == frame) step.Do(Rig);
            }
        }

        /// <summary>What the log says about one effect: "start", "end: ...", in order.</summary>
        public string?[] Texts(string effect)
        {
            return Rig.Effects(effect).Select(r => r.Text).ToArray();
        }

        /// <summary>What the engine answered to every event of one kind, in order.</summary>
        public string?[] Statuses(string eventName)
        {
            return Rig.Events(eventName).Select(r => r.Status).ToArray();
        }

        /// <summary>Frame on which the log says the effect last ended.</summary>
        public int EndFrame(string effect)
        {
            HapticLogRecord end = Rig.Effects(effect).Last(r => r.Text != null && r.Text.StartsWith("end: ", StringComparison.Ordinal));
            return (int)Math.Round(end.T / TestRig.Frame);
        }
    }

    internal static class NativeMixUtil
    {
        public const double Frame = TestRig.Frame;

        /// <summary>A level no effect of the mod produces on both motors at once.</summary>
        public const float GameLow = 0.33f;
        public const float GameHigh = 0.44f;

        /// <summary>Every effect of the mod except the sustained one, as <see cref="LifecycleUtil.ModEvent"/> names them.</summary>
        public static readonly string[] Replacing = { "Death", "ParryLate", "ParryPerfect", "ParryImprecise", "TalismanDetonated", "Damage" };

        /// <summary>The ways a game turns its own rumble off.</summary>
        public static readonly string[] Stops = { "stop", "zero level", "zero duration" };

        public static HapticEvent Game(float seconds)
        {
            return HapticEvent.NativeRumble(GameLow, GameHigh, seconds);
        }

        public static string EffectName(string kind)
        {
            return kind == "TalismanDetonated" ? "TalismanDetonation" : kind;
        }

        public static HapticEvent Stop(string how)
        {
            switch (how)
            {
                case "stop": return HapticEvent.NativeRumbleStop();
                case "zero level": return HapticEvent.NativeRumble(0f, 0f, 1f);
                case "zero duration": return HapticEvent.NativeRumble(0.8f, 0.8f, 0f);
                default: throw new ArgumentException("unknown stop: " + how, "how");
            }
        }

        public static string StopText(string how)
        {
            return how == "stop" ? "end: stopped by the game" : "end: zero request";
        }

        /// <summary>The status logged for the stop itself.</summary>
        public static void StopWasAccepted(NativeMixScene scene, string how)
        {
            if (how == "stop") Assert.Equal("ok", scene.Statuses("NativeRumbleStop").Last());
            else Assert.Equal("zero request", scene.Statuses("NativeRumble").Last());
        }

        /// <summary>Default time-based ramp, n frames after it started, computed here and not by the engine.</summary>
        public static (double Low, double High) Ramp(int framesSinceStart)
        {
            double k = Math.Min(1.0, framesSinceStart * Frame / 1.2);
            double low = 0.06 + 0.44 * k;
            return (low, low * 0.6);
        }

        public static void Level(double low, double high, Sample actual, string what)
        {
            LifecycleUtil.Level(low, actual.Low, what + ", low motor at " + actual);
            LifecycleUtil.Level(high, actual.High, what + ", high motor at " + actual);
        }

        /// <summary>Frames [from, to]: the motors do exactly what they do in the reference.</summary>
        public static void Same(NativeMixScene expected, NativeMixScene actual, int from, int to, string what)
        {
            Assert.True(from <= to, "empty range: " + what);
            for (int n = from; n <= to; n++)
            {
                Sample e = expected.S[n], a = actual.S[n];
                Assert.True(e.Low == a.Low && e.High == a.High, what + ", frame " + LifecycleUtil.F(n) + ": expected " + e + " but was " + a);
            }
        }

        /// <summary>Frames [from, to]: each motor gets exactly the stronger of the two references, and never their sum.</summary>
        public static void StrongerOfTheTwo(NativeMixScene ramp, NativeMixScene game, NativeMixScene actual, int from, int to)
        {
            Assert.True(from <= to, "empty range");
            for (int n = from; n <= to; n++)
            {
                Sample r = ramp.S[n], g = game.S[n], a = actual.S[n];
                string where = "frame " + LifecycleUtil.F(n) + ", ramp " + r + ", game " + g + " but was " + a;
                Assert.True(a.Low == Math.Max(r.Low, g.Low), "low motor is not the stronger of the two: " + where);
                Assert.True(a.High == Math.Max(r.High, g.High), "high motor is not the stronger of the two: " + where);
                if (r.Low > 0f && g.Low > 0f) Assert.True(a.Low < r.Low + g.Low - 0.005f, "low motor added up: " + where);
                if (r.High > 0f && g.High > 0f) Assert.True(a.High < r.High + g.High - 0.005f, "high motor added up: " + where);
            }
        }

        public static void Silent(NativeMixScene scene, int from, int to, string what)
        {
            Assert.True(from <= to, "empty range: " + what);
            for (int n = from; n <= to; n++)
            {
                Assert.False(scene.S[n].On, what + ", frame " + LifecycleUtil.F(n) + ": expected silence but was " + scene.S[n]);
            }
        }

        /// <summary>One emitter: the controller never gets two rumble commands in the same tick.</summary>
        public static void OneCommandPerTick(NativeMixScene scene)
        {
            Assert.All(scene.Rig.Rumble.GroupBy(c => c.Time), g => Assert.Single(g));
        }

        public static void NoErrors(NativeMixScene scene)
        {
            Assert.DoesNotContain(scene.Rig.Log.Records, r => r.Type == HapticLogRecord.TypeError);
        }

        public static IEnumerable<object[]> Rows(IEnumerable<string> first, params object[] second)
        {
            foreach (string a in first)
            {
                foreach (object b in second) yield return new[] { a, b };
            }
        }
    }

    // =====================================================================================
    //  While the preparation plays: per motor, the stronger of the two.
    // =====================================================================================

    public class NativeMixPreparationTests
    {
        private const double Frame = NativeMixUtil.Frame;

        /// <param name="lead">Frames between the game's request and the first frame of the preparation.</param>
        /// <param name="lowWinner">Which of the two is the stronger one on the low motor: game, ramp, or first the game and then the ramp.</param>
        [Theory]
        [InlineData(0.90f, 0.80f, 30, "game", "game")]
        [InlineData(0.90f, 0.80f, 0, "game", "game")]       // both in the same frame
        [InlineData(1.00f, 1.00f, 5, "game", "game")]
        [InlineData(0.05f, 0.03f, 5, "ramp", "ramp")]
        [InlineData(0.90f, 0.02f, 5, "game", "ramp")]       // stronger on the low motor only
        [InlineData(0.02f, 0.90f, 30, "ramp", "game")]      // stronger on the high motor only
        [InlineData(0.60f, 0.00f, 30, "game", "ramp")]      // the game uses one motor
        [InlineData(0.00f, 0.60f, 5, "ramp", "game")]
        [InlineData(0.30f, 0.20f, 5, "game then ramp", "game then ramp")]
        public void EachMotor_GetsTheStrongerOfTheGameAndTheRamp_OnEveryTick(float low, float high, int lead, string lowWinner, string highWinner)
        {
            const int start = 40, last = 200;
            HapticEvent request = HapticEvent.NativeRumble(low, high, 5f);
            NativeMixScene ramp = new NativeMixScene().Prepare(start, last + 1).RunTo(last);
            NativeMixScene game = new NativeMixScene().At(start - lead, request).RunTo(last);
            NativeMixScene both = new NativeMixScene().Prepare(start, last + 1).At(start - lead, request).RunTo(last);

            NativeMixUtil.StrongerOfTheTwo(ramp, game, both, 0, last);

            // The same thing computed here from the default ramp, without any reference run.
            var winsLow = new List<string>();
            var winsHigh = new List<string>();
            for (int n = start; n <= last; n++)
            {
                (double rampLow, double rampHigh) = NativeMixUtil.Ramp(n - start);
                NativeMixUtil.Level(Math.Max(low, rampLow), Math.Max(high, rampHigh), both.S[n], "mix");
                if (Math.Abs(low - rampLow) > 0.02) winsLow.Add(low > rampLow ? "game" : "ramp");
                if (Math.Abs(high - rampHigh) > 0.02) winsHigh.Add(high > rampHigh ? "game" : "ramp");
            }
            Assert.Equal(lowWinner, string.Join(" then ", winsLow.Distinct()));
            Assert.Equal(highWinner, string.Join(" then ", winsHigh.Distinct()));

            NativeMixUtil.OneCommandPerTick(both);
            Assert.Equal(new[] { "ok" }, both.Statuses("NativeRumble"));
            Assert.Equal(new[] { "start" }, both.Texts("Native"));             // still playing: neither replaced nor restarted
            Assert.Equal(new[] { "start" }, both.Texts("TalismanPrepare"));
            Assert.Equal(EffectKind.TalismanPrepare, both.Rig.Engine.CurrentEffect);
        }

        [Theory]
        //          progress  game          expected
        [InlineData(0.0f, 0.80f, 0.60f, 0.80f, 0.60f)]
        [InlineData(0.0f, 0.01f, 0.01f, 0.06f, 0.04f)]
        [InlineData(0.5f, 0.10f, 0.50f, 0.28f, 0.50f)]
        [InlineData(0.5f, 0.40f, 0.05f, 0.40f, 0.17f)]
        [InlineData(1.0f, 0.20f, 0.10f, 0.50f, 0.30f)]
        [InlineData(1.0f, 0.80f, 0.10f, 0.80f, 0.30f)]
        [InlineData(1.0f, 0.20f, 0.60f, 0.50f, 0.60f)]
        [InlineData(1.0f, 0.50f, 0.30f, 0.50f, 0.30f)]       // the same level twice is still that level, not the double
        public void WithTheRealProgressOfTheGame_TheMixIsOneSteadyCommand(float progress, float low, float high, float expectedLow, float expectedHigh)
        {
            const int asked = 30;
            NativeMixScene scene = new NativeMixScene().Prepare(10, 81, progress).At(asked, HapticEvent.NativeRumble(low, high, 5f)).RunTo(80);

            for (int n = asked; n <= 80; n++) NativeMixUtil.Level(expectedLow, expectedHigh, scene.S[n], "mix");

            // Constant inputs: one command for the ramp, and one more only if the game's rumble changes something. Not one per frame.
            Sample before = scene.S[asked - 1], mix = scene.S[asked];
            int commands = before.Low == mix.Low && before.High == mix.High ? 1 : 2;
            Assert.Equal(commands, LifecycleUtil.OnCalls(scene.Rig).Count);
            Assert.Equal(new[] { "ok" }, scene.Statuses("NativeRumble"));
        }

        [Fact]
        public void AShortGameRumble_InTheMiddleOfTheRamp_IsFeltOverIt_AndTheRampKeepsItsOwnClock()
        {
            const int start = 10, asked = 70, last = 200;
            HapticEvent accent = HapticEvent.NativeRumble(0.7f, 0.1f, 0.1f);
            NativeMixScene ramp = new NativeMixScene().Prepare(start, last + 1).RunTo(last);
            NativeMixScene game = new NativeMixScene().At(asked, accent).RunTo(last);
            NativeMixScene both = new NativeMixScene().Prepare(start, last + 1).At(asked, accent).RunTo(last);

            NativeMixUtil.StrongerOfTheTwo(ramp, game, both, 0, last);
            int end = both.EndFrame("Native");
            Assert.InRange(end, asked + 12, asked + 13);                        // 100 ms
            NativeMixUtil.Same(ramp, both, start, asked - 1, "before the accent");
            NativeMixUtil.Same(ramp, both, end, last, "after the accent");
            for (int n = asked; n < end; n++) LifecycleUtil.Level(0.7, both.S[n].Low, "the accent");

            Assert.Equal(new[] { "start", "end: finished" }, both.Texts("Native"));
            Assert.Equal(new[] { "start" }, both.Texts("TalismanPrepare"));
            Assert.Single(both.Rig.RumbleBursts());
        }

        [Fact]
        public void ALaterRequestDuringTheRamp_ReplacesTheEarlierOne_TheTwoAreNotCombined()
        {
            const int start = 10, first = 30, second = 60, last = 200;
            HapticEvent strong = HapticEvent.NativeRumble(0.9f, 0.9f, 5f), weak = HapticEvent.NativeRumble(0.1f, 0.6f, 0.5f);
            NativeMixScene ramp = new NativeMixScene().Prepare(start, last + 1).RunTo(last);
            NativeMixScene weakAlone = new NativeMixScene().At(second, weak).RunTo(last);
            NativeMixScene both = new NativeMixScene().Prepare(start, last + 1).At(first, strong).At(second, weak).RunTo(last);

            for (int n = first; n < second; n++) NativeMixUtil.Level(0.9, 0.9, both.S[n], "first request");
            // The five strong seconds are gone for good, also once the second, shorter request is over.
            NativeMixUtil.StrongerOfTheTwo(ramp, weakAlone, both, second, last);
            int end = both.EndFrame("Native");
            Assert.InRange(end, second + 60, second + 61);
            NativeMixUtil.Same(ramp, both, end, last, "after both requests");
            Assert.Equal(new[] { "ok", "ok" }, both.Statuses("NativeRumble"));
        }

        [Theory]
        //          master  ceiling gameIntensity  game          expected       (the ramp is at its end: 0.50 / 0.30 before scaling)
        [InlineData(1.0f, 0.90f, 1.0f, 0.80f, 0.10f, 0.80f, 0.30f)]
        [InlineData(2.0f, 0.40f, 1.0f, 0.70f, 0.20f, 0.70f, 0.40f)]     // the ceiling cuts the ramp, not the game
        [InlineData(2.0f, 0.40f, 0.5f, 0.70f, 0.20f, 0.40f, 0.40f)]     // the game at half: the ramp, at its ceiling, is stronger
        [InlineData(0.5f, 0.90f, 0.5f, 0.60f, 0.20f, 0.30f, 0.15f)]
        [InlineData(1.0f, 0.20f, 1.0f, 0.10f, 0.10f, 0.20f, 0.20f)]
        [InlineData(0.0f, 0.90f, 1.0f, 0.60f, 0.20f, 0.60f, 0.20f)]     // the mod turned down to nothing: the game alone
        [InlineData(1.0f, 0.00f, 1.0f, 0.60f, 0.20f, 0.60f, 0.20f)]
        [InlineData(1.0f, 0.90f, 0.0f, 1.00f, 1.00f, 0.50f, 0.30f)]     // the game turned down to nothing: the ramp alone
        [InlineData(2.0f, 1.00f, 1.0f, 1.00f, 1.00f, 1.00f, 1.00f)]     // both at full: full, not more
        public void MasterAndCeilingScaleOnlyTheRamp_NativeIntensityScalesOnlyTheGame(
            float master, float ceiling, float gameIntensity, float low, float high, float expectedLow, float expectedHigh)
        {
            Action<HapticSettings> tune = s =>
            {
                s.MasterIntensity = master;
                s.MaxRumble = ceiling;
                s.Native.Intensity = gameIntensity;
            };
            const int asked = 30, end = 80;
            NativeMixScene scene = new NativeMixScene(tune).Prepare(10, end + 1, 1f).At(asked, HapticEvent.NativeRumble(low, high, 5f)).RunTo(end);

            for (int n = 10; n < asked; n++)
            {
                NativeMixUtil.Level(Math.Min(0.5 * master, ceiling), Math.Min(0.3 * master, ceiling), scene.S[n], "ramp alone");
            }
            for (int n = asked; n <= end; n++) NativeMixUtil.Level(expectedLow, expectedHigh, scene.S[n], "mix");
        }

        /// <summary>
        /// Random play against an independent model of the rule: the last request of the game counts until it ends
        /// or is stopped, the preparation counts while it is reported, and each motor gets the stronger one.
        /// Requests in the 150 ms after a preparation are left out: see the suspected bug in NativeMixPreparationEndTests.
        /// </summary>
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        public void RandomRequestsStopsAndPreparations_AlwaysTheStrongerOfTheTwo(int seed)
        {
            var random = new Random(seed);
            var rig = new TestRig();
            double gameLow = 0, gameHigh = 0, progress = 0;
            int gameEnds = 0, preparingLeft = 0, quietUntil = 0, together = 0, gameOnly = 0, rampOnly = 0;

            for (int n = 1; n <= 3000; n++)
            {
                rig.Clock.Advance(Frame);
                bool ramp = false;
                if (preparingLeft == 0 && random.NextDouble() < 0.02) preparingLeft = random.Next(20, 200);
                if (preparingLeft > 0)
                {
                    preparingLeft--;
                    if (preparingLeft == 0)
                    {
                        rig.Send(HapticEvent.TalismanCancelled());
                        quietUntil = n + 19;
                    }
                    else
                    {
                        ramp = true;
                        progress = random.Next(0, 101) / 100.0;                // jumps around on purpose
                        rig.Send(HapticEvent.TalismanPrepare((float)progress));
                    }
                }

                double dice = random.NextDouble();
                if (dice < 0.03)
                {
                    rig.Send(NativeMixUtil.Stop(NativeMixUtil.Stops[random.Next(3)]));
                    gameEnds = 0;
                }
                else if (dice < 0.10 && n >= quietUntil)
                {
                    int frames = random.Next(3, 80);
                    gameLow = random.Next(0, 101) / 100.0;
                    gameHigh = random.Next(1, 101) / 100.0;
                    gameEnds = n + frames;                                     // still on at its last half frame
                    rig.Send(HapticEvent.NativeRumble((float)gameLow, (float)gameHigh, (float)((frames - 0.5) * Frame)));
                    Assert.Equal("ok", rig.Events("NativeRumble").Last().Status);
                }

                rig.Engine.Tick();
                bool game = n < gameEnds;
                double rampLow = ramp ? 0.06 + 0.44 * progress : 0.0;
                double low = Math.Max(rampLow, game ? gameLow : 0.0);
                double high = Math.Max(rampLow * 0.6, game ? gameHigh : 0.0);
                NativeMixUtil.Level(low, high, new Sample(rig.Clock.Now, rig.Output.Low, rig.Output.High), "seed " + LifecycleUtil.F(seed) + ", frame " + LifecycleUtil.F(n));
                Assert.Equal(ramp ? EffectKind.TalismanPrepare : game ? EffectKind.Native : EffectKind.None, rig.Engine.CurrentEffect);
                if (ramp && game) together++;
                else if (game) gameOnly++;
                else if (ramp) rampOnly++;
            }

            Assert.True(together > 100 && gameOnly > 100 && rampOnly > 100, "the random play must visit every combination");
            Assert.DoesNotContain(rig.Log.Records, r => r.Type == HapticLogRecord.TypeError);
        }
    }

    // =====================================================================================
    //  One of the two ends: the other goes on as if it had always been alone.
    // =====================================================================================

    public class NativeMixPreparationEndTests
    {
        [Theory]
        [InlineData(0.9f, 0.8f, 0.10)]
        [InlineData(0.9f, 0.8f, 0.60)]
        [InlineData(0.3f, 0.0f, 0.30)]
        [InlineData(0.05f, 0.03f, 0.60)]
        public void WhenTheGamesRumbleEnds_TheRampGoesOnAlone_WithoutAGapOrARestart(float low, float high, double seconds)
        {
            const int start = 10, asked = 40, last = 200;
            HapticEvent request = HapticEvent.NativeRumble(low, high, (float)seconds);
            NativeMixScene ramp = new NativeMixScene().Prepare(start, last + 1).RunTo(last);
            NativeMixScene game = new NativeMixScene().At(asked, request).RunTo(last);
            NativeMixScene both = new NativeMixScene().Prepare(start, last + 1).At(asked, request).RunTo(last);

            int end = both.EndFrame("Native");
            Assert.InRange(end, asked + (int)Math.Round(seconds * 120), asked + (int)Math.Round(seconds * 120) + 1);
            NativeMixUtil.StrongerOfTheTwo(ramp, game, both, asked, end - 1);
            NativeMixUtil.Same(ramp, both, end, last, "ramp alone after the game's rumble");
            for (int n = start; n <= last; n++) Assert.True(both.S[n].On, "gap at " + both.S[n]);
            Assert.Single(both.Rig.RumbleBursts());
            Assert.Equal(new[] { "start" }, both.Texts("TalismanPrepare"));
            Assert.Equal(new[] { "start", "end: finished" }, both.Texts("Native"));
        }

        [Theory]
        [InlineData("cancelled", "end: cancelled")]
        [InlineData("stale", "end: interrupted (no longer reported)")]
        [InlineData("time limit", "end: time limit")]
        public void WhenThePreparationEnds_TheGamesRumbleGoesOnAlone_ForItsRemainingTimeOnly(string how, string expectedText)
        {
            const int asked = 20, start = 40, last = 420;
            Action<HapticSettings> tune = s => { if (how == "time limit") s.Talisman.PrepareMaxMs = 500; };
            int fedUntil = how == "time limit" ? 160 : 100;
            HapticEvent request = HapticEvent.NativeRumble(0.10f, 0.44f, 2f);   // the ramp is stronger on the low motor, the game on the high one
            Func<bool, bool, NativeMixScene> play = (withRamp, withGame) =>
            {
                var scene = new NativeMixScene(tune);
                if (withRamp) scene.Prepare(start, fedUntil);
                if (withRamp && how == "cancelled") scene.At(fedUntil, HapticEvent.TalismanCancelled());
                if (withGame) scene.At(asked, request);
                return scene.RunTo(last);
            };
            NativeMixScene ramp = play(true, false), game = play(false, true), both = play(true, true);

            Assert.Equal(new[] { "start", expectedText }, both.Texts("TalismanPrepare"));
            int end = both.EndFrame("TalismanPrepare");
            int expectedEnd = how == "cancelled" ? fedUntil
                : how == "stale" ? fedUntil - 1 + 42                         // 350 ms after the last report
                : start + 60;                                                // 500 ms after the first one
            Assert.InRange(end, expectedEnd, expectedEnd + 1);

            NativeMixUtil.StrongerOfTheTwo(ramp, game, both, 0, last);
            Assert.True(both.S[end - 1].Low > 0.2f, "the ramp was on the low motor until its end: " + both.S[end - 1]);
            NativeMixUtil.Same(game, both, end, last, "the game alone after the preparation");
            NativeMixUtil.Level(0.10, 0.44, both.S[end], "first tick after the preparation");

            // The remaining time of the request, not a new two seconds.
            int gameEnd = both.EndFrame("Native");
            Assert.InRange(gameEnd, asked + 240, asked + 241);
            NativeMixUtil.Silent(both, gameEnd, last, "after the game's rumble");
            Assert.Equal(new[] { "start", "end: finished" }, both.Texts("Native"));
            Assert.Single(both.Rig.RumbleBursts());
            Assert.Equal(EffectKind.None, both.Rig.Engine.CurrentEffect);
            if (how == "time limit") Assert.Equal("preparation timed out", both.Statuses("TalismanPrepare").Last());
        }

        [Fact]
        public void PreparationCancelled_AfterTheGamesRumbleWasOver_LeavesSilence()
        {
            NativeMixScene scene = new NativeMixScene()
                .At(20, HapticEvent.NativeRumble(0.9f, 0.9f, 0.3f))
                .Prepare(30, 120)
                .At(120, HapticEvent.TalismanCancelled())
                .RunTo(300);

            Assert.True(scene.S[119].On);
            NativeMixUtil.Silent(scene, 120, 300, "after the cancelled preparation");
            Assert.Equal(new[] { "start", "end: finished" }, scene.Texts("Native"));
        }

        [Fact]
        public void PreparationCancelledAndGameRumbleStopped_InTheSameFrame_SilenceOnThatTick()
        {
            NativeMixScene scene = new NativeMixScene()
                .At(20, NativeMixUtil.Game(5f))
                .Prepare(30, 80)
                .At(80, HapticEvent.NativeRumbleStop(), HapticEvent.TalismanCancelled())
                .RunTo(300);

            Assert.True(scene.S[79].On);
            NativeMixUtil.Silent(scene, 80, 300, "after both ended");
        }

        [Fact]
        public void AGameRequest_SomeTimeAfterThePreparationEnded_IsPlayed()
        {
            const int cancelled = 80, asked = cancelled + 20;                    // 167 ms: past SuppressAfterMs
            HapticEvent request = NativeMixUtil.Game(0.5f);
            NativeMixScene game = new NativeMixScene().At(asked, request).RunTo(300);
            NativeMixScene scene = new NativeMixScene().Prepare(10, cancelled).At(cancelled, HapticEvent.TalismanCancelled()).At(asked, request).RunTo(300);

            Assert.Equal(new[] { "ok" }, scene.Statuses("NativeRumble"));
            NativeMixUtil.Same(game, scene, cancelled, 300, "the game alone");
        }

        [Fact]
        public void AGameRequest_RightAfterThePreparationEnded_IsPlayed()
        {
            // One frame before the cancellation the same request is played and goes on alone afterwards.
            const int cancelled = 80;
            HapticEvent request = NativeMixUtil.Game(0.5f);
            foreach (int asked in new[] { cancelled - 1, cancelled + 1, cancelled + 6 })
            {
                NativeMixScene game = new NativeMixScene().At(asked, request).RunTo(300);
                NativeMixScene scene = new NativeMixScene().Prepare(10, cancelled).At(cancelled, HapticEvent.TalismanCancelled()).At(asked, request).RunTo(300);

                Assert.Equal(new[] { "ok" }, scene.Statuses("NativeRumble"));
                NativeMixUtil.Same(game, scene, cancelled, 300, "nothing of the mod plays any more: the game alone");
            }
        }
    }

    // =====================================================================================
    //  The detonation ends the mix.
    // =====================================================================================

    public class NativeMixDetonationTests
    {
        private const int Start = 10, Boom = 100, Last = 420;

        [Fact]
        public void Detonation_OverRampAndGame_IsFeltAlone_ThenOnlyTheGamesRumbleContinues_UntilItsOwnEnd()
        {
            const int asked = 40;                                                // 500 ms before the detonation: not the same event
            HapticEvent request = HapticEvent.NativeRumble(1f, 1f, 2f);          // stronger than the detonation: it must still give way
            NativeMixScene game = new NativeMixScene().At(asked, request).RunTo(Last);
            NativeMixScene boom = new NativeMixScene().Prepare(Start, Boom).At(Boom, HapticEvent.TalismanDetonated()).RunTo(Last);
            NativeMixScene all = new NativeMixScene().Prepare(Start, Boom).At(asked, request).At(Boom, HapticEvent.TalismanDetonated()).RunTo(Last);

            NativeMixUtil.Level(1.0, 1.0, all.S[Boom - 1], "before the detonation");
            NativeMixUtil.Level(0.90, 0.75, all.S[Boom], "first tick of the detonation, alone");
            int end = all.EndFrame("TalismanDetonation");
            Assert.InRange(end, Boom + 19, Boom + 20);                           // 160 ms
            NativeMixUtil.Same(boom, all, Boom, end - 1, "the detonation alone");
            NativeMixUtil.Same(game, all, end, Last, "the game alone after it");

            int gameEnd = all.EndFrame("Native");
            Assert.InRange(gameEnd, asked + 240, asked + 241);
            NativeMixUtil.Silent(all, gameEnd, Last, "after everything");
            Assert.Equal(new[] { "start", "end: finished" }, all.Texts("Native"));
            Assert.Equal(new[] { "start", "replaced by TalismanDetonation" }, all.Texts("TalismanPrepare"));
            Assert.Equal(new[] { "start", "end: finished" }, all.Texts("TalismanDetonation"));
            NativeMixUtil.OneCommandPerTick(all);
        }

        [Theory]
        [InlineData(0, true)]
        [InlineData(6, true)]
        [InlineData(14, true)]       // 117 ms before: the game's rumble for the same event
        [InlineData(15, false)]      // 125 ms before: something else
        [InlineData(60, false)]
        public void GamesRumble_StartedJustBeforeTheDetonation_BelongsToIt_AndDoesNotComeBack(int lead, bool replaced)
        {
            HapticEvent request = NativeMixUtil.Game(2f);
            NativeMixScene game = new NativeMixScene().At(Boom - lead, request).RunTo(Last);
            NativeMixScene boom = new NativeMixScene().Prepare(Start, Boom).At(Boom, HapticEvent.TalismanDetonated()).RunTo(Last);
            NativeMixScene all = new NativeMixScene().Prepare(Start, Boom).At(Boom - lead, request).At(Boom, HapticEvent.TalismanDetonated()).RunTo(Last);

            int end = all.EndFrame("TalismanDetonation");
            NativeMixUtil.Same(boom, all, Boom, end - 1, "the detonation alone");
            if (replaced)
            {
                NativeMixUtil.Silent(all, end, Last, "after the detonation");
                Assert.Equal(new[] { "start", "end: replaced by TalismanDetonation" }, all.Texts("Native"));
            }
            else
            {
                NativeMixUtil.Same(game, all, end, Last, "the game alone after the detonation");
                Assert.Equal(new[] { "start", "end: finished" }, all.Texts("Native"));
            }
        }

        [Fact]
        public void GamesRumble_RunningOutUnderTheDetonation_LeavesSilenceAfterIt()
        {
            NativeMixScene boom = new NativeMixScene().Prepare(Start, Boom).At(Boom, HapticEvent.TalismanDetonated()).RunTo(Last);
            NativeMixScene all = new NativeMixScene().Prepare(Start, Boom)
                .At(Boom - 30, NativeMixUtil.Game(0.3f))                         // ends 50 ms into the detonation
                .At(Boom, HapticEvent.TalismanDetonated())
                .RunTo(Last);

            NativeMixUtil.Same(boom, all, Boom, Last, "the detonation alone, then silence");
            Assert.Equal(new[] { "start", "end: finished" }, all.Texts("Native"));
        }

        [Fact]
        public void CurrentEffect_NamesOneEffectAtATime()
        {
            var seen = new List<EffectKind>();
            Action<TestRig> note = rig => seen.Add(rig.Engine.CurrentEffect);
            new NativeMixScene()
                .Do(1, note)
                .At(2, NativeMixUtil.Game(3f)).Do(20, note)
                .Prepare(30, 80).Do(60, note)
                .At(80, HapticEvent.TalismanDetonated()).Do(85, note)
                .Do(120, note)
                .At(130, HapticEvent.NativeRumbleStop()).Do(131, note)
                .RunTo(140);

            Assert.Equal(new[] { EffectKind.None, EffectKind.Native, EffectKind.TalismanPrepare, EffectKind.TalismanDetonation, EffectKind.Native, EffectKind.None }, seen);
        }
    }

    // =====================================================================================
    //  Every other effect of the mod replaces the game's rumble, also with the ramp underneath.
    // =====================================================================================

    public class NativeMixReplaceTests
    {
        private const int Start = 10, Hit = 100, Last = 420;

        public static IEnumerable<object[]> KindsAndAge()
        {
            return NativeMixUtil.Rows(NativeMixUtil.Replacing, true, false);
        }

        public static IEnumerable<object[]> Kinds()
        {
            return NativeMixUtil.Replacing.Select(k => new object[] { k });
        }

        /// <summary>The detonation ends the preparation in the game too: it is not reported from then on.</summary>
        private static int FedUntil(string kind)
        {
            return kind == "TalismanDetonated" ? Hit : Last + 1;
        }

        [Theory]
        [MemberData(nameof(KindsAndAge))]
        public void AnyOtherEffect_OverTheMix_IsFeltAlone_ThenWhatIsLeftContinues(string kind, bool gameStartedJustBefore)
        {
            int asked = gameStartedJustBefore ? Hit - 6 : Hit - 30;              // 50 ms (same event) or 250 ms (not) before
            HapticEvent request = NativeMixUtil.Game(2f), effect = LifecycleUtil.ModEvent(kind);
            NativeMixScene alone = new NativeMixScene().At(Hit, effect).RunTo(Last);
            NativeMixScene ramp = new NativeMixScene().Prepare(Start, FedUntil(kind)).RunTo(Last);
            NativeMixScene game = new NativeMixScene().At(asked, request).RunTo(Last);
            NativeMixScene all = new NativeMixScene().Prepare(Start, FedUntil(kind)).At(asked, request).At(Hit, effect).RunTo(Last);

            NativeMixUtil.StrongerOfTheTwo(ramp, game, all, 0, Hit - 1);
            string name = NativeMixUtil.EffectName(kind);
            int end = all.EndFrame(name);
            Assert.InRange((end - Hit) * NativeMixUtil.Frame, LifecycleUtil.ModSeconds(kind, all.Rig.Settings) - NativeMixUtil.Frame, LifecycleUtil.ModSeconds(kind, all.Rig.Settings) + NativeMixUtil.Frame);

            // Weaker or stronger than the game's rumble, silences included: only the effect is on the motors.
            NativeMixUtil.Same(alone, all, Hit, end - 1, kind + " alone");

            bool gameGoesOn = !gameStartedJustBefore && kind != "Death";
            if (kind == "Death" || (kind == "TalismanDetonated" && !gameGoesOn)) NativeMixUtil.Silent(all, end, Last, "after " + kind);
            else if (kind == "TalismanDetonated") NativeMixUtil.Same(game, all, end, Last, "the game alone after " + kind);
            else if (gameGoesOn) NativeMixUtil.StrongerOfTheTwo(ramp, game, all, end, Last);
            else NativeMixUtil.Same(ramp, all, end, Last, "the ramp alone after " + kind);

            string expectedEnd = kind == "Death" ? "end: death" : gameGoesOn ? "end: finished" : "end: replaced by " + name;
            Assert.Equal(new[] { "start", expectedEnd }, all.Texts("Native"));
            NativeMixUtil.OneCommandPerTick(all);
            NativeMixUtil.NoErrors(all);
        }

        [Theory]
        [MemberData(nameof(Kinds))]
        public void AGameRequest_DuringAnyOtherEffect_IsDropped_AlsoWithTheRampUnderneath(string kind)
        {
            HapticEvent effect = LifecycleUtil.ModEvent(kind);
            NativeMixScene without = new NativeMixScene().Prepare(Start, FedUntil(kind)).At(Hit, effect).RunTo(Last);
            NativeMixScene all = new NativeMixScene().Prepare(Start, FedUntil(kind)).At(Hit, effect).At(Hit + 3, HapticEvent.NativeRumble(1f, 1f, 1f)).RunTo(Last);

            NativeMixUtil.Same(without, all, 0, Last, "as if the game had asked for nothing");
            Assert.Equal(new[] { "replaced by " + NativeMixUtil.EffectName(kind) }, all.Statuses("NativeRumble"));
            Assert.Empty(all.Texts("Native"));
        }

        [Theory]
        [MemberData(nameof(Kinds))]
        public void AGameRequest_AfterAnyOtherEffect_IsSuppressedForSuppressAfterMs_ThenPlayed(string kind)
        {
            HapticEvent effect = LifecycleUtil.ModEvent(kind);
            NativeMixScene without = new NativeMixScene().Prepare(Start, FedUntil(kind)).At(Hit, effect).RunTo(Last);
            int end = without.EndFrame(NativeMixUtil.EffectName(kind));

            foreach (int after in new[] { 1, 17 })                               // 8 ms and 142 ms
            {
                NativeMixScene early = new NativeMixScene().Prepare(Start, FedUntil(kind)).At(Hit, effect).At(end + after, NativeMixUtil.Game(1f)).RunTo(Last);
                Assert.Equal(new[] { "suppressed after a mod effect" }, early.Statuses("NativeRumble"));
                NativeMixUtil.Same(without, early, 0, Last, "as if the game had asked for nothing");
                Assert.Empty(early.Texts("Native"));
            }

            const int past = 19;                                                 // 158 ms
            NativeMixScene game = new NativeMixScene().At(end + past, NativeMixUtil.Game(0.5f)).RunTo(Last);
            NativeMixScene late = new NativeMixScene().Prepare(Start, FedUntil(kind)).At(Hit, effect).At(end + past, NativeMixUtil.Game(0.5f)).RunTo(Last);
            Assert.Equal(new[] { "ok" }, late.Statuses("NativeRumble"));
            NativeMixUtil.StrongerOfTheTwo(without, game, late, 0, Last);
            Assert.Equal(new[] { "start", "end: finished" }, late.Texts("Native"));
        }

        [Fact]
        public void AGameRequest_BetweenTheEndOfAnEffectAndTheNextTick_IsSuppressedToo()
        {
            // The 45 ms pulse is over by the clock at frame 106 (50 ms), but no tick has said so yet: hooks of the
            // game run before the tick of their frame.
            NativeMixScene without = new NativeMixScene().At(Hit, HapticEvent.ParryPerfect(1)).RunTo(Last);
            int end = without.EndFrame("ParryPerfect");
            NativeMixScene all = new NativeMixScene().At(Hit, HapticEvent.ParryPerfect(1)).At(end, NativeMixUtil.Game(1f)).RunTo(Last);

            Assert.Equal(new[] { "suppressed after a mod effect" }, all.Statuses("NativeRumble"));
            NativeMixUtil.Same(without, all, 0, Last, "one short, dry pulse and nothing glued to it");
        }

        [Fact]
        public void ANewerGameRequest_DroppedDuringAnEffect_DoesNotBringTheOlderRumbleBack()
        {
            // The game replaced its five weak seconds by a short strong rumble while the impact played.
            NativeMixScene all = new NativeMixScene()
                .At(20, NativeMixUtil.Game(5f))
                .At(Hit, HapticEvent.Damage(30f, 70f, 100f, 1))
                .At(Hit + 3, HapticEvent.NativeRumble(1f, 1f, 0.1f))
                .RunTo(Last);

            Assert.Equal(new[] { "ok", "replaced by Damage" }, all.Statuses("NativeRumble"));
            int end = all.EndFrame("Damage");
            for (int n = end; n <= Last; n++)
            {
                Assert.False(Math.Abs(all.S[n].Low - NativeMixUtil.GameLow) < 0.004f, "the replaced request came back at " + all.S[n]);
            }
        }

        [Fact]
        public void ANewerGameRequest_SuppressedAfterAnEffect_DoesNotLeaveTheOlderRumblePlaying()
        {
            const int asked = Hit + 12;                                          // 50 ms after the end of the pulse
            NativeMixScene all = new NativeMixScene()
                .At(20, NativeMixUtil.Game(5f))
                .At(Hit, HapticEvent.ParryPerfect(1))
                .At(asked, HapticEvent.NativeRumble(0.1f, 0.1f, 0.1f))           // the game turns its rumble down
                .RunTo(Last);

            for (int n = asked; n <= Last; n++)
            {
                Assert.False(Math.Abs(all.S[n].Low - NativeMixUtil.GameLow) < 0.004f, "the level the game replaced is still playing at " + all.S[n]);
            }
        }

        [Theory]
        [InlineData(120, 14, true)]
        [InlineData(120, 15, false)]
        [InlineData(0, 0, true)]          // the same instant is always the same event
        [InlineData(0, 1, false)]
        [InlineData(500, 59, true)]
        [InlineData(500, 61, false)]
        public void ReplaceWindowMs_DecidesWhichGameRumbleBelongsToTheEffect(int windowMs, int lead, bool replaced)
        {
            NativeMixScene all = new NativeMixScene(s => s.Native.ReplaceWindowMs = windowMs)
                .At(Hit - lead, NativeMixUtil.Game(2f))
                .At(Hit, HapticEvent.Damage(30f, 70f, 100f, 1))
                .RunTo(Last);

            int end = all.EndFrame("Damage");
            if (replaced) NativeMixUtil.Silent(all, end, Last, "after the impact");
            else NativeMixUtil.Level(NativeMixUtil.GameLow, NativeMixUtil.GameHigh, all.S[end], "the game again after the impact");
            Assert.Equal(new[] { "start", replaced ? "end: replaced by Damage" : "end: finished" }, all.Texts("Native"));
        }

        [Theory]
        [InlineData("Death")]
        [InlineData("ParryLate")]
        [InlineData("ParryPerfect")]
        [InlineData("ParryImprecise")]
        [InlineData("TalismanDetonated")]
        [InlineData("TalismanPrepare")]
        [InlineData("Damage")]
        public void AnEffectThatIsSwitchedOff_LeavesTheGamesRumbleExactlyAsItWas(string kind)
        {
            Action<HapticSettings> off = s =>
            {
                s.Death.Enabled = false;
                s.ParryLate.Enabled = false;
                s.ParryPerfect.Enabled = false;
                s.ParryImprecise.Enabled = false;
                s.Talisman.Enabled = false;
                s.Damage.Enabled = false;
            };
            HapticEvent first = NativeMixUtil.Game(1f), second = HapticEvent.NativeRumble(0.8f, 0.6f, 1f);
            NativeMixScene game = new NativeMixScene(off).At(Hit - 3, first).At(Hit + 6, second).RunTo(Last);
            NativeMixScene all = new NativeMixScene(off).At(Hit - 3, first).At(Hit, LifecycleUtil.ModEvent(kind)).At(Hit + 6, second).RunTo(Last);

            NativeMixUtil.Same(game, all, 0, Last, "the game alone");
            Assert.Contains(all.S, s => s.Low == 0.8f);
            Assert.Equal(new[] { "disabled" }, all.Statuses(kind));
            Assert.Equal(new[] { "ok", "ok" }, all.Statuses("NativeRumble"));
            Assert.Empty(all.Texts(NativeMixUtil.EffectName(kind)));
        }

        [Fact]
        public void EventsThatPlayNoRumble_DoNotTouchTheGamesRumble()
        {
            // Low health (light only), a charge (trigger only), a hit without health loss, a press that is not late...
            HapticEvent request = NativeMixUtil.Game(1.5f);
            NativeMixScene game = new NativeMixScene().At(20, request).RunTo(300);
            NativeMixScene all = new NativeMixScene()
                .At(20, request)
                .At(22, HapticEvent.Damage(0f, 20f, 100f, 1), HapticEvent.Health(20f, 100f))
                .At(24, HapticEvent.ParryPressed(), HapticEvent.ParryableImpact(2, ImpactFlags.None))
                .At(26, HapticEvent.TalismanCancelled())
                .At(28, HapticEvent.ChargeProgress(TriggerSide.Right, 0.8f))
                .At(60, HapticEvent.ChargeEnded())
                .RunTo(300);

            NativeMixUtil.Same(game, all, 0, 300, "the game alone");
            Assert.Equal(new[] { "start", "end: finished" }, all.Texts("Native"));
            Assert.True(all.Rig.Output.LightbarOverridden);
            Assert.NotEmpty(all.Rig.Output.CallsOf(OutputCallKind.Trigger));
        }
    }

    // =====================================================================================
    //  What the game turns off stays off, whatever the mod is doing.
    // =====================================================================================

    public class NativeMixStopTests
    {
        private const int Asked = 10, Hit = 60, Last = 420;

        public static IEnumerable<object[]> EverySituationAndStop()
        {
            return NativeMixUtil.Rows(NativeMixUtil.Replacing.Concat(new[] { "TalismanPrepare", "nothing" }), NativeMixUtil.Stops);
        }

        public static IEnumerable<object[]> ResumingKindsAndStop()
        {
            return NativeMixUtil.Rows(NativeMixUtil.Replacing.Where(k => k != "Death"), NativeMixUtil.Stops);
        }

        private static void Play(NativeMixScene scene, string kind)
        {
            if (kind == "TalismanPrepare") scene.Prepare(Hit, 200);
            else if (kind != "nothing") scene.At(Hit, LifecycleUtil.ModEvent(kind));
        }

        [Theory]
        [MemberData(nameof(EverySituationAndStop))]
        public void AStop_WhileSomethingPlays_EndsTheGamesRumbleForGood_AndNothingElse(string kind, string how)
        {
            const int stop = Hit + 3;
            var alone = new NativeMixScene();
            Play(alone, kind);
            alone.RunTo(Last);

            var all = new NativeMixScene().At(Asked, NativeMixUtil.Game(5f));    // would last far beyond the whole test
            Play(all, kind);
            all.At(stop, NativeMixUtil.Stop(how)).RunTo(Last);

            NativeMixUtil.Level(NativeMixUtil.GameLow, NativeMixUtil.GameHigh, all.S[Hit - 1], "the game before the effect");
            NativeMixUtil.Same(alone, all, stop, Last, "as if the game had never vibrated");
            NativeMixUtil.StopWasAccepted(all, how);
            // A death with its effect on has already silenced the game's rumble.
            Assert.Equal(new[] { "start", kind == "Death" ? "end: death" : NativeMixUtil.StopText(how) }, all.Texts("Native"));
            Assert.False(all.Rig.Output.IsRumbling);
        }

        [Theory]
        [InlineData("stop")]
        [InlineData("zero level")]
        [InlineData("zero duration")]
        public void AStop_InTheSilenceBetweenTheTwoLatePulses_KeepsTheSecondPulse_AndNothingAfterIt(string how)
        {
            const int stop = Hit + 8;                                            // 67 ms: between the pulses (40 to 120 ms)
            NativeMixScene alone = new NativeMixScene().At(Hit, HapticEvent.ParryLate(500)).RunTo(Last);
            NativeMixScene all = new NativeMixScene().At(Asked, NativeMixUtil.Game(5f)).At(Hit, HapticEvent.ParryLate(500)).At(stop, NativeMixUtil.Stop(how)).RunTo(Last);

            Assert.False(all.S[stop].On);
            NativeMixUtil.Same(alone, all, Hit, Last, "two pulses alone");
            Assert.Contains(all.S.Skip(stop), s => s.On);
            Assert.Equal(new[] { "start", NativeMixUtil.StopText(how) }, all.Texts("Native"));
        }

        [Theory]
        [MemberData(nameof(ResumingKindsAndStop))]
        public void AStop_WithinSuppressAfterMs_EndsTheResumedGameRumble_OnThatTick(string kind, string how)
        {
            NativeMixScene probe = new NativeMixScene().At(Hit, LifecycleUtil.ModEvent(kind)).RunTo(Last);
            int end = probe.EndFrame(NativeMixUtil.EffectName(kind));
            int stop = end + 6;                                                  // 50 ms, inside the 150 ms

            NativeMixScene all = new NativeMixScene()
                .At(Asked, NativeMixUtil.Game(5f))
                .At(Hit, LifecycleUtil.ModEvent(kind))
                .At(stop, NativeMixUtil.Stop(how))
                .RunTo(Last);

            for (int n = end; n < stop; n++) NativeMixUtil.Level(NativeMixUtil.GameLow, NativeMixUtil.GameHigh, all.S[n], "resumed");
            NativeMixUtil.Silent(all, stop, Last, "after the stop");
            NativeMixUtil.StopWasAccepted(all, how);
            Assert.Equal(new[] { "start", NativeMixUtil.StopText(how) }, all.Texts("Native"));
        }

        [Theory]
        [InlineData("stop")]
        [InlineData("zero level")]
        [InlineData("zero duration")]
        public void AStop_WhenTheGameIsNotVibrating_ChangesNothing_AndLeavesNoTrace(string how)
        {
            NativeMixScene without = new NativeMixScene().Prepare(20, 120).At(120, HapticEvent.TalismanDetonated()).RunTo(300);
            NativeMixScene all = new NativeMixScene().Prepare(20, 120).At(120, HapticEvent.TalismanDetonated())
                .At(60, NativeMixUtil.Stop(how)).At(125, NativeMixUtil.Stop(how)).At(145, NativeMixUtil.Stop(how)).At(250, NativeMixUtil.Stop(how))
                .RunTo(300);

            NativeMixUtil.Same(without, all, 0, 300, "the mod alone");
            Assert.Equal(without.Rig.Output.Calls.Count, all.Rig.Output.Calls.Count);
            Assert.Empty(all.Texts("Native"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ARequestAfterAStop_InTheSameFrame_IsPlayed(bool withRamp)
        {
            const int again = 50;
            HapticEvent next = HapticEvent.NativeRumble(0.7f, 0.8f, 0.5f);
            Func<bool, NativeMixScene> scene = replay =>
            {
                var s = new NativeMixScene();
                if (withRamp) s.Prepare(20, 301);
                if (replay) s.At(Asked, NativeMixUtil.Game(5f)).At(again, HapticEvent.NativeRumbleStop());
                return s.At(again, next).RunTo(300);
            };
            NativeMixScene fresh = scene(false), all = scene(true);

            NativeMixUtil.Same(fresh, all, again, 300, "the new request only");
            NativeMixUtil.Level(0.7, 0.8, all.S[again], "the new request");
            Assert.Equal(new[] { "ok", "ok" }, all.Statuses("NativeRumble"));
            Assert.Equal(new[] { "start", "end: stopped by the game", "start", "end: finished" }, all.Texts("Native"));
        }

        [Theory]
        [InlineData(false, "stop")]
        [InlineData(false, "zero level")]
        [InlineData(true, "stop")]
        [InlineData(true, "zero level")]
        public void ARequestTakenBackInTheSameFrame_IsNeverFelt(bool withRamp, string how)
        {
            Func<bool, NativeMixScene> scene = ask =>
            {
                var s = new NativeMixScene();
                if (withRamp) s.Prepare(20, 201);
                if (ask) s.At(50, HapticEvent.NativeRumble(1f, 1f, 5f), NativeMixUtil.Stop(how));
                return s.RunTo(200);
            };
            NativeMixScene without = scene(false), all = scene(true);

            NativeMixUtil.Same(without, all, 0, 200, "as if nothing had been asked");
            Assert.Equal(new[] { "start", NativeMixUtil.StopText(how) }, all.Texts("Native"));
        }
    }

    // =====================================================================================
    //  Death, with and without its own effect.
    // =====================================================================================

    public class NativeMixDeathTests
    {
        private const int Asked = 10, Dead = 100, Last = 420;

        [Theory]
        [InlineData("nothing")]
        [InlineData("TalismanPrepare")]
        [InlineData("TalismanDetonated")]
        [InlineData("ParryLate")]
        [InlineData("Damage")]
        public void WithTheDeathEffectOff_TheGamesRumbleGoesOn_AndTheModsOwnEffectsEnd(string playing)
        {
            Action<HapticSettings> off = s => s.Death.Enabled = false;
            HapticEvent request = NativeMixUtil.Game(2f);
            NativeMixScene game = new NativeMixScene(off).At(Asked, request).RunTo(Last);

            var all = new NativeMixScene(off).At(Asked, request);
            if (playing == "TalismanPrepare") all.Prepare(40, Last + 1, 1f);     // still reported for a dead character
            else if (playing != "nothing") all.At(Dead - 3, LifecycleUtil.ModEvent(playing));
            all.At(Dead, HapticEvent.Death()).RunTo(Last);

            if (playing != "nothing") Assert.True(all.S[Dead - 1].Low != game.S[Dead - 1].Low || all.S[Dead - 1].High != game.S[Dead - 1].High, "the mod's effect was on the motors");
            NativeMixUtil.Same(game, all, Dead, Last, "the game alone from the death on");
            Assert.Equal(new[] { "disabled" }, all.Statuses("Death"));
            Assert.Equal(new[] { "start", "end: finished" }, all.Texts("Native"));
            Assert.Empty(all.Texts("Death"));
            if (playing != "nothing") Assert.Equal(new[] { "start", "end: death" }, all.Texts(NativeMixUtil.EffectName(playing)));
            if (playing == "TalismanPrepare") Assert.Equal("dead", all.Statuses("TalismanPrepare").Last());
        }

        [Theory]
        [InlineData(3, false)]
        [InlineData(60, false)]
        [InlineData(3, true)]
        [InlineData(60, true)]
        public void WithTheDeathEffectOn_TheGamesRumbleIsSilencedForGood(int lead, bool withRamp)
        {
            NativeMixScene death = new NativeMixScene().At(Dead, HapticEvent.Death()).RunTo(Last);
            var all = new NativeMixScene().At(Dead - lead, HapticEvent.NativeRumble(1f, 1f, 5f));
            if (withRamp) all.Prepare(20, Dead);
            all.At(Dead, HapticEvent.Death()).RunTo(Last);

            NativeMixUtil.Level(1.0, 1.0, all.S[Dead - 1], "the game before the death");
            NativeMixUtil.Same(death, all, Dead, Last, "the death effect alone, then silence");
            Assert.Equal(new[] { "start", "end: death" }, all.Texts("Native"));
            Assert.Equal(new[] { "start", "end: finished" }, all.Texts("Death"));
            Assert.False(all.Rig.Output.IsRumbling);
        }

        [Fact]
        public void WithTheDeathEffectOff_WhatTheGameAsksForWhileDead_IsPlayed_AndItsStopIsHonoured()
        {
            Action<HapticSettings> off = s => s.Death.Enabled = false;
            NativeMixScene all = new NativeMixScene(off)
                .At(Dead - 2, HapticEvent.ParryPerfect(1))                       // cut by the death: it does not suppress what follows
                .At(Dead, HapticEvent.Death(), NativeMixUtil.Game(5f))
                .At(Dead + 60, HapticEvent.NativeRumbleStop())
                .RunTo(Last);

            for (int n = Dead; n < Dead + 60; n++) NativeMixUtil.Level(NativeMixUtil.GameLow, NativeMixUtil.GameHigh, all.S[n], "the game's own death rumble");
            NativeMixUtil.Silent(all, Dead + 60, Last, "after the stop");
            Assert.Equal(new[] { "ok" }, all.Statuses("NativeRumble"));
        }
    }

    // =====================================================================================
    //  Pass-through off, suspend, shutdown, demo, long frames.
    // =====================================================================================

    public class NativeMixSwitchTests
    {
        private const int Last = 300;

        [Fact]
        public void WithPassThroughOff_TheRampAndTheDetonationAreUntouchedByTheGame()
        {
            Action<HapticSettings> off = s => s.Native.PassThrough = false;
            NativeMixScene without = new NativeMixScene(off).Prepare(20, 120).At(120, HapticEvent.TalismanDetonated()).RunTo(Last);
            NativeMixScene all = new NativeMixScene(off).Prepare(20, 120).At(120, HapticEvent.TalismanDetonated())
                .At(10, HapticEvent.NativeRumble(1f, 1f, 5f))
                .At(60, HapticEvent.NativeRumble(1f, 1f, 5f))
                .At(125, HapticEvent.NativeRumble(1f, 1f, 5f))
                .At(200, HapticEvent.NativeRumble(1f, 1f, 5f))
                .RunTo(Last);

            NativeMixUtil.Same(without, all, 0, Last, "the mod alone");
            Assert.Equal(Enumerable.Repeat("pass-through disabled", 4), all.Statuses("NativeRumble"));
            Assert.Empty(all.Texts("Native"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void PassThroughSwitchedOffWhileTheGameVibrates_AStopStillEndsIt(bool withRamp)
        {
            NativeMixScene all = StopAfterSwitchingOff(withRamp, "stop");
            // The setting itself ends it, at the next tick; the game's stop finds nothing left.
            Assert.Equal(new[] { "start", "end: pass-through disabled" }, all.Texts("Native"));
        }

        [Fact]
        public void PassThroughSwitchedOffWhileTheGameVibrates_AZeroRequestStillEndsIt()
        {
            NativeMixScene all = StopAfterSwitchingOff(false, "zero level");
            Assert.Equal(new[] { "start", "end: pass-through disabled" }, all.Texts("Native"));
        }

        /// <summary>The setting is live: the player turns the game's rumble off in the middle of one, then the game ends it.</summary>
        private static NativeMixScene StopAfterSwitchingOff(bool withRamp, string how)
        {
            const int stop = 80;
            Func<bool, NativeMixScene> play = game =>
            {
                var s = new NativeMixScene();
                if (withRamp) s.Prepare(30, 150).At(150, HapticEvent.TalismanCancelled());
                if (game) s.At(20, HapticEvent.NativeRumble(1f, 1f, 5f)).Do(60, rig => rig.Settings.Native.PassThrough = false).At(stop, NativeMixUtil.Stop(how));
                return s.RunTo(Last);
            };
            NativeMixScene without = play(false), all = play(true);
            NativeMixUtil.Same(without, all, stop, Last, "nothing of the game after its stop");
            return all;
        }

        [Theory]
        [InlineData(SuspendReason.Paused)]
        [InlineData(SuspendReason.FocusLost)]
        [InlineData(SuspendReason.SceneChange)]
        [InlineData(SuspendReason.Disconnected)]
        [InlineData(SuspendReason.Disabled)]
        [InlineData(SuspendReason.Quit)]
        public void Suspend_ClearsRampAndGameAtOnce_AndNothingReturnsOnResume(SuspendReason reason)
        {
            const int suspend = 80, resume = 140;
            bool offAtOnce = false;
            NativeMixScene all = new NativeMixScene()
                .At(20, HapticEvent.NativeRumble(0.1f, 0.6f, 5f))                // would still have seconds to go after the resume
                .Prepare(30, suspend, 1f)
                .At(suspend, HapticEvent.Suspend(reason))
                .Do(suspend, rig => offAtOnce = !rig.Output.IsRumbling)          // before any tick
                .At(100, NativeMixUtil.Game(5f))                                 // asked while suspended
                .At(resume, HapticEvent.Resume(100f, 100f))
                .RunTo(Last);

            NativeMixUtil.Level(0.50, 0.60, all.S[suspend - 1], "one motor from each of the two");
            Assert.True(offAtOnce, "the motors must be told to stop by the suspend itself");
            NativeMixUtil.Silent(all, suspend, Last, "suspended and after the resume");
            Assert.Equal(new[] { "ok", "suspended" }, all.Statuses("NativeRumble"));
            Assert.Equal(new[] { "start", "end: suspended" }, all.Texts("Native"));
            Assert.Equal(new[] { "start", "end: suspended" }, all.Texts("TalismanPrepare"));
            Assert.False(all.Rig.Engine.IsSuspended);
            Assert.Equal(EffectKind.None, all.Rig.Engine.CurrentEffect);
        }

        [Fact]
        public void AfterAResume_TheRampStartsFromTheBeginning_AndANewGameRequestIsPlayedOverIt()
        {
            const int resume = 120, asked = 150;
            HapticEvent request = HapticEvent.NativeRumble(0.6f, 0.02f, 0.5f);
            NativeMixScene fresh = new NativeMixScene().Prepare(resume, Last + 1).At(asked, request).RunTo(Last);
            NativeMixScene all = new NativeMixScene()
                .At(20, NativeMixUtil.Game(5f))
                .Prepare(30, 80)
                .At(80, HapticEvent.Suspend(SuspendReason.Paused))
                .At(resume, HapticEvent.Resume(100f, 100f))
                .Prepare(resume + 1, Last + 1)
                .At(asked, request)
                .RunTo(Last);

            // The preparation is reported again from the first frame after the resume: a ramp one frame younger, no more.
            NativeMixUtil.Silent(all, 80, resume, "suspended");
            for (int n = resume + 1; n <= Last; n++)
            {
                (double low, double high) = NativeMixUtil.Ramp(n - resume - 1);
                bool game = fresh.S[n].Low == 0.6f;
                NativeMixUtil.Level(game ? 0.6 : low, high, all.S[n], "after the resume");
            }
            Assert.Equal(new[] { "ok", "ok" }, all.Statuses("NativeRumble"));
        }

        [Fact]
        public void Shutdown_ClearsRampAndGame_AndTheEngineStaysSilent()
        {
            NativeMixScene all = new NativeMixScene()
                .At(20, HapticEvent.NativeRumble(0.1f, 0.6f, 5f))
                .Prepare(30, Last + 1, 1f)
                .Do(80, rig => rig.Engine.Shutdown())
                .At(120, NativeMixUtil.Game(5f))
                .RunTo(Last);

            NativeMixUtil.Level(0.50, 0.60, all.S[79], "one motor from each of the two");
            NativeMixUtil.Silent(all, 80, Last, "after the shutdown");
            Assert.True(LifecycleUtil.IsZeroRumble(all.Rig.Rumble.Last()));
            Assert.True(all.Rig.Output.IsNeutral);
        }

        [Fact]
        public void Demo_EndsTheRealGameRumble_IgnoresNewOnes_AndMixesItsOwnByTheSameRule()
        {
            const int begin = 60, end = 200;
            NativeMixScene all = new NativeMixScene()
                .At(20, NativeMixUtil.Game(5f))
                .At(begin, HapticEvent.DemoBegin())
                .At(80, HapticEvent.NativeRumble(1f, 1f, 5f))                    // the real game, during the demonstration
                .At(100, HapticEvent.NativeRumble(0.1f, 0.6f, 5f).AsSimulated());
            for (int n = 90; n < end; n++) all.At(n, HapticEvent.TalismanPrepare(1f).AsSimulated());
            all.At(end, HapticEvent.DemoEnd()).RunTo(Last);

            NativeMixUtil.Silent(all, begin, 89, "the real rumble does not leak into the demonstration");
            for (int n = 90; n < 100; n++) NativeMixUtil.Level(0.50, 0.30, all.S[n], "simulated ramp alone");
            for (int n = 100; n < end; n++) NativeMixUtil.Level(0.50, 0.60, all.S[n], "simulated ramp and game rumble");
            NativeMixUtil.Silent(all, end, Last, "after the demonstration");
            Assert.Equal(new[] { "ok", "demo running", "ok" }, all.Statuses("NativeRumble"));
            Assert.Equal(new[] { "start", "end: demo", "start", "end: demo ended" }, all.Texts("Native"));
        }

        [Fact]
        public void AShortGameRumble_AskedDuringOneLongFrame_IsFeltOnceOverTheRamp()
        {
            var rig = new TestRig();
            rig.Send(HapticEvent.TalismanPrepare(1f));
            rig.Run(0.1);
            rig.Send(HapticEvent.NativeRumble(0.8f, 0.1f, 0.045f));              // 45 ms...
            rig.Clock.Advance(0.2);                                              // ...and the game hangs for 200
            rig.Send(HapticEvent.TalismanPrepare(1f));
            rig.Engine.Tick();
            double felt = rig.Clock.Now;
            var atOnce = new Sample(felt, rig.Output.Low, rig.Output.High);
            rig.EveryFrame = _ => rig.Send(HapticEvent.TalismanPrepare(1f));
            List<Sample> after = LifecycleUtil.RunSampled(rig, 0.5);

            NativeMixUtil.Level(0.8, 0.3, atOnce, "late start");
            foreach (Sample s in after) NativeMixUtil.Level(s.T < felt + 0.045 ? 0.8 : 0.5, 0.3, s, "after the long frame");
            Assert.Equal(new[] { "start", "started late (long frame)", "end: finished" }, rig.Effects("Native").Select(r => r.Text).ToArray());
        }
    }

    // =====================================================================================
    //  The log says which decision was taken, when, and why.
    // =====================================================================================

    public class NativeMixLogTests
    {
        [Fact]
        public void OneSession_LogsEveryDecisionAboutTheGamesRumble_InOrderAndAtTheRightTime()
        {
            HapticEvent weak = HapticEvent.NativeRumble(0.2f, 0.1f, 1f);
            NativeMixScene all = new NativeMixScene()
                .At(10, weak)                                                    // alone
                .At(20, HapticEvent.NativeRumble(0f, 0f, 0f))
                .Prepare(30, 100)
                .At(40, weak)                                                    // over the ramp
                .At(50, HapticEvent.NativeRumbleStop())
                .At(90, weak)                                                    // just before the detonation
                .At(100, HapticEvent.TalismanDetonated())
                .At(105, weak)                                                   // during it
                .At(125, weak)                                                   // right after it
                .At(160, weak)                                                   // long after it
                .At(170, HapticEvent.Death())
                .At(400, HapticEvent.Revive(100f, 100f))
                .Do(410, rig => rig.Settings.Native.PassThrough = false)
                .At(420, weak)
                .Do(430, rig => rig.Settings.Native.PassThrough = true)
                .At(440, weak)
                .At(450, HapticEvent.Suspend(SuspendReason.Paused))
                .At(460, weak)
                .RunTo(500);

            Assert.Equal(new[]
            {
                "10 ok",
                "20 zero request",
                "40 ok",
                "90 ok",
                "105 replaced by TalismanDetonation",
                "125 suppressed after a mod effect",
                "160 ok",
                "420 pass-through disabled",
                "440 ok",
                "460 suspended",
            }, all.Rig.Events("NativeRumble").Select(r => LifecycleUtil.F(Math.Round(r.T * 120)) + " " + r.Status).ToArray());

            Assert.Equal(new[]
            {
                "10 start", "20 end: zero request",
                "40 start", "50 end: stopped by the game",
                "90 start", "100 end: replaced by TalismanDetonation",
                "160 start", "170 end: death",
                "440 start", "450 end: suspended",
            }, all.Rig.Effects("Native").Select(r => LifecycleUtil.F(Math.Round(r.T * 120)) + " " + r.Text).ToArray());

            // The request itself is in the log as the game made it, also when it was not played.
            Assert.All(all.Rig.Events("NativeRumble").Where(r => r.Status != "zero request"), r =>
            {
                Assert.Equal(0.2f, r.A);
                Assert.Equal(0.1f, r.B);
                Assert.Equal(1f, r.C);
                Assert.False(r.Sim);
            });
            NativeMixUtil.NoErrors(all);
        }

        [Fact]
        public void TheCommandsInTheLog_AreTheOnesTheControllerGot_AlsoInTheMix()
        {
            NativeMixScene all = new NativeMixScene()
                .Prepare(10, 150)
                .At(30, HapticEvent.NativeRumble(0.3f, 0.2f, 0.4f))
                .At(150, HapticEvent.TalismanDetonated())
                .RunTo(300);

            List<HapticLogRecord> logged = all.Rig.Log.Records.Where(r => r.Type == HapticLogRecord.TypeOutput && r.Name == "rumble").ToList();
            List<OutputCall> sent = all.Rig.Rumble;
            Assert.True(sent.Count > 20);
            Assert.Equal(sent.Count, logged.Count);
            for (int i = 0; i < sent.Count; i++)
            {
                Assert.Equal(sent[i].A, logged[i].A);
                Assert.Equal(sent[i].B, logged[i].B);
                Assert.Equal(sent[i].Time, logged[i].T, 9);
                Assert.Equal("Sent", logged[i].Status);
            }
        }
    }
}
