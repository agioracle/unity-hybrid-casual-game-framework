using System;
using System.Collections.Generic;
using Game.Bootstrap;
using HCGF.Core.Storage;
using NUnit.Framework;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace Game.Tests.PlayMode
{
    // The SDK/platform is real, but end-to-end game tests must never mutate player storage.
    // SDK persistence is tested separately using dedicated keys in the adapter suites.
    public abstract class IsolatedGameTest
    {
        private IDisposable _installation;

        [SetUp]
        public void InstallTestStorage()
        {
            var storage = new TestMemoryStorage();
            _installation = LifetimeScope.Enqueue(builder =>
                { builder.RegisterInstance<IKeyValueStorage>(storage); builder.RegisterInstance<ISaveSnapshotStore>(storage); });
        }

        [TearDown]
        public void ReleaseTestScope()
        {
            try
            {
                foreach (var scope in UnityEngine.Object.FindObjectsOfType<GameLifetimeScope>())
                    UnityEngine.Object.DestroyImmediate(scope.gameObject);
            }
            finally
            {
                _installation?.Dispose();
                _installation = null;
            }
        }
    }

    public sealed class TestMemoryStorage : IKeyValueStorage, ISaveSnapshotStore
    {
        public SnapshotStoreCapabilities Capabilities => new SnapshotStoreCapabilities(850 * 1024, true, true);
        public string Read(string key) => HasKey(key) ? GetString(key) : null;
        public SaveCommitStatus Write(string key, string value) { SetString(key, value); return SaveCommitStatus.Committed; }

        private readonly Dictionary<string, string> _values = new Dictionary<string, string>();
        public bool HasKey(string key) => _values.ContainsKey(key);
        public string GetString(string key, string defaultValue = null)
            => _values.TryGetValue(key, out var value) ? value : defaultValue;
        public void SetString(string key, string value) => _values[key] = value;
        public int GetInt(string key, int defaultValue = 0)
            => int.TryParse(GetString(key), out var value) ? value : defaultValue;
        public void SetInt(string key, int value) => SetString(key, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        public void Delete(string key) => _values.Remove(key);
        public void Flush() { }
    }
}
