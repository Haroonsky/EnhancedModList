using System.Collections.Immutable;
using System.Reflection;
using Barotrauma;
using Barotrauma.Steam;
using Steamworks.Data;

namespace EnhancedModList.ModList;

/// <summary>
///  Fetches subscription dates for installed mods to sort barotraumas disabled list by subscription date.
/// </summary>

public static class SubscriptionInfo
{
    public static int subscriptionInfoVersion { get; private set; } = 0;

    private static bool subscriptionInfoRequested;
    private static ImmutableHashSet<PublishedFileId> currentSubscriptions = [];

    private static Dictionary<ulong, int> subscriptionOrder = [];
    private static Dictionary<ulong, DateTime> subscriptionDates = [];

    // Steam sends the subscription date with every result but steamworks stores it in an internal "details" field
    private static readonly FieldInfo? detailsField = typeof(Steamworks.Ugc.Item).GetField("details", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    private static readonly FieldInfo? addedToListField = detailsField?.FieldType.GetField("TimeAddedToUserList", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);


    public static int GetRank(ContentPackage package) => TryGetWorkshopId(package, out ulong workshopId) && subscriptionOrder.TryGetValue(workshopId, out int rank) ? rank : int.MaxValue;
    public static DateTime? GetSubscribedDate(ContentPackage package) => TryGetWorkshopId(package, out ulong workshopId) && subscriptionDates.TryGetValue(workshopId, out DateTime subscribedDate) ? subscribedDate : null;


    public static void RequestSubscriptionInfo()
    {
        if (subscriptionInfoRequested || !SteamManager.IsInitialized) { return; }

        ImmutableHashSet<PublishedFileId> subscriptions = SteamManager.Workshop.GetSubscribedItemIds();
        if (subscriptions.SetEquals(currentSubscriptions)) { return; }
        currentSubscriptions = subscriptions;

        subscriptionInfoRequested = true;        
        
        TaskPool.Add("EnhancedModList.SubscriptionOrder", GetSubscriptionInfo(), task =>
        {
            subscriptionInfoRequested = false;

            if (task.TryGetResult(out (Dictionary<ulong, int> subscriptionOrder, Dictionary<ulong, DateTime> subscriptionDates) result))
            {
                subscriptionOrder = result.subscriptionOrder;
                subscriptionDates = result.subscriptionDates;

                subscriptionInfoVersion++;
            }
        });
    }


    private static async Task<(Dictionary<ulong, int> subscriptionOrder, Dictionary<ulong, DateTime> subscriptionDates)> GetSubscriptionInfo()
    {
        Steamworks.Ugc.Query subscriptionQuery = Steamworks.Ugc.Query.Items.WhereUserSubscribed().SortBySubscriptionDate();

        Dictionary<ulong, int> subscriptionOrder = [];
        Dictionary<ulong, DateTime> subscriptionDates = [];

        for (int pageNumber = 1; ; pageNumber++)
        {
            using Steamworks.Ugc.ResultPage? page = await subscriptionQuery.GetPageAsync(pageNumber);
            if (page is not { Entries: var entries }) { break; }

            Steamworks.Ugc.Item[] subscribedItems = entries.ToArray();
            if (subscribedItems.Length <= 0) { break; }

            foreach (Steamworks.Ugc.Item subscribedItem in subscribedItems)
            {
                subscriptionOrder.TryAdd(subscribedItem.Id.Value, subscriptionOrder.Count);

                if (GetItemSubscribedDate(subscribedItem) is DateTime subscribedDate)
                {
                    subscriptionDates.TryAdd(subscribedItem.Id.Value, subscribedDate);
                }
            }
        }

        return (subscriptionOrder, subscriptionDates);
    }


    private static DateTime? GetItemSubscribedDate(Steamworks.Ugc.Item item)
    {
        if (detailsField?.GetValue(item) is not object details || addedToListField?.GetValue(details) is not uint seconds || seconds == 0)
        {
            return null;
        }

        return DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
    }


    private static bool TryGetWorkshopId(ContentPackage package, out ulong workshopId)
    {
        workshopId = package.UgcId.TryUnwrap(out ContentPackageId? id) && id is SteamWorkshopId steamWorkshopId ? steamWorkshopId.Value : 0;
        return workshopId != 0;
    }
}