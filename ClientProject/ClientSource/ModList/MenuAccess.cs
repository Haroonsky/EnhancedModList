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

    /// <summary>
    /// The area right of the core package dropdown. Its row of padding and the refresh and update buttons is centered vertically, level with the dropdown.
    /// The dropdown's parent is the left column of a row whose last column is this area
    /// </summary>
    public static GUILayoutGroup? GetAreaRightOfCoreDropdown(MutableWorkshopMenu menu) => menu.enabledCoreDropdown.Parent is { Parent: { } row } leftColumn && row.Children.OfType<GUILayoutGroup>().LastOrDefault() is { } area && area != leftColumn ? area : null;

    /// <summary>The refresh button, the first button in the row right of the core package dropdown</summary>
    public static GUIButton? GetRefreshButton(GUILayoutGroup areaRightOfCoreDropdown) => areaRightOfCoreDropdown.GetChild<GUILayoutGroup>()?.GetChild<GUIButton>();

    public static GUILayoutGroup? GetRowContent(GUIComponent row) => row.GetChild<GUILayoutGroup>();
}
