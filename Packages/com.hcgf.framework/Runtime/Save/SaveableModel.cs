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
    public abstract class SaveableModel<TData> : ISaveable, ISnapshotSaveable where TData : class, new()
    {
        protected TData Data { get; private set; } = new TData();

        public abstract string SaveKey { get; }
        public bool IsDirty { get; private set; }
        public long Revision { get; private set; }
        public virtual string ModuleId => "game";
        public virtual int SchemaVersion => 1;
        public virtual SaveResetPolicy ResetPolicy => SaveResetPolicy.Preserve;
        public virtual bool SyncEligible => true;
        protected bool HasSnapshot { get; private set; }

        /// <summary>For deferrable background work only. Mutate still validates ownership at the write boundary.</summary>
        protected bool CanMutate => HasSnapshot && !_mutating && (_owner is SaveService save ? save.CanWrite : _requireMutation != null);

        private object _owner;
        private Action _requireMutation;
        private ISerializer _mutationSerializer;
        private bool _mutating;
        void ISnapshotSaveable.Bind(object owner, Action requireMutation, ISerializer serializer)
        {
            if (_owner != null && !ReferenceEquals(_owner, owner)) throw new InvalidOperationException("Model already belongs to another save service: " + SaveKey);
            if (serializer is JsonUtilitySerializer) JsonModelSchema.Validate(typeof(TData));
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            _requireMutation = requireMutation ?? throw new ArgumentNullException(nameof(requireMutation));
            _mutationSerializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        }

        /// <summary>Local non-transactional mutation. Mutate only the detached DTO; publish after installation.</summary>
        protected void Mutate(Action<TData> mutation)
        {
            if (_requireMutation == null) throw new InvalidOperationException("Register and load the model before mutation: " + SaveKey);
            _requireMutation();
            if (_mutating) throw new InvalidOperationException("Reentrant model mutation: " + SaveKey);
            _mutating = true;
            try
            {
                var draft = _mutationSerializer.Deserialize<TData>(_mutationSerializer.Serialize(Data));
                mutation(draft);
                // A caller retaining its draft cannot mutate installed data later.
                draft = _mutationSerializer.Deserialize<TData>(_mutationSerializer.Serialize(draft));
                Validate(draft);
                var revision = checked(Revision + 1);
                Data = draft; Revision = revision; IsDirty = true;
                try { OnLoaded(); } catch (Exception ex) { Log.Warning("Save", "Model projection failed: " + ex.Message); }
            }
            finally { _mutating = false; }
        }

        protected void MarkDirty() { Revision = checked(Revision + 1); IsDirty = true; }

        private bool? _directCapture;

        private bool CanCaptureDirectly()
        {
            // A nested DTO may have serialization callbacks of its own. Only skip the
            // projection round trip for flat data. Unknown shapes keep the original path.
            try
            {
                if (typeof(TData).BaseType != typeof(object) || !typeof(TData).IsSerializable ||
                    ((Action)OnBeforeSave).Method?.DeclaringType != typeof(SaveableModel<TData>)) return false;
                const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                var members = typeof(TData).GetFields(fields);
                foreach (var field in members)
                {
                    var type = field.FieldType;
                    // Preserve the codec's normalization of floating point and unsupported field types.
                    var code = Type.GetTypeCode(type);
                    if (code != TypeCode.String && code != TypeCode.Boolean &&
                        (code < TypeCode.SByte || code > TypeCode.UInt64)) return false;
                }
                return members.Length != 0;
            }
            // An optional optimization must not make saving depend on reflection metadata on AOT.
            catch (NotSupportedException) { return false; }
            catch (MemberAccessException) { return false; }
            catch (TypeLoadException) { return false; }
        }

        ModelCapture ISnapshotSaveable.Capture(ISerializer serializer)
        {
            var revision = Revision;
            var live = Data;
            // Edit deserializes the captured bytes into its own detached draft. The default
            // hook has nothing to project, so avoid cloning and encoding the same DTO twice.
            // Inspect the bound virtual method once, including overrides inherited via a base class.
            if (serializer is JsonUtilitySerializer && live?.GetType() == typeof(TData) &&
                !(live is ISerializationCallbackReceiver) && (_directCapture ??= CanCaptureDirectly()))
            {
                var json = serializer.Serialize(live);
                if (Revision != revision) throw new InvalidOperationException("Model mutated during capture: " + SaveKey);
                return new ModelCapture(this, revision, json);
            }
            // Legacy projection hooks operate on a detached DTO. They must not publish events or mutate services.
            Data = serializer.Deserialize<TData>(serializer.Serialize(live)) ?? throw new InvalidOperationException("Cannot clone model data.");
            try
            {
                OnBeforeSave();
                var payload = serializer.Serialize(Data);
                if (Revision != revision) throw new InvalidOperationException("Model mutated during capture: " + SaveKey);
                return new ModelCapture(this, revision, payload);
            }
            finally { Data = live; }
        }
        object ISnapshotSaveable.PrepareInstall(string payload, int schema, ISerializer serializer)
        {
            if (schema > SchemaVersion || schema < 1) throw new NotSupportedException("Unsupported model schema: " + SaveKey);
            var data = serializer.Deserialize<TData>(payload) ?? throw new InvalidOperationException("Empty model payload: " + SaveKey);
            Migrate(data);
            Validate(data);
            return data;
        }
        string ISnapshotSaveable.UpgradePayload(string payload, int schema, ISerializer serializer)
            => serializer.Serialize((TData)((ISnapshotSaveable)this).PrepareInstall(payload, schema, serializer));
        void ISnapshotSaveable.Install(object data)
        {
            Data = (TData)data;
            HasSnapshot = true;
            Revision = checked(Revision + 1);
            IsDirty = false;
        }
        void ISnapshotSaveable.Publish() => OnLoaded();
        void ISnapshotSaveable.Acknowledge(long revision) { if (Revision == revision) IsDirty = false; }
        string ISnapshotSaveable.DefaultPayload(ISerializer serializer)
        {
            var data = CreateDefaultData(); Validate(data); return serializer.Serialize(data);
        }
        string ISnapshotSaveable.NormalizeLegacy(string payload, ISerializer legacySerializer, ISerializer targetSerializer)
        {
            var data = legacySerializer.Deserialize<TData>(payload) ?? throw new InvalidOperationException("Empty legacy model: " + SaveKey);
            Migrate(data);
            Validate(data);
            return targetSerializer.Serialize(data);
        }

        [Obsolete("Legacy fixture/import only. Registered models load through ISaveService.")]
        public void Load(IKeyValueStorage storage, ISerializer serializer)
        {
            RejectLegacyMutation();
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

        [Obsolete("Use ISaveService.ResetProgress; registered models cannot reset independently.")]
        public void Reset()
        {
            RejectLegacyMutation();
            Data = CreateDefaultData();
            IsDirty = false;
            OnLoaded();
            IsDirty = false; // Guard against reactive bindings in OnLoaded() inadvertently re-marking dirty.
        }

        [Obsolete("Legacy fixture/import only. Registered models save through ISaveService.")]
        public void Save(IKeyValueStorage storage, ISerializer serializer)
        {
            RejectLegacyMutation();
            OnBeforeSave();
            var previousRaw = storage.GetString(SaveKey);
            var nextRaw = serializer.Serialize(Data);
            // Rotate previous committed payload into .bak before overwriting primary key so an interrupted write can roll back.
            if (!string.IsNullOrEmpty(previousRaw)) storage.SetString(BackupKey, previousRaw);
            storage.SetString(SaveKey, nextRaw);
            IsDirty = false;
        }

        private string BackupKey => $"{SaveKey}.bak";
        private void RejectLegacyMutation()
        {
            if (_owner != null) throw new InvalidOperationException("Registered model cannot bypass snapshot persistence: " + SaveKey);
        }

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
        /// <summary>Reject unsupported schemas and invalid data before installing or writing it.</summary>
        protected virtual void Validate(TData data) { }

        /// <summary>Called after <see cref="Data"/> was (re)loaded and migrated: push values into reactive properties.</summary>
        protected virtual void OnLoaded() { }

        /// <summary>Called right before serialization: copy reactive state back into <see cref="Data"/>.</summary>
        protected virtual void OnBeforeSave() { }
    }
}
