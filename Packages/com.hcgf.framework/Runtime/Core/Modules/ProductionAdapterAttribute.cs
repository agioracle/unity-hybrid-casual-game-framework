using System;
using System.Collections.Generic;

namespace HCGF.Core.Modules
{
    /// <summary>Adapter author attestation, checked only on the implementation actually selected by Boot.
    /// This does not replace store/device acceptance. Test adapters must never declare it.</summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class ProductionAdapterAttribute : Attribute
    {
        public IReadOnlyList<string> Platforms { get; }
        public ProductionAdapterAttribute(params string[] platforms)
        {
            if (platforms == null || platforms.Length == 0) throw new ArgumentException("Supported platform IDs are required.");
            foreach (var platform in platforms) if (string.IsNullOrWhiteSpace(platform)) throw new ArgumentException("Invalid platform ID.");
            Platforms = Array.AsReadOnly((string[])platforms.Clone());
        }
    }
}
