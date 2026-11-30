using System;
using YooAsset;

namespace HCGF.Assets
{
    /// <summary>
    /// Strategy that builds YooAsset initialization parameters for a play mode.
    /// <para>
    /// WeChat / Douyin mini games should provide their own factory that returns the mini-game file systems from
    /// YooAsset's "MiniGame" extension sample, e.g.
    /// <c>WechatFileSystemCreater.CreateFileSystemParameters(packageRoot, remoteServices)</c> /
    /// <c>TiktokFileSystemCreater.CreateFileSystemParameters(packageRoot, remoteServices)</c>,
    /// assigned to <see cref="WebPlayModeParameters.WebServerFileSystemParameters"/>. Override
    /// <c>FrameworkLifetimeScope.CreateYooParametersFactory()</c> to plug it in.
    /// </para>
    /// </summary>
    public interface IYooInitParametersFactory
    {
        InitializeParameters Create(AssetPlayMode mode, AssetSettings settings);
    }

    public class DefaultYooInitParametersFactory : IYooInitParametersFactory
    {
        public virtual InitializeParameters Create(AssetPlayMode mode, AssetSettings settings)
        {
            switch (mode)
            {
                case AssetPlayMode.EditorSimulate:
                    return CreateEditorSimulate(settings);

                case AssetPlayMode.Offline:
                    return new OfflinePlayModeParameters
                    {
                        BuildinFileSystemParameters = FileSystemParameters.CreateDefaultBuildinFileSystemParameters(),
                    };

                case AssetPlayMode.Host:
                {
                    var remote = CreateRemoteServices(settings);
                    return new HostPlayModeParameters
                    {
                        BuildinFileSystemParameters = FileSystemParameters.CreateDefaultBuildinFileSystemParameters(),
                        CacheFileSystemParameters = FileSystemParameters.CreateDefaultCacheFileSystemParameters(remote),
                    };
                }

                case AssetPlayMode.Web:
                    return CreateWeb(settings);

                default:
                    throw new ArgumentOutOfRangeException(nameof(mode), mode, null);
            }
        }

        protected virtual InitializeParameters CreateWeb(AssetSettings settings)
        {
            var remote = CreateRemoteServices(settings);
            return new WebPlayModeParameters
            {
                WebServerFileSystemParameters = FileSystemParameters.CreateDefaultWebServerFileSystemParameters(),
                WebRemoteFileSystemParameters = FileSystemParameters.CreateDefaultWebRemoteFileSystemParameters(remote),
            };
        }

        protected virtual IRemoteServices CreateRemoteServices(AssetSettings settings)
            => new RemoteServices(settings.hostServer, settings.fallbackHostServer);

        private static InitializeParameters CreateEditorSimulate(AssetSettings settings)
        {
#if UNITY_EDITOR
            var buildResult = EditorSimulateModeHelper.SimulateBuild(settings.packageName);
            return new EditorSimulateModeParameters
            {
                EditorFileSystemParameters = FileSystemParameters.CreateDefaultEditorFileSystemParameters(buildResult.PackageRootDirectory),
            };
#else
            throw new InvalidOperationException("EditorSimulate play mode is only available in the Unity Editor.");
#endif
        }
    }

    /// <summary>Resolves bundle URLs on the main and fallback CDN.</summary>
    public sealed class RemoteServices : IRemoteServices
    {
        private readonly string _main;
        private readonly string _fallback;

        public RemoteServices(string main, string fallback)
        {
            _main = main.TrimEnd('/');
            _fallback = string.IsNullOrEmpty(fallback) ? _main : fallback.TrimEnd('/');
        }

        public string GetRemoteMainURL(string fileName) => $"{_main}/{fileName}";
        public string GetRemoteFallbackURL(string fileName) => $"{_fallback}/{fileName}";
    }
}
