using System.Linq;
using Barotrauma;
using Barotrauma.Steam;
using Microsoft.Xna.Framework;

namespace EnhancedModList.ModList;

/// <summary>
/// Lets the player choose which mod list the game's search box and filters apply to
/// </summary>
public enum SearchScope
{
    Both,
    Enabled,
    Disabled
}

public sealed class ModListVisibility
{
    public static SearchScope Scope { get; private set; } = SearchScope.Both;
    private static bool isAttached;

    private GUIFrame? scopeHolder;
    private GUILayoutGroup? scopeLayout;

    // ATTACH //
    public void Attach(MutableWorkshopMenu menu)
    {
        if (scopeLayout is not null)
        {
            return;
        }

        if (menu.modsListFilter.Parent?.Parent is not GUILayoutGroup filterRow || filterRow.Children.LastOrDefault() is not GUIFrame padding)
        {
            return;
        }
        scopeHolder = padding;

        scopeLayout = new GUILayoutGroup(new RectTransform(Vector2.One, padding.RectTransform), isHorizontal: true, childAnchor: Anchor.CenterLeft)
        {
            Stretch = true,
            RelativeSpacing = 0.02f
        };
        new GUITextBlock(new RectTransform((0.35f, 1.0f), scopeLayout.RectTransform), "Search:", font: GUIStyle.SmallFont, textAlignment: Alignment.CenterRight);

        GUIDropDown scopeDropDown = new GUIDropDown(new RectTransform((0.65f, 1.0f), scopeLayout.RectTransform), elementCount: 3);
        scopeDropDown.AddItem("Both Lists", SearchScope.Both, "Search and filters apply to both lists.");
        scopeDropDown.AddItem("Enabled List", SearchScope.Enabled, "Search and filters only apply to the enabled list.");
        scopeDropDown.AddItem("Disabled List", SearchScope.Disabled, "Search and filters only apply to the disabled list.");
        scopeDropDown.SelectItem(Scope);
        scopeDropDown.OnSelected = (GUIComponent selected, object userData) =>
        {
            Scope = (SearchScope)userData;
            menu.UpdateModListItemVisibility();
            return true;
        };

        isAttached = true;

        menu.UpdateModListItemVisibility();
    }

    // VISIBILITY //

    ///<summary>
    /// Runs after the game's UpdateModListItemVisibility: applies the search scope and shows enabled DLC rows
    ///</summary>
    public static void ApplyVisibility(MutableWorkshopMenu menu)
    {
        if (!isAttached)
        {
            return;
        }

        // SEARCH SCOPE //
        if (Scope != SearchScope.Both)
        {
            GUIListBox unfilteredList = Scope == SearchScope.Enabled ? menu.disabledRegularModsList : menu.enabledRegularModsList;
            foreach (GUIComponent row in unfilteredList.Content.Children)
            {
                row.Visible = true;
            }
        }

        // DLC ROWS //
        if (!SteamManager.IsInitialized)
        {
            return;
        }

        foreach (GUIComponent row in menu.enabledRegularModsList.Content.Children.Concat(menu.disabledRegularModsList.Content.Children))
        {
            if (row.UserData is not ContentPackage package || !package.SteamDlcAppId.IsSome())
            {
                continue;
            }

            bool isEnabledRow = row.RectTransform.Parent == menu.enabledRegularModsList.Content.RectTransform;
            bool isUnfilteredList = (Scope == SearchScope.Disabled && isEnabledRow) || (Scope == SearchScope.Enabled && !isEnabledRow);
            
            row.Visible = isUnfilteredList || MenuAccess.MatchesModFilter(menu, package);
        }
    }

    // DETACH //
    public void Detach()
    {
        isAttached = false;
        if (scopeHolder is not null && scopeLayout is not null)
        {
            scopeHolder.RemoveChild(scopeLayout);
        }
        scopeHolder = null;
        scopeLayout = null;
    }
}