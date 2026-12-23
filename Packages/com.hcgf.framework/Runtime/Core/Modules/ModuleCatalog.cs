using System;
using System.Collections.Generic;

namespace HCGF.Core.Modules
{
    public sealed class ModuleDescriptor
    {
        public string Id { get; }
        public IReadOnlyList<Type> Provides { get; }
        public IReadOnlyList<Type> Requires { get; }
        public ModuleDescriptor(string id, Type[] provides, Type[] requires)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Stable module ID is required.", nameof(id));
            Id = id; Provides = Array.AsReadOnly((Type[])(provides ?? Array.Empty<Type>()).Clone());
            Requires = Array.AsReadOnly((Type[])(requires ?? Array.Empty<Type>()).Clone());
            foreach (var type in Provides) if (type == null) throw new ArgumentException("Null provided capability.");
            foreach (var type in Requires) if (type == null) throw new ArgumentException("Null required capability.");
        }
    }
    public interface IModuleCatalog
    {
        IReadOnlyList<ModuleDescriptor> Installed { get; }
        string ProviderOf(Type capability);
    }
    /// <summary>Explicit registration metadata, not a service locator or automatic plugin discovery mechanism.</summary>
    public sealed class ModuleCatalog : IModuleCatalog
    {
        private readonly List<ModuleDescriptor> _installed = new List<ModuleDescriptor>();
        private readonly Dictionary<Type, string> _providers = new Dictionary<Type, string>();
        private readonly HashSet<string> _ids = new HashSet<string>(StringComparer.Ordinal);
        private bool _sealed;
        public IReadOnlyList<ModuleDescriptor> Installed => _installed.AsReadOnly();
        public string ProviderOf(Type capability) => _providers.TryGetValue(capability, out var id) ? id : null;
        internal void Add(ModuleDescriptor module, bool replaceProviders)
        {
            if (_sealed) throw new InvalidOperationException("Module composition is already sealed.");
            if (_ids.Contains(module.Id)) throw new InvalidOperationException("Duplicate module: " + module.Id);
            foreach (var capability in module.Provides)
                if (!replaceProviders && _providers.TryGetValue(capability, out var previous))
                    throw new InvalidOperationException("Select the provider explicitly for " + capability.FullName +
                        " (registered by " + previous + ", also provided by " + module.Id + ").");
            _ids.Add(module.Id); _installed.Add(module);
            foreach (var capability in module.Provides) _providers[capability] = module.Id;
        }
        internal void Validate(Func<Type, bool> registered)
        {
            foreach (var module in _installed)
            {
                foreach (var capability in module.Provides)
                    if (!registered(capability)) throw new InvalidOperationException(module.Id + " declares an unregistered capability: " + capability.FullName);
                foreach (var dependency in module.Requires)
                    if (!registered(dependency)) throw new InvalidOperationException(module.Id + " requires " + dependency.FullName);
            }
            var visited = new HashSet<string>(); var active = new HashSet<string>();
            foreach (var module in _installed) Visit(module, visited, active);
            _sealed = true;
        }
        private void Visit(ModuleDescriptor module, HashSet<string> visited, HashSet<string> active)
        {
            if (visited.Contains(module.Id)) return;
            if (!active.Add(module.Id)) throw new InvalidOperationException("Module dependency cycle at " + module.Id);
            foreach (var dependency in module.Requires)
            {
                var owner = ProviderOf(dependency);
                if (owner != null && owner != module.Id) Visit(_installed.Find(m => m.Id == owner), visited, active);
            }
            active.Remove(module.Id); visited.Add(module.Id);
        }
    }
}
