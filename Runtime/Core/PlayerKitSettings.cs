using System;
using System.Collections.Generic;
using UnityEngine;

namespace PlayerKit
{
    /// <summary>A leaderboard the game uses: a short key for code, and the ID from the Unity Dashboard.</summary>
    [Serializable]
    public class LeaderboardDefinition
    {
        [Tooltip("The name your code uses, for example \"high_score\".")]
        public string key = "";
        [Tooltip("The leaderboard ID from the Unity Dashboard (Leaderboards > your leaderboard).")]
        public string leaderboardId = "";
        [Tooltip("Must match the sort order set in the Unity Dashboard.")]
        public ScoreOrder order = ScoreOrder.HigherIsBetter;
        [Tooltip("Skip sending a score that doesn't beat the player's best. Saves requests.")]
        public bool submitOnlyIfBetter = true;
        [Tooltip("How scores are shown in a LeaderboardView.")]
        public ScoreFormat format = ScoreFormat.Integer;
    }

    /// <summary>
    /// Player Kit settings. One asset lives at Resources/PlayerKit/PlayerKitSettings;
    /// Tools > Player Kit > Setup Window creates it. Without it, the defaults below are used.
    /// </summary>
    [CreateAssetMenu(fileName = "PlayerKitSettings", menuName = "Player Kit/Settings")]
    public class PlayerKitSettings : ScriptableObject
    {
        internal const string ResourcePath = "PlayerKit/PlayerKitSettings";

        [Header("Sign-in")]
        [Tooltip("Start Unity Gaming Services and sign the player in anonymously when the game starts.")]
        public bool signInOnStart = true;
        [Tooltip("Try again with growing waits (5 s up to 2 min) when sign-in fails because the device is offline.")]
        public bool retrySignIn = true;
        [Tooltip("Unity Cloud environment name. Leave empty for the default (production).")]
        public string environmentName = "";

        [Header("Cloud Save")]
        [Tooltip("Upload saved keys to Cloud Save when signed in. Saving on the device always works.")]
        public bool cloudSaveEnabled = true;
        [Tooltip("What to keep when a key changed on this device and in the cloud since the last sync.")]
        public ConflictRule conflictRule = ConflictRule.NewestWins;
        [Tooltip("Download and merge the cloud save right after sign-in.")]
        public bool syncOnSignIn = true;
        [Min(0.5f), Tooltip("Seconds to wait after the last change before uploading.")]
        public float uploadDelay = 3f;
        [Min(1f), Tooltip("Upload after this many seconds even if changes keep coming.")]
        public float maxUploadWait = 30f;
        [Min(1f), Tooltip("Never upload more often than this. Keeps the game under Cloud Save's rate limits.")]
        public float minSecondsBetweenUploads = 10f;
        [Tooltip("Upload pending changes right away when the app goes to the background.")]
        public bool uploadOnPause = true;

        [Header("Leaderboards")]
        public List<LeaderboardDefinition> leaderboards = new List<LeaderboardDefinition>();
        [Min(1), Tooltip("Rows fetched by GetTopScoresAsync when no count is given.")]
        public int defaultTopCount = 10;
        [Min(1), Tooltip("Rows above and below the player fetched by GetScoresAroundPlayerAsync when no range is given.")]
        public int defaultRange = 5;

        [Header("Debug")]
        public bool verboseLogs;

        // ── Lookup ─────────────────────────────────────────────────────────────
        /// <summary>The leaderboard with this key, or with this dashboard ID. Null when neither matches.</summary>
        public LeaderboardDefinition GetLeaderboard(string keyOrId)
        {
            if (string.IsNullOrEmpty(keyOrId) || leaderboards == null) return null;
            foreach (var lb in leaderboards)
                if (lb != null && lb.key == keyOrId) return lb;
            foreach (var lb in leaderboards)
                if (lb != null && lb.leaderboardId == keyOrId) return lb;
            return null;
        }

        /// <summary>Problems with the settings, for the setup window and tests. Empty when all is fine.</summary>
        public List<string> Validate()
        {
            var problems = new List<string>();
            if (maxUploadWait < uploadDelay)
                problems.Add("Max Upload Wait is shorter than Upload Delay, so uploads wait only Max Upload Wait.");
            var keys = new HashSet<string>();
            var ids  = new HashSet<string>();
            for (var i = 0; i < (leaderboards?.Count ?? 0); i++)
            {
                var lb = leaderboards[i];
                var label = $"Leaderboard {i + 1}";
                if (lb == null) continue;
                if (string.IsNullOrWhiteSpace(lb.key)) problems.Add($"{label} has no key.");
                else if (!keys.Add(lb.key)) problems.Add($"{label}: the key \"{lb.key}\" is used twice.");
                if (string.IsNullOrWhiteSpace(lb.leaderboardId)) problems.Add($"{label} ({lb.key}) has no leaderboard ID.");
                else if (!ids.Add(lb.leaderboardId)) problems.Add($"{label}: the ID \"{lb.leaderboardId}\" is used twice.");
            }
            return problems;
        }

        // ── Loader ─────────────────────────────────────────────────────────────
        private static PlayerKitSettings _instance;
        private static bool _warned;

        /// <summary>The settings asset, or a default copy when there is none (never null).</summary>
        public static PlayerKitSettings Instance
        {
            get
            {
                if (_instance != null) return _instance;
                _instance = Resources.Load<PlayerKitSettings>(ResourcePath);
                if (_instance != null) return _instance;

                if (!_warned)
                {
                    _warned = true;
                    Debug.LogWarning("[PlayerKit] No PlayerKitSettings in Resources/PlayerKit. Using the defaults. " +
                                     "Open Tools > Player Kit > Setup Window to create it.");
                }
                _instance = CreateInstance<PlayerKitSettings>();
                _instance.hideFlags = HideFlags.DontSave;
                return _instance;
            }
        }

        /// <summary>True when the settings asset exists in Resources.</summary>
        public static bool HasAsset => Instance != null && Instance.hideFlags != HideFlags.DontSave;

        // Supports Enter Play Mode without a domain reload.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _instance = null;
            _warned = false;
        }

        /// <summary>Overrides the settings, for tests. Pass null to load the asset again.</summary>
        internal static void SetInstanceForTests(PlayerKitSettings settings) => _instance = settings;

        // ── Logging ────────────────────────────────────────────────────────────
        /// <summary>Logs only when Verbose Logs is on.</summary>
        public static void Log(string message)
        {
            if (Instance.verboseLogs) Debug.Log("[PlayerKit] " + message);
        }

        internal static void Warn(string message) => Debug.LogWarning("[PlayerKit] " + message);

        internal static void Error(string message) => Debug.LogError("[PlayerKit] " + message);
    }
}
