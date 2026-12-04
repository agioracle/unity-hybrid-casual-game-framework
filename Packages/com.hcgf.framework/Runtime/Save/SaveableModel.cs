using System;
using HCGF.Core;
using HCGF.Core.Storage;
using UnityEngine;

namespace HCGF.Save
{
    /// <summary>Serialization strategy. Default is JsonUtility (zero dependencies, IL2CPP/WebGL safe).
    /// Swap for Newtonsoft / MemoryPack when you need dictionaries or binary size.</summary>
    public interface ISerializer
    {
        string Serialize<T>(T value);
        T Deserialize<T>(string data);
    }

    public sealed class JsonUtilitySerializer : ISerializer
    {
        public string Serialize<T>(T value) => JsonUtility.ToJson(value);
        public T Deserialize<T>(string data) => JsonUtility.FromJson<T>(data);
    }

    /// <summary>A persistable unit (usually a Model in MVP terms).</summary>
    public interface ISaveable
    {
        string SaveKey { get; }
        bool IsDirty { get; }
        void Load(IKeyValueStorage storage, ISerializer serializer);
        void Save(IKeyValueStorage storage, ISerializer serializer);

        /// <summary>Resets in-memory state to defaults without marking dirty (used by <see cref="ISaveService.DeleteAll"/>).</summary>
        void Reset();
    }

    /// <summary>
    /// Base class for persistent Models. Holds a plain [Serializable] data object (<typeparamref name="TData"/>),
    /// tracks dirtiness, and exposes hooks to sync reactive properties with the data.
    /// Only dirty models are written, which matters on mini games where storage writes are synchronous bridge calls.
    /// </summary>
    public abstract class SaveableModel<TData> : ISaveable where TData : class, new()
    {
        protected TData Data { get; private set; } = new TData();

        public abstract string SaveKey { get; }
        public bool IsDirty { get; private set; }

        protected void MarkDirty() => IsDirty = true;

        public void Load(IKeyValueStorage storage, ISerializer serializer)
        {
            var raw = storage.GetString(SaveKey);
            if (!string.IsNullOrEmpty(raw))
            {
                if (!TryDeserializeAndMigrate(raw, serializer, out var loaded))
                {
                    var backupRaw = storage.GetString(BackupKey);
                    if (!string.IsNullOrEmpty(backupRaw) && TryDeserializeAndMigrate(backupRaw, serializer, out var recovered))
                    {
                        Log.Warning("Save", $"Primary save '{SaveKey}' corrupted; recovered cleanly from backup slot '{BackupKey}'.");
                        Data = recovered;
                    }
                    else
                    {
                        Log.Error("Save", $"Save '{SaveKey}' (and backup) corrupted, resetting to defaults.");
                        Data = CreateDefaultData();
                    }
                }
                else
                {
                    Data = loaded;
                }
            }
            else
            {
                Data = CreateDefaultData();
            }

            IsDirty = false;
            OnLoaded();
        }

        public void Reset()
        {
            Data = CreateDefaultData();
            IsDirty = false;
            OnLoaded();
            IsDirty = false; // Guard against reactive bindings in OnLoaded() inadvertently re-marking dirty.
        }

        public void Save(IKeyValueStorage storage, ISerializer serializer)
        {
            OnBeforeSave();
            var previousRaw = storage.GetString(SaveKey);
            var nextRaw = serializer.Serialize(Data);
            // Rotate previous committed payload into .bak before overwriting primary key so an interrupted write can roll back.
            if (!string.IsNullOrEmpty(previousRaw)) storage.SetString(BackupKey, previousRaw);
            storage.SetString(SaveKey, nextRaw);
            IsDirty = false;
        }

        private string BackupKey => $"{SaveKey}.bak";

        private bool TryDeserializeAndMigrate(string raw, ISerializer serializer, out TData result)
        {
            try
            {
                result = serializer.Deserialize<TData>(raw) ?? new TData();
                Migrate(result);
                return true;
            }
            catch (Exception e)
            {
                Log.Warning("Save", $"Failed to deserialize '{SaveKey}': {e.Message}");
                result = null;
                return false;
            }
        }

        /// <summary>Creates a fresh default DTO instance when no save exists, corruption occurs, or <see cref="Reset"/> is called.</summary>
        protected virtual TData CreateDefaultData() => new TData();

        /// <summary>Upgrade older DTO schemas in-place after deserialization (check your DTO's version field).</summary>
        protected virtual void Migrate(TData data) { }

        /// <summary>Called after <see cref="Data"/> was (re)loaded and migrated: push values into reactive properties.</summary>
        protected virtual void OnLoaded() { }

        /// <summary>Called right before serialization: copy reactive state back into <see cref="Data"/>.</summary>
        protected virtual void OnBeforeSave() { }
    }
}
