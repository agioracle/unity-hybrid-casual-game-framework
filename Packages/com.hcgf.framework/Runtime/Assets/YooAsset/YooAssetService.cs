using System;
using System.Runtime.CompilerServices;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Core;
using UnityEngine;
using YooAsset;
using Object = UnityEngine.Object;

[assembly: InternalsVisibleTo("HCGF.Tests")]

namespace HCGF.Assets
{
    /// <summary>
    /// YooAsset implementation of <see cref="IAssetService"/>:
    /// init -> request version -> update manifest -> (optional) download, then ref-counted async loading.
    /// Targets YooAsset 2.3.x.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class YooAssetService : IAssetService, IDisposable
    {
        private const string Tag = "Assets";

        private readonly AssetSettings _settings;
        private readonly IYooInitParametersFactory _parametersFactory;
        private readonly Func<IProgress<float>, CancellationToken, UniTask<string>> _preparePackageOverride;
        private readonly Func<IProgress<float>, CancellationToken, UniTask<bool>> _bootDownloadOverride;
        private ResourcePackage _package;
        private bool _packageReady;

        [UnityEngine.Scripting.Preserve]
        public YooAssetService(AssetSettings settings, IYooInitParametersFactory parametersFactory)
        {
            _settings = settings;
            _parametersFactory = parametersFactory;
        }

        /// <summary>
        /// Internal test seam for deterministic fault-injection of package initialization and boot download retry semantics.
        /// </summary>
        internal YooAssetService(
            AssetSettings settings,
            Func<IProgress<float>, CancellationToken, UniTask<string>> preparePackageOverride,
            Func<IProgress<float>, CancellationToken, UniTask<bool>> bootDownloadOverride)
        {
            _settings = settings ?? new AssetSettings();
            _preparePackageOverride = preparePackageOverride ?? throw new ArgumentNullException(nameof(preparePackageOverride));
            _bootDownloadOverride = bootDownloadOverride ?? throw new ArgumentNullException(nameof(bootDownloadOverride));
        }

        public bool IsInitialized { get; private set; }
        internal bool IsPackageReady => _packageReady;

        internal ResourcePackage Package
        {
            get
            {
                if (!IsInitialized) throw new InvalidOperationException("IAssetService is not initialized yet.");
                return _package;
            }
        }

        public async UniTask InitializeAsync(IProgress<float> progress, CancellationToken cancellationToken)
        {
            if (IsInitialized) return;

            var mode = _settings.ResolvePlayMode();
            string packageVersion = null;

            // Steps 1-3: Prepare YooAsset package & manifest (skipped on retry once already ready).
            if (!_packageReady)
            {
                if (_preparePackageOverride != null)
                {
                    packageVersion = await _preparePackageOverride(Scale(progress, 0f, 0.2f), cancellationToken);
                }
                else
                {
                    packageVersion = await PreparePackageAndManifestAsync(mode, progress, cancellationToken);
                }

                _packageReady = true;
            }

            // Step 4: Boot download (must succeed before IsInitialized becomes true so BootPipeline retries actually re-run downloads).
            var downloadProgress = Scale(progress, 0.2f, 1f);
            if (_bootDownloadOverride != null)
            {
                if (!await _bootDownloadOverride(downloadProgress, cancellationToken))
                {
                    throw new InvalidOperationException("[YooAsset] Boot download failed.");
                }
            }
            else if (mode == AssetPlayMode.Host && _settings.downloadAllOnBootForApp)
            {
                var downloader = _package.CreateResourceDownloader(_settings.maxConcurrentDownloads, _settings.downloadRetryCount);
                await RunDownloaderAsync(downloader, downloadProgress, cancellationToken);
            }
            else if (_settings.bootDownloadTags != null && _settings.bootDownloadTags.Length > 0 && mode != AssetPlayMode.EditorSimulate)
            {
                if (!await DownloadWithPackageAsync(_package, _settings.bootDownloadTags, downloadProgress, cancellationToken))
                {
                    throw new InvalidOperationException("[YooAsset] Boot download failed.");
                }
            }

            IsInitialized = true;
            progress?.Report(1f);
            Log.Info(Tag, $"Package ready, version {packageVersion ?? "cached"}");
        }

        private async UniTask<string> PreparePackageAndManifestAsync(AssetPlayMode mode, IProgress<float> progress, CancellationToken cancellationToken)
        {
            if (!YooAssets.Initialized) YooAssets.Initialize();

            _package = YooAssets.TryGetPackage(_settings.packageName) ?? YooAssets.CreatePackage(_settings.packageName);
            YooAssets.SetDefaultPackage(_package);

            Log.Info(Tag, $"Initializing package '{_settings.packageName}' in {mode} mode");

            // 1. Initialize file systems (skipped on retry if it already succeeded).
            if (_package.InitializeStatus != EOperationStatus.Succeed)
            {
                var init = _package.InitializeAsync(_parametersFactory.Create(mode, _settings));
                await init.ToUniTask(Scale(progress, 0f, 0.1f), cancellationToken);
                init.EnsureSucceeded("InitializeAsync");
            }

            // 2. Resolve the latest package version (remote for Host/Web, built-in for Offline).
            var versionOp = _package.RequestPackageVersionAsync();
            await versionOp.ToUniTask(Scale(progress, 0.1f, 0.15f), cancellationToken);
            versionOp.EnsureSucceeded("RequestPackageVersionAsync");

            // 3. Load the manifest for that version.
            var manifestOp = _package.UpdatePackageManifestAsync(versionOp.PackageVersion);
            await manifestOp.ToUniTask(Scale(progress, 0.15f, 0.2f), cancellationToken);
            manifestOp.EnsureSucceeded("UpdatePackageManifestAsync");

            return versionOp.PackageVersion;
        }

        public async UniTask<AssetLease<T>> LoadAsync<T>(string location, CancellationToken cancellationToken = default) where T : Object
        {
            var handle = Package.LoadAssetAsync<T>(location);
            try
            {
                await handle.ToUniTask(cancellationToken);
            }
            catch
            {
                handle.Release();
                throw;
            }

            if (handle.Status != EOperationStatus.Succeed)
            {
                var error = handle.LastError;
                handle.Release();
                throw new AssetLoadException(location, error);
            }

            return new AssetLease<T>(handle.AssetObject as T, new HandleReleaser(handle));
        }

        public async UniTask<GameObject> InstantiateAsync(string location, Transform parent = null, CancellationToken cancellationToken = default)
        {
            var lease = await LoadAsync<GameObject>(location, cancellationToken);
            var instance = Object.Instantiate(lease.Asset, parent, false);
            instance.AddComponent<AssetReleaseOnDestroy>().Bind(lease);
            return instance;
        }

        public bool IsLocationValid(string location) => Package.CheckLocationValid(location);

        public long GetDownloadBytes(params string[] tags)
        {
            var downloader = Package.CreateResourceDownloader(tags, _settings.maxConcurrentDownloads, _settings.downloadRetryCount);
            return downloader.TotalDownloadBytes;
        }

        public UniTask<bool> DownloadAsync(string[] tags, IProgress<float> progress = null, CancellationToken cancellationToken = default)
            => DownloadWithPackageAsync(Package, tags, progress, cancellationToken);

        private async UniTask<bool> DownloadWithPackageAsync(ResourcePackage package, string[] tags, IProgress<float> progress, CancellationToken cancellationToken)
        {
            var downloader = package.CreateResourceDownloader(tags, _settings.maxConcurrentDownloads, _settings.downloadRetryCount);
            try
            {
                await RunDownloaderAsync(downloader, progress, cancellationToken);
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                Log.Warning(Tag, e.Message);
                return false;
            }
        }

        public async UniTask UnloadUnusedAsync()
        {
            if (!IsInitialized) return;
            await _package.UnloadUnusedAssetsAsync().ToUniTask();
        }

        public void Dispose()
        {
            _packageReady = false;
            IsInitialized = false;
            _package = null;
        }

        private static async UniTask RunDownloaderAsync(ResourceDownloaderOperation downloader, IProgress<float> progress, CancellationToken ct)
        {
            if (downloader.TotalDownloadCount == 0)
            {
                progress?.Report(1f);
                return;
            }

            Log.Info(Tag, $"Downloading {downloader.TotalDownloadCount} files, {downloader.TotalDownloadBytes / 1024} KB");
            downloader.BeginDownload();
            try
            {
                await downloader.ToUniTask(progress, ct);
            }
            catch (OperationCanceledException)
            {
                downloader.CancelDownload();
                throw;
            }
            downloader.EnsureSucceeded("Download");
        }

        private static IProgress<float> Scale(IProgress<float> target, float from, float to)
            => target == null ? null : new ScaledProgress(target, from, to);

        private sealed class ScaledProgress : IProgress<float>
        {
            private readonly IProgress<float> _target;
            private readonly float _from;
            private readonly float _range;

            public ScaledProgress(IProgress<float> target, float from, float to)
            {
                _target = target;
                _from = from;
                _range = to - from;
            }

            public void Report(float value) => _target.Report(_from + Mathf.Clamp01(value) * _range);
        }
    }
}
