using System;
using System.Collections.Generic;
using System.Linq;

namespace PlayerKit
{
    /// <summary>What to do when the same key changed on this device and in the cloud since the last sync.</summary>
    public enum ConflictRule
    {
        /// <summary>The value written last wins (by the device clocks that wrote them). Ties go to the cloud.</summary>
        NewestWins = 0,
        /// <summary>The cloud value always wins.</summary>
        CloudWins = 1,
        /// <summary>This device's value always wins.</summary>
        LocalWins = 2,
        /// <summary>The game decides, through <see cref="SaveConflictResolver"/>. Without one, NewestWins is used.</summary>
        Custom = 3,
    }

    /// <summary>
    /// Picks or builds the value to keep when a key changed in two places.
    /// A null value means the key was deleted on that side. Return the value to keep, or null to delete the key.
    /// </summary>
    public delegate string SaveConflictResolver(string key, string localValue, string cloudValue);

    /// <summary>The changes a sync makes. Built by <see cref="SyncPlanner"/>, applied by <see cref="SaveCache.Apply"/>.</summary>
    public sealed class SyncPlan
    {
        /// <summary>Cloud values to store on this device.</summary>
        public readonly List<SaveRecord> TakeCloud = new List<SaveRecord>();
        /// <summary>Keys to remove from this device (deleted on another device, or belonging to another account).</summary>
        public readonly List<string> RemoveLocal = new List<string>();
        /// <summary>Records to send to the cloud: values to save, or deleted markers to delete.</summary>
        public readonly List<SaveRecord> Upload = new List<SaveRecord>();
        /// <summary>Keys that match the cloud already.</summary>
        public readonly List<SaveRecord> MarkSynced = new List<SaveRecord>();
        /// <summary>Keys whose value on this device changes, so the game can reload them.</summary>
        public readonly List<string> ChangedKeys = new List<string>();
        /// <summary>How many keys changed in both places.</summary>
        public int Conflicts;

        public bool HasUploads => Upload.Count > 0;
    }

    /// <summary>
    /// Compares the device copy with the cloud copy key by key and decides what each side gets.
    /// <list type="bullet">
    /// <item>Only one side changed since the last sync: that side wins.</item>
    /// <item>Both changed: the <see cref="ConflictRule"/> decides.</item>
    /// <item>The device data belongs to another account: the cloud copy replaces it, unless the cloud is empty.</item>
    /// </list>
    /// </summary>
    public static class SyncPlanner
    {
        public static SyncPlan Plan(SaveCache local, IDictionary<string, CloudValue> cloud, string playerId,
            ConflictRule rule, SaveConflictResolver resolver = null)
        {
            if (local == null) throw new ArgumentNullException(nameof(local));
            cloud = cloud ?? new Dictionary<string, CloudValue>();
            var plan = new SyncPlan();

            var foreign = local.OwnerPlayerId != null && playerId != null && local.OwnerPlayerId != playerId;
            if (foreign && cloud.Count > 0)
            {
                PlanReplaceWithCloud(local, cloud, plan);
                return plan;
            }

            foreach (var record in local.Records)
            {
                if (cloud.TryGetValue(record.key, out var remote))
                    PlanBoth(record, remote, rule, resolver, plan, foreign);
                else
                    PlanLocalOnly(record, plan, foreign);
            }

            foreach (var pair in cloud)
            {
                if (local.GetRecord(pair.Key) != null) continue;
                plan.TakeCloud.Add(FromCloud(pair.Key, pair.Value));
                plan.ChangedKeys.Add(pair.Key);
            }
            return plan;
        }

        // Another account's data on this device and a cloud save to load: the cloud copy wins outright.
        private static void PlanReplaceWithCloud(SaveCache local, IDictionary<string, CloudValue> cloud, SyncPlan plan)
        {
            foreach (var record in local.Records)
            {
                if (cloud.ContainsKey(record.key)) continue;
                plan.RemoveLocal.Add(record.key);
                if (!record.deleted) plan.ChangedKeys.Add(record.key);
            }
            foreach (var pair in cloud)
            {
                var record = local.GetRecord(pair.Key);
                plan.TakeCloud.Add(FromCloud(pair.Key, pair.Value));
                if (record == null || record.deleted || record.value != pair.Value.Value) plan.ChangedKeys.Add(pair.Key);
            }
        }

        private static void PlanLocalOnly(SaveRecord record, SyncPlan plan, bool foreign)
        {
            if (record.deleted)
            {
                // Already gone from the cloud: drop the marker.
                plan.RemoveLocal.Add(record.key);
                return;
            }
            if (!foreign && record.WasSynced && !record.dirty)
            {
                // The cloud had it, nobody here changed it, and now it's gone: deleted on another device.
                plan.RemoveLocal.Add(record.key);
                plan.ChangedKeys.Add(record.key);
                return;
            }
            // New here, or changed here after being deleted elsewhere (keeping data beats losing it).
            plan.Upload.Add(AsUpload(record, record.value, false, record.modified, 0, null));
        }

        private static void PlanBoth(SaveRecord record, CloudValue remote, ConflictRule rule,
            SaveConflictResolver resolver, SyncPlan plan, bool foreign)
        {
            var same = !record.deleted && record.value == remote.Value;
            if (same)
            {
                // Same value in both places (even if written twice): nothing to send.
                plan.MarkSynced.Add(new SaveRecord(record.key, record.value, remote.Modified) { writeLock = remote.WriteLock });
                return;
            }

            var cloudChanged = foreign || record.syncedModified != remote.Modified;
            if (!record.dirty)
            {
                // Unchanged here: take whatever the cloud has now.
                if (cloudChanged || record.deleted) TakeCloud(record, remote, plan);
                else plan.MarkSynced.Add(new SaveRecord(record.key, record.value, remote.Modified) { writeLock = remote.WriteLock });
                return;
            }

            if (!cloudChanged)
            {
                // Changed only here: send it, with the cloud's write lock.
                plan.Upload.Add(AsUpload(record, record.value, record.deleted, record.modified, remote.Modified, remote.WriteLock));
                return;
            }

            // Changed in both places.
            plan.Conflicts++;
            if (rule == ConflictRule.Custom && resolver != null)
            {
                string merged;
                try { merged = resolver(record.key, record.deleted ? null : record.value, remote.Value); }
                catch (Exception) { merged = PickNewest(record, remote) ? remote.Value : (record.deleted ? null : record.value); }
                ApplyChoice(record, remote, merged, plan);
                return;
            }

            bool cloudWins;
            switch (rule)
            {
                case ConflictRule.CloudWins: cloudWins = true; break;
                case ConflictRule.LocalWins: cloudWins = false; break;
                default:                     cloudWins = PickNewest(record, remote); break;
            }
            if (cloudWins) TakeCloud(record, remote, plan);
            else plan.Upload.Add(AsUpload(record, record.value, record.deleted, record.modified, remote.Modified, remote.WriteLock));
        }

        // True when the cloud copy is the newer one. Ties go to the cloud, so every device settles on the same value.
        private static bool PickNewest(SaveRecord record, CloudValue remote) => remote.Modified >= record.modified;

        private static void ApplyChoice(SaveRecord record, CloudValue remote, string chosen, SyncPlan plan)
        {
            if (chosen != null && chosen == remote.Value)
            {
                TakeCloud(record, remote, plan);
                return;
            }
            // A new or local value (or a delete) goes up, written later than both.
            var time = Math.Max(record.modified, remote.Modified) + 1;
            var before = record.deleted ? null : record.value;
            plan.Upload.Add(AsUpload(record, chosen, chosen == null, time, remote.Modified, remote.WriteLock));
            if (before != chosen) plan.ChangedKeys.Add(record.key);
        }

        private static void TakeCloud(SaveRecord record, CloudValue remote, SyncPlan plan)
        {
            plan.TakeCloud.Add(FromCloud(record.key, remote));
            if (record.deleted || record.value != remote.Value) plan.ChangedKeys.Add(record.key);
        }

        private static SaveRecord FromCloud(string key, CloudValue remote) =>
            new SaveRecord(key, remote.Value, remote.Modified) { syncedModified = remote.Modified, writeLock = remote.WriteLock };

        private static SaveRecord AsUpload(SaveRecord record, string value, bool deleted, long modified,
            long syncedModified, string writeLock) =>
            new SaveRecord(record.key, deleted ? null : value, modified)
            {
                deleted        = deleted,
                dirty          = true,
                syncedModified = syncedModified,
                writeLock      = writeLock,
            };

        /// <summary>The keys in a plan that will be sent, for logging.</summary>
        public static string Describe(SyncPlan plan) =>
            $"take {plan.TakeCloud.Count}, remove {plan.RemoveLocal.Count}, upload {plan.Upload.Count}, " +
            $"in sync {plan.MarkSynced.Count}, conflicts {plan.Conflicts}" +
            (plan.ChangedKeys.Count > 0 ? " (" + string.Join(", ", plan.ChangedKeys.Take(10)) + ")" : "");
    }
}
