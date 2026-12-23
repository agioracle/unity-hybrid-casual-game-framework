using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("HCGF.Bootstrap")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("HCGF.Save")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("HCGF.Tests")]

namespace HCGF.Core
{
    // PlayerLoop only. Neither the writer nor its records accept application strings.
    internal enum TimingStage { Boot, Entry, Edit, Prepare, Copy, Encode, Write, Recover, Notify }
    internal enum TimingResult { Ok, Failed, Cancelled, Committed, NotCommitted, Indeterminate }

    internal readonly struct OperationTiming
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private struct Sample
        {
            internal long Request, Ticks;
            internal TimingStage Stage;
            internal TimingResult Result;
        }

        internal const int Capacity = 128;
        private static Sample[] _samples;
        private static Guid _run;
        private static int _cursor, _count, _dropped, _missing;
        private static long _sequence, _first;
        private readonly long _request;
        private OperationTiming(long request) => _request = request;
#if UNITY_EDITOR
        internal static Action TestBeforeRecord;
#endif
        internal static bool Enabled
        {
            get => _samples != null;
            set
            {
                if (value == Enabled) return;
                _samples = null;
                _cursor = _count = _dropped = _missing = 0;
                if (!value) return;
                _run = Guid.NewGuid();
                _first = _sequence + 1;
                _samples = new Sample[Capacity];
            }
        }

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            Enabled = false;
#if UNITY_EDITOR
            TestBeforeRecord = null;
#endif
#if !UNITY_WEBGL || UNITY_EDITOR
            try { Enabled = Array.IndexOf(Environment.GetCommandLineArgs(), "-hcgfTimings") >= 0; }
            catch (Exception) { Enabled = false; }
#endif
        }

        internal static OperationTiming Begin() => Enabled ? new OperationTiming(++_sequence) : default;
        internal long Stamp() => Enabled && _request >= _first ? Stopwatch.GetTimestamp() : 0;

        internal static string Report()
        {
            if (!Enabled) return "HCGF_TIMING disabled";
            var text = new StringBuilder();
            text.AppendFormat(CultureInfo.InvariantCulture,
                "HCGF_TIMING v=1 run={0:N} count={1} dropped={2} missing={3} hz={4}",
                _run, _count, _dropped, _missing, Stopwatch.Frequency);
            for (int i = 0; i < _count; i++)
            {
                var s = _samples[(_cursor + Capacity - _count + i) % Capacity];
                text.AppendFormat(CultureInfo.InvariantCulture, "\n{0} {1} {2} {3}",
                    s.Request, s.Stage, s.Result, s.Ticks);
            }
            return text.ToString();
        }
#else
        internal static bool Enabled { get => false; set { } }
        internal static OperationTiming Begin() => default;
        internal long Stamp() => 0;
        internal static string Report() => "HCGF_TIMING disabled";
#endif

        [Conditional("UNITY_EDITOR"), Conditional("DEVELOPMENT_BUILD")]
        internal void End(long start, TimingStage stage, TimingResult result = TimingResult.Ok)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            // A disabled or earlier capture window cannot contribute to this run's counters.
            if (!Enabled || _request < _first) return;
            if (start == 0) { _missing++; return; }
            try
            {
                var elapsed = Stopwatch.GetTimestamp() - start;
#if UNITY_EDITOR
                TestBeforeRecord?.Invoke();
                if (!Enabled || _request < _first) return;
#endif
                _samples[_cursor] = new Sample { Request = _request, Stage = stage, Result = result, Ticks = elapsed };
                _cursor = (_cursor + 1) % Capacity;
                if (_count < Capacity) _count++;
                else _dropped++;
            }
            catch (Exception) { if (Enabled && _request >= _first) _missing++; }
#endif
        }
    }
}
