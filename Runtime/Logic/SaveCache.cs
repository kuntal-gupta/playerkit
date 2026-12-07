using System;
using System.Collections.Generic;
using System.Linq;

namespace PlayerKit
{
    /// <summary>
    /// The saved keys on this device, with what still has to go to the cloud.
    /// Plain C#: it knows nothing about files or Unity, so it can be tested anywhere.
    /// </summary>
    public sealed class SaveCache
    {
        private readonly Dictionary<string, SaveRecord> _records = new Dictionary<string, SaveRecord>(StringComparer.Ordinal);

        /// <summary>The player ID this data was last synced with. Null until the first sync.</summary>
        public string OwnerPlayerId { get; set; }

        public int Count => _records.Count(r => !r.Value.deleted);

        public bool HasDirty => _records.Values.Any(r => r.dirty);

        public IEnumerable<string> Keys => _records.Values.Where(r => !r.deleted).Select(r => r.key);

        public IReadOnlyCollection<SaveRecord> Records => _records.Values;

        public bool Has(string key) => key != null && _records.TryGetValue(key, out var r) && !r.deleted;

        public string Get(string key) =>
            key != null && _records.TryGetValue(key, out var r) && !r.deleted ? r.value : null;

        public SaveRecord GetRecord(string key) =>
            key != null && _records.TryGetValue(key, out var r) ? r : null;

        /// <summary>Stores a value. Returns false when it was already stored with that value.</summary>
        public bool Set(string key, string value, long now)
        {
            value = value ?? "";
            if (_records.TryGetValue(key, out var record))
            {
                if (!record.deleted && record.value == value) return false;
                record.value    = value;
                record.deleted  = false;
                record.modified = NextTime(record.modified, now);
                record.dirty    = true;
                return true;
            }
            _records[key] = new SaveRecord(key, value, now) { dirty = true };
            return true;
        }

        /// <summary>
        /// Deletes a key. A key the cloud may have is kept as a deleted marker until the cloud copy is deleted too.
        /// </summary>
        public bool Delete(string key, long now)
        {
            if (key == null || !_records.TryGetValue(key, out var record) || record.deleted) return false;
            // Created after the last sync and never uploaded: the cloud can't have it.
            if (OwnerPlayerId != null && !record.WasSynced && string.IsNullOrEmpty(record.writeLock))
            {
                _records.Remove(key);
                return true;
            }
            record.deleted  = true;
            record.value    = null;
            record.modified = NextTime(record.modified, now);
            record.dirty    = true;
            return true;
        }

        /// <summary>Copies of the records waiting for upload, so later changes don't alter what is being sent.</summary>
        public List<SaveRecord> SnapshotDirty() => _records.Values.Where(r => r.dirty).Select(r => r.Clone()).ToList();

        /// <summary>
        /// Marks uploaded records as synced. A record changed again while it was uploading stays dirty.
        /// </summary>
        public void MarkUploaded(IEnumerable<SaveRecord> uploaded, IDictionary<string, string> newWriteLocks = null)
        {
            foreach (var sent in uploaded)
            {
                if (!_records.TryGetValue(sent.key, out var record)) continue;
                string newLock = null;
                newWriteLocks?.TryGetValue(sent.key, out newLock);

                if (record.modified != sent.modified)
                {
                    // Changed again during the upload: still dirty, but the cloud now holds what was sent.
                    record.syncedModified = sent.modified;
                    if (newLock != null) record.writeLock = newLock;
                    continue;
                }
                if (record.deleted)
                {
                    _records.Remove(sent.key);
                    continue;
                }
                record.dirty          = false;
                record.syncedModified = record.modified;
                if (newLock != null) record.writeLock = newLock;
            }
        }

        /// <summary>Applies a plan from <see cref="SyncPlanner"/>.</summary>
        public void Apply(SyncPlan plan)
        {
            foreach (var key in plan.RemoveLocal) _records.Remove(key);

            foreach (var cloud in plan.TakeCloud)
            {
                _records[cloud.key] = new SaveRecord(cloud.key, cloud.value, cloud.modified)
                {
                    syncedModified = cloud.modified,
                    writeLock      = cloud.writeLock,
                };
            }

            foreach (var synced in plan.MarkSynced)
            {
                if (!_records.TryGetValue(synced.key, out var record)) continue;
                record.dirty          = false;
                record.syncedModified = synced.modified;
                record.writeLock      = synced.writeLock;
            }

            foreach (var upload in plan.Upload)
            {
                // Keep the local value, but remember the cloud version it replaces (for the write lock).
                if (!_records.TryGetValue(upload.key, out var record))
                {
                    record = upload.Clone();
                    _records[upload.key] = record;
                }
                record.value          = upload.value;
                record.deleted        = upload.deleted;
                record.modified       = upload.modified;
                record.dirty          = true;
                record.syncedModified = upload.syncedModified;
                record.writeLock      = upload.writeLock;
            }
        }

        public void Clear()
        {
            _records.Clear();
            OwnerPlayerId = null;
        }

        public List<SaveRecord> ToList() => _records.Values.Select(r => r.Clone()).ToList();

        public void Load(IEnumerable<SaveRecord> records, string owner)
        {
            _records.Clear();
            OwnerPlayerId = string.IsNullOrEmpty(owner) ? null : owner;
            if (records == null) return;
            foreach (var r in records)
                if (r != null && !string.IsNullOrEmpty(r.key)) _records[r.key] = r.Clone();
        }

        // Each write gets a later time than the last one, even if the clock went back.
        private static long NextTime(long previous, long now) => now > previous ? now : previous + 1;
    }
}
