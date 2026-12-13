#if DEVELOPMENT_BUILD && !UNITY_EDITOR
using System;
using Cysharp.Threading.Tasks;
using Game.Features.Samples;
using UnityEngine;

namespace Game.Bootstrap
{
    // Only copied to a fresh validation project. No gameplay test driver ships with generated games.
    internal static class MergePlayerSmoke
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Start() => Run().Forget();

        private static async UniTask Run()
        {
            try
            {
                var deadline = Time.realtimeSinceStartup + 15;
                SampleBoardView view;
                while (!(view = UnityEngine.Object.FindObjectOfType<SampleBoardView>()))
                {
                    if (Time.realtimeSinceStartup >= deadline) throw new TimeoutException("Board did not open.");
                    await UniTask.NextFrame();
                }
                var resume = Array.IndexOf(Environment.GetCommandLineArgs(), "-verifyResume") >= 0;
                if (!resume)
                {
                    if (view.Labels[3].text != "4") throw new InvalidOperationException("Expected a new save.");
                    view.Cells[2].onClick.Invoke();
                    view.Cells[3].onClick.Invoke();
                }
                if (view.Labels[3].text != "8" || view.Labels[2].text != "")
                    throw new InvalidOperationException("Saved pair mismatch.");
                await UnityEngine.Object.FindObjectOfType<GameLifetimeScope>().ShutdownAsync();
                HCGF.Core.Log.Info("PlayerSmoke", resume ? "resume verified" : "merge verified");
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
