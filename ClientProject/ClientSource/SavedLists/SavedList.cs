namespace EnhancedModList.SavedLists;

/// <summary>
/// Container for barotrauma mod list data and any additional EML spedcific data
/// </summary>
/// 

public sealed class SavedList(ModListSnapshot snapshot, ModListExtras extras)
{
    public ModListSnapshot Snapshot { get; } = snapshot;

    public ModListExtras Extras { get; } = extras;

    public string Name => Snapshot.Name;
}