using System;
using System.Diagnostics;
using Cysharp.Threading.Tasks;
namespace HCGF.Core
{
    /// <summary>Development diagnostic at ownership boundaries. Native SDK adapters must marshal callbacks through UniTask.SwitchToMainThread.</summary>
    public static class MainThreadGuard
    {
        [Conditional("UNITY_EDITOR"), Conditional("DEVELOPMENT_BUILD")]
        public static void Require()
        {
            if (!PlayerLoopHelper.IsMainThread) throw new InvalidOperationException("HCGF state access requires the Unity main thread. Marshal SDK callbacks with UniTask.SwitchToMainThread before completing them.");
        }
    }
}
