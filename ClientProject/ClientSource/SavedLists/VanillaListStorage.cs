using System.Globalization;
using System.Xml.Linq;
using Barotrauma;
using EnhancedModList.Safety;

namespace EnhancedModList.SavedLists;

/// <summary>
/// A vanilla barotrauma mod list save. It's handled independently so that basic mod list save functionality still works without Enhanced Mod List loaded.
/// </summary>

public sealed class VanillaListStorage(string fileName, string? folder = null, string? sidecarFolder = null) : IModListStorage
{
    public static string SidecarFolder => Path.Combine(ModListSettings.SaveFolder, "ModLists");

    /// <summary>The file name in ModLists</summary>
    public string FileName { get; } = fileName;

    public string Folder => folder ?? ModListPreset.SavePath;

    public string VanillaPath => Path.Combine(Folder, FileName);

    public string SidecarPath => Path.Combine(sidecarFolder ?? SidecarFolder, FileName);

    public bool Exists => File.Exists(VanillaPath);

    /// <summary>The storage the game would use for a list with this name</summary>
    public static VanillaListStorage ForName(string listName) => new(ToolBox.RemoveInvalidFileNameChars($"{listName}.xml"));

    // READING //

    public SavedList? Read()
    {
        if (!Exists || ModListSnapshot.FromPresetFile(VanillaPath) is not { } snapshot)
        {
            return null;
        }
        return new(snapshot, ModListExtras.Load(SidecarPath));
    }

    // WRITING //
    public void Write(SavedList list)
    {
        if (!Barotrauma.IO.Directory.Exists(Folder))
        {
            Barotrauma.IO.Directory.CreateDirectory(Folder, catchUnauthorizedAccessExceptions: false);
        }
        Barotrauma.IO.SafeXML.SaveSafe(ToVanillaXml(list.Snapshot), VanillaPath, throwExceptions: true);

        try
        {
            if (list.Extras.IsEmpty)
            {
                DeleteSidecar();
            }
            else
            {
                list.Extras.Save(SidecarPath);
            }
        }
        catch (Exception)
        {
            Plugin.DebugConsole.AddWarning($"Enhanced Mod List: saved \"{list.Name}\" but couldn't save it's own additional data.");
        }
    }

    public void Delete()
    {
        if (File.Exists(VanillaPath))
        {
            File.Delete(VanillaPath);
        }
        DeleteSidecar();
    }

    private void DeleteSidecar()
    {
        if (File.Exists(SidecarPath))
        {
            File.Delete(SidecarPath);
        }
    }

    // VANILLA FORMAT //

    private static XDocument ToVanillaXml(ModListSnapshot snapshot)
    {
        XElement root = new("mods", new XAttribute("name", snapshot.Name));
        root.Add(ToVanillaElement(snapshot.Core));
        foreach (ModListEntry entry in snapshot.Mods)
        {
            root.Add(ToVanillaElement(entry));
        }
        return new XDocument(root);
    }

    private static XElement ToVanillaElement(ModListEntry entry) => entry.Source switch
    {
        ModListEntrySource.Vanilla => new XElement(nameof(ModListEntrySource.Vanilla)),
        ModListEntrySource.Workshop => new XElement(nameof(ModListEntrySource.Workshop), new XAttribute("name", entry.Name), new XAttribute("id", entry.WorkshopId.ToString(CultureInfo.InvariantCulture))),
        _ => new XElement(nameof(ModListEntrySource.Local), new XAttribute("name", entry.Name))
    };
}