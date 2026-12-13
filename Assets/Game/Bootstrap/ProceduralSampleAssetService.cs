using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core.Configs;
using Game.Features.Home;
using Game.Features.LiveOps;
using Game.Features.Result;
using Game.Features.Settings;
using Game.Features.Shop;
using Game.Gameplay;
using HCGF.Assets;
using HCGF.UI;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Game.Bootstrap
{
    /// <summary>
    /// Fallback <see cref="IAssetService"/> used by the zero-asset starter demo so <c>Assets/Game/Scenes/Boot.unity</c>
    /// runs a complete Home -&gt; Settings/LiveOps/Shop -&gt; Gameplay (BGM + pooled VFX + Undo/Redo + Skill CD + Pause) -&gt; Result loop
    /// out-of-the-box without binary prefabs.
    /// Production games remove <see cref="GameLifetimeScope.RegisterCustomAssetBackend"/> to use <see cref="YooAssetService"/>.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class ProceduralSampleAssetService : IAssetService, IDisposable
    {
        public const string DefaultFontAssetPath = "Assets/Game/Art/Fonts/DouyinSansBold.ttf";

        private readonly ConfigManifest _manifest;
        private readonly Dictionary<string, GameObject> _prefabs = new Dictionary<string, GameObject>(StringComparer.Ordinal);

        public void BindPrefab(string location, GameObject prefab)
        {
            RequireActive(default);
            if (IsInitialized) throw new InvalidOperationException("Bind starter prefabs before initialization.");
            if (prefab == null || prefab.scene.IsValid())
                throw new ArgumentException($"Starter prefab '{location}' must reference a prefab asset.");
            if (string.IsNullOrWhiteSpace(location) || location.Trim() != location || _prefabs.ContainsKey(location))
                throw new ArgumentException($"Invalid or duplicate starter prefab address '{location}'.");
            _prefabs.Add(location, prefab);
        }

        private readonly Dictionary<string, Func<GameObject>> _builders = new Dictionary<string, Func<GameObject>>();
        private readonly Dictionary<string, AudioClip> _audioClips = new Dictionary<string, AudioClip>();
        private Transform _templateVault;
        private Font _defaultFont;

        [UnityEngine.Scripting.Preserve]
        public ProceduralSampleAssetService(ConfigManifest manifest)
        {
            _manifest = manifest;
#if UNITY_EDITOR
            _builders["UI/merge"] = () => ProceduralViewPrefabs.BuildBoard(ResolveFont(), "Tile Orchard", 4, 4);
            _builders["UI/runner"] = () => ProceduralViewPrefabs.BuildBoard(ResolveFont(), "Night Relay", 3, 6);
            _builders["UI/idle"] = () => ProceduralViewPrefabs.BuildBoard(ResolveFont(), "Sun Mill", 3, 1);
            _builders["UI/Counter"] = () => ProceduralViewPrefabs.BuildCounter(ResolveFont());
#endif
            _builders["UI/HomeView"] = () => ProceduralViewPrefabs.BuildHomeView(ResolveFont());
            _builders["UI/GameplayHudView"] = () => ProceduralViewPrefabs.BuildGameplayHudView(ResolveFont());
            _builders["UI/GameplayPausePopupView"] = () => ProceduralViewPrefabs.BuildGameplayPausePopupView(ResolveFont());
            _builders["UI/ResultPopupView"] = () => ProceduralViewPrefabs.BuildResultPopupView(ResolveFont());
            _builders["UI/ShopPopupView"] = () => ProceduralViewPrefabs.BuildShopPopupView(ResolveFont());
            _builders["UI/SettingsPopupView"] = () => ProceduralViewPrefabs.BuildSettingsPopupView(ResolveFont());
            _builders["UI/CheckInPopupView"] = () => ProceduralViewPrefabs.BuildCheckInPopupView(ResolveFont());
            _builders["UI/QuestPopupView"] = () => ProceduralViewPrefabs.BuildQuestPopupView(ResolveFont());
            _builders[GameplayHudPresenter.FloatingDamageLocation] = () => ProceduralViewPrefabs.BuildFloatingDamagePrefab(ResolveFont());
        }

        public void SetDefaultFont(Font font) => _defaultFont = font;

        public Font ResolveFont()
        {
            if (_defaultFont != null) return _defaultFont;
#if UNITY_EDITOR
            _defaultFont = UnityEditor.AssetDatabase.LoadAssetAtPath<Font>(DefaultFontAssetPath);
            if (_defaultFont != null) return _defaultFont;
#endif
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        private bool _disposed;
        public bool IsInitialized { get; private set; }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            IsInitialized = false;
            if (_templateVault != null) Object.Destroy(_templateVault.gameObject);
            _templateVault = null;
            foreach (var clip in _audioClips.Values)
                if (clip != null) Object.Destroy(clip);
            _audioClips.Clear();
        }

        private void RequireActive(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_disposed) throw new ObjectDisposedException(nameof(ProceduralSampleAssetService));
        }

        public UniTask InitializeAsync(IProgress<float> progress, CancellationToken cancellationToken)
        {
            RequireActive(cancellationToken);
            EnsureVault();
            IsInitialized = true;
            progress?.Report(1f);
            return UniTask.CompletedTask;
        }

        private Transform EnsureVault()
        {
            if (_templateVault != null) return _templateVault;
            var go = new GameObject("[Game.ProceduralPrefabTemplates]");
            go.SetActive(false);
            Object.DontDestroyOnLoad(go);
            _templateVault = go.transform;
            return _templateVault;
        }

        public long GetDownloadBytes(params string[] tags) => 0;

        public UniTask<bool> DownloadAsync(string[] tags, IProgress<float> progress = null, CancellationToken cancellationToken = default)
        {
            RequireActive(cancellationToken);
            progress?.Report(1f);
            return UniTask.FromResult(true);
        }

        public UniTask<AssetLease<T>> LoadAsync<T>(string location, CancellationToken cancellationToken = default) where T : Object
        {
            RequireActive(cancellationToken);
            if (string.IsNullOrWhiteSpace(location)) throw new AssetLoadException(location, "Missing sample asset location.");
            if (typeof(T) == typeof(TextAsset) && _manifest != null)
            {
                var textAsset = _manifest.ResolveByLocation(location);
                if (textAsset != null)
                    return UniTask.FromResult(new AssetLease<T>(textAsset as T, EmptyDisposable.Instance));
            }

            // A serialized prefab is owned by the Boot scope, not by a generated template lease.
            if (typeof(T) == typeof(GameObject) && _prefabs.TryGetValue(location, out var prefab))
                return UniTask.FromResult(new AssetLease<T>(prefab as T, EmptyDisposable.Instance));

            if (typeof(T) == typeof(GameObject) && _builders.TryGetValue(location, out var factory))
            {
                var template = factory();
                template.transform.SetParent(EnsureVault(), false);
                return UniTask.FromResult(new AssetLease<T>(template as T, new TemplateLease(template)));
            }

            if (typeof(T) == typeof(AudioClip) && location.StartsWith("Audio/Sfx/", StringComparison.Ordinal))
            {
                if (!_audioClips.TryGetValue(location, out var clip) || clip == null)
                {
                    var freq = location.EndsWith("reward", StringComparison.Ordinal) ? 740f
                        : location.EndsWith("hit", StringComparison.Ordinal) ? 280f
                        : 520f;
                    clip = CreateSynthTone(location, freq, 0.08f);
                    _audioClips[location] = clip;
                }
                return UniTask.FromResult(new AssetLease<T>(clip as T, EmptyDisposable.Instance));
            }

            if (typeof(T) == typeof(AudioClip) && location.StartsWith("Audio/Music/", StringComparison.Ordinal))
            {
                if (!_audioClips.TryGetValue(location, out var clip) || clip == null)
                {
                    var isBattle = location.EndsWith("battle", StringComparison.Ordinal);
                    clip = CreateSynthBgm(location, isBattle ? 220f : 196f, 2.0f);
                    _audioClips[location] = clip;
                }
                return UniTask.FromResult(new AssetLease<T>(clip as T, EmptyDisposable.Instance));
            }

            throw new AssetLoadException(location, "No starter asset at this address. Select the prefab and use HCGF > Starter > Bind Selected Prefab in Boot, or configure the production backend.");
        }

        public async UniTask<GameObject> InstantiateAsync(string location, Transform parent = null, CancellationToken cancellationToken = default)
        {
            var lease = await LoadAsync<GameObject>(location, cancellationToken);
            GameObject instance = null;
            try
            {
                RequireActive(cancellationToken);
                instance = Object.Instantiate(lease.Asset, parent, false);
                instance.AddComponent<AssetReleaseOnDestroy>().Bind(lease);
                instance.SetActive(true);
                return instance;
            }
            catch
            {
                if (instance != null) Object.Destroy(instance);
                lease.Dispose();
                throw;
            }
        }

        public bool IsLocationValid(string location) =>
            !_disposed && !string.IsNullOrWhiteSpace(location) &&
            (_prefabs.ContainsKey(location) || _builders.ContainsKey(location) ||
             (_manifest != null && _manifest.ResolveByLocation(location) != null) ||
             location.StartsWith("Audio/Sfx/", StringComparison.Ordinal) ||
             location.StartsWith("Audio/Music/", StringComparison.Ordinal));

        public UniTask UnloadUnusedAsync() => Resources.UnloadUnusedAssets().ToUniTask();

        private static AudioClip CreateSynthTone(string name, float frequencyHz, float durationSec)
        {
            const int sampleRate = 22050;
            var samples = Mathf.Max(1, Mathf.RoundToInt(sampleRate * durationSec));
            var data = new float[samples];
            for (var i = 0; i < samples; i++)
            {
                var t = (float)i / sampleRate;
                var env = 1f - (float)i / samples;
                data[i] = Mathf.Sin(2f * Mathf.PI * frequencyHz * t) * env * 0.25f;
            }

            var clip = AudioClip.Create(name, samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateSynthBgm(string name, float rootHz, float durationSec)
        {
            const int sampleRate = 22050;
            var samples = Mathf.Max(1, Mathf.RoundToInt(sampleRate * durationSec));
            var data = new float[samples];
            float[] ratios = { 1f, 1.25f, 1.5f, 1.25f };
            var segLen = samples / ratios.Length;
            for (var i = 0; i < samples; i++)
            {
                var seg = Mathf.Min(ratios.Length - 1, i / Mathf.Max(1, segLen));
                var t = (float)i / sampleRate;
                var freq = rootHz * ratios[seg];
                data[i] = (Mathf.Sin(2f * Mathf.PI * freq * t) * 0.06f) + (Mathf.Sin(2f * Mathf.PI * (freq * 0.5f) * t) * 0.04f);
            }

            var clip = AudioClip.Create(name, samples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private sealed class TemplateLease : IDisposable
        {
            private GameObject _go;
            public TemplateLease(GameObject go) => _go = go;
            public void Dispose() { if (_go != null) Object.Destroy(_go); _go = null; }
        }

        private sealed class EmptyDisposable : IDisposable
        {
            public static readonly EmptyDisposable Instance = new EmptyDisposable();
            public void Dispose() { }
        }
    }

    internal static partial class ProceduralViewPrefabs
    {
        private static Font ResolveFont(Font font) =>
            font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        public static GameObject BuildHomeView(Font font = null)
        {
            var resolvedFont = ResolveFont(font);
            var root = CreateWindowRoot("HomeView", new Color(0.09f, 0.11f, 0.17f, 1f));
            var content = UIRoot.CreateSafeAreaContainer(root.transform);
            var view = root.AddComponent<HomeView>();

            view.TitleText = CreateLabel(content, "HYBRID CASUAL DEMO", 48, new Vector2(0, 620), resolvedFont);
            view.CurrencyText = CreateLabel(content, "Coins: 0 | Gems: 0 | Energy: 0/30", 30, new Vector2(0, 520), resolvedFont);
            view.EnergyRegenText = CreateLabel(content, "Energy Full", 24, new Vector2(0, 465), resolvedFont);
            view.EnergyRegenText.color = new Color(0.68f, 0.88f, 1f, 1f);
            view.PowerText = CreateLabel(content, "Tap Power Lv.1", 32, new Vector2(0, 385), resolvedFont);

            view.PlayButton = CreateButton(content, "PLAY LEVEL (5 Energy)", new Vector2(0, 230), new Color(0.20f, 0.72f, 0.42f), resolvedFont);
            view.UpgradeButton = CreateButton(content, "UPGRADE TAP POWER (40 Coins)", new Vector2(0, 95), new Color(0.24f, 0.52f, 0.92f), resolvedFont);
            view.BreakthroughButton = CreateButton(content, "BREAKTHROUGH +2 LV (60C + 3G)", new Vector2(0, -40), new Color(0.18f, 0.62f, 0.78f), resolvedFont);
            view.DailyBonusButton = CreateButton(content, "DAILY CHECK-IN", new Vector2(0, -175), new Color(0.88f, 0.58f, 0.16f), resolvedFont);
            view.QuestButton = CreateButton(content, "DAILY QUESTS", new Vector2(0, -310), new Color(0.62f, 0.36f, 0.86f), resolvedFont);
            view.ShopButton = CreateButton(content, "OPEN SHOP", new Vector2(-195, -445), new Color(0.18f, 0.64f, 0.72f), resolvedFont, 360);
            view.SettingsButton = CreateButton(content, "SETTINGS", new Vector2(195, -445), new Color(0.38f, 0.42f, 0.52f), resolvedFont, 360);
            view.SidebarButton = CreateButton(content, "SIDEBAR BONUS", new Vector2(-195, -575), new Color(0.76f, 0.36f, 0.48f), resolvedFont, 360);
            view.LanguageButton = CreateButton(content, "LANG: EN", new Vector2(195, -575), new Color(0.30f, 0.36f, 0.48f), resolvedFont, 360);

            view.DailyCheckInRedDotBadge = AttachRedDotBadge(view.DailyBonusButton.gameObject, "DailyCheckInRedDot", new Vector2(340, 40), resolvedFont);
            view.QuestRedDotBadge = AttachRedDotBadge(view.QuestButton.gameObject, "QuestRedDot", new Vector2(340, 40), resolvedFont);
            view.LobbyRedDotBadge = AttachRedDotBadge(view.TitleText.gameObject, "LobbyRedDot", new Vector2(400, 0), resolvedFont);
            return root;
        }

        public static GameObject BuildGameplayHudView(Font font = null)
        {
            var resolvedFont = ResolveFont(font);
            var root = CreateWindowRoot("GameplayHudView", new Color(0.12f, 0.09f, 0.18f, 1f));
            var content = UIRoot.CreateSafeAreaContainer(root.transform);
            var view = root.AddComponent<GameplayHudView>();

            view.HeaderText = CreateLabel(content, "LEVEL 1", 44, new Vector2(0, 560), resolvedFont);
            view.PauseButton = CreateButton(content, "PAUSE", new Vector2(310, 640), new Color(0.38f, 0.42f, 0.52f), resolvedFont, 210, 82);
            view.ProgressText = CreateLabel(content, "Boss HP: 85 / 85", 42, new Vector2(0, 340), resolvedFont);
            view.TimerText = CreateLabel(content, "Time: 15.0s", 34, new Vector2(0, 230), resolvedFont);
            view.AttackButton = CreateButton(content, "TAP TO ATTACK!", new Vector2(0, 30), new Color(0.90f, 0.28f, 0.34f), resolvedFont);
            view.SkillButton = CreateButton(content, "POWER STRIKE x3", new Vector2(0, -115), new Color(0.92f, 0.56f, 0.14f), resolvedFont);
            view.UndoButton = CreateButton(content, "UNDO", new Vector2(-195, -260), new Color(0.42f, 0.45f, 0.56f), resolvedFont, 360);
            view.RedoButton = CreateButton(content, "REDO", new Vector2(195, -260), new Color(0.36f, 0.52f, 0.64f), resolvedFont, 360);

            var fxRoot = new GameObject("FloatingTextRoot", typeof(RectTransform));
            var fxRect = (RectTransform)fxRoot.transform;
            fxRect.SetParent(content, false);
            fxRect.anchorMin = Vector2.zero;
            fxRect.anchorMax = Vector2.one;
            fxRect.offsetMin = Vector2.zero;
            fxRect.offsetMax = Vector2.zero;
            view.FloatingTextRoot = fxRoot.transform;
            return root;
        }

        public static GameObject BuildGameplayPausePopupView(Font font = null)
        {
            var resolvedFont = ResolveFont(font);
            var root = CreateWindowRoot("GameplayPausePopupView", new Color(0f, 0f, 0f, 0.82f));
            var content = UIRoot.CreateSafeAreaContainer(root.transform);
            root.AddComponent<FadeScaleTransition>();
            var view = root.AddComponent<GameplayPausePopupView>();

            var title = CreateLabel(content, "PAUSED", 54, new Vector2(0, 300), resolvedFont);
            view.TitleLocalizedText = title.gameObject.AddComponent<LocalizedTextView>();
            view.ResumeButton = CreateButton(content, "RESUME", new Vector2(0, 110), new Color(0.20f, 0.72f, 0.42f), resolvedFont);
            view.RestartButton = CreateButton(content, "RESTART LEVEL", new Vector2(0, -40), new Color(0.24f, 0.52f, 0.92f), resolvedFont);
            view.HomeButton = CreateButton(content, "RETURN HOME", new Vector2(0, -190), new Color(0.68f, 0.30f, 0.34f), resolvedFont);
            return root;
        }

        public static GameObject BuildResultPopupView(Font font = null)
        {
            var resolvedFont = ResolveFont(font);
            var root = CreateWindowRoot("ResultPopupView", new Color(0f, 0f, 0f, 0.78f));
            var content = UIRoot.CreateSafeAreaContainer(root.transform);
            root.AddComponent<FadeScaleTransition>();
            var view = root.AddComponent<ResultPopupView>();

            view.OutcomeText = CreateLabel(content, "VICTORY!", 60, new Vector2(0, 340), resolvedFont);
            view.RewardText = CreateLabel(content, "+50 Coins", 40, new Vector2(0, 200), resolvedFont);
            view.ClaimX3AdButton = CreateButton(content, "WATCH AD -> BONUS x3", new Vector2(0, 30), new Color(0.92f, 0.62f, 0.12f), resolvedFont);
            view.ShareVideoButton = CreateButton(content, "SHARE VIDEO (+30 Coins)", new Vector2(0, -115), new Color(0.22f, 0.64f, 0.88f), resolvedFont);
            view.ContinueButton = CreateButton(content, "CONTINUE", new Vector2(0, -260), new Color(0.26f, 0.68f, 0.44f), resolvedFont);
            return root;
        }

        public static GameObject BuildShopPopupView(Font font = null)
        {
            var resolvedFont = ResolveFont(font);
            var root = CreateWindowRoot("ShopPopupView", new Color(0f, 0f, 0f, 0.82f));
            var content = UIRoot.CreateSafeAreaContainer(root.transform);
            root.AddComponent<FadeScaleTransition>();
            var view = root.AddComponent<ShopPopupView>();

            view.TitleText = CreateLabel(content, "STARTER SHOP", 52, new Vector2(0, 380), resolvedFont);
            view.CoinPackButton = CreateButton(content, "200 Coins (10 Gems)", new Vector2(0, 180), new Color(0.92f, 0.66f, 0.16f), resolvedFont);
            view.EnergyRefillButton = CreateButton(content, "+15 Energy (5 Gems)", new Vector2(0, 20), new Color(0.22f, 0.68f, 0.86f), resolvedFont);
            view.NoAdsButton = CreateButton(content, "Remove Interstitial Ads (IAP)", new Vector2(0, -140), new Color(0.32f, 0.76f, 0.42f), resolvedFont);
            view.CloseButton = CreateButton(content, "CLOSE", new Vector2(0, -320), new Color(0.42f, 0.45f, 0.56f), resolvedFont, 420);
            return root;
        }

        public static GameObject BuildSettingsPopupView(Font font = null)
        {
            var resolvedFont = ResolveFont(font);
            var root = CreateWindowRoot("SettingsPopupView", new Color(0f, 0f, 0f, 0.84f));
            var content = UIRoot.CreateSafeAreaContainer(root.transform);
            root.AddComponent<FadeScaleTransition>();
            var view = root.AddComponent<SettingsPopupView>();

            var title = CreateLabel(content, "SETTINGS", 52, new Vector2(0, 420), resolvedFont);
            view.TitleLocalizedText = title.gameObject.AddComponent<LocalizedTextView>();
            view.MusicToggleButton = CreateButton(content, "MUSIC: ON", new Vector2(0, 240), new Color(0.24f, 0.54f, 0.86f), resolvedFont);
            view.SfxToggleButton = CreateButton(content, "SFX: ON", new Vector2(0, 100), new Color(0.24f, 0.62f, 0.72f), resolvedFont);
            view.HapticsToggleButton = CreateButton(content, "HAPTICS: ON", new Vector2(0, -40), new Color(0.56f, 0.40f, 0.82f), resolvedFont);
            view.LanguageButton = CreateButton(content, "LANG: EN", new Vector2(0, -180), new Color(0.84f, 0.54f, 0.18f), resolvedFont);
            view.CloseButton = CreateButton(content, "CLOSE", new Vector2(0, -340), new Color(0.42f, 0.45f, 0.56f), resolvedFont, 420);
            return root;
        }

        public static GameObject BuildCheckInPopupView(Font font = null)
        {
            var resolvedFont = ResolveFont(font);
            var root = CreateWindowRoot("CheckInPopupView", new Color(0f, 0f, 0f, 0.84f));
            var content = UIRoot.CreateSafeAreaContainer(root.transform);
            root.AddComponent<FadeScaleTransition>();
            var view = root.AddComponent<CheckInPopupView>();

            var title = CreateLabel(content, "DAILY CHECK-IN", 50, new Vector2(0, 460), resolvedFont);
            view.TitleLocalizedText = title.gameObject.AddComponent<LocalizedTextView>();
            view.SummaryText = CreateLabel(content, "Day 1 Ready", 30, new Vector2(0, 380), resolvedFont);
            view.DaySlotTexts = new Text[7];
            for (var i = 0; i < 7; i++)
            {
                view.DaySlotTexts[i] = CreateLabel(content, $"D{i + 1}", 28, new Vector2(0, 295 - i * 62), resolvedFont);
            }
            view.ClaimButton = CreateButton(content, "CLAIM", new Vector2(0, -240), new Color(0.88f, 0.58f, 0.16f), resolvedFont);
            view.CloseButton = CreateButton(content, "CLOSE", new Vector2(0, -385), new Color(0.42f, 0.45f, 0.56f), resolvedFont, 420);
            return root;
        }

        public static GameObject BuildQuestPopupView(Font font = null)
        {
            var resolvedFont = ResolveFont(font);
            var root = CreateWindowRoot("QuestPopupView", new Color(0f, 0f, 0f, 0.84f));
            var content = UIRoot.CreateSafeAreaContainer(root.transform);
            root.AddComponent<FadeScaleTransition>();
            var view = root.AddComponent<QuestPopupView>();

            var title = CreateLabel(content, "DAILY QUESTS", 50, new Vector2(0, 420), resolvedFont);
            view.TitleLocalizedText = title.gameObject.AddComponent<LocalizedTextView>();
            view.QuestRowButtons = new[]
            {
                CreateButton(content, "Quest 1", new Vector2(0, 210), new Color(0.56f, 0.36f, 0.82f), resolvedFont),
                CreateButton(content, "Quest 2", new Vector2(0, 60), new Color(0.56f, 0.36f, 0.82f), resolvedFont),
                CreateButton(content, "Quest 3", new Vector2(0, -90), new Color(0.56f, 0.36f, 0.82f), resolvedFont),
            };
            view.CloseButton = CreateButton(content, "CLOSE", new Vector2(0, -290), new Color(0.42f, 0.45f, 0.56f), resolvedFont, 420);
            return root;
        }

        public static GameObject BuildFloatingDamagePrefab(Font font = null)
        {
            var go = new GameObject("FloatingDamage", typeof(RectTransform), typeof(Text));
            var rect = (RectTransform)go.transform;
            rect.sizeDelta = new Vector2(220, 70);
            var txt = go.GetComponent<Text>();
            txt.font = ResolveFont(font);
            txt.fontSize = 42;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.color = new Color(1f, 0.92f, 0.25f, 1f);
            txt.raycastTarget = false;
            var fx = go.AddComponent<FloatingDamageText>();
            fx.Label = txt;
            return go;
        }

        private static RedDotBadgeView AttachRedDotBadge(GameObject host, string name, Vector2 pos, Font font)
        {
            var badgeGo = new GameObject(name, typeof(RectTransform), typeof(Image));
            var badgeRect = (RectTransform)badgeGo.transform;
            badgeRect.SetParent(host.transform, false);
            badgeRect.sizeDelta = new Vector2(44, 44);
            badgeRect.anchoredPosition = pos;
            badgeGo.GetComponent<Image>().color = new Color(0.95f, 0.22f, 0.22f, 1f);

            var countLabel = CreateLabel(badgeGo.transform, "0", 22, Vector2.zero, font);
            countLabel.rectTransform.sizeDelta = badgeRect.sizeDelta;
            badgeGo.SetActive(false);

            var badge = host.AddComponent<RedDotBadgeView>();
            badge.Configure(badgeGo, countLabel);
            return badge;
        }
    }
}
