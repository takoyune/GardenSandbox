using System;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace PrivateServerRedirect;

/// <summary>
/// Optional offline-only quality-of-life and Steam-restoration patches for
/// GardenSandbox (active only when launched with --private-server).
///
/// Clean-room BepInEx/reflection implementation inspired by hook targets
/// discovered by the community project GirlsGarden/GardenHook.
/// </summary>
internal static class SandboxQolPatches
{
    private const string Section = "SandboxQoL";

    private static ManualLogSource? _log;
    private static bool _autoSkipBattle;
    private static bool _enableSteamRestore;
    private static bool _disableMosaic;
    private static bool _cockpitPatchesApplied;
    private static Harmony? _harmony;

    internal static int Apply(Harmony harmony, ConfigFile config, ManualLogSource log)
    {
        _harmony = harmony;
        _log = log;

        bool enableSkipUnlock = config.Bind(
            Section,
            "EnableSkipUnlock",
            true,
            "Allow using the Skip button in every battle (including Maze). Offline private server only.").Value;

        _autoSkipBattle = config.Bind(
            Section,
            "AutoSkipBattle",
            false,
            "Automatically press Skip as soon as a battle allows it. Off by default.").Value;

        bool unlockAnsweredChoices = config.Bind(
            Section,
            "UnlockAnsweredChoices",
            true,
            "Let already-answered scenario route/dialogue choices remain selectable in-game.").Value;

        _enableSteamRestore = config.Bind(
            Section,
            "EnableSteamRestore",
            true,
            "On guarded/Steam builds, switch asset URLs to unguarded paths and enable cockpit view.").Value;

        _disableMosaic = config.Bind(
            Section,
            "DisableMosaic",
            false,
            "Disable the dynamic mosaic renderer pass keyword. Off by default (can also be toggled in Manage_Choices -> QoL).").Value;

        bool? serverMosaic = TryFetchDisableMosaicFromServer();
        if (serverMosaic.HasValue)
        {
            _disableMosaic = serverMosaic.Value;
            _log?.LogInfo($"[QoL] Loaded DisableMosaic={_disableMosaic} from local server.");
        }

        int patched = 0;

        if (enableSkipUnlock || _autoSkipBattle)
        {
            patched += PatchSkipAvailability(harmony);
        }

        if (unlockAnsweredChoices)
        {
            patched += PatchScenarioChoices(harmony);
        }

        if (_enableSteamRestore)
        {
            patched += PatchAssetEnvironment(harmony);
            patched += PatchWindowsPlatformRating(harmony);
        }

        if (_disableMosaic)
        {
            patched += PatchMosaicRenderer(harmony);
        }

        return patched;
    }

    private static bool? TryFetchDisableMosaicFromServer()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(1500) };
            string json = http.GetStringAsync($"{UrlRewriter.LocalApiOrigin}/sandbox/qol").GetAwaiter().GetResult();
            Match m = Regex.Match(json, "\"disableMosaic\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                return string.Equals(m.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch (Exception ex)
        {
            _log?.LogDebug($"[QoL] Could not fetch /sandbox/qol (falling back to config): {ex.Message}");
        }
        return null;
    }

    private static Type? FindType(string fullName)
    {
        foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type? t = asm.GetType(fullName, throwOnError: false);
            if (t != null)
            {
                return t;
            }
        }
        return null;
    }

    private static int PatchSkipAvailability(Harmony harmony)
    {
        Type? hudType = FindType("Assets.Battle.Overseers.HudOverseer");
        MethodInfo? target = hudType?.GetMethod(
            "SetSkipAvaiability",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (target == null)
        {
            _log?.LogWarning("[QoL] HudOverseer.SetSkipAvaiability not found.");
            return 0;
        }

        var prefix = AccessTools.Method(typeof(SandboxQolPatches), nameof(SkipAvailabilityPrefix));
        harmony.Patch(target, prefix: new HarmonyMethod(prefix));
        _log?.LogInfo("[QoL] Patched HudOverseer.SetSkipAvaiability");
        return 1;
    }

    private static void SkipAvailabilityPrefix(object __instance, ref bool __0)
    {
        __0 = true;

        if (!_autoSkipBattle || __instance == null)
        {
            return;
        }

        try
        {
            MethodInfo? click = __instance.GetType().GetMethod(
                "ProcessSkipButtonClick",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            click?.Invoke(__instance, null);
        }
        catch (Exception ex)
        {
            _log?.LogWarning($"[QoL] Auto-skip invocation failed: {ex.Message}");
        }
    }

    private static int PatchScenarioChoices(Harmony harmony)
    {
        Type? scenarioType = FindType("Assets.GameUi.Scenario.ScenarioController");
        if (scenarioType == null)
        {
            _log?.LogWarning("[QoL] ScenarioController type not found.");
            return 0;
        }

        MethodInfo? target = null;
        foreach (Type nested in scenarioType.GetNestedTypes(
                     BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
        {
            if (!nested.Name.Contains("DisplayClass", StringComparison.Ordinal))
            {
                continue;
            }

            MethodInfo? candidate = nested
                .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
                .FirstOrDefault(m => m.Name.Contains("GenerateChoice", StringComparison.Ordinal));
            if (candidate != null)
            {
                target = candidate;
                break;
            }
        }

        if (target == null)
        {
            _log?.LogWarning("[QoL] ScenarioController GenerateChoice closure not found.");
            return 0;
        }

        var prefix = AccessTools.Method(typeof(SandboxQolPatches), nameof(UnlockChoicePrefix));
        harmony.Patch(target, prefix: new HarmonyMethod(prefix));
        _log?.LogInfo($"[QoL] Patched {target.DeclaringType?.Name}.{target.Name}");
        return 1;
    }

    private static void UnlockChoicePrefix(object __instance)
    {
        if (__instance == null)
        {
            return;
        }

        PropertyInfo? prop = __instance.GetType().GetProperty(
            "disableAnswer",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (prop != null && prop.CanWrite)
        {
            prop.SetValue(__instance, false);
        }
    }

    private static int PatchAssetEnvironment(Harmony harmony)
    {
        Type? envService = FindType("Assets.GameUi.Services.EnvironmentService");
        MethodInfo? target = envService?.GetMethod(
            "CreateAssetEnvironmentSettings",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance);
        if (target == null)
        {
            _log?.LogWarning("[QoL] EnvironmentService.CreateAssetEnvironmentSettings not found.");
            return 0;
        }

        var postfix = AccessTools.Method(typeof(SandboxQolPatches), nameof(AssetEnvironmentPostfix));
        harmony.Patch(target, postfix: new HarmonyMethod(postfix));
        _log?.LogInfo("[QoL] Patched EnvironmentService.CreateAssetEnvironmentSettings");
        return 1;
    }

    private static void AssetEnvironmentPostfix(ref object? __result)
    {
        if (!_enableSteamRestore || __result == null)
        {
            return;
        }

        try
        {
            Type settingsType = __result.GetType();
            string? bundleUrl = settingsType.GetProperty("BundleAssetUrl")?.GetValue(__result) as string;
            string? directUrl = settingsType.GetProperty("DirectAssetUrl")?.GetValue(__result) as string;
            object? isAstc = settingsType.GetProperty("IsAstcFormatSupported")?.GetValue(__result);

            if (string.IsNullOrEmpty(bundleUrl) || !bundleUrl.Contains("/Guard/", StringComparison.Ordinal))
            {
                return;
            }

            if (!_cockpitPatchesApplied && _harmony != null)
            {
                _cockpitPatchesApplied = true;
                ApplyCockpitPatches(_harmony);
            }

            string newBundle = bundleUrl.Replace("/Guard/", "/Default/", StringComparison.Ordinal);
            string newDirect = (directUrl ?? string.Empty).Replace("/XG/", "/X/", StringComparison.Ordinal);
            bool astcFlag = isAstc is bool b && b;

            object? replacement = Activator.CreateInstance(settingsType, newBundle, newDirect, astcFlag);
            if (replacement != null)
            {
                __result = replacement;
                _log?.LogInfo("[QoL] Restored unguarded asset environment URLs.");
            }
        }
        catch (Exception ex)
        {
            _log?.LogWarning($"[QoL] AssetEnvironmentPostfix failed: {ex.Message}");
        }
    }

    private static int PatchWindowsPlatformRating(Harmony harmony)
    {
        Type? platformType = FindType("Assets.Platform.Platform");
        MethodInfo? target = platformType?.GetMethod(
            "TryCreateWindowsPlatform",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
        if (target == null)
        {
            _log?.LogWarning("[QoL] Platform.TryCreateWindowsPlatform not found.");
            return 0;
        }

        var postfix = AccessTools.Method(typeof(SandboxQolPatches), nameof(PlatformRatingPostfix));
        harmony.Patch(target, postfix: new HarmonyMethod(postfix));
        _log?.LogInfo("[QoL] Patched Platform.TryCreateWindowsPlatform");
        return 1;
    }

    private static void PlatformRatingPostfix(object __instance)
    {
        if (!_enableSteamRestore || __instance == null)
        {
            return;
        }

        try
        {
            object? cfg = __instance.GetType()
                .GetProperty("configuration", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                ?.GetValue(__instance);
            if (cfg == null)
            {
                return;
            }

            PropertyInfo? ratingProp = cfg.GetType().GetProperty("GameRating", BindingFlags.Public | BindingFlags.Instance);
            if (ratingProp == null || !ratingProp.CanWrite)
            {
                return;
            }

            object ratedValue = Enum.Parse(ratingProp.PropertyType, "Rated");
            ratingProp.SetValue(cfg, ratedValue);
            _log?.LogInfo("[QoL] Set ApplicationConfiguration.GameRating = Rated");
        }
        catch (Exception ex)
        {
            _log?.LogWarning($"[QoL] PlatformRatingPostfix failed: {ex.Message}");
        }
    }

    private static void ApplyCockpitPatches(Harmony harmony)
    {
        Type? battleCtrl = FindType("Assets.Battle.BattleController");
        MethodInfo? updateMethod = battleCtrl?.GetMethod(
            "UpdateDataModel",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (updateMethod != null)
        {
            var postfix = AccessTools.Method(typeof(SandboxQolPatches), nameof(BattleCockpitPostfix));
            harmony.Patch(updateMethod, postfix: new HarmonyMethod(postfix));
            _log?.LogInfo("[QoL] Patched BattleController.UpdateDataModel");
        }

        Type? viewerCtrl = FindType("Assets.GameUi.CharacterDetail.CharacterIllustViewer.CharacterIllustViewerController");
        MethodInfo? refreshMethod = viewerCtrl?.GetMethod(
            "Refresh",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (refreshMethod != null)
        {
            var postfix = AccessTools.Method(typeof(SandboxQolPatches), nameof(IllustCockpitPostfix));
            harmony.Patch(refreshMethod, postfix: new HarmonyMethod(postfix));
            _log?.LogInfo("[QoL] Patched CharacterIllustViewerController.Refresh");
        }
    }

    private static void BattleCockpitPostfix(object __instance)
    {
        object? model = __instance?.GetType()
            .GetProperty("model", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            ?.GetValue(__instance);
        PropertyInfo? prop = model?.GetType().GetProperty("RemoveCockpitButton");
        if (prop != null && prop.CanWrite)
        {
            prop.SetValue(model, false);
        }
    }

    private static void IllustCockpitPostfix(object __instance)
    {
        object? modelProp = __instance?.GetType()
            .GetProperty("Model", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            ?.GetValue(__instance);
        object? vm = modelProp?.GetType().GetProperty("Value")?.GetValue(modelProp);
        PropertyInfo? prop = vm?.GetType().GetProperty("IsShowableCockpit");
        if (prop != null && prop.CanWrite)
        {
            prop.SetValue(vm, true);
        }
    }

    private static int PatchMosaicRenderer(Harmony harmony)
    {
        Type? mosaicType = FindType("Assets.CustomRendererFeatures.MosaicRendererFeature");
        MethodInfo? target = mosaicType?.GetMethod(
            "Create",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (target == null)
        {
            _log?.LogWarning("[QoL] MosaicRendererFeature.Create not found.");
            return 0;
        }

        var postfix = AccessTools.Method(typeof(SandboxQolPatches), nameof(MosaicPostfix));
        harmony.Patch(target, postfix: new HarmonyMethod(postfix));
        _log?.LogInfo("[QoL] Patched MosaicRendererFeature.Create");
        return 1;
    }

    private static void MosaicPostfix(object __instance)
    {
        if (!_disableMosaic || __instance == null)
        {
            return;
        }

        try
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            Type instType = __instance.GetType();
            object? settings = instType.GetProperty("passSettings", flags)?.GetValue(__instance)
                ?? instType.GetField("passSettings", flags)?.GetValue(__instance);
            if (settings == null)
            {
                _log?.LogWarning("[QoL] MosaicRendererFeature.passSettings not found (neither property nor field).");
                return;
            }

            Type settingsType = settings.GetType();
            PropertyInfo? keywordProp = settingsType.GetProperty("Keyword", flags);
            if (keywordProp != null && keywordProp.CanWrite)
            {
                string? before = keywordProp.GetValue(settings) as string;
                keywordProp.SetValue(settings, "disabled_by_sandbox");
                _log?.LogInfo($"[QoL] MosaicRendererFeature.passSettings.Keyword: '{before}' -> 'disabled_by_sandbox' (property)");
                return;
            }

            FieldInfo? keywordField = settingsType.GetField("Keyword", flags);
            if (keywordField != null)
            {
                string? before = keywordField.GetValue(settings) as string;
                keywordField.SetValue(settings, "disabled_by_sandbox");
                _log?.LogInfo($"[QoL] MosaicRendererFeature.passSettings.Keyword: '{before}' -> 'disabled_by_sandbox' (field)");
                return;
            }

            _log?.LogWarning("[QoL] MosaicRendererFeature.passSettings.Keyword not found (neither property nor field).");
        }
        catch (Exception ex)
        {
            _log?.LogWarning($"[QoL] MosaicPostfix failed: {ex.Message}");
        }
    }
}
