using Barotrauma;
using Barotrauma.Steam;

namespace EnhancedModList.ModList;

/// <summary>
/// Interface between the plugins custom menu and Barotraumas menu code to make maintaining compatibility easier.
/// Source: Barotrauma/BarotraumaClient/ClientSource/Steam/WorkshopMenu/Mutable/InstalledTab.cs (checked against v1.15.34.1)
/// </summary>

internal static class MenuAccess
{
    /// <summary>Enabled mods list</summary>
    public static GUIListBox GetEnabledList(MutableWorkshopMenu menu) => menu.enabledRegularModsList;

    public static GUIListBox GetDisabledList(MutableWorkshopMenu menu) => menu.disabledRegularModsList;

    /// <summary>The core package currently picked in the dropdown</summary>
    public static CorePackage? GetSelectedCore(MutableWorkshopMenu menu) => menu.enabledCoreDropdown.SelectedData as CorePackage ?? ContentPackageManager.EnabledPackages.Core; //This differs from the applied core package

   public static bool MatchesModFilter(MutableWorkshopMenu menu, ContentPackage package) => menu.ModNameMatches(package, menu.modsListFilter.Text);

    /// <summary>
    /// Enabled mods heading above the enabled list
    /// </summary>
    public static GUITextBlock? GetEnabledListHeading(MutableWorkshopMenu menu) => menu.enabledRegularModsList.Parent?.Children.OfType<GUITextBlock>().FirstOrDefault();

    public static GUILayoutGroup? GetRowContent(GUIComponent row) => row.GetChild<GUILayoutGroup>();
}
