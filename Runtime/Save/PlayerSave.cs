using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace PlayerKit
{
    /// <summary>
    /// Saves keyed data on the device at once and keeps it in sync with Unity Cloud Save.
    /// <para>
    /// Every Set* call writes to the device (works offline and before sign-in). Changes are uploaded a few
    /// seconds later in one request, and right away when the app goes to the background. After sign-in the
    /// cloud copy is downloaded and merged key by key with <see cref="PlayerKitSettings.conflictRule"/>;
    /// keys that changed are listed in <see cref="DataChanged"/>.
    /// </para>
    /// Keys: 1 to 255 letters, digits, '_' or '-'.
    /// </summary>
    public static class PlayerSave
    {
        /// <summary>Raised on the main thread with the keys a sync changed on this device. Reload them from here.</summary>
#pragma warning disable CS0414 // used only when the Cloud Save package is installed
        public static event Action<IReadOnlyList<string>> DataChanged;
#pragma warning restore CS0414
        /// <summary>Raised on the main thread after each download-and-merge, with its result.</summary>
        public static event Action<PlayerResult> Synced;

        /// <summary>Used when the conflict rule is Custom. Gets the key, the device value and the cloud value (null = deleted).</summary>
        public static SaveConflictResolver ConflictResolver { get; set; }

        private static readonly SaveCache Cache = new SaveCache();
        private static readonly SaveScheduler Scheduler = new SaveScheduler();
        private static bool _loaded;
        private static bool _fileDirty;
        private static double _fileDirtySince;
        private static Task<PlayerResult> _syncTask;
        private static Task<PlayerResult> _uploadTask;
#pragma warning disable CS0414
        private static int _uploadFailures;
#pragma warning restore CS0414
        private const double FileWriteDelay = 0.25;

        /// <summary>True when the Cloud Save package is installed.</summary>
        public static bool IsCloudAvailable
        {
            get
            {
#if PLAYERKIT_CLOUDSAVE && PLAYERKIT_AUTH
                return true;
#else
                return false;
#endif
            }
        }

        /// <summary>True while a download-and-merge is running.</summary>
        public static bool IsSyncing => _syncTask != null && !_syncTask.IsCompleted;
        public static bool IsUploading => _uploadTask != null && !_uploadTask.IsCompleted;
        /// <summary>Changes on this device that the cloud doesn't have yet.</summary>
        public static bool HasUnsyncedChanges { get { EnsureLoaded(); return Cache.HasDirty; } }
        /// <summary>When the last sync finished (UTC), or null.</summary>
        public static DateTime? LastSyncTime { get; private set; }

        // ── Lifecycle ──────────────────────────────────────────────────────────
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            DataChanged = null;
            Synced = null;
            ConflictResolver = null;
            Cache.Clear();
            Scheduler.Reset();
            _loaded = false;
            _fileDirty = false;
            _syncTask = null;
            _uploadTask = null;
            _uploadFailures = 0;
            LastSyncTime = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot()
        {
            PlayerKitLoop.Tick -= OnTick;
            PlayerKitLoop.Tick += OnTick;
            PlayerKitLoop.FocusChanged -= OnFocusChanged;
            PlayerKitLoop.FocusChanged += OnFocusChanged;
            PlayerKitLoop.Quitting -= SaveLocalNow;
            PlayerKitLoop.Quitting += SaveLocalNow;
        }

        private static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            LocalSaveFile.Load(Cache);
            if (Cache.HasDirty) Scheduler.NotifyChange(PlayerKitLoop.Now);
        }

        private static void ApplyTiming()
        {
            var s = PlayerKitSettings.Instance;
            Scheduler.Delay       = Math.Max(0.5, s.uploadDelay);
            Scheduler.MaxWait     = Math.Max(Scheduler.Delay, s.maxUploadWait);
            Scheduler.MinInterval = Math.Max(1, s.minSecondsBetweenUploads);
        }

        private static void OnTick()
        {
            var now = PlayerKitLoop.Now;
            if (_fileDirty && now - _fileDirtySince >= FileWriteDelay) SaveLocalNow();

            if (!CloudUsable || IsUploading || IsSyncing) return;
            ApplyTiming();
            if (Scheduler.IsDue(now)) Flush(now);
        }

        private static void OnFocusChanged(bool focused)
        {
            if (focused) return;
            SaveLocalNow();
            var now = PlayerKitLoop.Now;
            if (PlayerKitSettings.Instance.uploadOnPause && CloudUsable && !IsUploading && !IsSyncing &&
                Scheduler.CanFlushNow(now))
                Flush(now);
        }

        // Uploads, or merges first when this device hasn't synced with the signed-in player yet.
        private static void Flush(double now)
        {
            if (Cache.OwnerPlayerId == PlayerAccount.PlayerId)
            {
                _ = UploadAsync();
                return;
            }
            Scheduler.FlushStarted(now);
            _ = SyncAsync();
        }

        internal static void OnSignedIn()
        {
            EnsureLoaded();
            if (!PlayerKitSettings.Instance.cloudSaveEnabled || !IsCloudAvailable) return;
            if (PlayerKitSettings.Instance.syncOnSignIn) _ = SyncAsync();
            else if (Cache.HasDirty) Scheduler.NotifyChange(PlayerKitLoop.Now);
        }

        private static bool CloudUsable =>
            IsCloudAvailable && PlayerKitSettings.Instance.cloudSaveEnabled && PlayerAccount.IsSignedIn;

        // ── Local API ──────────────────────────────────────────────────────────
        public static bool HasKey(string key) { EnsureLoaded(); return Cache.Has(key); }

        /// <summary>The saved keys (not deleted ones).</summary>
        public static IReadOnlyList<string> Keys { get { EnsureLoaded(); return Cache.Keys.ToList(); } }

        /// <summary>Saves a string. Returns false when the key is not valid.</summary>
        public static bool SetString(string key, string value)
        {
            if (!CheckKey(key)) return false;
            EnsureLoaded();
            if (Cache.Set(key, value ?? "", PlayerKitLoop.UnixMillisNow)) Changed();
            return true;
        }

        public static string GetString(string key, string defaultValue = "")
        {
            EnsureLoaded();
            return Cache.Get(key) ?? defaultValue;
        }

        public static bool SetInt(string key, int value) => SetString(key, value.ToString(CultureInfo.InvariantCulture));

        public static int GetInt(string key, int defaultValue = 0) =>
            int.TryParse(GetString(key, null), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : defaultValue;

        public static bool SetLong(string key, long value) => SetString(key, value.ToString(CultureInfo.InvariantCulture));

        public static long GetLong(string key, long defaultValue = 0) =>
            long.TryParse(GetString(key, null), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : defaultValue;

        public static bool SetFloat(string key, float value) => SetString(key, value.ToString("R", CultureInfo.InvariantCulture));

        public static float GetFloat(string key, float defaultValue = 0f) =>
            float.TryParse(GetString(key, null), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : defaultValue;

        public static bool SetBool(string key, bool value) => SetString(key, value ? "1" : "0");

        public static bool GetBool(string key, bool defaultValue = false)
        {
            var text = GetString(key, null);
            return text == null ? defaultValue : text == "1" || text.Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Saves an object as JSON with JsonUtility (a [Serializable] class or struct with public or [SerializeField] fields).</summary>
        public static bool SetObject<T>(string key, T value)
        {
            if (value == null) return DeleteKey(key);
            string json;
            try { json = JsonUtility.ToJson(value); }
            catch (Exception e)
            {
                PlayerKitSettings.Error($"Could not save \"{key}\" as JSON: {e.Message}");
                return false;
            }
            return SetString(key, json);
        }

        /// <summary>Loads an object saved with <see cref="SetObject{T}"/>. Returns default when the key is missing or not valid JSON.</summary>
        public static T GetObject<T>(string key, T defaultValue = default)
        {
            return TryGetObject<T>(key, out var value) ? value : defaultValue;
        }

        public static bool TryGetObject<T>(string key, out T value)
        {
            value = default;
            var json = GetString(key, null);
            if (string.IsNullOrEmpty(json)) return false;
            try
            {
                value = JsonUtility.FromJson<T>(json);
                return value != null;
            }
            catch (Exception e)
            {
                PlayerKitSettings.Warn($"Saved \"{key}\" is not valid JSON for {typeof(T).Name}: {e.Message}");
                return false;
            }
        }

        /// <summary>Deletes a key here, and in the cloud on the next upload.</summary>
        public static bool DeleteKey(string key)
        {
            if (!CheckKey(key)) return false;
            EnsureLoaded();
            if (Cache.Delete(key, PlayerKitLoop.UnixMillisNow)) Changed();
            return true;
        }

        /// <summary>Writes pending changes to the device now, instead of a moment later.</summary>
        public static void SaveLocalNow()
        {
            if (!_loaded || !_fileDirty) return;
            if (LocalSaveFile.Save(Cache)) _fileDirty = false;
        }

        private static void Changed()
        {
            var now = PlayerKitLoop.Now;
            if (!_fileDirty) _fileDirtySince = now;
            _fileDirty = true;
            Scheduler.NotifyChange(now);
            // Outside play mode (Edit Mode tests, editor scripts) nothing ticks, so write at once.
            if (!Application.isPlaying) SaveLocalNow();
        }

        private static bool CheckKey(string key)
        {
            if (SaveKeys.IsValid(key)) return true;
            PlayerKitSettings.Error($"\"{key}\" is not a valid save key. Use 1 to 255 letters, digits, '_' or '-'.");
            return false;
        }

        // ── Cloud ──────────────────────────────────────────────────────────────
        /// <summary>
        /// Downloads the cloud save, merges it with this device's save and uploads what the cloud is missing.
        /// Runs by itself after sign-in; call it again for a "Sync now" button.
        /// </summary>
        public static Task<PlayerResult> SyncAsync()
        {
            if (IsSyncing) return _syncTask;
            return _syncTask = RunSync(allowConflictRetry: true);
        }

        /// <summary>Callback version of <see cref="SyncAsync"/>. The callback runs on the main thread.</summary>
        public static void Sync(Action<PlayerResult> onDone = null) => PlayerKitLoop.Forward(SyncAsync(), onDone);

        /// <summary>Uploads pending changes now, skipping the delay. The rate limit still applies.</summary>
        public static Task<PlayerResult> UploadNowAsync()
        {
            var check = CheckCloud();
            if (!check.Success) return Task.FromResult(check);
            if (Cache.OwnerPlayerId != PlayerAccount.PlayerId) return SyncAsync();
            if (IsUploading) return _uploadTask;
            if (!Cache.HasDirty) return Task.FromResult(PlayerResult.Ok());
            var now = PlayerKitLoop.Now;
            if (now < Scheduler.BlockedUntil)
                return Task.FromResult(PlayerResult.Fail(PlayerError.RateLimited, "Uploads are paused after a rate limit.",
                    (float)(Scheduler.BlockedUntil - now)));
            return UploadAsync();
        }

        private static PlayerResult CheckCloud()
        {
            EnsureLoaded();
            if (!IsCloudAvailable)
                return PlayerResult.Fail(PlayerError.NotAvailable,
                    "Install com.unity.services.cloudsave (Tools > Player Kit > Setup Window) to use Cloud Save. The save on this device still works.");
            if (!PlayerKitSettings.Instance.cloudSaveEnabled)
                return PlayerResult.Fail(PlayerError.NotConfigured, "Cloud Save is turned off in the Player Kit settings.");
            if (!PlayerAccount.IsSignedIn)
                return PlayerResult.Fail(PlayerError.NotSignedIn, "The player is not signed in yet. Changes stay on this device until then.");
            return PlayerResult.Ok();
        }

        private static async Task<PlayerResult> RunSync(bool allowConflictRetry)
        {
            var check = CheckCloud();
            if (!check.Success) return Finish(check);
            if (IsUploading) await _uploadTask;
#if PLAYERKIT_CLOUDSAVE && PLAYERKIT_AUTH
            Dictionary<string, Unity.Services.CloudSave.Models.Item> items;
            try
            {
                items = await Unity.Services.CloudSave.CloudSaveService.Instance.Data.Player.LoadAllAsync();
            }
            catch (Exception e)
            {
                var failure = ServiceErrors.FromException(e, "Loading the cloud save");
                // Keep the changes pending and wait before the next try, so a failing sync isn't retried every frame.
                var wait = failure.RetryAfter > 0 ? failure.RetryAfter : RetryBackoff.Delay(_uploadFailures++);
                Scheduler.FlushFailed(PlayerKitLoop.Now, failure.IsTemporary ? wait : RetryBackoff.Max);
                return Finish(failure);
            }

            var playerId = PlayerAccount.PlayerId;
            if (playerId == null) return Finish(PlayerResult.Fail(PlayerError.NotSignedIn, "Signed out during the sync."));

            var cloud = new Dictionary<string, CloudValue>();
            foreach (var pair in items)
            {
                var item = pair.Value;
                if (item == null) continue;
                string text;
                try { text = item.Value?.GetAsString() ?? ""; }
                catch (Exception) { text = ""; }
                var fallback = item.Modified.HasValue ? new DateTimeOffset(DateTime.SpecifyKind(item.Modified.Value, DateTimeKind.Utc)).ToUnixTimeMilliseconds() : 1;
                cloud[pair.Key] = SaveEnvelope.Unwrap(text, fallback, item.WriteLock);
            }

            // Planned and applied in one go on the main thread, so changes the game made during the download are included.
            var rule = PlayerKitSettings.Instance.conflictRule;
            var plan = SyncPlanner.Plan(Cache, cloud, playerId, rule, ConflictResolver);
            Cache.Apply(plan);
            Cache.OwnerPlayerId = playerId;
            MarkFileDirty();
            SaveLocalNow();
            PlayerKitSettings.Log("Cloud sync: " + SyncPlanner.Describe(plan));

            if (plan.ChangedKeys.Count > 0)
            {
                var keys = plan.ChangedKeys.Distinct().ToList();
                var handler = DataChanged;
                if (handler != null) PlayerKitLoop.SafeInvoke(() => handler(keys));
            }

            if (Cache.HasDirty)
            {
                var upload = await UploadAsync(allowConflictRetry);
                if (!upload.Success) return Finish(upload);
            }
            LastSyncTime = DateTime.UtcNow;
            return Finish(PlayerResult.Ok());
#else
            await Task.CompletedTask;
            return Finish(PlayerResult.Fail(PlayerError.NotAvailable, "The Cloud Save package is not installed."));
#endif
        }

        private static PlayerResult Finish(PlayerResult result)
        {
            var handler = Synced;
            if (handler != null) PlayerKitLoop.Post(() => handler(result));
            return result;
        }

        private static void MarkFileDirty()
        {
            if (!_fileDirty) _fileDirtySince = PlayerKitLoop.Now;
            _fileDirty = true;
        }

        private static Task<PlayerResult> UploadAsync(bool allowConflictRetry = true)
        {
            if (IsUploading) return _uploadTask;
            return _uploadTask = RunUpload(allowConflictRetry);
        }

        private static async Task<PlayerResult> RunUpload(bool allowConflictRetry)
        {
            var now = PlayerKitLoop.Now;
            Scheduler.FlushStarted(now);
            var batch = Cache.SnapshotDirty();
            if (batch.Count == 0) return PlayerResult.Ok();
#if PLAYERKIT_CLOUDSAVE && PLAYERKIT_AUTH
            var player = Unity.Services.CloudSave.CloudSaveService.Instance.Data.Player;
            var saves = batch.Where(r => !r.deleted).ToList();
            var deletes = batch.Where(r => r.deleted).ToList();
            var sent = new List<SaveRecord>();
            var locks = new Dictionary<string, string>();
            try
            {
                if (saves.Count > 0)
                {
                    var data = new Dictionary<string, Unity.Services.CloudSave.Models.SaveItem>();
                    foreach (var r in saves)
                        data[r.key] = new Unity.Services.CloudSave.Models.SaveItem(
                            SaveEnvelope.Wrap(r.value, r.modified), string.IsNullOrEmpty(r.writeLock) ? null : r.writeLock);
                    var result = await player.SaveAsync(data);
                    if (result != null) foreach (var pair in result) locks[pair.Key] = pair.Value;
                    sent.AddRange(saves);
                }
                foreach (var r in deletes)
                {
                    // Never send an empty key: before Cloud Save 3.4.2 that deleted every key of the player.
                    if (!SaveKeys.IsValid(r.key)) { sent.Add(r); continue; }
                    try
                    {
                        var options = new Unity.Services.CloudSave.Models.Data.Player.DeleteOptions();
                        if (!string.IsNullOrEmpty(r.writeLock)) options.WriteLock = r.writeLock;
                        await player.DeleteAsync(r.key, options);
                    }
                    catch (Exception e) when (ServiceErrors.Classify(e).error == PlayerError.NotFound)
                    {
                        // Already gone.
                    }
                    sent.Add(r);
                }
                Cache.MarkUploaded(sent, locks);
                MarkFileDirty();
                _uploadFailures = 0;
                PlayerKitSettings.Log($"Uploaded {saves.Count} keys, deleted {deletes.Count}.");
                return PlayerResult.Ok();
            }
            catch (Exception e)
            {
                if (sent.Count > 0) { Cache.MarkUploaded(sent, locks); MarkFileDirty(); }
                var failure = ServiceErrors.FromException(e, "Uploading the save");
                var retry = failure.RetryAfter > 0 ? failure.RetryAfter : RetryBackoff.Delay(_uploadFailures++);
                if (failure.Error == PlayerError.Conflict && allowConflictRetry)
                {
                    // Another device wrote first: merge with its data, then upload once more.
                    PlayerKitSettings.Log("The cloud save changed on another device. Merging again.");
                    _uploadTask = null;
                    _syncTask = RunSync(allowConflictRetry: false);
                    return await _syncTask;
                }
                Scheduler.FlushFailed(PlayerKitLoop.Now, failure.IsTemporary || failure.Error == PlayerError.Conflict ? retry : RetryBackoff.Max);
                return failure;
            }
#else
            await Task.CompletedTask;
            return PlayerResult.Fail(PlayerError.NotAvailable, "The Cloud Save package is not installed.");
#endif
        }

        /// <summary>
        /// Deletes the whole save on this device and, with <paramref name="includeCloud"/>, every Cloud Save key of the
        /// player (for account deletion requests). The device copy is deleted even when the cloud call fails.
        /// </summary>
        public static async Task<PlayerResult> DeleteAllAsync(bool includeCloud = true)
        {
            EnsureLoaded();
            var owner = Cache.OwnerPlayerId;
            Cache.Clear();
            Scheduler.Reset();
            LocalSaveFile.Delete();
            _fileDirty = false;
            if (!includeCloud) return PlayerResult.Ok();

            var check = CheckCloud();
            if (!check.Success) return check;
#if PLAYERKIT_CLOUDSAVE && PLAYERKIT_AUTH
            try
            {
                if (IsUploading) await _uploadTask;
                await Unity.Services.CloudSave.CloudSaveService.Instance.Data.Player.DeleteAllAsync();
                Cache.OwnerPlayerId = PlayerAccount.PlayerId ?? owner;
                PlayerKitSettings.Log("Deleted all Cloud Save data of the player.");
                return PlayerResult.Ok();
            }
            catch (Exception e)
            {
                return ServiceErrors.FromException(e, "Deleting the cloud save");
            }
#else
            await Task.CompletedTask;
            return PlayerResult.Fail(PlayerError.NotAvailable, "The Cloud Save package is not installed.");
#endif
        }

        // ── Tests ──────────────────────────────────────────────────────────────
        internal static void ResetForTests(string filePath)
        {
            ResetStatics();
            LocalSaveFile.SetPathForTests(filePath);
        }

        internal static SaveCache CacheForTests { get { EnsureLoaded(); return Cache; } }
    }
}
