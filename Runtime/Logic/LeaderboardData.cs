using System;
using System.Collections.Generic;

namespace PlayerKit
{
    /// <summary>One row of a leaderboard, copied from Unity's entry so game code needs no Unity Services types.</summary>
    public sealed class LeaderboardEntryData
    {
        public string PlayerId    { get; }
        /// <summary>The name as Unity stores it, with its "#1234" suffix.</summary>
        public string PlayerName  { get; }
        /// <summary>The name without the "#1234" suffix, for display.</summary>
        public string DisplayName { get; }
        /// <summary>Unity's rank: 0 for first place.</summary>
        public int    Rank        { get; }
        /// <summary>The place to show: 1 for first place.</summary>
        public int    Position    => RankWindow.ToPosition(Rank);
        public double Score       { get; }
        public bool   IsCurrentPlayer { get; }
        /// <summary>The tier, for tiered leaderboards. Null otherwise.</summary>
        public string Tier        { get; }
        /// <summary>When the score was last updated (UTC). Default when unknown.</summary>
        public DateTime UpdatedTime { get; }

        public LeaderboardEntryData(string playerId, string playerName, int rank, double score,
            bool isCurrentPlayer, string tier = null, DateTime updatedTime = default)
        {
            PlayerId        = playerId ?? "";
            PlayerName      = playerName ?? "";
            DisplayName     = PlayerNames.WithoutSuffix(PlayerName);
            Rank            = rank;
            Score           = score;
            IsCurrentPlayer = isCurrentPlayer;
            Tier            = tier;
            UpdatedTime     = updatedTime;
        }

        public override string ToString() => $"#{Position} {DisplayName} {Score}";
    }

    /// <summary>A list of leaderboard rows.</summary>
    public sealed class LeaderboardPage
    {
        public string LeaderboardId { get; }
        public IReadOnlyList<LeaderboardEntryData> Entries { get; }
        public int Offset { get; }
        /// <summary>Number of players on the leaderboard, or -1 when the call doesn't say.</summary>
        public int Total  { get; }
        /// <summary>The player's own entry when the call fetched it; null otherwise.</summary>
        public LeaderboardEntryData PlayerEntry { get; }

        public LeaderboardPage(string leaderboardId, IReadOnlyList<LeaderboardEntryData> entries, int offset, int total,
            LeaderboardEntryData playerEntry = null)
        {
            LeaderboardId = leaderboardId;
            Entries       = entries ?? Array.Empty<LeaderboardEntryData>();
            Offset        = offset;
            Total         = total;
            PlayerEntry   = playerEntry;
        }

        public bool IsEmpty => Entries.Count == 0;
    }

    /// <summary>The result of submitting a score.</summary>
    public sealed class ScoreSubmission
    {
        /// <summary>Sent to the leaderboard now.</summary>
        public bool Submitted { get; }
        /// <summary>Kept on the device and sent once the player is signed in and online.</summary>
        public bool Queued    { get; }
        /// <summary>Not sent: it does not beat the player's best and the leaderboard only takes better scores.</summary>
        public bool SkippedNotBetter => !Submitted && !Queued;
        /// <summary>The player's entry after sending, with the score the leaderboard kept. Null unless Submitted.</summary>
        public LeaderboardEntryData Entry { get; }

        public ScoreSubmission(bool submitted, bool queued, LeaderboardEntryData entry)
        {
            Submitted = submitted;
            Queued    = queued;
            Entry     = entry;
        }
    }
}
