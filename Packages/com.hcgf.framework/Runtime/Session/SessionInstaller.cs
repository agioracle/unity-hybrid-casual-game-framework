using HCGF.Core.Modules;
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core.Identity;
using HCGF.Core.Lifecycle;
using VContainer;
using VContainer.Unity;

namespace HCGF.Session
{
    public sealed class SessionInstaller : IInstaller
    {
        private readonly SessionSettings _settings;
        public SessionInstaller(SessionSettings settings) => _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        public void Install(IContainerBuilder builder)
        {
            builder.RegisterInstance(_settings);
            InstallWithRegisteredSettings(builder);
        }

        /// <summary>Use when the game resolves SessionSettings from the selected platform.</summary>
        public static void InstallWithRegisteredSettings(IContainerBuilder builder)
        {
            builder.RegisterModule("hcgf.session", new[] { typeof(HCGF.Core.Identity.IPlayerSession) }, new[] { typeof(HCGF.Core.Storage.IKeyValueStorage) });
            builder.Register(r => new PlayerSession(r.Resolve<HCGF.Core.Storage.IKeyValueStorage>(),
                r.Resolve<SessionSettings>(), r.TryResolve<HCGF.Core.Storage.ISaveSnapshotStore>(out var store) ? store : null),
                Lifetime.Singleton).AsSelf().As<HCGF.Core.Identity.IPlayerSession>().As<HCGF.Core.Identity.IPlayerSessionController>();
            builder.Register<SessionBootStep>(Lifetime.Singleton).As<IBootStep>();
            builder.Register(r => new HCGF.Core.Lifecycle.ShutdownStep("hcgf.session", 600,
                r.Resolve<PlayerSession>().StopTransitions, () => { r.Resolve<PlayerSession>().Stop(); return UniTask.CompletedTask; }), Lifetime.Transient);
        }
    }
    public sealed class SessionBootStep : IBootStep
    {
        private readonly PlayerSession _session;
        [UnityEngine.Scripting.Preserve]
        public SessionBootStep(PlayerSession session) => _session = session;
        public int Order => BootOrder.Platform + 10;
        public string Description => "Restoring local player identity";
        public float Weight => 0.1f;
        public bool Retryable => false;
        public UniTask ExecuteAsync(IProgress<float> progress, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _session.InitializeLocal();
            progress?.Report(1f);
            return UniTask.CompletedTask;
        }
    }
}
