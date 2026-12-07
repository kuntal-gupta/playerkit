using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace PlayerKit
{
    /// <summary>Which way a leaderboard is sorted. Set it to match the leaderboard in the Unity Dashboard.</summary>
    public enum ScoreOrder
    {
        /// <summary>Points: a higher score is better.</summary>
        HigherIsBetter = 0,
        /// <summary>Times or moves: a lower score is better.</summary>
        LowerIsBetter = 1,
    }

    public static class ScoreRules
    {
        /// <summary>True when <paramref name="candidate"/> beats <paramref name="best"/>. Any score beats no score.</summary>
        public static bool IsBetter(double candidate, double? best, ScoreOrder order)
        {
            if (double.IsNaN(candidate) || double.IsInfinity(candidate)) return false;
            if (!best.HasValue) return true;
            return order == ScoreOrder.HigherIsBetter ? candidate > best.Value : candidate < best.Value;
        }

        /// <summary>The better of two scores.</summary>
        public static double Best(double a, double b, ScoreOrder order) =>
            IsBetter(b, a, order) ? b : a;

        /// <summary>
        /// Whether a score should be sent. With <paramref name="onlyIfBetter"/>, a score that does not beat the
        /// player's known best is skipped, which saves a request. Unknown best: always send.
        /// </summary>
        public static bool ShouldSubmit(double candidate, double? knownBest, ScoreOrder order, bool onlyIfBetter)
        {
            if (double.IsNaN(candidate) || double.IsInfinity(candidate)) return false;
            return !onlyIfBetter || IsBetter(candidate, knownBest, order);
        }
    }

    /// <summary>
    /// Scores waiting to be sent (made offline or before sign-in). Only the best score per leaderboard is kept,
    /// because a leaderboard that keeps the best score would ignore the others anyway.
    /// </summary>
    public sealed class PendingScores
    {
        private readonly Dictionary<string, double> _scores = new Dictionary<string, double>(StringComparer.Ordinal);

        public int Count => _scores.Count;

        public IEnumerable<string> LeaderboardIds => _scores.Keys.ToList();

        /// <summary>Adds a score. Returns true when it replaced a worse one or was the first.</summary>
        public bool Add(string leaderboardId, double score, ScoreOrder order)
        {
            if (string.IsNullOrEmpty(leaderboardId) || double.IsNaN(score) || double.IsInfinity(score)) return false;
            if (_scores.TryGetValue(leaderboardId, out var existing) && !ScoreRules.IsBetter(score, existing, order))
                return false;
            _scores[leaderboardId] = score;
            return true;
        }

        public bool TryGet(string leaderboardId, out double score) => _scores.TryGetValue(leaderboardId, out score);

        /// <summary>Removes the score once sent, unless a better one was added while it was sending.</summary>
        public void MarkSent(string leaderboardId, double sentScore)
        {
            if (_scores.TryGetValue(leaderboardId, out var current) && current.Equals(sentScore))
                _scores.Remove(leaderboardId);
        }

        public void Clear() => _scores.Clear();

        /// <summary>One "id TAB score" per line. Leaderboard IDs contain no tabs or line breaks.</summary>
        public string Serialize()
        {
            var sb = new StringBuilder();
            foreach (var pair in _scores)
                sb.Append(pair.Key).Append('\t').Append(pair.Value.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
            return sb.ToString();
        }

        public static PendingScores Parse(string text)
        {
            var pending = new PendingScores();
            if (string.IsNullOrEmpty(text)) return pending;
            foreach (var line in text.Split('\n'))
            {
                var tab = line.IndexOf('\t');
                if (tab <= 0) continue;
                if (double.TryParse(line.Substring(tab + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var score))
                    pending._scores[line.Substring(0, tab)] = score;
            }
            return pending;
        }
    }

    /// <summary>Paging and placement helpers for leaderboard lists.</summary>
    public static class RankWindow
    {
        /// <summary>Unity's rank is 0 for first place. This is the 1-based position to show.</summary>
        public static int ToPosition(int rank) => rank < 0 ? 0 : rank + 1;

        /// <summary>The page (0-based) that holds a rank.</summary>
        public static int PageOf(int rank, int pageSize) => rank < 0 || pageSize <= 0 ? 0 : rank / pageSize;

        public static int PageOffset(int page, int pageSize) => Math.Max(0, page) * Math.Max(1, pageSize);

        public static int PageCount(int total, int pageSize) =>
            total <= 0 || pageSize <= 0 ? 0 : (total + pageSize - 1) / pageSize;

        /// <summary>
        /// The offset and count of a window of <c>2 × range + 1</c> entries centred on a rank, moved down
        /// near the top so it stays full (rank 1 with range 2 gives offset 0, count 5).
        /// </summary>
        public static void Around(int rank, int range, int total, out int offset, out int count)
        {
            range = Math.Max(0, range);
            var size = range * 2 + 1;
            offset = Math.Max(0, rank - range);
            if (total > 0)
            {
                if (offset + size > total) offset = Math.Max(0, total - size);
                count = Math.Min(size, total - offset);
            }
            else
            {
                count = size;
            }
        }

        /// <summary>
        /// The top entries plus the player's own entry when it is not among them, for "Top 10 + you" lists.
        /// The player's entry is appended last.
        /// </summary>
        public static List<LeaderboardEntryData> TopWithPlayer(IList<LeaderboardEntryData> top, LeaderboardEntryData player)
        {
            var list = top != null ? new List<LeaderboardEntryData>(top) : new List<LeaderboardEntryData>();
            if (player == null) return list;
            if (list.Any(e => e != null && e.PlayerId == player.PlayerId)) return list;
            list.Add(player);
            return list;
        }
    }

    /// <summary>Unity player names: no spaces, up to 50 characters, shown with a "#1234" suffix.</summary>
    public static class PlayerNames
    {
        public const int MaxLength = 50;

        /// <summary>Turns a typed name into one Unity accepts: spaces become '_', '#' is removed, cut to 50. Null if nothing is left.</summary>
        public static string Sanitize(string name)
        {
            if (name == null) return null;
            var sb = new StringBuilder();
            var lastWasSpace = false;
            foreach (var c in name.Trim())
            {
                if (char.IsWhiteSpace(c))
                {
                    if (!lastWasSpace) sb.Append('_');
                    lastWasSpace = true;
                    continue;
                }
                lastWasSpace = false;
                if (c == '#' || char.IsControl(c)) continue;
                sb.Append(c);
            }
            var result = sb.ToString().Trim('_');
            if (result.Length > MaxLength) result = result.Substring(0, MaxLength);
            return result.Length == 0 ? null : result;
        }

        /// <summary>"Rook#1234" → "Rook". Names without a suffix are returned as they are.</summary>
        public static string WithoutSuffix(string name)
        {
            if (string.IsNullOrEmpty(name)) return name ?? "";
            var hash = name.LastIndexOf('#');
            if (hash <= 0 || hash == name.Length - 1) return name;
            for (var i = hash + 1; i < name.Length; i++)
                if (name[i] < '0' || name[i] > '9') return name;
            return name.Substring(0, hash);
        }
    }

    /// <summary>How a score is shown in a leaderboard list.</summary>
    public enum ScoreFormat
    {
        /// <summary>1,250</summary>
        Integer = 0,
        /// <summary>1,250.50</summary>
        Decimal = 1,
        /// <summary>Score in seconds shown as 1:05</summary>
        TimeSeconds = 2,
        /// <summary>Score in milliseconds shown as 1:05.250</summary>
        TimeMilliseconds = 3,
    }

    public static class ScoreFormatter
    {
        public static string Format(double score, ScoreFormat format, IFormatProvider culture = null)
        {
            culture = culture ?? CultureInfo.CurrentCulture;
            switch (format)
            {
                case ScoreFormat.Decimal:
                    return score.ToString("N2", culture);
                case ScoreFormat.TimeSeconds:
                    return FormatTime(TimeSpan.FromSeconds(Math.Max(0, Math.Round(score))), false);
                case ScoreFormat.TimeMilliseconds:
                    return FormatTime(TimeSpan.FromMilliseconds(Math.Max(0, Math.Round(score))), true);
                default:
                    return Math.Round(score).ToString("N0", culture);
            }
        }

        private static string FormatTime(TimeSpan t, bool millis)
        {
            var minutes = (int)t.TotalMinutes;
            var text = minutes.ToString(CultureInfo.InvariantCulture) + ":" + t.Seconds.ToString("00", CultureInfo.InvariantCulture);
            return millis ? text + "." + t.Milliseconds.ToString("000", CultureInfo.InvariantCulture) : text;
        }
    }
}
