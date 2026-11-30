using HCGF.Core.Lifecycle;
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
            builder.RegisterInstance(_settings);
            builder.Register<ISerializer>(_ =>
            {
                var json = new JsonUtilitySerializer();
#if !UNITY_EDITOR
                if (_settings.enableIntegrityInRelease)
                    return new IntegritySerializer(json, _settings.integritySalt);
#endif
                return json;
            }, Lifetime.Singleton);
            builder.Register<SaveService>(Lifetime.Singleton).As<ISaveService>();
            builder.Register<NullCloudSaveSync>(Lifetime.Singleton).As<ICloudSaveSync>();
            builder.Register<SaveBootStep>(Lifetime.Singleton).As<IBootStep>();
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
