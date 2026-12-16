#if UNITY_EDITOR
using HCGF.Core.Events;
using UnityEditor;
using UnityEngine;
using VContainer;

namespace Game.Bootstrap
{
    internal static class StarterDiagnostics
    {
        internal static void Observe(IContainerBuilder builder)
        {
            if (Application.isBatchMode) return;
            builder.RegisterBuildCallback(resolver =>
            {
                var bus = resolver.Resolve<IEventBus>();
                // The scope owns and disposes this event bus, including both observers.
                bus.Subscribe<BootFailedEvent>(failure =>
                {
                    SessionState.SetString("HCGF.StartupFailure", failure.Step + "\n" + failure.Exception?.GetBaseException().Message);
                    EditorApplication.delayCall += () => EditorApplication.ExecuteMenuItem("HCGF/Starter/Startup Diagnostics");
                });
                bus.Subscribe<GameEntryCompletedEvent>(_ => SessionState.EraseString("HCGF.StartupFailure"));
            });
        }
    }
}
#endif
