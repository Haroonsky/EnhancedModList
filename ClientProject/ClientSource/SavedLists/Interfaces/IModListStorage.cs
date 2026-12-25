namespace EnhancedModList.SavedLists;

/// <summary>
/// Interface for vanilla mod list save file data
/// </summary>

public interface IModListStorage
{
    bool Exists { get; }

    /// <summary>Reads the list, or null if it doesn't exist or isn't a valid mod list</summary>
    SavedList? Read();

    void Write(SavedList list);

    void Delete();
}