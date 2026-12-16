#if DEVELOPMENT_BUILD && !UNITY_EDITOR
using System;
using Cysharp.Threading.Tasks;
using Game.Features.Startup;
using HCGF.Template.Economy;
using UnityEngine;
using VContainer;

namespace Game.Bootstrap
{
    internal static class ModulePlayerSmoke
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Start() => Run().Forget();

        private static async UniTask Run()
        {
            try
            {
                var deadline = Time.realtimeSinceStartup + 20;
                while (!UnityEngine.Object.FindObjectOfType<StartupView>())
                {
                    if (Time.realtimeSinceStartup >= deadline) throw new TimeoutException("Startup did not finish.");
                    await UniTask.NextFrame();
                }
                var scope = UnityEngine.Object.FindObjectOfType<GameLifetimeScope>();
                var inventory = scope.Container.Resolve<InventoryModel>();
                var resume = Array.IndexOf(Environment.GetCommandLineArgs(), "-verifyResume") >= 0;
                if (!resume)
                {
                    if (inventory.Get("upgrade_probe") != 0) throw new InvalidOperationException("Expected a new save.");
                    scope.Container.Resolve<IEconomyService>().Grant("upgrade_probe", 17);
                }
                if (inventory.Get("upgrade_probe") != 17)
                    throw new InvalidOperationException("Lost guest balance.");
                await UnityEngine.Object.FindObjectOfType<GameLifetimeScope>().ShutdownAsync();
                HCGF.Core.Log.Info("PlayerSmoke", resume ? "resume verified" : "guest verified");
                Application.Quit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Application.Quit(1);
            }
        }
    }
}
#endif
