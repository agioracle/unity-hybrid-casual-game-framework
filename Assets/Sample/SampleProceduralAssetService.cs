using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using HCGF.Assets;
using HCGF.UI;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace HCGF.Sample
{
    /// <summary>
    /// Decorator/Fallback <see cref="IAssetService"/> used by the zero-asset Sample so you can open an empty scene,
    /// add <see cref="SampleLifetimeScope"/>, hit Play, and run a complete Home -> Gameplay -> Result hybrid-casual loop
    /// without needing pre-authored binary prefabs. Real projects use the default <see cref="YooAssetService"/>.
    /// </summary>
    [UnityEngine.Scripting.Preserve]
    public sealed class SampleProceduralAssetService : IAssetService
    {
        private readonly Dictionary<string, Func<GameObject>> _builders = new Dictionary<string, Func<GameObject>>();
        private Transform _templateVault;

        [UnityEngine.Scripting.Preserve]
        public SampleProceduralAssetService()
        {
            _builders["UI/HomeView"] = SampleViewPrefabs.BuildHomeView;
            _builders["UI/GameplayHudView"] = SampleViewPrefabs.BuildGameplayHudView;
            _builders["UI/ResultPopupView"] = SampleViewPrefabs.BuildResultPopupView;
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
            var go = new GameObject("[Sample.PrefabTemplates]");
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
            if (typeof(T) == typeof(GameObject) && _builders.TryGetValue(location, out var factory))
            {
                var template = factory();
                template.transform.SetParent(EnsureVault(), false);
                return UniTask.FromResult(new AssetLease<T>(template as T, new TemplateLease(template)));
            }
            var loaded = Resources.Load<T>(location);
            if (loaded != null) return UniTask.FromResult(new AssetLease<T>(loaded, EmptyDisposable.Instance));
            throw new AssetLoadException(location, "Sample asset not found.");
        }

        public async UniTask<GameObject> InstantiateAsync(string location, Transform parent = null, CancellationToken cancellationToken = default)
        {
            var lease = await LoadAsync<GameObject>(location, cancellationToken);
            var instance = Object.Instantiate(lease.Asset, parent, false);
            instance.SetActive(true);
            instance.AddComponent<AssetReleaseOnDestroy>().Bind(lease);
            return instance;
        }

        public bool IsLocationValid(string location) => _builders.ContainsKey(location) || Resources.Load(location) != null;

        public UniTask UnloadUnusedAsync() => Resources.UnloadUnusedAssets().ToUniTask();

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

    internal static class SampleViewPrefabs
    {
        private static Font DefaultFont => Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        public static GameObject BuildHomeView()
        {
            var root = CreateWindowRoot("HomeView", new Color(0.09f, 0.11f, 0.17f, 1f));
            var content = UIRoot.CreateSafeAreaContainer(root.transform);
            var view = root.AddComponent<HomeView>();

            view.TitleText = CreateLabel(content, "HYBRID CASUAL DEMO", 52, new Vector2(0, 520));
            view.CurrencyText = CreateLabel(content, "Coins: 0 | Gems: 0 | Energy: 0/30", 34, new Vector2(0, 380));
            view.PowerText = CreateLabel(content, "Tap Power Lv.1", 36, new Vector2(0, 180));
            view.PlayButton = CreateButton(content, "PLAY LEVEL (5 Energy)", new Vector2(0, -40), new Color(0.20f, 0.72f, 0.42f));
            view.UpgradeButton = CreateButton(content, "UPGRADE TAP POWER (50 Coins)", new Vector2(0, -200), new Color(0.24f, 0.52f, 0.92f));
            view.DailyBonusButton = CreateButton(content, "CLAIM DAILY BONUS", new Vector2(0, -360), new Color(0.88f, 0.58f, 0.16f));
            return root;
        }

        public static GameObject BuildGameplayHudView()
        {
            var root = CreateWindowRoot("GameplayHudView", new Color(0.12f, 0.09f, 0.18f, 1f));
            var content = UIRoot.CreateSafeAreaContainer(root.transform);
            var view = root.AddComponent<GameplayHudView>();

            view.HeaderText = CreateLabel(content, "LEVEL 1", 46, new Vector2(0, 560));
            view.ProgressText = CreateLabel(content, "Boss HP: 100 / 100", 42, new Vector2(0, 320));
            view.TimerText = CreateLabel(content, "Time: 15.0s", 34, new Vector2(0, 210));
            view.AttackButton = CreateButton(content, "TAP TO ATTACK!", new Vector2(0, -40), new Color(0.90f, 0.28f, 0.34f));
            view.UndoButton = CreateButton(content, "UNDO MOVE (CommandHistory)", new Vector2(0, -220), new Color(0.42f, 0.45f, 0.56f));
            return root;
        }

        public static GameObject BuildResultPopupView()
        {
            var root = CreateWindowRoot("ResultPopupView", new Color(0f, 0f, 0f, 0.78f));
            var content = UIRoot.CreateSafeAreaContainer(root.transform);
            root.AddComponent<FadeScaleTransition>();
            var view = root.AddComponent<ResultPopupView>();

            view.OutcomeText = CreateLabel(content, "VICTORY!", 60, new Vector2(0, 300));
            view.RewardText = CreateLabel(content, "+50 Coins", 40, new Vector2(0, 160));
            view.ClaimX3AdButton = CreateButton(content, "WATCH AD -> BONUS x3", new Vector2(0, -20), new Color(0.92f, 0.62f, 0.12f));
            view.ContinueButton = CreateButton(content, "CONTINUE", new Vector2(0, -190), new Color(0.26f, 0.68f, 0.44f));
            return root;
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

        private static Text CreateLabel(Transform parent, string content, int fontSize, Vector2 anchoredPos)
        {
            var go = new GameObject("Label", typeof(RectTransform), typeof(Text));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.sizeDelta = new Vector2(920, 90);
            rect.anchoredPosition = anchoredPos;

            var txt = go.GetComponent<Text>();
            txt.font = DefaultFont;
            txt.fontSize = fontSize;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.color = Color.white;
            txt.text = content;
            return txt;
        }

        private static Button CreateButton(Transform parent, string label, Vector2 anchoredPos, Color color)
        {
            var go = new GameObject("Button", typeof(RectTransform), typeof(Image), typeof(Button));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.sizeDelta = new Vector2(760, 120);
            rect.anchoredPosition = anchoredPos;
            go.GetComponent<Image>().color = color;

            var txt = CreateLabel(go.transform, label, 32, Vector2.zero);
            txt.rectTransform.sizeDelta = rect.sizeDelta;
            return go.GetComponent<Button>();
        }
    }
}
