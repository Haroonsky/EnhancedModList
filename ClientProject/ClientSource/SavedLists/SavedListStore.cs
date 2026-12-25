using Barotrauma;

namespace EnhancedModList.SavedLists;

/// <summary>
/// Exception thrown when a mod list is written with an illegal name
/// </summary>
/// <param name="message"></param>

public sealed class InvalidListNameException(string message) : Exception(message);

/// <summary>
/// A saved list together with where it's stored
/// </summary>

public sealed record StoredList(VanillaListStorage Storage, SavedList List);

public static class SavedListStore
{
    // CACHE //
    private static readonly Dictionary<string, CacheEntry> cache = new(StringComparer.OrdinalIgnoreCase);
    private static List<StoredList> lists = [];

    private readonly record struct CacheEntry(DateTime VanillaWriteTime, DateTime SidecarWriteTime, StoredList? Stored);

    /// <summary>Goes up whenever a list was added, changed or removed </summary>

    public static int Version { get; private set; }

    // NAMING //

    public static void VerifyFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new InvalidListNameException("File name is empty");
        }
        if (ToolBox.RemoveInvalidFileNameChars(fileName) != fileName)
        {
            throw new InvalidListNameException("File names can't contain \\ / : * ? \" < > | or ;");
        }
        if (fileName != fileName.Trim() || fileName.EndsWith('.'))
        {
            throw new  InvalidListNameException("File names can't start or end with a space, or end with a dot.");
        }
    }

    // LISTING //

    /// <summary>
    /// Returns every valid saved list sorted by name
    /// </summary>

    public static IReadOnlyList<StoredList> LoadAll()
    {
        Refresh();
        return lists;
    }

    /// <summary>Returns a saved list with the given name or none if it doesnt exist</summary>

    public static StoredList? FindByName(string listName)
    {
        string fileName = VanillaListStorage.ForName(listName).FileName;
        return LoadAll().FirstOrDefault(stored => string.Equals(stored.Storage.FileName, fileName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The first saved list that's exactly the same as the given one</summary>
    
    public static StoredList? FindMatching(ModListSnapshot current) => LoadAll().FirstOrDefault(stored => ModListComparison.Compare(stored.List.Snapshot, current).IsIdentical);


    // UPDATING //

    /// <summary>Reads lists whose files changed since the last call and removes lists whose files are gone</summary>
    
    public static void Refresh()
    {
        string[] vanillaPaths = Directory.Exists(ModListPreset.SavePath) ? Directory.GetFiles(ModListPreset.SavePath, "*.xml") : [];

        bool changed = false;
        HashSet<string> seenFileNames = new(StringComparer.OrdinalIgnoreCase);
        foreach (string vanillaPath in vanillaPaths)
        {
            string fileName = Path.GetFileName(vanillaPath);
            seenFileNames.Add(fileName);

            VanillaListStorage storage = new(fileName);
            DateTime vanillaWriteTime = File.GetLastWriteTimeUtc(vanillaPath);
            DateTime sidecarWriteTime = File.Exists(storage.SidecarPath) ? File.GetLastWriteTimeUtc(storage.SidecarPath) : DateTime.MinValue;

            if (cache.TryGetValue(fileName, out CacheEntry cached) && cached.VanillaWriteTime == vanillaWriteTime && cached.SidecarWriteTime == sidecarWriteTime)
            {
                continue;
            }

            cache[fileName] = new(vanillaWriteTime, sidecarWriteTime, storage.Read() is { } list ? new StoredList(storage, list) : null);
            changed = true;
        }

        foreach (string removedFileName in cache.Keys.Where(fileName => !seenFileNames.Contains(fileName)).ToList())
        {
            cache.Remove(removedFileName);
            changed = true;
        }

        if (changed)
        {
            lists = cache.Values.Select(entry => entry.Stored).OfType<StoredList>().OrderBy(stored => stored.List.Name, StringComparer.OrdinalIgnoreCase).ToList();
            Version++;
        }
    }

    // SAVING //

    /// <summary>
    /// Saves/ovewrites the given list under the given name
    /// </summary>

    public static StoredList Save(string listName, ModListSnapshot snapshot, ModListExtras extras)
    {
        VerifyFileName(listName);

        VanillaListStorage storage = VanillaListStorage.ForName(listName);
        SavedList list = new(new ModListSnapshot(listName, storage.VanillaPath, snapshot.Core, snapshot.Mods), extras);
        storage.Write(list);

        Refresh();
        return new StoredList(storage, list);
    }

    // RENAMING //

    /// <summary>
    /// Saves the given list under its new name and deletes its old files
    /// </summary>

    public static StoredList? Rename(StoredList stored, string newName, bool allowOverwrite = false)
    {
        VerifyFileName(newName);

        VanillaListStorage newStorage = VanillaListStorage.ForName(newName);
        string oldFileName = stored.Storage.FileName;

        if (string.Equals(newStorage.FileName, oldFileName, StringComparison.Ordinal))
        {
            return stored;
        }

        if (string.Equals(newStorage.FileName, oldFileName, StringComparison.OrdinalIgnoreCase))
        {
            stored.Storage.Delete();
            
            try
            {
                return Save(newName, stored.List.Snapshot, stored.List.Extras);
            }
            catch
            {
                Save(stored.List.Name, stored.List.Snapshot, stored.List.Extras);
                throw;
            }
        }

        if (newStorage.Exists && !allowOverwrite)
        {
            return null;
        }

        StoredList renamed = Save(newName, stored.List.Snapshot, stored.List.Extras);
        Delete(stored);

        return renamed;
    }

    // DELETING //

    public static void Delete(StoredList stored)
    {
        stored.Storage.Delete();
        Refresh();
    }

    // CLEANUP //

    /// <summary>
    /// Deletes sidecar files whose vanilla list is gone
    /// </summary>
 
    public static int RemoveOrphans()
    {
        if (!Directory.Exists(ModListPreset.SavePath) || !Directory.Exists(VanillaListStorage.SidecarFolder))
        {
            return 0;
        }

        int removed = 0;
        foreach (string sidecarPath in Directory.GetFiles(VanillaListStorage.SidecarFolder, "*.xml"))
        {
            if (File.Exists(Path.Combine(ModListPreset.SavePath, Path.GetFileName(sidecarPath))))
            {
                continue;
            }

            try
            {
                File.Delete(sidecarPath);
                removed++;
            }
            catch (Exception exception)
            {
                Plugin.DebugConsole.AddWarning($"Enhanced Mod List: couldn't remove the unused file \"{sidecarPath}\" ({exception.Message}).");
            }
        }
        return removed;
    }
}