using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Game.Core.Configs;
using Game.Features.Home;
using Game.Features.Result;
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
    /// runs a complete Home -&gt; Shop -&gt; Gameplay (pooled VFX + SFX) -&gt; Result loop out-of-the-box without binary prefabs.
    /// Production games remove <see cref="GameLifetimeScope.RegisterCustomAssetBackend"/> to use <see cref="YooAssetService"/>.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class ProceduralSampleAssetService : IAssetService
    {
        public const string DefaultFontAssetPath = "Assets/Game/Art/Fonts/DouyinSansBold.ttf";

        private readonly ConfigManifest _manifest;
        private readonly Dictionary<string, Func<GameObject>> _builders = new Dictionary<string, Func<GameObject>>();
        private readonly Dictionary<string, AudioClip> _sfxClips = new Dictionary<string, AudioClip>();
        private Transform _templateVault;
        private Font _defaultFont;

        [UnityEngine.Scripting.Preserve]
        public ProceduralSampleAssetService(ConfigManifest manifest)
        {
            _manifest = manifest;
            _builders["UI/HomeView"] = () => ProceduralViewPrefabs.BuildHomeView(ResolveFont());
            _builders["UI/GameplayHudView"] = () => ProceduralViewPrefabs.BuildGameplayHudView(ResolveFont());
            _builders["UI/ResultPopupView"] = () => ProceduralViewPrefabs.BuildResultPopupView(ResolveFont());
            _builders["UI/ShopPopupView"] = () => ProceduralViewPrefabs.BuildShopPopupView(ResolveFont());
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

        public bool IsInitialized { get; private set; }

        public UniTask InitializeAsync(IProgress<float> progress, CancellationToken cancellationToken)
        {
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
            progress?.Report(1f);
            return UniTask.FromResult(true);
        }

        public UniTask<AssetLease<T>> LoadAsync<T>(string location, CancellationToken cancellationToken = default) where T : Object
        {
            if (typeof(T) == typeof(TextAsset) && _manifest != null)
            {
                var textAsset = _manifest.ResolveByLocation(location);
                if (textAsset != null)
                    return UniTask.FromResult(new AssetLease<T>(textAsset as T, EmptyDisposable.Instance));
            }

            if (typeof(T) == typeof(GameObject) && _builders.TryGetValue(location, out var factory))
            {
                var template = factory();
                template.transform.SetParent(EnsureVault(), false);
                return UniTask.FromResult(new AssetLease<T>(template as T, new TemplateLease(template)));
            }

            if (typeof(T) == typeof(AudioClip) && location.StartsWith("Audio/Sfx/", StringComparison.Ordinal))
            {
                if (!_sfxClips.TryGetValue(location, out var clip) || clip == null)
                {
                    var freq = location.EndsWith("reward", StringComparison.Ordinal) ? 740f
                        : location.EndsWith("hit", StringComparison.Ordinal) ? 280f
                        : 520f;
                    clip = CreateSynthTone(location, freq, 0.08f);
                    _sfxClips[location] = clip;
                }
                return UniTask.FromResult(new AssetLease<T>(clip as T, EmptyDisposable.Instance));
            }

            var loaded = Resources.Load<T>(location);
            if (loaded != null) return UniTask.FromResult(new AssetLease<T>(loaded, EmptyDisposable.Instance));
            throw new AssetLoadException(location, "Procedural demo asset not found.");
        }

        public async UniTask<GameObject> InstantiateAsync(string location, Transform parent = null, CancellationToken cancellationToken = default)
        {
            var lease = await LoadAsync<GameObject>(location, cancellationToken);
            var instance = Object.Instantiate(lease.Asset, parent, false);
            instance.SetActive(true);
            instance.AddComponent<AssetReleaseOnDestroy>().Bind(lease);
            return instance;
        }

        public bool IsLocationValid(string location) =>
            _builders.ContainsKey(location) ||
            (_manifest != null && _manifest.ResolveByLocation(location) != null) ||
            location.StartsWith("Audio/Sfx/", StringComparison.Ordinal) ||
            Resources.Load(location) != null;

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

    internal static class ProceduralViewPrefabs
    {
        private static Font ResolveFont(Font font) =>
            font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        public static GameObject BuildHomeView(Font font = null)
        {
            var resolvedFont = ResolveFont(font);
            var root = CreateWindowRoot("HomeView", new Color(0.09f, 0.11f, 0.17f, 1f));
            var content = UIRoot.CreateSafeAreaContainer(root.transform);
            var view = root.AddComponent<HomeView>();

            view.TitleText = CreateLabel(content, "HYBRID CASUAL DEMO", 50, new Vector2(0, 560), resolvedFont);
            view.CurrencyText = CreateLabel(content, "Coins: 0 | Gems: 0 | Energy: 0/30", 32, new Vector2(0, 440), resolvedFont);
            view.PowerText = CreateLabel(content, "Tap Power Lv.1", 34, new Vector2(0, 310), resolvedFont);
            view.PlayButton = CreateButton(content, "PLAY LEVEL (5 Energy)", new Vector2(0, 120), new Color(0.20f, 0.72f, 0.42f), resolvedFont);
            view.UpgradeButton = CreateButton(content, "UPGRADE TAP POWER (40 Coins)", new Vector2(0, -20), new Color(0.24f, 0.52f, 0.92f), resolvedFont);
            view.DailyBonusButton = CreateButton(content, "CLAIM DAILY BONUS", new Vector2(0, -160), new Color(0.88f, 0.58f, 0.16f), resolvedFont);
            view.QuestButton = CreateButton(content, "CLAIM DAILY QUEST", new Vector2(0, -300), new Color(0.62f, 0.36f, 0.86f), resolvedFont);
            view.ShopButton = CreateButton(content, "OPEN SHOP", new Vector2(-195, -440), new Color(0.18f, 0.64f, 0.72f), resolvedFont, 360);
            view.LanguageButton = CreateButton(content, "LANG: EN", new Vector2(195, -440), new Color(0.38f, 0.42f, 0.52f), resolvedFont, 360);

            var badgeGo = new GameObject("QuestRedDot", typeof(RectTransform), typeof(Image));
            var badgeRect = (RectTransform)badgeGo.transform;
            badgeRect.SetParent(view.QuestButton.transform, false);
            badgeRect.sizeDelta = new Vector2(36, 36);
            badgeRect.anchoredPosition = new Vector2(340, 42);
            badgeGo.GetComponent<Image>().color = new Color(0.95f, 0.22f, 0.22f, 1f);
            badgeGo.SetActive(false);
            var badge = view.QuestButton.gameObject.AddComponent<RedDotBadgeView>();
            badge.Configure(badgeGo);
            view.QuestRedDotBadge = badge;
            return root;
        }

        public static GameObject BuildGameplayHudView(Font font = null)
        {
            var resolvedFont = ResolveFont(font);
            var root = CreateWindowRoot("GameplayHudView", new Color(0.12f, 0.09f, 0.18f, 1f));
            var content = UIRoot.CreateSafeAreaContainer(root.transform);
            var view = root.AddComponent<GameplayHudView>();

            view.HeaderText = CreateLabel(content, "LEVEL 1", 46, new Vector2(0, 560), resolvedFont);
            view.ProgressText = CreateLabel(content, "Boss HP: 85 / 85", 42, new Vector2(0, 320), resolvedFont);
            view.TimerText = CreateLabel(content, "Time: 15.0s", 34, new Vector2(0, 210), resolvedFont);
            view.AttackButton = CreateButton(content, "TAP TO ATTACK!", new Vector2(0, -40), new Color(0.90f, 0.28f, 0.34f), resolvedFont);
            view.UndoButton = CreateButton(content, "UNDO MOVE", new Vector2(0, -210), new Color(0.42f, 0.45f, 0.56f), resolvedFont);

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

        public static GameObject BuildResultPopupView(Font font = null)
        {
            var resolvedFont = ResolveFont(font);
            var root = CreateWindowRoot("ResultPopupView", new Color(0f, 0f, 0f, 0.78f));
            var content = UIRoot.CreateSafeAreaContainer(root.transform);
            root.AddComponent<FadeScaleTransition>();
            var view = root.AddComponent<ResultPopupView>();

            view.OutcomeText = CreateLabel(content, "VICTORY!", 60, new Vector2(0, 300), resolvedFont);
            view.RewardText = CreateLabel(content, "+50 Coins", 40, new Vector2(0, 160), resolvedFont);
            view.ClaimX3AdButton = CreateButton(content, "WATCH AD -> BONUS x3", new Vector2(0, -20), new Color(0.92f, 0.62f, 0.12f), resolvedFont);
            view.ContinueButton = CreateButton(content, "CONTINUE", new Vector2(0, -190), new Color(0.26f, 0.68f, 0.44f), resolvedFont);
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

        private static GameObject CreateWindowRoot(string name, Color bgColor)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster), typeof(CanvasGroup), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            go.GetComponent<Image>().color = bgColor;
            return go;
        }

        private static Text CreateLabel(Transform parent, string content, int fontSize, Vector2 anchoredPos, Font font)
        {
            var go = new GameObject("Label", typeof(RectTransform), typeof(Text));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.sizeDelta = new Vector2(920, 90);
            rect.anchoredPosition = anchoredPos;

            var txt = go.GetComponent<Text>();
            txt.font = font;
            txt.fontSize = fontSize;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.color = Color.white;
            txt.text = content;
            return txt;
        }

        private static Button CreateButton(Transform parent, string label, Vector2 anchoredPos, Color color, Font font, float width = 760f)
        {
            var go = new GameObject("Button", typeof(RectTransform), typeof(Image), typeof(Button));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.sizeDelta = new Vector2(width, 112);
            rect.anchoredPosition = anchoredPos;
            go.GetComponent<Image>().color = color;

            var txt = CreateLabel(go.transform, label, 30, Vector2.zero, font);
            txt.rectTransform.sizeDelta = rect.sizeDelta;
            return go.GetComponent<Button>();
        }
    }
}
