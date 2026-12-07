using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace PlayerKit
{
    /// <summary>Reads and writes the save on this device: a JSON file in Application.persistentDataPath/PlayerKit.</summary>
    internal static class LocalSaveFile
    {
        [Serializable]
        internal sealed class FileData
        {
            public int version = 1;
            public string owner = "";
            public List<SaveRecord> records = new List<SaveRecord>();
        }

        private static string _pathOverride;

        /// <summary>Where the save is kept. Tests point it at a temporary folder.</summary>
        internal static string FilePath =>
            _pathOverride ?? Path.Combine(Application.persistentDataPath, "PlayerKit", "save.json");

        internal static void SetPathForTests(string path) => _pathOverride = path;

        internal static string ToJson(SaveCache cache) =>
            JsonUtility.ToJson(new FileData { owner = cache.OwnerPlayerId ?? "", records = cache.ToList() });

        internal static void FromJson(string json, SaveCache cache)
        {
            var data = string.IsNullOrEmpty(json) ? null : JsonUtility.FromJson<FileData>(json);
            cache.Load(data?.records, data?.owner);
        }

        /// <summary>Loads the file into the cache. A missing or broken file gives an empty save.</summary>
        internal static void Load(SaveCache cache)
        {
            var path = FilePath;
            foreach (var candidate in new[] { path, path + ".bak" })
            {
                try
                {
                    if (!File.Exists(candidate)) continue;
                    FromJson(File.ReadAllText(candidate), cache);
                    PlayerKitSettings.Log($"Loaded {cache.Count} saved keys from {candidate}");
                    return;
                }
                catch (Exception e)
                {
                    PlayerKitSettings.Warn($"Could not read {candidate}: {e.Message}");
                }
            }
            cache.Load(null, null);
        }

        /// <summary>
        /// Writes the cache. The new file is written next to the old one first, so a crash mid-write
        /// leaves the previous save in place.
        /// </summary>
        internal static bool Save(SaveCache cache)
        {
            var path = FilePath;
            var temp = path + ".tmp";
            var backup = path + ".bak";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                File.WriteAllText(temp, ToJson(cache));
                if (File.Exists(backup)) File.Delete(backup);
                if (File.Exists(path)) File.Move(path, backup);
                File.Move(temp, path);
                if (File.Exists(backup)) File.Delete(backup);
                return true;
            }
            catch (Exception e)
            {
                PlayerKitSettings.Error($"Could not write the save file {path}: {e.Message}");
                return false;
            }
        }

        internal static void Delete()
        {
            var path = FilePath;
            foreach (var file in new[] { path, path + ".tmp", path + ".bak" })
            {
                try { if (File.Exists(file)) File.Delete(file); }
                catch (Exception e) { PlayerKitSettings.Warn($"Could not delete {file}: {e.Message}"); }
            }
        }
    }
}
