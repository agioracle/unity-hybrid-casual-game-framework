using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core;
using Game.Core.Configs;
using HCGF.Assets;
using HCGF.Audio;
using HCGF.Config;
using HCGF.Core.FSM;
using HCGF.Platform;
using HCGF.UI;
using UnityEngine;

namespace Game.Gameplay
{
    public sealed class GameplayState : IState, ITickableState
    {
        private readonly CombatSession _session;
        private readonly IPlayerProgression _progression;
        private readonly IConfigService _configs;
        private readonly IGameObjectPool _pool;
        private readonly IUIService _ui;
        private readonly IPreloadService _preload;
        private readonly IGameRecorderService _recorder;
        private readonly IAudioService _audio;
        private readonly IGameFlowNavigator _navigator;
        private bool _finished;
        private string _outcomeId;
        private bool _preloadPaused, _poolUsed, _audioUsed, _musicStarted, _recordingStarted, _hudRequested;

        [UnityEngine.Scripting.Preserve]
        public GameplayState(
            CombatSession session,
            IPlayerProgression progression,
            IConfigService configs,
            IGameObjectPool pool,
            IUIService ui,
            IPreloadService preload,
            IGameRecorderService recorder,
            IAudioService audio,
            IGameFlowNavigator navigator)
        {
            _session = session;
            _progression = progression;
            _configs = configs;
            _pool = pool;
            _ui = ui;
            _preload = preload;
            _recorder = recorder;
            _audio = audio;
            _navigator = navigator;
        }

        public async UniTask EnterAsync(CancellationToken cancellationToken)
        {
            _finished = false;
            _outcomeId = (_progression as ILevelAttemptSource)?.BeginAttempt() ?? Guid.NewGuid().ToString("N");
            _preloadPaused = true;
            _preload.Pause();

            var levelNumber = _progression.CurrentLevel.CurrentValue;
            if (_configs.TryGet<LevelConfigTable>(out var table))
                _session.StartLevel(table.GetLevel(levelNumber));
            else
                _session.StartLevel(levelNumber);

            _poolUsed = true;
            await _pool.PrewarmAsync(GameplayHudPresenter.FloatingDamageLocation, 6, cancellationToken);
            _audioUsed = true;
            await _audio.PreloadSfxAsync("Audio/Sfx/hit", cancellationToken);
            _musicStarted = true;
            _audio.PlayMusicAsync("Audio/Music/battle", 0.3f, cancellationToken).Forget();
            if (_recorder.IsSupported)
            {
                _recordingStarted = true;
                _recorder.StartRecording(120);
            }
            _hudRequested = true;
            await _ui.OpenAsync<GameplayHudPresenter>(cancellationToken);
        }

        public void Tick(float deltaTime)
        {
            if (_finished || _session.IsPaused.CurrentValue) return;

            if (_session.BossHp.CurrentValue <= 0)
            {
                Finish(won: true);
                return;
            }

            var next = _session.RemainingTime.CurrentValue - deltaTime;
            _session.RemainingTime.Value = Mathf.Max(0f, next);
            if (next <= 0f) Finish(won: false);
        }

        public async UniTask ExitAsync(CancellationToken cancellationToken)
        {
            // Cleanup is independent of the canceled request, attempts every acquired resource,
            // and retains failed ownership flags so a repeated Exit can retry them.
            var errors = new List<Exception>();
            try { _session.SetPaused(false); } catch (Exception e) { errors.Add(e); }
            try
            {
                if (_ui.IsOpen<GameplayPausePopupPresenter>())
                    await _ui.CloseAsync<GameplayPausePopupPresenter>(CancellationToken.None);
            }
            catch (Exception e) { errors.Add(e); }
            try
            {
                if (_hudRequested) await _ui.CloseAsync<GameplayHudPresenter>(CancellationToken.None);
                _hudRequested = false;
            }
            catch (Exception e) { errors.Add(e); }
            try
            {
                if (_recordingStarted && _recorder.IsRecording) _recorder.StopRecording();
                _recordingStarted = false;
            }
            catch (Exception e) { errors.Add(e); }
            try { if (_poolUsed) _pool.TrimInactive(); _poolUsed = false; } catch (Exception e) { errors.Add(e); }
            try { if (_musicStarted) _audio.StopMusic(0f); _musicStarted = false; } catch (Exception e) { errors.Add(e); }
            try { if (_audioUsed) _audio.ReleaseSfxCache(); _audioUsed = false; } catch (Exception e) { errors.Add(e); }
            try { if (_preloadPaused) _preload.Resume(); _preloadPaused = false; } catch (Exception e) { errors.Add(e); }
            if (errors.Count > 0) throw new AggregateException("Gameplay cleanup failed.", errors);
        }

        private void Finish(bool won)
        {
            _finished = true;
            var reward = won ? _session.RewardCoins : 0L;
            _navigator.ShowResultAsync(new LevelOutcomeArgs(won, reward, _outcomeId)).Forget();
        }
    }
}
