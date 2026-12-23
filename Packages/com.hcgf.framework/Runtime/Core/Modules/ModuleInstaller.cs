using System;
using System.Runtime.CompilerServices;
using VContainer;

namespace HCGF.Core.Modules
{
    /// <summary>Called by an Installer alongside its actual registrations. No persistent resolver escapes the composition root.</summary>
    public static class ModuleInstaller
    {
        private static readonly ConditionalWeakTable<IContainerBuilder, ModuleCatalog> Catalogs = new ConditionalWeakTable<IContainerBuilder, ModuleCatalog>();
        public static void RegisterModule(this IContainerBuilder builder, string id, Type[] provides, Type[] requires = null, bool replaceProviders = false)
        {
            if (!Catalogs.TryGetValue(builder, out var catalog))
            {
                catalog = new ModuleCatalog(); Catalogs.Add(builder, catalog);
                builder.RegisterInstance<IModuleCatalog>(catalog);
                var owned = catalog;
                builder.RegisterBuildCallback(root => owned.Validate(type => IsExposed(root, type)));
            }
            catalog.Add(new ModuleDescriptor(id, provides, requires), replaceProviders);
        }

        // Builder.Exists also sees implementation types registered only under an interface.
        // Inspect the actual scope chain without invoking a service factory.
        private static bool IsExposed(IObjectResolver scope, Type type)
        {
            for (; scope != null; scope = (scope as IScopedObjectResolver)?.Parent)
                if (scope.TryGetRegistration(type, out _)) return true;
            return false;
        }

        public static IModuleCatalog ValidateModules(this IContainerBuilder builder)
        {
            if (!Catalogs.TryGetValue(builder, out var catalog)) return new ModuleCatalog();
            catalog.Validate(type => builder.Exists(type, true, true)); return catalog;
        }
    }
}
