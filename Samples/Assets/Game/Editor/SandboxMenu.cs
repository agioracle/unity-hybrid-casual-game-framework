using UnityEditor;
using UnityEngine.SceneManagement;

namespace Game.Editor
{
    public static class SandboxMenu
    {
        private const string Sandbox = "HCGF/Samples/Play Local Account and Store";

        [MenuItem(Sandbox, true)]
        private static bool CanRunSandbox() => !EditorApplication.isPlayingOrWillChangePlaymode &&
            SceneManager.GetActiveScene().path == "Assets/Game/Scenes/Boot.unity";

        [MenuItem(Sandbox)]
        private static void PlaySandbox()
        {
            SessionState.SetBool("HCGF.Showcase.Sandbox", true);
            EditorApplication.EnterPlaymode();
        }
    }
}
