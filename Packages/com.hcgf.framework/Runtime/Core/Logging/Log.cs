using System;
using System.Diagnostics;

namespace HCGF.Core
{
    /// <summary>
    /// Zero-cost logging facade.
    /// <para>
    /// <see cref="Verbose"/> and <see cref="Info"/> are marked with <see cref="ConditionalAttribute"/>, so in release
    /// builds the call *and its argument evaluation* (string interpolation) are removed by the compiler. This matters on
    /// WebGL / mini games where every allocation and every string format is visible in frame time.
    /// Define <c>HCGF_LOG</c> to keep them in a release build.
    /// </para>
    /// </summary>
    public static class Log
    {
        [Conditional("UNITY_EDITOR"), Conditional("DEVELOPMENT_BUILD"), Conditional("HCGF_LOG_VERBOSE")]
        public static void Verbose(string tag, string message) => UnityEngine.Debug.Log($"[{tag}] {message}");

        [Conditional("UNITY_EDITOR"), Conditional("DEVELOPMENT_BUILD"), Conditional("HCGF_LOG")]
        public static void Info(string tag, string message) => UnityEngine.Debug.Log($"[{tag}] {message}");

        public static void Warning(string tag, string message) => UnityEngine.Debug.LogWarning($"[{tag}] {message}");

        public static void Error(string tag, string message) => UnityEngine.Debug.LogError($"[{tag}] {message}");

        public static void Exception(Exception exception) => UnityEngine.Debug.LogException(exception);
    }
}
