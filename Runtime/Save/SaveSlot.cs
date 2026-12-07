using System;
using System.Collections.Generic;

namespace PlayerKit
{
    /// <summary>
    /// The whole save of a game in one object, stored under one key:
    /// <code>
    /// var progress = new SaveSlot&lt;Progress&gt;("progress");
    /// progress.Data.level++;
    /// progress.Save();
    /// </code>
    /// When a cloud sync changes the key, <see cref="Data"/> is reloaded and <see cref="Reloaded"/> is raised.
    /// T must be a [Serializable] class that JsonUtility can write.
    /// </summary>
    public sealed class SaveSlot<T> : IDisposable where T : class, new()
    {
        public string Key { get; }
        public T Data { get; private set; }

        /// <summary>Raised on the main thread after a cloud sync replaced <see cref="Data"/>.</summary>
        public event Action<T> Reloaded;

        private bool _disposed;

        public SaveSlot(string key)
        {
            // An invalid key is logged (by PlayerSave) and the slot then lives only in memory.
            Key = key;
            Load();
            PlayerSave.DataChanged += OnDataChanged;
        }

        /// <summary>Reads the slot from the save. A missing or broken slot gives a new T.</summary>
        public void Load() => Data = PlayerSave.GetObject<T>(Key) ?? new T();

        /// <summary>Writes <see cref="Data"/> to the device; it reaches the cloud with the next upload.</summary>
        public bool Save() => PlayerSave.SetObject(Key, Data ?? new T());

        /// <summary>Replaces the data with a new T and saves it.</summary>
        public void ResetToDefault()
        {
            Data = new T();
            Save();
        }

        private void OnDataChanged(IReadOnlyList<string> keys)
        {
            if (_disposed) return;
            foreach (var key in keys)
            {
                if (key != Key) continue;
                Load();
                Reloaded?.Invoke(Data);
                return;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            PlayerSave.DataChanged -= OnDataChanged;
        }
    }
}
