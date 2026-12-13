namespace HCGF.Core.Events
{
    // Framework-level events shared by all modules. Keep them small, immutable structs.

    /// <summary>Application paused/resumed (native OnApplicationPause, or mini-game onHide/onShow).</summary>
    public readonly struct AppPauseEvent
    {
        public readonly bool IsPaused;
        public AppPauseEvent(bool isPaused) => IsPaused = isPaused;
    }

    /// <summary>Application is about to quit. Last chance to persist data.</summary>
    public readonly struct AppQuitEvent { }

    /// <summary>
    /// Something (e.g. a full-screen ad or a system dialog) needs exclusive audio.
    /// Published by the ads facade, consumed by the audio service.
    /// </summary>
    public readonly struct AudioInterruptEvent
    {
        public readonly bool Interrupted;
        public AudioInterruptEvent(bool interrupted) => Interrupted = interrupted;
    }

    /// <summary>Boot pipeline progress (0..1). A splash/loading view can subscribe to this.</summary>
    public readonly struct BootProgressEvent
    {
        public readonly float Progress;
        public readonly string Description;

        public BootProgressEvent(float progress, string description)
        {
            Progress = progress;
            Description = description;
        }
    }

    /// <summary>The game entry completed, including any first screen it awaited.</summary>
    public readonly struct GameEntryCompletedEvent { }

    /// <summary>A boot step exhausted retries or the game entry failed.</summary>
    public readonly struct BootFailedEvent
    {
        public readonly string Step;
        public readonly System.Exception Exception;

        public BootFailedEvent(string step, System.Exception exception)
        {
            Step = step;
            Exception = exception;
        }
    }

    /// <summary>
    /// Host OS or mini-game runtime reported low memory (Application.lowMemory / WX.OnMemoryWarning / TT.OnMemoryWarning).
    /// Level 0 = moderate/unknown, 1 = critical (mini-game level >= 10).
    /// </summary>
    public readonly struct MemoryWarningEvent
    {
        public readonly int Level;
        public MemoryWarningEvent(int level) => Level = level;
    }

    /// <summary>Active UI language changed via ILocalizationService.</summary>
    public readonly struct LanguageChangedEvent
    {
        public readonly string LanguageCode;
        public LanguageChangedEvent(string languageCode) => LanguageCode = languageCode;
    }
}
