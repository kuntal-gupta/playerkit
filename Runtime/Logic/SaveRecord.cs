using System;
using System.Globalization;

namespace PlayerKit
{
    /// <summary>One saved key as kept on the device. Public fields so JsonUtility can write it to the save file.</summary>
    [Serializable]
    public sealed class SaveRecord
    {
        public string key;
        public string value;
        /// <summary>When this value was written, in Unix milliseconds (device clock).</summary>
        public long modified;
        /// <summary>Changed on this device and not uploaded yet.</summary>
        public bool dirty;
        /// <summary>The <see cref="modified"/> time the cloud had for this key at the last sync. 0 = never synced.</summary>
        public long syncedModified;
        /// <summary>Deleted on this device; the cloud copy is deleted on the next upload.</summary>
        public bool deleted;
        /// <summary>The cloud write lock from the last sync, so an upload fails instead of overwriting newer data.</summary>
        public string writeLock;

        public SaveRecord() { }

        public SaveRecord(string key, string value, long modified)
        {
            this.key      = key;
            this.value    = value;
            this.modified = modified;
        }

        public bool WasSynced => syncedModified > 0;

        public SaveRecord Clone() => (SaveRecord)MemberwiseClone();
    }

    /// <summary>A key as it is stored in the cloud.</summary>
    public struct CloudValue
    {
        public string Value;
        /// <summary>When the value was written, in Unix milliseconds.</summary>
        public long Modified;
        public string WriteLock;

        public CloudValue(string value, long modified, string writeLock = null)
        {
            Value     = value;
            Modified  = modified;
            WriteLock = writeLock;
        }
    }

    /// <summary>
    /// Packs a value with the time it was written, so two devices can be compared:
    /// <c>pk1:&lt;unix ms&gt;:&lt;value&gt;</c>. Values without the prefix (written by other tools) are read as they are.
    /// </summary>
    public static class SaveEnvelope
    {
        public const string Prefix = "pk1:";

        public static string Wrap(string value, long modified) =>
            Prefix + modified.ToString(CultureInfo.InvariantCulture) + ":" + (value ?? "");

        /// <summary>Reads a cloud value. <paramref name="fallbackModified"/> is used for values without the prefix.</summary>
        public static CloudValue Unwrap(string stored, long fallbackModified, string writeLock = null)
        {
            if (stored != null && stored.StartsWith(Prefix, StringComparison.Ordinal))
            {
                var colon = stored.IndexOf(':', Prefix.Length);
                if (colon > Prefix.Length &&
                    long.TryParse(stored.Substring(Prefix.Length, colon - Prefix.Length),
                        NumberStyles.Integer, CultureInfo.InvariantCulture, out var time))
                    return new CloudValue(stored.Substring(colon + 1), time, writeLock);
            }
            return new CloudValue(stored ?? "", fallbackModified, writeLock);
        }
    }

    /// <summary>Cloud Save key rules: 1 to 255 characters, letters, digits, '_' and '-'.</summary>
    public static class SaveKeys
    {
        public const int MaxLength = 255;

        public static bool IsValid(string key)
        {
            if (string.IsNullOrEmpty(key) || key.Length > MaxLength) return false;
            foreach (var c in key)
            {
                var ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-';
                if (!ok) return false;
            }
            return true;
        }
    }
}
