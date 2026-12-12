using HCGF.Core.Modules;
using HCGF.Core.Lifecycle;
using HCGF.Core.Identity;
using HCGF.Core.Storage;
using VContainer;
using VContainer.Unity;

namespace HCGF.Save
{
    public sealed class SaveInstaller : IInstaller
    {
        private readonly SaveSettings _settings;

        public SaveInstaller(SaveSettings settings) => _settings = settings;

        public void Install(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.save", new[] { typeof(ISaveService) }, new[] { typeof(HCGF.Core.Identity.IPlayerSession), typeof(HCGF.Core.Storage.ISaveSnapshotStore), typeof(HCGF.Core.Storage.IKeyValueStorage), typeof(HCGF.Core.Events.IEventBus) });
            builder.RegisterInstance(_settings);
            builder.Register<ISerializer>(_ => new JsonUtilitySerializer(), Lifetime.Singleton);
#if !UNITY_WEBGL || UNITY_EDITOR
            if (!builder.Exists(typeof(ISaveSnapshotStore), true))
                builder.Register<ISaveSnapshotStore>(_ => new FileSnapshotStore(System.IO.Path.Combine(UnityEngine.Application.persistentDataPath, "hcgf-snapshots")), Lifetime.Singleton);
#endif
            builder.Register(r => new SaveService(r.Resolve<IKeyValueStorage>(), r.Resolve<ISerializer>(),
                r.Resolve<HCGF.Core.Events.IEventBus>(), _settings, r.Resolve<ISaveSnapshotStore>(),
                r.Resolve<IPlayerSession>(), r.Resolve<ICloudSaveSync>()), Lifetime.Singleton).AsSelf().As<ISaveService>();
            builder.Register<NullCloudSaveSync>(Lifetime.Singleton).As<ICloudSaveSync>();
            builder.Register<SaveBootStep>(Lifetime.Singleton).As<IBootStep>();
            builder.Register(r => new ShutdownStep("hcgf.save", 650, r.Resolve<SaveService>().StopAccepting,
                r.Resolve<SaveService>().DrainAsync), Lifetime.Transient);
        }
    }

    public static class SaveContainerBuilderExtensions
    {
        /// <summary>
        /// Registers a persistent model as a singleton (resolvable as itself and its interfaces) and enrolls it
        /// in the save service so it is loaded during boot and autosaved.
        /// </summary>
        public static void RegisterSaveable<TModel>(this IContainerBuilder builder) where TModel : class, ISaveable
        {
            builder.Register<TModel>(Lifetime.Singleton).AsSelf().AsImplementedInterfaces();
            builder.RegisterBuildCallback(r => r.Resolve<ISaveService>().Register(r.Resolve<TModel>()));
        }
    }
}
