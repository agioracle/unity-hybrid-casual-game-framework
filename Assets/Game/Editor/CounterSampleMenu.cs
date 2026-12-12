#if UNITY_EDITOR
using UnityEditor;
using UnityEngine.SceneManagement;

namespace Game.Editor
{
    public static class CounterSampleMenu
    {
        private const string Path = "HCGF/Samples/Play Counter";

        private const string Merge = "HCGF/Samples/Play Merge";
        private const string Runner = "HCGF/Samples/Play Runner";
        private const string Idle = "HCGF/Samples/Play Idle";

        [MenuItem(Merge, true), MenuItem(Runner, true), MenuItem(Idle, true)]
        [MenuItem(Path, true)]
        private static bool CanPlay() => !EditorApplication.isPlayingOrWillChangePlaymode &&
            SceneManager.GetActiveScene().path == "Assets/Game/Scenes/Boot.unity";

        [MenuItem(Path)] private static void Counter() => Play("counter");
        [MenuItem(Merge)] private static void PlayMerge() => Play("merge");
        [MenuItem(Runner)] private static void PlayRunner() => Play("runner");
        [MenuItem(Idle)] private static void PlayIdle() => Play("idle");

        private static void Play(string sample)
        {
            SessionState.SetString("HCGF.SampleOnce", sample);
            EditorApplication.EnterPlaymode();
        }
    }
}
#endif
