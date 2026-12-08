using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using UnityEngine;

namespace PlayerKit
{
    /// <summary>
    /// Unity Leaderboards: submit scores and read rankings. Pass the key of a leaderboard from the
    /// Player Kit settings, or a leaderboard ID from the Unity Dashboard.
    /// <para>
    /// Scores made offline or before sign-in are kept on the device (the best one per leaderboard)
    /// and sent after sign-in.
    /// </para>
    /// </summary>
    public static class PlayerLeaderboards
    {
        private const string PendingPrefsKey    = "PlayerKit.PendingScores";
        private const string BestPrefsPrefix    = "PlayerKit.Best.";
        private const string LastPlayerPrefsKey = "PlayerKit.LastPlayerId";

        private static PendingScores _pending;
        private static readonly Dictionary<string, double> Best = new Dictionary<string, double>(StringComparer.Ordinal);
        private static bool _flushing;

        /// <summary>True when the Leaderboards package is installed.</summary>
        public static bool IsAvailable
        {
            get
            {
#if PLAYERKIT_LEADERBOARDS && PLAYERKIT_AUTH
                return true;
#else
                return false;
#endif
            }
        }

        /// <summary>Scores waiting to be sent.</summary>
        public static int PendingCount => Pending.Count;

        private static PendingScores Pending => _pending ?? (_pending = PendingScores.Parse(PlayerPrefs.GetString(PendingPrefsKey, "")));

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _pending = null;
            Best.Clear();
            _flushing = false;
        }

        // ── Lookup ─────────────────────────────────────────────────────────────
        private struct Board
        {
            public string Id;
            public ScoreOrder Order;
            public bool OnlyIfBetter;
        }

        private static bool Resolve(string keyOrId, out Board board, out PlayerResult failure)
        {
            board = default;
            failure = null;
            if (string.IsNullOrWhiteSpace(keyOrId))
            {
                failure = PlayerResult.Fail(PlayerError.InvalidInput, "No leaderboard key given.");
                return false;
            }
            var def = PlayerKitSettings.Instance.GetLeaderboard(keyOrId);
            if (def != null && string.IsNullOrWhiteSpace(def.leaderboardId))
            {
                failure = PlayerResult.Fail(PlayerError.NotConfigured, $"Leaderboard \"{keyOrId}\" has no ID in the Player Kit settings.");
                return false;
            }
            board = def != null
                ? new Board { Id = def.leaderboardId.Trim(), Order = def.order, OnlyIfBetter = def.submitOnlyIfBetter }
                : new Board { Id = keyOrId.Trim(), Order = ScoreOrder.HigherIsBetter, OnlyIfBetter = false };
            return true;
        }

        /// <summary>The order set for a leaderboard key or ID (HigherIsBetter when it isn't in the settings).</summary>
        public static ScoreOrder GetOrder(string keyOrId) =>
            PlayerKitSettings.Instance.GetLeaderboard(keyOrId)?.order ?? ScoreOrder.HigherIsBetter;

        /// <summary>The player's best score this device knows of (from earlier submits and reads), or null.</summary>
        public static double? GetKnownBest(string keyOrId)
        {
            if (!Resolve(keyOrId, out var board, out _)) return null;
            return KnownBest(board.Id);
        }

        private static double? KnownBest(string id)
        {
            if (Best.TryGetValue(id, out var cached)) return cached;
            var text = PlayerPrefs.GetString(BestPrefsPrefix + id, "");
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var stored))
            {
                Best[id] = stored;
                return stored;
            }
            return null;
        }

        private static void RememberBest(string id, double score)
        {
            Best[id] = score;
            PlayerPrefs.SetString(BestPrefsPrefix + id, score.ToString("R", CultureInfo.InvariantCulture));
        }

        private static void SavePending() => PlayerPrefs.SetString(PendingPrefsKey, Pending.Serialize());

        // ── Submit ─────────────────────────────────────────────────────────────
        /// <summary>
        /// Submits a score. When the leaderboard only takes better scores and this one doesn't beat the known best,
        /// nothing is sent (<see cref="ScoreSubmission.SkippedNotBetter"/>). Offline or before sign-in the score is
        /// kept and sent later (<see cref="ScoreSubmission.Queued"/>); both count as success.
        /// </summary>
        public static async Task<PlayerResult<ScoreSubmission>> SubmitScoreAsync(string keyOrId, double score)
        {
            if (!Resolve(keyOrId, out var board, out var failure)) return PlayerResult<ScoreSubmission>.From(failure);
            if (double.IsNaN(score) || double.IsInfinity(score))
                return PlayerResult<ScoreSubmission>.Fail(PlayerError.InvalidInput, "The score is not a number.");
            if (!IsAvailable)
                return PlayerResult<ScoreSubmission>.Fail(PlayerError.NotAvailable,
                    "Install com.unity.services.leaderboards (Tools > Player Kit > Setup Window) to use leaderboards.");

            var best = KnownBest(board.Id);
            if (!ScoreRules.ShouldSubmit(score, best, board.Order, board.OnlyIfBetter))
            {
                PlayerKitSettings.Log($"Score {score} on {board.Id} doesn't beat {best}. Not sent.");
                return PlayerResult<ScoreSubmission>.Ok(new ScoreSubmission(false, false, null));
            }

            if (!PlayerAccount.IsSignedIn) return Queue(board, score, "not signed in");

            var sent = await Send(board.Id, score);
            if (sent.Success) return PlayerResult<ScoreSubmission>.Ok(new ScoreSubmission(true, false, sent.Value));
            if (sent.Error == PlayerError.Offline || sent.Error == PlayerError.ServiceError) return Queue(board, score, "offline");
            return PlayerResult<ScoreSubmission>.From(sent);
        }

        /// <summary>Callback version of <see cref="SubmitScoreAsync"/>. The callback runs on the main thread.</summary>
        public static void SubmitScore(string keyOrId, double score, Action<PlayerResult<ScoreSubmission>> onDone = null) =>
            PlayerKitLoop.Forward(SubmitScoreAsync(keyOrId, score), onDone);

        private static PlayerResult<ScoreSubmission> Queue(Board board, double score, string why)
        {
            if (Pending.Add(board.Id, score, board.Order)) SavePending();
            PlayerKitSettings.Log($"Score {score} on {board.Id} kept for later ({why}).");
            return PlayerResult<ScoreSubmission>.Ok(new ScoreSubmission(false, true, null));
        }

        private static async Task<PlayerResult<LeaderboardEntryData>> Send(string id, double score)
        {
#if PLAYERKIT_LEADERBOARDS && PLAYERKIT_AUTH
            try
            {
                var entry = await Unity.Services.Leaderboards.LeaderboardsService.Instance.AddPlayerScoreAsync(id, score);
                var data = Convert(entry);
                // The leaderboard returns the score it kept (the best one, for "keep best" leaderboards).
                if (data != null) RememberBest(id, data.Score);
                PlayerKitSettings.Log($"Sent {score} to {id}: position {data?.Position}, kept {data?.Score}.");
                return PlayerResult<LeaderboardEntryData>.Ok(data);
            }
            catch (Exception e)
            {
                return ServiceErrors.FromException<LeaderboardEntryData>(e, $"Submitting a score to {id}");
            }
#else
            await Task.CompletedTask;
            return PlayerResult<LeaderboardEntryData>.Fail(PlayerError.NotAvailable, "The Leaderboards package is not installed.");
#endif
        }

        /// <summary>Sends the scores kept while offline. Runs by itself after sign-in.</summary>
        public static async Task<PlayerResult> SendPendingAsync()
        {
            if (_flushing || Pending.Count == 0) return PlayerResult.Ok();
            var ready = await PlayerAccount.RequireSignedIn();
            if (!ready.Success) return ready;
            _flushing = true;
            try
            {
                foreach (var id in Pending.LeaderboardIds)
                {
                    if (!Pending.TryGet(id, out var score)) continue;
                    var sent = await Send(id, score);
                    if (sent.Success || !sent.IsTemporary)
                    {
                        // Sent, or refused for good (unknown leaderboard, bad score): drop it either way.
                        Pending.MarkSent(id, score);
                        SavePending();
                    }
                    if (!sent.Success && sent.IsTemporary) return sent;
                }
                return PlayerResult.Ok();
            }
            finally
            {
                _flushing = false;
            }
        }

        // ── Read ───────────────────────────────────────────────────────────────
        /// <summary>The best <paramref name="count"/> scores (Default Top Count from the settings when 0).</summary>
        public static Task<PlayerResult<LeaderboardPage>> GetTopScoresAsync(string keyOrId, int count = 0) =>
            GetScoresAsync(keyOrId, 0, count > 0 ? count : PlayerKitSettings.Instance.defaultTopCount);

        public static void GetTopScores(string keyOrId, int count, Action<PlayerResult<LeaderboardPage>> onDone) =>
            PlayerKitLoop.Forward(GetTopScoresAsync(keyOrId, count), onDone);

        /// <summary>A page of scores, starting at <paramref name="offset"/> (0 = first place).</summary>
        public static async Task<PlayerResult<LeaderboardPage>> GetScoresAsync(string keyOrId, int offset, int limit)
        {
            if (!Resolve(keyOrId, out var board, out var failure)) return PlayerResult<LeaderboardPage>.From(failure);
            var ready = await RequireReady();
            if (!ready.Success) return PlayerResult<LeaderboardPage>.From(ready);
#if PLAYERKIT_LEADERBOARDS && PLAYERKIT_AUTH
            try
            {
                var options = new Unity.Services.Leaderboards.GetScoresOptions
                {
                    Offset = Math.Max(0, offset),
                    Limit  = Math.Max(1, limit),
                };
                var page = await Unity.Services.Leaderboards.LeaderboardsService.Instance.GetScoresAsync(board.Id, options);
                var entries = ConvertAll(page?.Results);
                NoteOwnEntry(board.Id, entries);
                return PlayerResult<LeaderboardPage>.Ok(new LeaderboardPage(board.Id, entries, page?.Offset ?? offset, page?.Total ?? -1));
            }
            catch (Exception e)
            {
                return ServiceErrors.FromException<LeaderboardPage>(e, $"Loading scores of {board.Id}");
            }
#else
            return PlayerResult<LeaderboardPage>.Fail(PlayerError.NotAvailable, "The Leaderboards package is not installed.");
#endif
        }

        /// <summary>The player's own entry. Fails with NotFound when the player has no score yet.</summary>
        public static async Task<PlayerResult<LeaderboardEntryData>> GetPlayerScoreAsync(string keyOrId)
        {
            if (!Resolve(keyOrId, out var board, out var failure)) return PlayerResult<LeaderboardEntryData>.From(failure);
            var ready = await RequireReady();
            if (!ready.Success) return PlayerResult<LeaderboardEntryData>.From(ready);
#if PLAYERKIT_LEADERBOARDS && PLAYERKIT_AUTH
            try
            {
                var entry = Convert(await Unity.Services.Leaderboards.LeaderboardsService.Instance.GetPlayerScoreAsync(board.Id));
                if (entry == null) return PlayerResult<LeaderboardEntryData>.Fail(PlayerError.NotFound, "The player has no score yet.");
                RememberBest(board.Id, entry.Score);
                return PlayerResult<LeaderboardEntryData>.Ok(entry);
            }
            catch (Exception e)
            {
                // A player with no score yet is an ordinary answer, not a failure worth a console warning.
                if (ServiceErrors.Classify(e).error == PlayerError.NotFound)
                    return PlayerResult<LeaderboardEntryData>.Fail(PlayerError.NotFound, "The player has no score yet.");
                return ServiceErrors.FromException<LeaderboardEntryData>(e, $"Loading the player's score on {board.Id}");
            }
#else
            return PlayerResult<LeaderboardEntryData>.Fail(PlayerError.NotAvailable, "The Leaderboards package is not installed.");
#endif
        }

        public static void GetPlayerScore(string keyOrId, Action<PlayerResult<LeaderboardEntryData>> onDone) =>
            PlayerKitLoop.Forward(GetPlayerScoreAsync(keyOrId), onDone);

        /// <summary>
        /// The scores just above and below the player, <paramref name="range"/> on each side (Default Range from
        /// the settings when 0). Fails with NotFound when the player has no score yet.
        /// </summary>
        public static async Task<PlayerResult<LeaderboardPage>> GetScoresAroundPlayerAsync(string keyOrId, int range = 0)
        {
            if (!Resolve(keyOrId, out var board, out var failure)) return PlayerResult<LeaderboardPage>.From(failure);
            var ready = await RequireReady();
            if (!ready.Success) return PlayerResult<LeaderboardPage>.From(ready);
            if (range <= 0) range = PlayerKitSettings.Instance.defaultRange;
#if PLAYERKIT_LEADERBOARDS && PLAYERKIT_AUTH
            try
            {
                var options = new Unity.Services.Leaderboards.GetPlayerRangeOptions { RangeLimit = range };
                var scores = await Unity.Services.Leaderboards.LeaderboardsService.Instance.GetPlayerRangeAsync(board.Id, options);
                var entries = ConvertAll(scores?.Results);
                var own = NoteOwnEntry(board.Id, entries);
                var offset = entries.Count > 0 ? entries[0].Rank : 0;
                return PlayerResult<LeaderboardPage>.Ok(new LeaderboardPage(board.Id, entries, offset, -1, own));
            }
            catch (Exception e)
            {
                var result = ServiceErrors.FromException<LeaderboardPage>(e, $"Loading scores around the player on {board.Id}");
                return result.Error == PlayerError.NotFound
                    ? PlayerResult<LeaderboardPage>.Fail(PlayerError.NotFound, "The player has no score yet.")
                    : result;
            }
#else
            return PlayerResult<LeaderboardPage>.Fail(PlayerError.NotAvailable, "The Leaderboards package is not installed.");
#endif
        }

        public static void GetScoresAroundPlayer(string keyOrId, int range, Action<PlayerResult<LeaderboardPage>> onDone) =>
            PlayerKitLoop.Forward(GetScoresAroundPlayerAsync(keyOrId, range), onDone);

        /// <summary>
        /// The best <paramref name="count"/> scores, plus the player's own entry at the end when it is not among them
        /// ("Top 10 + you"). Two requests when the player is outside the top.
        /// </summary>
        public static async Task<PlayerResult<LeaderboardPage>> GetTopWithPlayerAsync(string keyOrId, int count = 0)
        {
            var top = await GetTopScoresAsync(keyOrId, count);
            if (!top.Success) return top;
            LeaderboardEntryData own = null;
            foreach (var e in top.Value.Entries)
                if (e.IsCurrentPlayer) own = e;
            if (own == null && PlayerAccount.IsSignedIn)
            {
                var mine = await GetPlayerScoreAsync(keyOrId);
                if (mine.Success) own = mine.Value;
                else if (mine.Error != PlayerError.NotFound) return PlayerResult<LeaderboardPage>.From(mine);
            }
            var page = top.Value;
            var entries = RankWindow.TopWithPlayer(new List<LeaderboardEntryData>(page.Entries), own);
            return PlayerResult<LeaderboardPage>.Ok(new LeaderboardPage(page.LeaderboardId, entries, page.Offset, page.Total, own));
        }

        public static void GetTopWithPlayer(string keyOrId, int count, Action<PlayerResult<LeaderboardPage>> onDone) =>
            PlayerKitLoop.Forward(GetTopWithPlayerAsync(keyOrId, count), onDone);

        private static Task<PlayerResult> RequireReady()
        {
            if (!IsAvailable)
                return Task.FromResult(PlayerResult.Fail(PlayerError.NotAvailable,
                    "Install com.unity.services.leaderboards (Tools > Player Kit > Setup Window) to use leaderboards."));
            return PlayerAccount.RequireSignedIn();
        }

        private static LeaderboardEntryData NoteOwnEntry(string id, IReadOnlyList<LeaderboardEntryData> entries)
        {
            foreach (var e in entries)
            {
                if (!e.IsCurrentPlayer) continue;
                RememberBest(id, e.Score);
                return e;
            }
            return null;
        }

#if PLAYERKIT_LEADERBOARDS && PLAYERKIT_AUTH
        private static LeaderboardEntryData Convert(Unity.Services.Leaderboards.Models.LeaderboardEntry e)
        {
            if (e == null) return null;
            var me = PlayerAccount.PlayerId;
            return new LeaderboardEntryData(e.PlayerId, e.PlayerName, e.Rank, e.Score,
                me != null && e.PlayerId == me, e.Tier, e.UpdatedTime);
        }

        private static List<LeaderboardEntryData> ConvertAll(List<Unity.Services.Leaderboards.Models.LeaderboardEntry> list)
        {
            var result = new List<LeaderboardEntryData>();
            if (list == null) return result;
            foreach (var e in list)
            {
                var data = Convert(e);
                if (data != null) result.Add(data);
            }
            return result;
        }
#endif

        // ── Account changes ────────────────────────────────────────────────────
        internal static void OnSignedIn(string playerId)
        {
            // Best scores belong to a player: forget them when another player signs in on this device.
            var last = PlayerPrefs.GetString(LastPlayerPrefsKey, "");
            if (!string.IsNullOrEmpty(last) && last != playerId) ClearKnownBests();
            PlayerPrefs.SetString(LastPlayerPrefsKey, playerId ?? "");
            if (IsAvailable && Pending.Count > 0) _ = SendPendingAsync();
        }

        internal static void ForgetPlayer()
        {
            ClearKnownBests();
            Pending.Clear();
            SavePending();
            PlayerPrefs.DeleteKey(LastPlayerPrefsKey);
        }

        private static void ClearKnownBests()
        {
            foreach (var def in PlayerKitSettings.Instance.leaderboards)
                if (def != null && !string.IsNullOrEmpty(def.leaderboardId)) PlayerPrefs.DeleteKey(BestPrefsPrefix + def.leaderboardId.Trim());
            foreach (var id in Best.Keys) PlayerPrefs.DeleteKey(BestPrefsPrefix + id);
            Best.Clear();
        }
    }
}
