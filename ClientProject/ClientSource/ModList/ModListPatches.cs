using HarmonyLib;
using Barotrauma;
using Barotrauma.Steam;
using EnhancedModList.Safety;
using EnhancedModList.SavedLists;
using EnhancedModList.Separators;

namespace EnhancedModList.ModList;

/// <summary>
/// Patches the custom mod list into the game.
/// !! Harmony patches need to be applied explicitly to prevent exceptions from disabling the plugin if the game version is unsupported. !!
/// </summary>

internal static class ModListPatches
{
    public static void Apply(Harmony harmony)
    {
        var original = AccessTools.Method(typeof(MutableWorkshopMenu), nameof(MutableWorkshopMenu.PopulateInstalledModLists));
        harmony.Patch(original, postfix: new HarmonyMethod(typeof(ModListPatches), nameof(PopulateInstalledModListsPostfix)));

        var visibilityMethod = AccessTools.Method(typeof(MutableWorkshopMenu), nameof(MutableWorkshopMenu.UpdateModListItemVisibility));
        harmony.Patch(visibilityMethod, postfix: new HarmonyMethod(typeof(ModListPatches), nameof(UpdateModListItemVisibilityPostfix)));

        var applyMethod = AccessTools.Method(typeof(MutableWorkshopMenu), "Apply");
        harmony.Patch(applyMethod, prefix: new HarmonyMethod(typeof(ModListPatches), nameof(ApplyPrefix)), finalizer: new HarmonyMethod(typeof(ModListPatches), nameof(ApplyFinalizer)));

        var setRegularMethod = AccessTools.Method(typeof(ContentPackageManager.EnabledPackages), nameof(ContentPackageManager.EnabledPackages.SetRegular));
        harmony.Patch(setRegularMethod, postfix: new HarmonyMethod(typeof(ModListPatches), nameof(SetRegularPostfix)));
    }

    private static void ApplyPrefix()
    {
        if (PluginGuard.IsActive)
        {
            DisabledModsCheck.BeforeApply();
        }
    }

    private static void ApplyFinalizer(Exception? __exception)
    {
        if (PluginGuard.IsActive)
        {
            PluginGuard.Run("recording the applied mod list", () => DisabledModsCheck.AfterApply(succeeded: __exception is null));
        }
    }

    private static void SetRegularPostfix()
    {
        if (PluginGuard.IsActive)
        {
            PluginGuard.Run("checking for disabled mods", DisabledModsCheck.AfterEnabledModsSet);
        }
    }

    private static void PopulateInstalledModListsPostfix(MutableWorkshopMenu __instance)
    {
        if (!PluginGuard.IsActive)
        {
            UntestedVersionNotice.TryShow(__instance);
            return;
        }

        Decorate(__instance);
    }

    private static void UpdateModListItemVisibilityPostfix(MutableWorkshopMenu __instance)
    {
        if (!PluginGuard.IsActive)
        {
            return;
        }
        PluginGuard.Run("updating mod list visibility", () => ModListVisibility.ApplyVisibility(__instance));
    }

    public static void Decorate(MutableWorkshopMenu menu)
    {
        // Separators first so they're in place before the mod list gets decorated
        PluginGuard.Run("adding the separators", () => SeparatorRows.OnListsPopulated(menu));
        PluginGuard.Run("decorating the mod list", () => ModListDecorator.OnListsPopulated(menu));
    }
}
