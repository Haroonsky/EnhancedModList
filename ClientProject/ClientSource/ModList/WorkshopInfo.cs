using System.Globalization;
using System.Text;
using Barotrauma;
using EnhancedModList.ModAnalyzer;

namespace EnhancedModList.ModList;

/// <summary>
/// Fetches workshop details for mods to show update date, description etc 
/// </summary>

internal static class WorkshopInfo
{
    // Maximum description size for a mod 
    private const int SummaryByteLimit = 255;

    /// <summary>Starts the game's own fetch if nobody has asked for this mod's workshop data yet</summary>
    public static void RequestIfNeeded(ContentPackage gamePackage)
    {
        if (gamePackage.UgcItemStatus != ContentPackage.UgcStatus.NotFetched) { return; }

        // No callback is intentional to make sure the mod can unload completely, since these would otherwise be considered references keeping it in memory
        gamePackage.TryFetchUgcItem(onFinished: (Action)null!);
    }

    public static bool HasData(ContentPackage gamePackage) => gamePackage.UgcItemStatus == ContentPackage.UgcStatus.Fetched && gamePackage.UgcItem.IsSome();

    public static List<SummaryLine> GetLines(ContentPackage gamePackage, bool definesGameVersion)
    {
        List<SummaryLine> lines = [];

        if (gamePackage.UgcItemStatus == ContentPackage.UgcStatus.Fetched && gamePackage.UgcItem.TryUnwrap(out var workshopItem))
        {
            DateTime updateTime = workshopItem.LatestUpdateTime;
            int daysSinceUpdate = (int)(DateTime.UtcNow - updateTime).TotalDays;

            lines.Add(new(daysSinceUpdate >= 365 ? Tone.Warning : Tone.Heading, $"Updated on the workshop {FormatTimeAgo(daysSinceUpdate)} ({updateTime.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture)})"));

            // Same comparison the game uses to decide whether an installed mod is out of date
            if (gamePackage.InstallTime.TryUnwrap(out var installTime) && updateTime > installTime.ToUtcValue())
            {
                lines.Add(new(Tone.Warning, "A newer version of this mod is available on the workshop"));
            }
        }
        if (!definesGameVersion)
        {
            lines.Add(new(Tone.Heading, "The mod does not specify which game version it was published for"));
        }
        else if (gamePackage.GameVersion < GameMain.Version)
        {
            bool isOlderUpdate = gamePackage.GameVersion.Major != GameMain.Version.Major || gamePackage.GameVersion.Minor != GameMain.Version.Minor;
            lines.Add(new(isOlderUpdate ? Tone.Warning : Tone.Heading, $"Last published for game version {gamePackage.GameVersion} (current: {GameMain.Version})"));
        }
        else
        {
            lines.Add(new(Tone.Heading, $"Last published for the current game version (current: {GameMain.Version})"));
        }

        return lines;
    }

    public static string? GetDescription(ContentPackage gamePackage)
    {
        if (gamePackage.UgcItemStatus == ContentPackage.UgcStatus.Fetched && gamePackage.UgcItem.TryUnwrap(out var workshopItem) && !string.IsNullOrWhiteSpace(workshopItem.Description))
        {
            bool isCutOff = Encoding.UTF8.GetByteCount(workshopItem.Description) >= SummaryByteLimit;
            return isCutOff ? workshopItem.Description.TrimEnd() + "..." : workshopItem.Description;
        }

        return null;
    }

    private static string FormatTimeAgo(int days)
    {

        if (days < 1) { return "today"; }
        if (days < 2) { return "yesterday"; }
        if (days < 30) { return $"{days} days ago"; }
        if (days < 365) { return (days / 30) == 1 ? "1 month ago" : $"{(days / 30)} months ago"; }

        return (days / 365) == 1 ? "1 year ago" : $"{days / 365} years ago";
    }
}