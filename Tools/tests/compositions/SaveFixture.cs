using System;
using System.Collections.Generic;
using HCGF.Core;
using HCGF.Core.Identity;
using HCGF.Core.Storage;
using HCGF.Save;
using VContainer;

namespace HCGF.Tests
{
    internal sealed class CompositionSession : IPlayerSession
    {
        private readonly bool _authenticated;
        public CompositionSession(bool authenticated) => _authenticated = authenticated;
        public PlayerSessionSnapshot Current => new PlayerSessionSnapshot(new SaveScope("composition", "test", _authenticated ? "account:A" : "guest:A"), 1, _authenticated, PlayerSessionState.Ready);
        public bool IsCurrent(PlayerSessionSnapshot s) => s.Scope == Current.Scope && s.Generation == Current.Generation;
    }
    internal sealed class CompositionStore : IKeyValueStorage, ISaveSnapshotStore
    {
        private readonly Dictionary<string, string> _values = new Dictionary<string, string>();
        public SnapshotStoreCapabilities Capabilities => new SnapshotStoreCapabilities(850 * 1024, true, true);
        public string Read(string key) => GetString(key);
        public SaveCommitStatus Write(string key, string value) { SetString(key, value); return SaveCommitStatus.Committed; }
        public bool HasKey(string key) => _values.ContainsKey(key);
        public string GetString(string key, string fallback = null) => _values.TryGetValue(key, out var value) ? value : fallback;
        public void SetString(string key, string value) => _values[key] = value;
        public int GetInt(string key, int fallback = 0) => fallback;
        public void SetInt(string key, int value) => SetString(key, value.ToString());
        public void Delete(string key) => _values.Remove(key);
        public void Flush() { }
    }
    internal static class CompositionSave
    {
        internal static void Install(IContainerBuilder builder, bool authenticated = false, CompositionStore store = null)
        {
            store ??= new CompositionStore();
            builder.RegisterInstance<IKeyValueStorage>(store); builder.RegisterInstance<ISaveSnapshotStore>(store);
            builder.RegisterInstance<IPlayerSession>(new CompositionSession(authenticated));
            new SaveInstaller(new SaveSettings { autoSaveInterval = 0 }).Install(builder);
        }
    }
}
