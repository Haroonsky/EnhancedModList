using Barotrauma;
using Barotrauma.Steam;

namespace EnhancedModList.ModList;

/// <summary>
/// Sorts Barotrauma's disabled mod list according to a set of presets
/// </summary>
public enum SortMode
{
    Name,
    SubscribeDate,
    UpdateDate
}

public sealed class ModListSorter
{
    private static SortMode sortMode = SortMode.SubscribeDate; //Default since its the most useful

    private GUITextBlock? disabledLabel;
    private GUILayoutGroup? sortLayout;
    private (SortMode, int, int, int, GUIComponent?) sortedKey;

    // ATTACH //
    public void Attach(MutableWorkshopMenu menu)
    {
        if (sortLayout is not null)
        {
            return;
        }

        disabledLabel = menu.disabledRegularModsList.Parent.GetChild<GUITextBlock>();

        sortLayout = new GUILayoutGroup(new RectTransform((0.45f, 1.0f), disabledLabel.RectTransform, Anchor.CenterRight), isHorizontal: true, childAnchor: Anchor.CenterLeft)
        {
            Stretch = true,
            RelativeSpacing = 0.02f
        };
        new GUITextBlock(new RectTransform((0.35f, 1.0f), sortLayout.RectTransform), "Sort by", font: GUIStyle.SmallFont, textAlignment: Alignment.CenterRight);

        GUIDropDown sortDropDown = new GUIDropDown(new RectTransform((0.65f, 1.0f), sortLayout.RectTransform), elementCount: 3);
        sortDropDown.AddItem("Name (A-Z)", SortMode.Name, "Sorts by mod name from A-Z.");
        sortDropDown.AddItem("Sub. Date", SortMode.SubscribeDate, "Sorts by subscription date from newest to oldest.");
        sortDropDown.AddItem("Upd. Date", SortMode.UpdateDate, "Sorts by update date from newest to oldest.");
        sortDropDown.SelectItem(sortMode);
        sortDropDown.OnSelected = (GUIComponent selected, object userData) =>
        {
            sortMode = (SortMode)userData;
            return true;
        };
    }

    // UPDATE //
    public void Update(MutableWorkshopMenu menu)
    {
        GUIListBox disabledList = menu.disabledRegularModsList;

        if (CurrentKey(disabledList) == sortedKey || disabledList.DraggedElement is not null)
        {
            return;
        }

        if (sortMode == SortMode.SubscribeDate)
        {
            SubscriptionInfo.RequestSubscriptionInfo();
        }
        else if (sortMode == SortMode.UpdateDate)
        {
            foreach (GUIComponent row in disabledList.Content.Children)
            {
                if (RowPackage(row) is ContentPackage package)
                {
                    WorkshopInfo.RequestIfNeeded(package);
                }
            }
        }


        SortModList(disabledList, sortMode);
        sortedKey = CurrentKey(disabledList);
    }

    // SORTING //
    private static void SortModList(GUIListBox disabledList, SortMode mode)
    {
        foreach (GUIComponent row in SortRows(disabledList.Content.Children.Where(row => RowPackage(row) is not null), mode).ToList())
        {
            row.RectTransform.SetAsLastChild();
        }
    }

    private static IEnumerable<GUIComponent> SortRows(IEnumerable<GUIComponent> rows, SortMode mode) => mode switch
    {
        SortMode.SubscribeDate => rows.OrderBy(row => SubscriptionInfo.GetRank(RowPackage(row)!)).ThenBy(row => RowPackage(row)!.Name, StringComparer.OrdinalIgnoreCase),
        SortMode.UpdateDate => rows.OrderByDescending(row => LatestUpdate(RowPackage(row)!)).ThenBy(row => RowPackage(row)!.Name, StringComparer.OrdinalIgnoreCase),
        _ => rows.OrderBy(row => RowPackage(row)!.Name, StringComparer.OrdinalIgnoreCase)
    };

    private static ContentPackage? RowPackage(GUIComponent row) => row.UserData as ContentPackage;

    private (SortMode, int, int, int, GUIComponent?) CurrentKey(GUIListBox disabledList) => (sortMode, disabledList.Content.CountChildren, SubscriptionInfo.subscriptionInfoVersion, disabledList.Content.Children.Count(row => RowPackage(row)?.UgcItemStatus == ContentPackage.UgcStatus.Fetched), disabledList.Content.Children.FirstOrDefault());

    private static DateTime LatestUpdate(ContentPackage package) => package.UgcItem.TryUnwrap(out Steamworks.Ugc.Item item) ? item.LatestUpdateTime : DateTime.MinValue;

    // DETACH //
    public void Detach()
    {
        if (disabledLabel is not null && sortLayout is not null)
        {
            disabledLabel.RemoveChild(sortLayout);
        }
        disabledLabel = null;
        sortLayout = null;
    }
}