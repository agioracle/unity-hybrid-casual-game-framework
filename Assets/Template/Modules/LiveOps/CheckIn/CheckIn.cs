using System;
using System.Collections.Generic;
using HCGF.Core;
using VContainer;
using VContainer.Unity;
using HCGF.Core.Events;
using HCGF.Save;
using R3;
using UnityEngine;

namespace HCGF.Template.LiveOps
{
    // ============================================================================================
    // 1. Policy-Free Daily Check-In State Machine
    // ============================================================================================

    public readonly struct DailyCheckInClaimedEvent
    {
        /// <summary>1-based claimed day number (1..cycleDays).</summary>
        public readonly int DayNumber;
        public DailyCheckInClaimedEvent(int dayNumber) => DayNumber = dayNumber;
    }

    [Serializable]
    public sealed class CheckInSaveDto
    {
        public int version = 1;
        public int dayIndex;
        public long lastClaimDayKey = long.MinValue;
        public bool completed;
    }

    [Serializable]
    public sealed class CheckInSettings
    {
        public int cycleDays = 7;
        public bool loopAfterComplete = true;
        public int utcOffsetHours = 0;
        public int resetHourOfDay = 0;
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class DailyCheckInModel : SaveableModel<CheckInSaveDto>, IDisposable
    {
        private readonly ITimeService _time;
        private readonly CheckInSettings _settings;
        private readonly IDisposable _resumeSub;

        private readonly ReactiveProperty<int> _currentDayIndex = new ReactiveProperty<int>(0);
        private readonly ReactiveProperty<bool> _isCompleted = new ReactiveProperty<bool>(false);
        private readonly ReactiveProperty<bool> _canClaim = new ReactiveProperty<bool>(false);
        private bool _loaded;

        [UnityEngine.Scripting.Preserve]
        public DailyCheckInModel(ITimeService time, CheckInSettings settings, IEventBus bus = null)
        {
            _time = time;
            _settings = settings ?? new CheckInSettings();
            if (bus != null)
            {
                // Re-evaluate on foreground resume to catch daily reset rollovers while backgrounded.
                _resumeSub = bus.Subscribe<AppPauseEvent>(e =>
                {
                    if (!e.IsPaused && _loaded) RefreshStatus();
                });
            }
        }

        public override string SaveKey => "tpl.liveops.checkin";
        public override string ModuleId => "hcgf.template.liveops";

        public int CycleDays => Mathf.Max(1, _settings.cycleDays);
        public ReadOnlyReactiveProperty<int> CurrentDayIndex => _currentDayIndex;
        public ReadOnlyReactiveProperty<bool> IsCompleted => _isCompleted;
        public ReadOnlyReactiveProperty<bool> CanClaim => _canClaim;

        public bool EvaluateCanClaim()
        {
            if (!_settings.loopAfterComplete && Data.completed) return false;
            var today = DayKeyUtility.GetDayIndex(_time.UtcNowSeconds, _settings.utcOffsetHours, _settings.resetHourOfDay);
            return Data.lastClaimDayKey < today;
        }

        public void RefreshStatus()
        {
            var can = EvaluateCanClaim();
            _canClaim.Value = can;
        }

        internal bool PrepareClaim(SaveBatch batch, out int claimedDayNumber)
        {
            var data = batch.Edit(this);
            claimedDayNumber = 0;
            var today = DayKeyUtility.GetDayIndex(_time.UtcNowSeconds, _settings.utcOffsetHours, _settings.resetHourOfDay);
            if ((!_settings.loopAfterComplete && data.completed) || data.lastClaimDayKey >= today) return false;
            claimedDayNumber = data.dayIndex + 1;
            if (claimedDayNumber >= CycleDays)
            {
                data.dayIndex = _settings.loopAfterComplete ? 0 : CycleDays - 1;
                data.completed = !_settings.loopAfterComplete;
            }
            else data.dayIndex = claimedDayNumber;
            data.lastClaimDayKey = today;
            return true;
        }
        protected override void Validate(CheckInSaveDto data)
        {
            if (data.version > SchemaVersion) throw new NotSupportedException("Future check-in schema.");
            if (data.dayIndex < 0 || data.dayIndex >= CycleDays) throw new InvalidOperationException("Invalid check-in day.");
        }
        protected override void OnLoaded()
        {
            _loaded = true;
            _currentDayIndex.Value = Data.dayIndex;
            _isCompleted.Value = !_settings.loopAfterComplete && Data.completed;
            RefreshStatus();
        }

        public void Dispose()
        {
            _resumeSub?.Dispose();
            _currentDayIndex.Dispose();
            _isCompleted.Dispose();
            _canClaim.Dispose();
        }
    }

    public interface ICheckInService
    {
        bool CanClaim { get; }
        void Refresh();
        bool PrepareClaim(SaveBatch batch, out int claimedDayNumber);
    }

    [UnityEngine.Scripting.Preserve]
    public sealed class CheckInService : ICheckInService
    {
        private readonly DailyCheckInModel _model;
        private readonly IEventBus _bus;
        private readonly ISaveService _save;

        [UnityEngine.Scripting.Preserve]
        public CheckInService(DailyCheckInModel model, IEventBus bus, ISaveService save)
        {
            _model = model;
            _bus = bus;
            _save = save;
        }

        public bool CanClaim => _model.EvaluateCanClaim();

        public void Refresh() => _model.RefreshStatus();

        public bool PrepareClaim(SaveBatch batch, out int claimedDayNumber)
        {
            if (!_model.PrepareClaim(batch, out claimedDayNumber)) return false;
            var day = claimedDayNumber;
            batch.NotifyAfterCommit(() => _bus.Publish(new DailyCheckInClaimedEvent(day)));
            return true;
        }

    }

    /// <summary>Installs only the policy-free Daily Check-In state machine.</summary>
    public sealed class CheckInInstaller : IInstaller
    {
        private readonly CheckInSettings _settings;

        public CheckInInstaller(CheckInSettings settings = null) => _settings = settings ?? new CheckInSettings();

        public void Install(IContainerBuilder builder)
        {
            builder.RegisterInstance(_settings);
            LiveOpsInstaller.Register<DailyCheckInModel, ICheckInService>(builder, "hcgf.template.checkin");
            builder.Register<CheckInService>(Lifetime.Singleton).As<ICheckInService>().AsSelf();
        }
    }
}
