using EnhancedModList.Safety;

namespace EnhancedModList.SavedLists;

/// <summary>
/// Slot for holding the "Previous list" backup on the mod lists menu
/// </summary>

public static class PreviousListBackup
{
    public const string Name = "Previous list";

    private static string Folder => Path.Combine(ModListSettings.SaveFolder, "PreviousList");

    private static VanillaListStorage Storage => new($"{Name}.xml", folder: Folder, sidecarFolder: Path.Combine(Folder, "Data"));

    public static StoredList? Load() => Storage.Read() is { } list ? new StoredList(Storage, list) : null;

    public static bool IsBackup(StoredList stored) => string.Equals(Path.GetFullPath(stored.Storage.VanillaPath), Path.GetFullPath(Storage.VanillaPath), StringComparison.OrdinalIgnoreCase);

    public static void Save(ModListSnapshot snapshot, ModListExtras extras, string loadedListName, string? reason = null)
    {
        extras.Set(new BackupInfoExtra { LoadedListName = loadedListName, Reason = reason ?? "", SavedAt = DateTime.UtcNow });
        Storage.Write(new SavedList(new ModListSnapshot(Name, null, snapshot.Core, snapshot.Mods), extras));
    }
}
