using System.Collections.Immutable;
using Barotrauma;
using Barotrauma.Steam;
using HarmonyLib;

namespace EnhancedModList.Safety;

/// <summary>
/// Handles figuring out if the plugin is compatible with the current game version.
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

        void CheckField(string name, Type expectedType, Type? owner = null)
        {
            owner ??= typeof(MutableWorkshopMenu);
            if (AccessTools.Field(owner, name) is not { } field || !expectedType.IsAssignableFrom(field.FieldType))
            {
                missing.Add($"{owner.Name}.{name}");
            }
        }

        void CheckMethod(string name, Type returnType, Type? owner = null)
        {
            owner ??= typeof(MutableWorkshopMenu);
            if (AccessTools.Method(owner, name) is not { } method || method.ReturnType != returnType)
            {
                missing.Add($"{owner.Name}.{name}()");
            }
        }
        
        CheckMethod("Apply", typeof(void));
        CheckField("modsListFilter", typeof(GUITextBox));
        CheckMethod("ModNameMatches", typeof(bool));
        CheckMethod("UpdateModListItemVisibility", typeof(void));
        CheckField("enabledRegularModsList", typeof(GUIListBox));
        CheckField("disabledRegularModsList", typeof(GUIListBox));
        CheckField("enabledCoreDropdown", typeof(GUIDropDown));
        CheckMethod(nameof(MutableWorkshopMenu.PopulateInstalledModLists), typeof(void));
        CheckMethod(nameof(MutableWorkshopMenu.HasUnsavedModListChanges), typeof(bool));
        CheckMethod(nameof(SettingsMenu.RefreshDlcTab), typeof(void), typeof(SettingsMenu));
        CheckField("mainFrame", typeof(GUIFrame), typeof(SettingsMenu));
        CheckMethod("InitiateDownloads", typeof(void), typeof(BulkDownloader));
        CheckField("dependencyIdentifiers", typeof(ImmutableArray<Identifier>), typeof(ContentPackage.FileConditional));
        CheckField("logicalOperator", typeof(PropertyConditional.LogicalOperatorType), typeof(ContentPackage.FileConditional));
        CheckMethod(nameof(ContentPackageManager.EnabledPackages.SetRegular), typeof(void), typeof(ContentPackageManager.EnabledPackages));
        CheckField("Regular", typeof(ImmutableArray<RegularPackage>?), typeof(ContentPackageManager.EnabledPackages.BackupPackages));
        CheckField("Core", typeof(CorePackage), typeof(ContentPackageManager.EnabledPackages.BackupPackages));

        return missing;
    }
}
