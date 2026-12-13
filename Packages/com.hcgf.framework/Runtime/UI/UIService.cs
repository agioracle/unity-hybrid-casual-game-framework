using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Assets;
using HCGF.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HCGF.UI
{
    public interface IUIService
    {
        UniTask<TPresenter> OpenAsync<TPresenter>(CancellationToken cancellationToken = default)
            where TPresenter : class, IPresenter;

        UniTask<TPresenter> OpenAsync<TPresenter, TArgs>(TArgs args, CancellationToken cancellationToken = default)
            where TPresenter : class, IPresenter<TArgs>;

        UniTask CloseAsync<TPresenter>(CancellationToken cancellationToken = default) where TPresenter : class, IPresenter;
        UniTask CloseAsync(IPresenter presenter, CancellationToken cancellationToken = default);

        /// <summary>Loads and instantiates the window hidden so the first open is instant.</summary>
        UniTask PreloadAsync<TPresenter>(CancellationToken cancellationToken = default) where TPresenter : class, IPresenter;

        bool IsOpen<TPresenter>() where TPresenter : class, IPresenter;

        /// <summary>Routes a back press to the top-most window. Returns false if nobody handled it.</summary>
        bool HandleBack();

        void CloseAll();
    }

    /// <summary>
    /// Window manager: loads view prefabs through <see cref="IAssetService"/>, resolves presenters from the container,
    /// maintains a per-layer stack, blocks input during transitions and culls windows covered by full-screen ones.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class UIService : IUIService, IDisposable
    {
        private static readonly UILayer[] LayersTopDown =
        {
            UILayer.Loading, UILayer.Toast, UILayer.Overlay, UILayer.Popup, UILayer.Screen, UILayer.Background,
        };

        private readonly IAssetService _assets;
        private readonly UIRegistry _registry;
        private readonly UIRoot _root;

        private readonly Dictionary<Type, Window> _windows = new Dictionary<Type, Window>();
        private readonly Dictionary<Type, UniTaskCompletionSource<Window>> _creating = new Dictionary<Type, UniTaskCompletionSource<Window>>();
        private readonly List<Window> _open = new List<Window>(8); // in open order
        private bool _disposed;
        private bool _stopping;
        private int _activeTransitions;
        private Exception _shutdownError;

        [UnityEngine.Scripting.Preserve]
        public UIService(IAssetService assets, UIRegistry registry, UIRoot root)
        {
            _assets = assets;
            _registry = registry;
            _root = root;
        }

        public async UniTask<TPresenter> OpenAsync<TPresenter>(CancellationToken cancellationToken = default)
            where TPresenter : class, IPresenter
        {
            if (OpenContract<TPresenter>.RequiresArgs)
                throw new InvalidOperationException($"{typeof(TPresenter).Name} requires window arguments. Use OpenAsync<TPresenter, TArgs>.");
            var window = await PrepareWindowForOpenAsync(typeof(TPresenter), cancellationToken);
            await OpenWindowAsync(
                window, null,
                static (w, ct) => w.Presenter.OpenAsync(ct),
                cancellationToken);
            return (TPresenter)window.Presenter;
        }

        private static class OpenContract<TPresenter>
        {
            internal static readonly bool RequiresArgs = Array.Exists(typeof(TPresenter).GetInterfaces(),
                type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IPresenter<>));
        }

        public async UniTask<TPresenter> OpenAsync<TPresenter, TArgs>(TArgs args, CancellationToken cancellationToken = default)
            where TPresenter : class, IPresenter<TArgs>
        {
            var window = await PrepareWindowForOpenAsync(typeof(TPresenter), cancellationToken);
            await OpenWindowAsync(
                window, args,
                (w, ct) => ((IPresenter<TArgs>)w.Presenter).OpenAsync(args, ct),
                cancellationToken);
            return (TPresenter)window.Presenter;
        }

        private async UniTask<Window> PrepareWindowForOpenAsync(Type presenterType, CancellationToken ct)
        {
            var window = await GetOrCreateAsync(presenterType, ct);
            if (_disposed || _stopping) throw new ObjectDisposedException(nameof(UIService));
            ct.ThrowIfCancellationRequested();
            // If the window is currently animating closed, wait for close to finish cleanly
            // (and re-create if CacheOnClose == false destroyed it at the end of close).
            while (window.CloseTask != null)
            {
                await window.CloseTask.Task.AttachExternalCancellation(ct);
                window = await GetOrCreateAsync(presenterType, ct);
            }
            return window;
        }

        private async UniTask OpenWindowAsync(Window window, object args, Func<Window, CancellationToken, UniTask> open, CancellationToken ct)
        {
            if (window.Opening != null)
            {
                if (!Equals(args, window.Arguments))
                    throw new InvalidOperationException($"Conflicting arguments while opening {window.Type.Name}.");
                await window.Opening.Task.AttachExternalCancellation(ct);
                return;
            }
            if (window.IsOpen) return;
            var ready = new UniTaskCompletionSource();
            window.Opening = ready;
            window.Arguments = args;
            CompleteOpenAsync(window, ready, open, ct).Forget();
            await ready.Task;
        }

        private async UniTask CompleteOpenAsync(Window window, UniTaskCompletionSource ready,
            Func<Window, CancellationToken, UniTask> open, CancellationToken ct)
        {
            Exception failure = null;
            try { await ShowPreparedWindowAsync(window, open, ct); }
            catch (Exception error) { failure = error; }
            window.Opening = null;
            window.Arguments = null;
            if (failure is OperationCanceledException cancelled) ready.TrySetCanceled(cancelled.CancellationToken);
            else if (failure != null) ready.TrySetException(failure);
            else ready.TrySetResult();
        }

        private async UniTask ShowPreparedWindowAsync(Window window, Func<Window, CancellationToken, UniTask> openPresenter, CancellationToken ct)
        {
            window.IsOpen = true;
            _open.Add(window);
            window.View.RectTransform.SetAsLastSibling();

            using var transitionScope = window.BeginTransition(ct);
            var token = transitionScope.Token;

            _activeTransitions++;
            _root.PushInputBlock();
            try
            {
                await openPresenter(window, token);
                token.ThrowIfCancellationRequested();
                await window.View.ShowAsync(token);
                token.ThrowIfCancellationRequested();
                RefreshCoverage();
            }
            catch (OperationCanceledException) when (window.IsClosing || !window.IsOpen || _disposed || _stopping)
            {
                throw; // CloseWindowAsync owns state cleanup.
            }
            catch
            {
                window.IsOpen = false;
                _open.Remove(window);
                try
                {
                    if (window.View.IsVisible)
                    {
                        await window.View.HideAsync(CancellationToken.None);
                    }
                }
                catch (Exception hideEx)
                {
                    Log.Exception(hideEx);
                }
                try
                {
                    await window.Presenter.CloseAsync(CancellationToken.None);
                }
                catch (Exception closeEx)
                {
                    Log.Exception(closeEx);
                }
                RefreshCoverage();
                throw;
            }
            finally
            {
                _root.PopInputBlock();
                _activeTransitions--;
            }
        }

        public UniTask CloseAsync<TPresenter>(CancellationToken cancellationToken = default) where TPresenter : class, IPresenter
        {
            return _windows.TryGetValue(typeof(TPresenter), out var window) ? CloseWindowAsync(window, cancellationToken) : UniTask.CompletedTask;
        }

        public UniTask CloseAsync(IPresenter presenter, CancellationToken cancellationToken = default)
        {
            return presenter != null && _windows.TryGetValue(presenter.GetType(), out var window) && ReferenceEquals(presenter, window.Presenter)
                ? CloseWindowAsync(window, cancellationToken)
                : UniTask.CompletedTask;
        }

        public async UniTask PreloadAsync<TPresenter>(CancellationToken cancellationToken = default) where TPresenter : class, IPresenter
        {
            await GetOrCreateAsync(typeof(TPresenter), cancellationToken);
        }

        public bool IsOpen<TPresenter>() where TPresenter : class, IPresenter
            => _windows.TryGetValue(typeof(TPresenter), out var window) && window.IsOpen;

        public bool HandleBack()
        {
            var top = FindTopInteractive();
            if (top == null) return false;
            if (top.Presenter.OnBackPressed()) return true;
            if (!top.Config.CloseOnBack) return false;
            CloseWindowAsync(top, CancellationToken.None).Forget();
            return true;
        }

        public void CloseAll()
        {
            for (var i = _open.Count - 1; i >= 0; i--) CloseWindowAsync(_open[i], CancellationToken.None).Forget();
        }

        public void StopAccepting()
        {
            _stopping = true;
            var errors = new List<Exception>();
            foreach (var pending in new List<UniTaskCompletionSource<Window>>(_creating.Values)) pending.TrySetCanceled();
            foreach (var window in new List<Window>(_windows.Values))
            {
                try { window.Presenter.BeginClose(); }
                catch (Exception error) { errors.Add(error); }
                try { window.CancelActiveTransition(); }
                catch (Exception error) { errors.Add(error); }
            }
            if (errors.Count > 0) throw new AggregateException(errors);
        }

        public async UniTask DrainAsync()
        {
            StopAccepting();
            if (_shutdownError != null) throw new InvalidOperationException("UI cleanup previously failed; dependencies remain retained.", _shutdownError);
            try
            {
                foreach (var window in new List<Window>(_windows.Values))
                    if (window.IsOpen) await CloseWindowAsync(window, CancellationToken.None);
                if (_creating.Count != 0 || _activeTransitions != 0)
                    await UniTask.WaitUntil(() => _creating.Count == 0 && _activeTransitions == 0);
                Dispose();
                if (Application.isPlaying) await UniTask.NextFrame();
            }
            catch (Exception error) { _shutdownError = error; throw; }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var pending in _creating.Values) pending.TrySetCanceled();
            foreach (var window in _windows.Values) DestroyWindow(window);
            _windows.Clear();
            _open.Clear();
        }

        private async UniTask CloseWindowAsync(Window window, CancellationToken ct)
        {
            if (!window.IsOpen) return;
            if (window.CloseTask != null)
            {
                await window.CloseTask.Task.AttachExternalCancellation(ct);
                return;
            }

            var closeTcs = new UniTaskCompletionSource();
            window.IsClosing = true;
            window.CloseTask = closeTcs;
            window.CancelActiveTransition(); // Preempt any in-flight ShowAsync before starting HideAsync

            using var transitionScope = window.BeginTransition(ct);
            var token = transitionScope.Token;

            _activeTransitions++;
            _root.PushInputBlock();
            Exception hideError = null;
            try
            {
                try { window.Presenter.BeginClose(); }
                catch (Exception error) { hideError = error; }
                // Uncover windows below first so they are visible while this one animates out.
                _open.Remove(window);
                RefreshCoverage();
                try
                {
                    await window.View.HideAsync(token);
                }
                catch (OperationCanceledException) when (_disposed)
                {
                }
                catch (Exception e)
                {
                    hideError = hideError == null ? e : new AggregateException(hideError, e);
                    // Ensure non-ViewBase custom IView implementations are still hidden even when the hide animation is canceled/faulted.
                    if (window.View.IsVisible)
                    {
                        try
                        {
                            await window.View.HideAsync(CancellationToken.None);
                        }
                        catch (Exception forceHideEx)
                        {
                            Log.Exception(forceHideEx);
                        }
                    }
                }

                // Always release Presenter open scope (OpenToken + OpenBindings + OnCloseAsync) even if HideAsync was canceled.
                await window.Presenter.CloseAsync(CancellationToken.None);

                if (hideError != null)
                {
                    ExceptionDispatchInfo.Capture(hideError).Throw();
                }
            }
            catch (OperationCanceledException) when (_disposed)
            {
            }
            finally
            {
                window.IsOpen = false;
                window.IsClosing = false;
                _root.PopInputBlock();
                _activeTransitions--;

                if (!window.Config.CacheOnClose)
                {
                    _windows.Remove(window.Type);
                    DestroyWindow(window);
                }

                window.CloseTask = null;
                closeTcs.TrySetResult();
            }
        }

        private UniTask<Window> GetOrCreateAsync(Type type, CancellationToken ct)
        {
            if (_disposed || _stopping) throw new ObjectDisposedException(nameof(UIService));
            ct.ThrowIfCancellationRequested();
            if (_windows.TryGetValue(type, out var existing)) return UniTask.FromResult(existing);
            if (!_creating.TryGetValue(type, out var pending))
            {
                // Shared creation runs uncanceled via UniTaskCompletionSource (supports multiple concurrent waiters)
                // so canceling a PreloadAsync never aborts a concurrent OpenAsync.
                pending = new UniTaskCompletionSource<Window>();
                _creating.Add(type, pending);
                CreateWindowCoreAsync(type, pending).Forget();
            }
            return pending.Task.AttachExternalCancellation(ct);
        }

        private async UniTaskVoid CreateWindowCoreAsync(Type type, UniTaskCompletionSource<Window> tcs)
        {
            GameObject go = null;
            IPresenter presenter = null;
            var transferred = false;
            try
            {
                var registration = _registry.GetRegistration(type);
                var config = registration.Config;
                // Passive View MVP: View prefabs hold serialized UI widgets only; never run recursive InjectGameObject scans.
                go = await _assets.InstantiateAsync(config.Location, _root.GetLayer(config.Layer), CancellationToken.None);
                if (_disposed || _stopping)
                {
                    tcs.TrySetCanceled();
                    return;
                }

                if (!go.TryGetComponent(out IView view))
                {
                    throw new InvalidOperationException($"Prefab '{config.Location}' has no IView component.");
                }

                presenter = registration.Factory();
                presenter.Initialize(view, this);
                if (_disposed || _stopping) throw new ObjectDisposedException(nameof(UIService));

                var window = new Window(type, config, presenter, view);
                _windows.Add(type, window);
                transferred = true;
                tcs.TrySetResult(window);
            }
            catch (OperationCanceledException)
            {
                tcs.TrySetCanceled();
            }
            catch (Exception e)
            {
                tcs.TrySetException(e);
            }
            finally
            {
                if (!transferred)
                {
                    try { presenter?.Dispose(); }
                    catch (Exception cleanupError) { Log.Exception(cleanupError); }
                    if (go != null)
                    {
                        if (Application.isPlaying) Object.Destroy(go);
                        else Object.DestroyImmediate(go);
                    }
                }
                _creating.Remove(type);
            }
        }

        /// <summary>Disables rendering of everything below the top-most full-screen window.</summary>
        private void RefreshCoverage()
        {
            var covered = false;
            foreach (var layer in LayersTopDown)
            {
                for (var i = _open.Count - 1; i >= 0; i--)
                {
                    var window = _open[i];
                    if (window.Config.Layer != layer) continue;
                    window.View.SetCovered(covered);
                    if (window.Config.Fullscreen) covered = true;
                }
            }
        }

        private Window FindTopInteractive()
        {
            foreach (var layer in LayersTopDown)
            {
                if (layer > UILayer.Popup) continue; // overlays, toasts and loading never consume back
                for (var i = _open.Count - 1; i >= 0; i--)
                {
                    if (_open[i].Config.Layer == layer && !_open[i].IsClosing) return _open[i];
                }
            }
            return null;
        }

        private static void DestroyWindow(Window window)
        {
            window.CancelActiveTransition();
            try
            {
                window.Presenter.Dispose();
            }
            catch (Exception e)
            {
                Log.Exception(e);
            }

            if (window.View is UnityEngine.Component component && component != null)
            {
                if (UnityEngine.Application.isPlaying) Object.Destroy(component.gameObject);
                else Object.DestroyImmediate(component.gameObject);
            }
        }

        private sealed class Window
        {
            public readonly Type Type;
            public readonly UIWindowConfig Config;
            public readonly IPresenter Presenter;
            public readonly IView View;
            public bool IsOpen;
            public bool IsClosing;
            public UniTaskCompletionSource CloseTask;
            public UniTaskCompletionSource Opening;
            public object Arguments;
            private CancellationTokenSource _transitionCts;

            public Window(Type type, UIWindowConfig config, IPresenter presenter, IView view)
            {
                Type = type;
                Config = config;
                Presenter = presenter;
                View = view;
            }

            public TransitionScope BeginTransition(CancellationToken external)
            {
                CancelActiveTransition();
                var cts = CancellationTokenSource.CreateLinkedTokenSource(external);
                _transitionCts = cts;
                return new TransitionScope(this, cts);
            }

            public void CancelActiveTransition()
            {
                var cts = _transitionCts;
                if (cts == null) return;
                _transitionCts = null;
                cts.Cancel();
                cts.Dispose();
            }

            private void EndTransition(CancellationTokenSource cts)
            {
                // Only clear _transitionCts if it wasn't already replaced by a preempting transition.
                if (ReferenceEquals(_transitionCts, cts))
                    _transitionCts = null;
                cts.Dispose();
            }

            public readonly struct TransitionScope : IDisposable
            {
                private readonly Window _window;
                private readonly CancellationTokenSource _cts;

                public TransitionScope(Window window, CancellationTokenSource cts)
                {
                    _window = window;
                    _cts = cts;
                }

                public CancellationToken Token => _cts.Token;
                public void Dispose() => _window.EndTransition(_cts);
            }
        }
    }
}
