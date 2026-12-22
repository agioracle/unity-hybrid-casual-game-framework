using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;
using HCGF.Bootstrap;
using HCGF.Core.FSM;
using HCGF.Core.Lifecycle;
using HCGF.Platform;
using HCGF.Save;
using HCGF.UI;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace HCGF.Editor
{
    /// <summary>
    /// Pre-build compliance &amp; poka-yoke scanner for WeChat / Douyin Mini Games and mobile hybrid-casual builds.
    /// Catches:
    /// <list type="bullet">
    /// <item>IL2CPP High-stripping constructor loss on DI-resolved classes missing <c>[Inject]</c> / <c>[Preserve]</c>,</item>
    /// <item>Composition-root boundary leaks (<see cref="IObjectResolver"/> / <see cref="IContainerBuilder"/> outside installers),</item>
    /// <item>Default <see cref="SaveSettings.integritySalt"/> and <see cref="ReleaseMockPolicy"/> violations on Release builds,</item>
    /// <item>Extra scenes in Build Settings, stray <c>Resources/</c> assets, Read/Write or &gt;2048px textures, and long PCM audio.</item>
    /// </list>
    /// </summary>
    public static class MiniGameAssetValidator
    {
        private static readonly Type[] DiRoleInterfaces =
        {
            typeof(IExitableState),
            typeof(IPresenter),
            typeof(ISaveable),
            typeof(IBootStep),
            typeof(IGameEntry),
            typeof(IInitializable),
            typeof(IStartable),
            typeof(IAsyncStartable),
            typeof(ITickable),
            typeof(IFixedTickable),
            typeof(ILateTickable),
            typeof(IPostTickable),
        };

        [MenuItem("HCGF/Validate Mini-Game Assets", priority = 40)]
        public static void ValidateProjectAssets() => ValidateProjectAssets(false);

        /// <summary>CLI entry point: compliance errors must fail the Unity process.</summary>
        public static void ValidateProjectAssetsBatch() => ValidateProjectAssets(true);

        private static void ValidateProjectAssets(bool failOnError)
        {
            var warnings = new List<string>();
            var errors = new List<string>();

            // Only the manual host audit can omit the game. Builds always require a valid composition.
            bool host = File.Exists("Tools/creation/host-seed.json") &&
                        File.Exists("Assets/Editor/Creation/CreateGameWindow.cs") &&
                        !File.Exists("game-profile.json") && !File.Exists(".hcgf-profile.json");
            if (host)
            {
                Debug.Log("[HCGF Validator] Camera-only host. Run Create Game to validate the game composition.");
                AuditSharedAssets(true, errors, warnings);
            }
            else RunUnifiedAudit(isReleaseBuild: false, includeMediaScan: true, errors, warnings, EditorUserBuildSettings.activeBuildTarget);

            if (errors.Count == 0 && warnings.Count == 0)
            {
                if (host) Debug.Log("[HCGF Validator] Scan Report (0 error(s), 0 warning(s)) — host assets only.");
                else Debug.Log("[HCGF Validator] All asset, save-salt, monetization, IL2CPP DI, and DI-boundary checks passed! 0 issues found.");
                return;
            }

            var report = new StringBuilder();
            report.AppendLine($"[HCGF Validator] Scan Report ({errors.Count} error(s), {warnings.Count} warning(s)):");
            foreach (var err in errors) report.AppendLine($"  ERROR: {err}");
            foreach (var warn in warnings) report.AppendLine($"  WARN:  {warn}");

            if (errors.Count > 0) Debug.LogError(report.ToString());
            else Debug.LogWarning(report.ToString());
            if (failOnError && errors.Count > 0) throw new BuildFailedException(report.ToString());
        }

        /// <summary>
        /// Single source of truth shared by both manual <c>HCGF/Validate Mini-Game Assets</c> and automatic
        /// <see cref="HcgfBuildPreprocessor"/>. In Release builds, default save salt and <c>RequireProductionAdapter</c>
        /// violations escalate to blocking errors.
        /// </summary>
        internal static void RunUnifiedAudit(bool isReleaseBuild, bool includeMediaScan, List<string> errors, List<string> warnings, BuildTarget target)
        {
            AuditSharedAssets(includeMediaScan, errors, warnings);
            AuditAllProjectFrameworkSettings(isReleaseBuild, errors, warnings, target);
        }

        private static void AuditSharedAssets(bool includeMediaScan, List<string> errors, List<string> warnings)
        {
            if (includeMediaScan)
            {
                AuditProjectMediaAssets(warnings);
            }

            AuditProjectResourcesAssets(errors, warnings);
            AuditBuildSettingsScenes(errors);
            ScanRuntimeAssembliesForIl2CppDi(errors);
            ScanRuntimeAssembliesForDiBoundary(errors);
        }

        public static void AuditProjectMediaAssets(List<string> warnings)
        {
            // 1. Textures: check Read/Write enabled and oversized maxTextureSize
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (AssetImporter.GetAtPath(path) is not TextureImporter ti) continue;

                if (ti.isReadable)
                    warnings.Add($"[Texture Read/Write] {path} — duplicates texture in CPU RAM; disable unless required.");
                if (ti.maxTextureSize > 2048)
                    warnings.Add($"[Texture >2048] {path} (max={ti.maxTextureSize}) — clamp to <=1024/2048 for mini-game memory.");
            }

            // 2. AudioClips: warn on uncompressed PCM clips > 2 seconds
            foreach (var guid in AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                if (clip == null || AssetImporter.GetAtPath(path) is not AudioImporter ai) continue;

                if (ai.defaultSampleSettings.compressionFormat == AudioCompressionFormat.PCM && clip.length > 2f)
                    warnings.Add($"[Audio PCM] {path} ({clip.length:0.1}s) — switch to ADPCM (SFX) or Vorbis (BGM) for WebGL.");
            }
        }

        /// <summary>
        /// Checks whether <paramref name="type"/> is a DI-managed class whose selected constructor would be stripped
        /// under IL2CPP <see cref="ManagedStrippingLevel.High"/> unless annotated with <c>[Inject]</c> or <c>[Preserve]</c>.
        /// </summary>
        public static bool AuditTypeForIl2CppDi(Type type, out string reason, bool forceDiCandidate = false)
        {
            reason = null;
            if (type == null || !type.IsClass || type.IsAbstract || type.ContainsGenericParameters)
                return true;
            if (typeof(UnityEngine.Object).IsAssignableFrom(type) || typeof(Attribute).IsAssignableFrom(type) || typeof(Exception).IsAssignableFrom(type))
                return true;

            if (!forceDiCandidate && !IsDiCandidateType(type))
                return true;

            // Match VContainer 1.17 TypeAnalyzer, including non-public constructors.
            // A spare default overload must not hide a stripped injection constructor.
            ConstructorInfo selected = null;
            foreach (var ctor in type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                if (ctor.IsDefined(typeof(InjectAttribute), false))
                    return true;
                if (selected == null || ctor.GetParameters().Length > selected.GetParameters().Length)
                    selected = ctor;
            }

            if (selected == null || HasPreserveOrInjectAttribute(selected))
                return true;
            if (selected.GetParameters().Length == 0 && HasPreserveOrInjectAttribute(type))
                return true;

            reason =
                $"[IL2CPP DI Stripping] '{type.FullName}' may lose its {selected.GetParameters().Length}-parameter constructor. " +
                "Declare even implicit constructors explicitly and mark the resolved constructor [VContainer.Inject] or " +
                "[UnityEngine.Scripting.Preserve]. Class-level [Preserve] protects only the default constructor.";
            return false;
        }

        /// <summary>
        /// Enforces composition-root isolation: forbids runtime classes outside <see cref="IInstaller"/>,
        /// <see cref="LifetimeScope"/>, or <c>*ContainerBuilderExtensions</c> from holding or constructor-injecting
        /// <see cref="IObjectResolver"/> or <see cref="IContainerBuilder"/> (Service Locator anti-pattern).
        /// </summary>
        public static bool AuditTypeForDiBoundary(Type type, out string reason)
        {
            reason = null;
            if (type == null || !type.IsClass || type.IsDefined(typeof(CompilerGeneratedAttribute), false) ||
                type.Name.StartsWith("<", StringComparison.Ordinal))
            {
                return true;
            }

            if (typeof(IInstaller).IsAssignableFrom(type) ||
                typeof(LifetimeScope).IsAssignableFrom(type) ||
                type.Name.EndsWith("ContainerBuilderExtensions", StringComparison.Ordinal))
            {
                return true;
            }

            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (var field in type.GetFields(flags))
            {
                if (IsContainerBoundaryType(field.FieldType))
                {
                    reason = $"[DI Boundary] '{type.FullName}' has field '{field.Name}' of type '{field.FieldType.Name}'. " +
                             "Isolate VContainer to *Installer / LifetimeScope and inject explicit Func/Registry factories instead of IObjectResolver.";
                    return false;
                }
            }

            foreach (var ctor in type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                foreach (var param in ctor.GetParameters())
                {
                    if (IsContainerBoundaryType(param.ParameterType))
                    {
                        reason = $"[DI Boundary] '{type.FullName}' constructor takes '{param.ParameterType.Name} {param.Name}'. " +
                                 "Isolate VContainer to *Installer / LifetimeScope and inject explicit Func/Registry factories instead of IObjectResolver.";
                        return false;
                    }
                }
            }

            return true;
        }

        public static void ScanRuntimeAssembliesForDiBoundary(List<string> errors)
        {
            foreach (var type in EnumerateProjectRuntimeTypes())
            {
                if (!AuditTypeForDiBoundary(type, out var reason))
                    errors.Add(reason);
            }
        }

        private static bool IsContainerBoundaryType(Type t)
            => t != null && (typeof(IObjectResolver).IsAssignableFrom(t) || typeof(IContainerBuilder).IsAssignableFrom(t));

        /// <summary>
        /// Validates a <see cref="FrameworkSettings"/> instance for production readiness (e.g., unchanged default save HMAC salt).
        /// </summary>
        public static bool AuditFrameworkSettings(FrameworkSettings settings, bool isReleaseBuild, out string warning, string assetPath = null)
        {
            warning = null;
            if (settings != null && (string.IsNullOrWhiteSpace(settings.gameId) || settings.gameId.Length > 256))
            {
                warning = "[Session GameId] Set FrameworkSettings.gameId to a stable, nonblank game namespace (1..256 characters).";
                return false;
            }
            if (!isReleaseBuild || settings == null || settings.save == null)
                return true;

            var salt = settings.save.integritySalt;
            if (string.IsNullOrWhiteSpace(salt) || string.Equals(salt, SaveSettings.DefaultIntegritySalt, StringComparison.Ordinal))
            {
                var label = string.IsNullOrEmpty(assetPath) ? settings.name : assetPath;
                warning =
                    $"[Save IntegritySalt] '{label}' still uses default SaveSettings.integritySalt ('{SaveSettings.DefaultIntegritySalt}'). " +
                    "Set a unique project-specific secret salt before shipping a Release / Mini-Game build.";
                return false;
            }

            return true;
        }

        internal static void AuditAllProjectFrameworkSettings(bool isReleaseBuild, List<string> errors, List<string> warnings, BuildTarget target)
        {
            var selected = CompositionAudit.InspectBoot(errors, out var installedSettings);
            if (selected.ContainsKey(typeof(ISaveService)) && !installedSettings.Exists(x => x is SaveSettings))
                errors.Add("[Composition] Installed Save requires inspectable SaveSettings registered as an instance.");
            if ((selected.ContainsKey(typeof(IAdsService)) || selected.ContainsKey(typeof(HCGF.Core.IPurchaseService))) &&
                !installedSettings.Exists(x => x is PlatformSettings))
                errors.Add("[Composition] Installed monetization requires inspectable PlatformSettings for release policy.");
            if (isReleaseBuild) AuditOnlineAdapters(selected, errors);
            SettingsChecks.Resources(selected, installedSettings, target,
                isReleaseBuild ? errors : warnings);
            var hasRealAdProvider = CompositionAudit.Production(selected, typeof(IAdProvider));
            // Only the explicitly selected recoverable channel counts; legacy IIapService cannot satisfy this gate.
            var purchaseChannel = Type.GetType("HCGF.Purchases.IPurchaseChannel, HCGF.Purchases");
            var verifier = Type.GetType("HCGF.Purchases.IPurchaseVerifier, HCGF.Purchases");
            var authority = Type.GetType("HCGF.Purchases.IPurchaseAuthority, HCGF.Purchases");
            var hasRealIapService = purchaseChannel != null && verifier != null && CompositionAudit.Production(selected, purchaseChannel) &&
                CompositionAudit.Production(selected, verifier) && selected.ContainsKey(typeof(HCGF.Core.IPurchaseService)) &&
                (authority == null || !selected.ContainsKey(authority) || CompositionAudit.Production(selected, authority));

            foreach (var value in installedSettings)
            {
                if (value is SaveSettings save && selected.ContainsKey(typeof(ISaveService)) &&
                    (string.IsNullOrWhiteSpace(save.integritySalt) || save.integritySalt == SaveSettings.DefaultIntegritySalt))
                {
                    const string message = "[Save IntegritySalt] Installed SaveSettings uses the default/empty salt. Set a project-specific value before release.";
                    if (isReleaseBuild) errors.Add(message); else warnings.Add(message);
                }
                if (value is PlatformSettings platform)
                {
                    if (selected.ContainsKey(typeof(IAdsService)))
                        AuditSingleMonetizationChannel("Ads", platform.releaseAdsPolicy, hasRealAdProvider, isReleaseBuild, "Boot composition", errors, warnings);
                    if (selected.ContainsKey(typeof(HCGF.Core.IPurchaseService)))
                    {
                        AuditSingleMonetizationChannel("IAP", platform.releaseIapPolicy, hasRealIapService, isReleaseBuild, "Boot composition", errors, warnings);
                        if (isReleaseBuild && !hasRealIapService && platform.releaseIapPolicy != ReleaseMockPolicy.AllowMockInRelease)
                            errors.Add("[Purchases] Selected channel/verifier/authority must declare ProductionAdapter for this target. Internal test mocks require an explicit AllowMockInRelease policy.");
                    }
                    if (selected.ContainsKey(typeof(IAdsService)))
                    {
                        bool required = platform.releaseAdsPolicy == ReleaseMockPolicy.RequireProductionAdapter ||
                            platform.requiredRewardedPlacements?.Length > 0 || platform.requiredInterstitialPlacements?.Length > 0;
                        if (required || hasRealAdProvider)
                            SettingsChecks.Ads(platform, required && isReleaseBuild ? errors : warnings);
                    }
                }
            }
        }

        internal static bool HasAdConfiguration(PlatformSettings platform)
        {
            if (!string.IsNullOrWhiteSpace(platform.rewardedAdUnitId) || !string.IsNullOrWhiteSpace(platform.interstitialAdUnitId)) return true;
            foreach (var mappings in new[] { platform.rewardedPlacements, platform.interstitialPlacements })
                if (mappings != null) foreach (var entry in mappings)
                    if (!string.IsNullOrWhiteSpace(entry.placement) && !string.IsNullOrWhiteSpace(entry.adUnitId)) return true;
            return false;
        }
        internal static void AuditOnlineAdapters(Dictionary<Type, Type> selected, List<string> errors)
        {
            foreach (var name in new[] { "HCGF.Cloud.IAccountAuthenticator, HCGF.Cloud", "HCGF.Cloud.ICloudSaveTransport, HCGF.Cloud", "HCGF.Cloud.IAccountMigrationTransport, HCGF.Cloud" })
            {
                var contract = Type.GetType(name);
                if (contract != null && selected.ContainsKey(contract) && !CompositionAudit.Production(selected, contract))
                    errors.Add("[Online Adapter] Selected " + contract.Name + " must declare ProductionAdapter support for this target before release.");
            }
        }

        public static void AuditReleaseMonetizationPolicy(
            FrameworkSettings settings,
            bool isReleaseBuild,
            bool hasProductionAdProvider,
            bool hasProductionIapService,
            List<string> errors,
            List<string> warnings,
            string assetPath = null)
        {
            if (settings == null || settings.platform == null) return;
            var label = string.IsNullOrEmpty(assetPath) ? settings.name : assetPath;

            AuditSingleMonetizationChannel(
                "Ads",
                settings.platform.releaseAdsPolicy,
                hasProductionAdProvider,
                isReleaseBuild,
                label,
                errors,
                warnings);

            AuditSingleMonetizationChannel(
                "IAP",
                settings.platform.releaseIapPolicy,
                hasProductionIapService,
                isReleaseBuild,
                label,
                errors,
                warnings);
        }

        private static void AuditSingleMonetizationChannel(
            string channel,
            ReleaseMockPolicy policy,
            bool hasProductionAdapter,
            bool isReleaseBuild,
            string label,
            List<string> errors,
            List<string> warnings)
        {
            if (hasProductionAdapter) return;

            if (policy == ReleaseMockPolicy.RequireProductionAdapter)
            {
                var msg =
                    $"[Release {channel} Gate] '{label}' sets release{channel}Policy = RequireProductionAdapter, " +
                    $"but the Boot scope has no selected concrete {channel} adapter (Mock/Null or unresolved factories do not qualify).";
                if (isReleaseBuild) errors?.Add(msg);
                else warnings?.Add(msg);
            }
            else if (policy == ReleaseMockPolicy.AllowMockInRelease && isReleaseBuild)
            {
                warnings?.Add(
                    $"[Release {channel} Mock] '{label}' explicitly allows Mock {channel} in Release builds. " +
                    "Do NOT submit this build to app stores or mini-game platforms.");
            }
        }

        public static void AuditProjectResourcesAssets(List<string> errors, List<string> warnings)
        {
            foreach (var guid in AssetDatabase.FindAssets("", new[] { "Assets" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path) || !path.Contains("/Resources/") || AssetDatabase.IsValidFolder(path))
                    continue;

                if (IsThirdPartyAssetPath(path))
                {
                    warnings?.Add($"[ThirdParty Resources/] {path} — keep third-party Resources minimal so it does not bloat the <4MB first package.");
                }
                else
                {
                    errors?.Add($"[Forbidden Resources/ Asset] {path} — Assets/Resources/ is strictly forbidden; move to Assets/Game/Data/ or a YooAsset collector.");
                }
            }
        }

        public static bool AuditScenePaths(IReadOnlyList<(string path, bool enabled)> scenes, out string error)
        {
            error = null;
            if (scenes == null) return true;

            var enabledBootCount = 0;
            for (var i = 0; i < scenes.Count; i++)
            {
                var (path, enabled) = scenes[i];
                if (!enabled || string.IsNullOrEmpty(path)) continue;
                // Ignore ephemeral scene injected by Unity PlayMode TestRunner
                if (path.IndexOf("InitTestScene", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                if (path.IndexOf("/Features/", StringComparison.Ordinal) >= 0)
                {
                    error = $"[Build Settings Scene] '{path}' is enabled in Build Settings. Gameplay/feature scenes must NEVER be added to Build Settings; load them via ISceneService so they stay out of the <4MB first package.";
                    return false;
                }

                enabledBootCount++;
                if (enabledBootCount > 1)
                {
                    error = $"[Build Settings Scene] Multiple scenes are enabled in Build Settings (found '{path}'). Only Assets/Game/Scenes/Boot.unity may be enabled in Build Settings.";
                    return false;
                }
            }

            return true;
        }

        public static void AuditBuildSettingsScenes(List<string> errors)
        {
            var raw = EditorBuildSettings.scenes;
            var list = new List<(string path, bool enabled)>(raw.Length);
            for (var i = 0; i < raw.Length; i++) list.Add((raw[i].path, raw[i].enabled));
            if (!AuditScenePaths(list, out var error))
                errors.Add(error);
        }

        private static bool IsThirdPartyAssetPath(string path)
        {
            return path.StartsWith("Assets/WX-WASM-SDK", StringComparison.Ordinal) ||
                   path.StartsWith("Assets/Plugins/", StringComparison.Ordinal) ||
                   path.StartsWith("Assets/ThirdParty/", StringComparison.Ordinal) ||
                   path.StartsWith("Assets/Packages/", StringComparison.Ordinal) ||
                   path.StartsWith("Assets/TextMesh Pro/", StringComparison.Ordinal);
        }

        public static void ScanRuntimeAssembliesForIl2CppDi(List<string> errors)
        {
            var runtimeTypes = new List<Type>();
            foreach (var type in EnumerateProjectRuntimeTypes())
                runtimeTypes.Add(type);

            var installerRegistered = DiscoverInstallerRegisteredTypes(runtimeTypes);
            var seen = new HashSet<Type>();

            for (var i = 0; i < runtimeTypes.Count; i++)
            {
                var type = runtimeTypes[i];
                if (!seen.Add(type)) continue;
                var forceCandidate = installerRegistered.Contains(type);
                if (!AuditTypeForIl2CppDi(type, out var reason, forceCandidate))
                    errors.Add(reason);
            }
        }

        /// <summary>
        /// Walks IL method bodies of any <see cref="IInstaller"/> or <see cref="LifetimeScope"/> type
        /// (such as <c>ConfigureGame</c>) and extracts generic type arguments passed to <c>Register*</c> methods,
        /// catching custom DI domain services that lack class-level <c>[Preserve]</c> and role interfaces.
        /// </summary>
        public static HashSet<Type> DiscoverInstallerRegisteredTypes(IEnumerable<Type> typesToScan)
        {
            var result = new HashSet<Type>();
            if (typesToScan == null) return result;

            const BindingFlags methodFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (var type in typesToScan)
            {
                if (type == null || type.IsAbstract && !typeof(LifetimeScope).IsAssignableFrom(type)) continue;
                if (!typeof(IInstaller).IsAssignableFrom(type) && !typeof(LifetimeScope).IsAssignableFrom(type))
                    continue;

                foreach (var method in type.GetMethods(methodFlags))
                {
                    CollectRegisteredTypesFromMethodIl(type, method, result);
                }
            }

            return result;
        }

        private static void CollectRegisteredTypesFromMethodIl(Type declaringType, MethodInfo method, HashSet<Type> output)
        {
            byte[] il;
            try
            {
                il = method.GetMethodBody()?.GetILAsByteArray();
            }
            catch
            {
                return;
            }

            if (il == null || il.Length == 0) return;

            var module = declaringType.Module;
            var typeArgs = declaringType.IsGenericType ? declaringType.GetGenericArguments() : Type.EmptyTypes;
            var methodArgs = method.IsGenericMethod ? method.GetGenericArguments() : Type.EmptyTypes;

            var pos = 0;
            while (pos < il.Length)
            {
                var opByte = il[pos++];
                OpCode op;
                if (opByte == 0xFE)
                {
                    if (pos >= il.Length) break;
                    op = TwoByteOpCodes[il[pos++]];
                }
                else
                {
                    op = SingleByteOpCodes[opByte];
                }

                switch (op.OperandType)
                {
                    case OperandType.InlineNone:
                        break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar:
                        pos += 1;
                        break;
                    case OperandType.InlineVar:
                        pos += 2;
                        break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR:
                        pos += 8;
                        break;
                    case OperandType.InlineSwitch:
                        if (pos + 4 > il.Length) return;
                        var cases = BitConverter.ToInt32(il, pos);
                        pos += 4 + cases * 4;
                        break;
                    case OperandType.InlineMethod:
                    {
                        if (pos + 4 > il.Length) return;
                        var token = BitConverter.ToInt32(il, pos);
                        pos += 4;
                        try
                        {
                            var called = module.ResolveMethod(token, typeArgs, methodArgs);
                            if (called != null && called.IsGenericMethod &&
                                called.Name.StartsWith("Register", StringComparison.Ordinal) &&
                                !string.Equals(called.Name, "RegisterInstance", StringComparison.Ordinal))
                            {
                                // Register(resolver => new T(...), lifetime) calls the constructor
                                // directly. Do not treat its return type as a reflection registration.
                                if (called.Name == "Register" && called.DeclaringType == typeof(VContainer.ContainerBuilderExtensions) &&
                                    Array.Exists(called.GetParameters(), p => typeof(Delegate).IsAssignableFrom(p.ParameterType)))
                                    break;

                                foreach (var arg in called.GetGenericArguments())
                                {
                                    if (arg != null && arg.IsClass && !arg.IsAbstract)
                                        output.Add(arg);
                                }
                            }
                        }
                        catch
                        {
                            // Ignore unresolvable external tokens
                        }
                        break;
                    }
                    default:
                        // InlineBrTarget, InlineField, InlineI, InlineSig, InlineString, InlineTok, InlineType, ShortInlineR = 4 bytes
                        pos += 4;
                        break;
                }
            }
        }

        private static readonly OpCode[] SingleByteOpCodes = new OpCode[256];
        private static readonly OpCode[] TwoByteOpCodes = new OpCode[256];

        static MiniGameAssetValidator()
        {
            foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (field.FieldType != typeof(OpCode)) continue;
                var op = (OpCode)field.GetValue(null);
                var val = (ushort)op.Value;
                if (val < 0x100)
                    SingleByteOpCodes[val] = op;
                else if ((val & 0xFF00) == 0xFE00)
                    TwoByteOpCodes[val & 0xFF] = op;
            }
        }

        private static IEnumerable<Type> EnumerateProjectRuntimeTypes()
        {
            // Editor compilations include runtime assemblies too. Subtracting them silently
            // excludes the very game and framework types that both scans need to inspect.
            var playerAsmNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var playerAsm in UnityEditor.Compilation.CompilationPipeline.GetAssemblies(UnityEditor.Compilation.AssembliesType.PlayerWithoutTestAssemblies))
            {
                playerAsmNames.Add(playerAsm.name);
            }

            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var name = asm.GetName().Name;
                if (string.IsNullOrEmpty(name) || !playerAsmNames.Contains(name))
                    continue;
                if (!IsProjectOrHcgfAssembly(name))
                    continue;

                Type[] types;
                try
                {
                    types = asm.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    types = ex.Types;
                }

                if (types == null) continue;
                for (var i = 0; i < types.Length; i++)
                {
                    if (types[i] != null)
                        yield return types[i];
                }
            }
        }

        private static bool IsProjectOrHcgfAssembly(string asmName)
        {
            if (asmName.StartsWith("Unity", StringComparison.Ordinal) ||
                asmName.StartsWith("System", StringComparison.Ordinal) ||
                asmName.StartsWith("mscorlib", StringComparison.Ordinal) ||
                asmName.StartsWith("netstandard", StringComparison.Ordinal) ||
                asmName.StartsWith("Mono.", StringComparison.Ordinal) ||
                asmName.StartsWith("Cysharp.", StringComparison.Ordinal) ||
                asmName.StartsWith("UniTask", StringComparison.Ordinal) ||
                asmName.StartsWith("VContainer", StringComparison.Ordinal) ||
                asmName.StartsWith("R3", StringComparison.Ordinal) ||
                asmName.StartsWith("YooAsset", StringComparison.Ordinal) ||
                asmName.StartsWith("Wx", StringComparison.Ordinal) ||
                asmName.StartsWith("TT", StringComparison.Ordinal) ||
                asmName.StartsWith("com.bytedance", StringComparison.Ordinal))
            {
                return false;
            }

            return true;
        }

        private static bool IsDiCandidateType(Type type)
        {
            if (HasPreserveOrInjectAttribute(type))
                return true;

            for (var i = 0; i < DiRoleInterfaces.Length; i++)
            {
                if (DiRoleInterfaces[i].IsAssignableFrom(type))
                    return true;
            }

            var ifaces = type.GetInterfaces();
            for (var i = 0; i < ifaces.Length; i++)
            {
                var iface = ifaces[i];
                if (iface.IsGenericType)
                {
                    var defName = iface.GetGenericTypeDefinition().Name;
                    if (defName.StartsWith("ICommandHandler`", StringComparison.Ordinal) ||
                        defName.StartsWith("IAsyncCommandHandler`", StringComparison.Ordinal))
                        return true;
                }
            }

            return false;
        }

        private static bool HasPreserveOrInjectAttribute(MemberInfo member)
        {
            var attrs = member.GetCustomAttributesData();
            for (var i = 0; i < attrs.Count; i++)
            {
                var attrName = attrs[i].AttributeType.Name;
                if (attrName == "PreserveAttribute" || attrName == "InjectAttribute")
                    return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Automatic pre-build guardrail hook running before every Unity / WeChat / Douyin player build.
    /// Surfaces IL2CPP DI stripping errors and Release save-salt warnings before a broken package reaches DevTools.
    /// </summary>
    internal sealed class HcgfBuildPreprocessor : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var isRelease = (report.summary.options & BuildOptions.Development) == 0;
            var warnings = new List<string>();
            var errors = new List<string>();

            MiniGameAssetValidator.RunUnifiedAudit(isReleaseBuild: isRelease, includeMediaScan: true, errors, warnings, report.summary.platform);

            for (var i = 0; i < warnings.Count; i++)
                Debug.LogWarning($"[HCGF Build Guardrail] {warnings[i]}");

            if (errors.Count > 0)
            {
                var sb = new StringBuilder();
                sb.AppendLine($"[HCGF Build Guardrail] Aborting build due to {errors.Count} compliance error(s):");
                for (var i = 0; i < errors.Count; i++)
                {
                    Debug.LogError($"[HCGF Build Guardrail] {errors[i]}");
                    sb.AppendLine($"  - {errors[i]}");
                }
                throw new BuildFailedException(sb.ToString());
            }
        }
    }
}
