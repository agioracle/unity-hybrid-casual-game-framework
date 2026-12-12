#if UNITY_EDITOR
using UnityEditor;
using UnityEngine.SceneManagement;

namespace Game.Editor
{
    public static class CounterSampleMenu
    {
        private const string Path = "HCGF/Samples/Play Counter";

        [MenuItem(Path, true)]
        private static bool CanPlay() => !EditorApplication.isPlayingOrWillChangePlaymode &&
            SceneManager.GetActiveScene().path == "Assets/Game/Scenes/Boot.unity";

        [MenuItem(Path)]
        private static void Play()
        {
            SessionState.SetBool("HCGF.PlayCounterOnce", true);
            EditorApplication.EnterPlaymode();
        }
    }
}
#endif
