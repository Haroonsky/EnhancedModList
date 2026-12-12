using Barotrauma;
using Barotrauma.Steam;
using HarmonyLib;

namespace EnhancedModList.Safety;

/// <summary>
/// Handles figuring out if hte plugin is compatible with the current game version.
/// Failing to do so automatically disables the plugin to prevent the mod list from breaking and leaving the player unable to disable this plugin.
/// </summary>

internal static class GameCompatibility
{
    /// <summary>The game version this plugin was last tested on.</summary>
    public static readonly Version TestedGameVersion = new(1, 15, 38, 1);

    public static bool IsTestedGameVersion => GameMain.Version is { } version && version.Major == TestedGameVersion.Major && version.Minor == TestedGameVersion.Minor;

    /// <summary>Checks if the fields the plugin interfaces with are present.</summary>
    public static List<string> FindMissingGameMembers()
    {
        var missing = new List<string>();

        void CheckField(string name, Type expectedType)
        {
            if (AccessTools.Field(typeof(MutableWorkshopMenu), name) is not { } field || !expectedType.IsAssignableFrom(field.FieldType))
            {
                missing.Add($"MutableWorkshopMenu.{name}");
            }
        }

        void CheckMethod(string name, Type returnType)
        {
            if (AccessTools.Method(typeof(MutableWorkshopMenu), name) is not { } method || method.ReturnType != returnType)
            {
                missing.Add($"MutableWorkshopMenu.{name}()");
            }
        }
        
        CheckField("modsListFilter", typeof(GUITextBox));
        CheckMethod("ModNameMatches", typeof(bool));
        CheckMethod("UpdateModListItemVisibility", typeof(void));
        CheckField("enabledRegularModsList", typeof(GUIListBox));
        CheckField("disabledRegularModsList", typeof(GUIListBox));
        CheckField("enabledCoreDropdown", typeof(GUIDropDown));
        CheckMethod(nameof(MutableWorkshopMenu.PopulateInstalledModLists), typeof(void));
        CheckMethod(nameof(MutableWorkshopMenu.HasUnsavedModListChanges), typeof(bool));

        return missing;
    }
}
