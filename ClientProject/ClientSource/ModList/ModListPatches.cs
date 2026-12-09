using Barotrauma.Steam;
using EnhancedModList.Safety;
using HarmonyLib;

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

    public static void Decorate(MutableWorkshopMenu menu)
    {
        // Separators first so they're in place before the mod list gets decorated
        PluginGuard.Run("adding the separators", () => SeparatorRows.OnListsPopulated(menu));
        PluginGuard.Run("decorating the mod list", () => ModListDecorator.OnListsPopulated(menu));
    }
}
