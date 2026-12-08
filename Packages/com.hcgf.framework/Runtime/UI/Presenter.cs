using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using R3;

namespace HCGF.UI
{
    /// <summary>
    /// MVP "Presenter": plain C# object (constructor-injected by VContainer) that
    /// <list type="bullet">
    /// <item>subscribes to Models (R3 reactive properties) and pushes data into the View,</item>
    /// <item>subscribes to View input and turns it into Commands / service calls,</item>
    /// <item>owns no Unity objects, so it is unit-testable with a fake view.</item>
    /// </list>
    /// </summary>
    public interface IPresenter : IDisposable
    {
        IView View { get; }
        void Initialize(IView view, IUIService ui);
        UniTask OpenAsync(CancellationToken cancellationToken);
        /// <summary>Ends open-scope work before the hide animation. Cleanup remains in CloseAsync.</summary>
        void BeginClose();
        UniTask CloseAsync(CancellationToken cancellationToken);

        /// <summary>Return true if the back press was consumed.</summary>
        bool OnBackPressed();
    }

    /// <summary>Strongly typed argument contract so struct payloads never box on OpenAsync.</summary>
    public interface IPresenter<in TArgs> : IPresenter
    {
        UniTask OpenAsync(TArgs args, CancellationToken cancellationToken);
    }

    public abstract class Presenter<TView> : IPresenter where TView : class, IView
    {
        private IUIService _ui;
        private CancellationTokenSource _openCts;
        private bool _disposed;

        protected TView View { get; private set; }
        IView IPresenter.View => View;

        protected IUIService UI => _ui;

        /// <summary>Subscriptions living as long as the presenter (view input wiring done in <see cref="OnBind"/>).</summary>
        protected CompositeDisposable Bindings { get; } = new CompositeDisposable();

        /// <summary>Subscriptions living while the window is open (model observation). Cleared on close.</summary>
        protected CompositeDisposable OpenBindings { get; } = new CompositeDisposable();

        /// <summary>Cancelled when the window closes - pass it to async work started while open.</summary>
        protected CancellationToken OpenToken => _openCts?.Token ?? new CancellationToken(true);

        void IPresenter.Initialize(IView view, IUIService ui)
        {
            View = view as TView ?? throw new InvalidCastException($"{GetType().Name} expects view {typeof(TView).Name} but got {view?.GetType().Name}.");
            _ui = ui;
            OnBind();
        }

        UniTask IPresenter.OpenAsync(CancellationToken cancellationToken)
        {
            ResetOpenScope(cancellationToken);
            return OnOpenAsync(cancellationToken);
        }

        async UniTask IPresenter.CloseAsync(CancellationToken cancellationToken)
        {
            BeginClose();
            await OnCloseAsync(cancellationToken);
        }

        public void BeginClose()
        {
            var cts = _openCts;
            _openCts = null; // Reentrant observers see a closed context immediately.
            try { cts?.Cancel(); }
            finally
            {
                cts?.Dispose();
                OpenBindings.Clear();
            }
        }

        public virtual bool OnBackPressed() => false;

        /// <summary>Closes this window through the UI service.</summary>
        protected UniTask CloseSelfAsync() => _ui.CloseAsync(this);

        protected void ResetOpenScope(CancellationToken cancellationToken = default)
        {
            if (_disposed) throw new ObjectDisposedException(GetType().Name);
            cancellationToken.ThrowIfCancellationRequested();
            BeginClose();
            _openCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        }

        /// <summary>One-time wiring of view events (called once per view instance).</summary>
        protected virtual void OnBind() { }

        /// <summary>Called on every open, before the show transition: refresh view and subscribe to models.</summary>
        protected virtual UniTask OnOpenAsync(CancellationToken cancellationToken) => UniTask.CompletedTask;

        /// <summary>Called on every close, after the hide transition.</summary>
        protected virtual UniTask OnCloseAsync(CancellationToken cancellationToken) => UniTask.CompletedTask;

        public virtual void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { BeginClose(); }
            finally
            {
                try { OpenBindings.Dispose(); }
                finally { Bindings.Dispose(); }
            }
        }
    }

    /// <summary>Presenter with strongly typed open arguments (zero boxing for struct payloads).</summary>
    public abstract class Presenter<TView, TArgs> : Presenter<TView>, IPresenter<TArgs> where TView : class, IView
    {
        UniTask IPresenter<TArgs>.OpenAsync(TArgs args, CancellationToken cancellationToken)
        {
            ResetOpenScope(cancellationToken);
            return OnOpenAsync(args, cancellationToken);
        }

        protected sealed override UniTask OnOpenAsync(CancellationToken cancellationToken)
            => throw new InvalidOperationException("This presenter requires explicit window arguments.");

        protected abstract UniTask OnOpenAsync(TArgs args, CancellationToken cancellationToken);
    }
}
