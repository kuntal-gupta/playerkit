using System.Globalization;
using NUnit.Framework;

namespace PlayerKit.Tests
{
    public class ScoreRulesTests
    {
        [TestCase(10, 5, ScoreOrder.HigherIsBetter, true)]
        [TestCase(5, 10, ScoreOrder.HigherIsBetter, false)]
        [TestCase(5, 5, ScoreOrder.HigherIsBetter, false)]
        [TestCase(30, 45, ScoreOrder.LowerIsBetter, true)]
        [TestCase(45, 30, ScoreOrder.LowerIsBetter, false)]
        public void IsBetter(double candidate, double best, ScoreOrder order, bool expected) =>
            Assert.AreEqual(expected, ScoreRules.IsBetter(candidate, best, order));

        [Test]
        public void AnyScoreBeatsNoScore() => Assert.IsTrue(ScoreRules.IsBetter(0, null, ScoreOrder.HigherIsBetter));

        [Test]
        public void NaN_NeverSubmitted()
        {
            Assert.IsFalse(ScoreRules.ShouldSubmit(double.NaN, null, ScoreOrder.HigherIsBetter, false));
            Assert.IsFalse(ScoreRules.IsBetter(double.PositiveInfinity, 1, ScoreOrder.HigherIsBetter));
        }

        [Test]
        public void ShouldSubmit_OnlyIfBetter()
        {
            Assert.IsFalse(ScoreRules.ShouldSubmit(5, 10, ScoreOrder.HigherIsBetter, true));
            Assert.IsTrue(ScoreRules.ShouldSubmit(5, 10, ScoreOrder.HigherIsBetter, false));
            Assert.IsTrue(ScoreRules.ShouldSubmit(5, null, ScoreOrder.HigherIsBetter, true));
        }
    }

    public class PendingScoresTests
    {
        [Test]
        public void KeepsOnlyBestPerBoard()
        {
            var p = new PendingScores();
            Assert.IsTrue(p.Add("hs", 10, ScoreOrder.HigherIsBetter));
            Assert.IsFalse(p.Add("hs", 5, ScoreOrder.HigherIsBetter));
            Assert.IsTrue(p.Add("hs", 20, ScoreOrder.HigherIsBetter));
            Assert.IsTrue(p.Add("time", 50, ScoreOrder.LowerIsBetter));
            Assert.IsTrue(p.Add("time", 40, ScoreOrder.LowerIsBetter));
            p.TryGet("hs", out var hs);
            p.TryGet("time", out var time);
            Assert.AreEqual(20, hs);
            Assert.AreEqual(40, time);
        }

        [Test]
        public void MarkSent_KeepsBetterScoreAddedMeanwhile()
        {
            var p = new PendingScores();
            p.Add("hs", 10, ScoreOrder.HigherIsBetter);
            p.Add("hs", 30, ScoreOrder.HigherIsBetter);
            p.MarkSent("hs", 10);
            Assert.AreEqual(1, p.Count);
            p.MarkSent("hs", 30);
            Assert.AreEqual(0, p.Count);
        }

        [Test]
        public void SerializeParse_RoundTrips_InAnyCulture()
        {
            var old = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            try
            {
                var p = new PendingScores();
                p.Add("a", 1.5, ScoreOrder.HigherIsBetter);
                p.Add("b-2", 1234567.25, ScoreOrder.HigherIsBetter);
                var back = PendingScores.Parse(p.Serialize());
                back.TryGet("a", out var a);
                back.TryGet("b-2", out var b);
                Assert.AreEqual(1.5, a);
                Assert.AreEqual(1234567.25, b);
            }
            finally { CultureInfo.CurrentCulture = old; }
        }

        [Test]
        public void Parse_IgnoresGarbage() => Assert.AreEqual(0, PendingScores.Parse("x\n\tnope\nfoo\tbar").Count);
    }

    public class RankWindowTests
    {
        [Test]
        public void Position_IsRankPlusOne() => Assert.AreEqual(1, RankWindow.ToPosition(0));

        [Test]
        public void Pages()
        {
            Assert.AreEqual(2, RankWindow.PageOf(25, 10));
            Assert.AreEqual(20, RankWindow.PageOffset(2, 10));
            Assert.AreEqual(3, RankWindow.PageCount(21, 10));
            Assert.AreEqual(0, RankWindow.PageCount(0, 10));
        }

        [TestCase(1, 2, 100, 0, 5)]
        [TestCase(50, 2, 100, 48, 5)]
        [TestCase(99, 2, 100, 95, 5)]
        [TestCase(1, 5, 3, 0, 3)]
        [TestCase(10, 2, 0, 8, 5)]
        public void Around(int rank, int range, int total, int expectedOffset, int expectedCount)
        {
            RankWindow.Around(rank, range, total, out var offset, out var count);
            Assert.AreEqual(expectedOffset, offset);
            Assert.AreEqual(expectedCount, count);
        }

        [Test]
        public void TopWithPlayer_AppendsOnlyWhenMissing()
        {
            var top = new[] { Entry("a", 0), Entry("b", 1) };
            Assert.AreEqual(2, RankWindow.TopWithPlayer(top, Entry("a", 0)).Count);
            var list = RankWindow.TopWithPlayer(top, Entry("me", 40));
            Assert.AreEqual(3, list.Count);
            Assert.AreEqual("me", list[2].PlayerId);
            Assert.AreEqual(2, RankWindow.TopWithPlayer(top, null).Count);
        }

        private static LeaderboardEntryData Entry(string id, int rank) => new LeaderboardEntryData(id, id + "#1234", rank, 100 - rank, false);
    }

    public class PlayerNamesTests
    {
        [TestCase("  Rook  Player ", "Rook_Player")]
        [TestCase("Ann#5", "Ann5")]
        [TestCase("   ", null)]
        [TestCase(null, null)]
        public void Sanitize(string input, string expected) => Assert.AreEqual(expected, PlayerNames.Sanitize(input));

        [Test]
        public void Sanitize_CutsTo50() => Assert.AreEqual(50, PlayerNames.Sanitize(new string('x', 80)).Length);

        [TestCase("Rook#1234", "Rook")]
        [TestCase("Rook", "Rook")]
        [TestCase("C#Dev", "C#Dev")]
        [TestCase("#1234", "#1234")]
        public void WithoutSuffix(string input, string expected) => Assert.AreEqual(expected, PlayerNames.WithoutSuffix(input));

        [Test]
        public void Entry_ShowsNameWithoutSuffix()
        {
            var e = new LeaderboardEntryData("p", "Rook#1234", 0, 5, true);
            Assert.AreEqual("Rook", e.DisplayName);
            Assert.AreEqual(1, e.Position);
        }
    }

    public class ScoreFormatterTests
    {
        private static readonly CultureInfo En = CultureInfo.InvariantCulture;

        [Test]
        public void Formats()
        {
            Assert.AreEqual("1,250", ScoreFormatter.Format(1250, ScoreFormat.Integer, En));
            Assert.AreEqual("1,250.50", ScoreFormatter.Format(1250.5, ScoreFormat.Decimal, En));
            Assert.AreEqual("1:05", ScoreFormatter.Format(65, ScoreFormat.TimeSeconds, En));
            Assert.AreEqual("61:01", ScoreFormatter.Format(3661, ScoreFormat.TimeSeconds, En));
            Assert.AreEqual("1:05.250", ScoreFormatter.Format(65250, ScoreFormat.TimeMilliseconds, En));
        }
    }

    public class PlayerResultTests
    {
        [TestCase(ServiceErrorCodes.TransportError, PlayerError.Offline)]
        [TestCase(ServiceErrorCodes.Timeout, PlayerError.Offline)]
        [TestCase(ServiceErrorCodes.TooManyRequests, PlayerError.RateLimited)]
        [TestCase(ServiceErrorCodes.TokenExpired, PlayerError.Unauthorized)]
        [TestCase(ServiceErrorCodes.NotFound, PlayerError.NotFound)]
        [TestCase(ServiceErrorCodes.Conflict, PlayerError.Conflict)]
        [TestCase(12345, PlayerError.Unknown)]
        public void CommonCodes(int code, PlayerError expected) => Assert.AreEqual(expected, ServiceErrorCodes.ToPlayerError(code));

        [Test]
        public void Fail_IsNeverSuccess()
        {
            var r = PlayerResult.Fail(PlayerError.None, "x");
            Assert.IsFalse(r.Success);
            Assert.AreEqual(PlayerError.Unknown, r.Error);
        }

        [Test]
        public void Temporary_Errors()
        {
            Assert.IsTrue(PlayerResult.Fail(PlayerError.Offline, "").IsTemporary);
            Assert.IsTrue(PlayerResult.Fail(PlayerError.RateLimited, "", 5).IsTemporary);
            Assert.IsFalse(PlayerResult.Fail(PlayerError.NotConfigured, "").IsTemporary);
        }

        [Test]
        public void TypedResult_CopiesFailure()
        {
            var r = PlayerResult<int>.From(PlayerResult.Fail(PlayerError.RateLimited, "slow", 3));
            Assert.AreEqual(PlayerError.RateLimited, r.Error);
            Assert.AreEqual(3, r.RetryAfter);
            Assert.AreEqual(0, r.Value);
        }
    }
}
