using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Barotrauma;
using Barotrauma.Steam;
using EnhancedModList.ModList;

namespace EnhancedModList.SavedLists;

/// <summary>
/// Mod type
/// </summary>

public enum ModListEntrySource
{
    Vanilla,
    Local,
    Workshop
}

/// <summary>
/// Represents one mod in a mod list
/// </summary>
public sealed record ModListEntry(ModListEntrySource Source, string Name, ulong WorkshopId)
{
    public ContentPackage? Resolve() => Source switch
    {
        ModListEntrySource.Vanilla => ContentPackageManager.VanillaCorePackage,
        ModListEntrySource.Workshop => ContentPackageManager.WorkshopPackages.FirstOrDefault(package => package.TryExtractSteamWorkshopId(out SteamWorkshopId? workshopId) && workshopId.Value == WorkshopId),
        _ => ContentPackageManager.LocalPackages.Concat(ContentPackageManager.DlcPackages).FirstOrDefault(package => package.NameMatches(Name))
    };

    /// <summary>Describes an installed package the same way the game's ModListPreset.Save does</summary>
    public static ModListEntry FromPackage(ContentPackage package)
    {
        if (package == ContentPackageManager.VanillaCorePackage)
        {
            return new(ModListEntrySource.Vanilla, package.Name, 0);
        }
        if (ContentPackageManager.WorkshopPackages.Contains(package))
        {
            return new(ModListEntrySource.Workshop, package.Name, package.TryExtractSteamWorkshopId(out SteamWorkshopId? workshopId) ? workshopId.Value : 0);
        }
        // Local mods and DLCs are both saved by name
        return new(ModListEntrySource.Local, package.Name, 0);
    }
}

/// <summary>
/// Represents an entire mod list 
/// </summary>

public sealed class ModListSnapshot
{
    public string Name { get; }

    public string? FilePath { get; }

    public ModListEntry Core { get; }
    public IReadOnlyList<ModListEntry> Mods { get; }

    public ModListSnapshot(string name, string? filePath, ModListEntry core, IReadOnlyList<ModListEntry> mods)
    {
        Name = name;
        FilePath = filePath;
        Core = core;
        Mods = mods;
    }

    // CURRENT LIST //

    /// <summary>
    /// The enabled list as it is shown right now, including changes that haven't been applied
    /// </summary>

    public static ModListSnapshot FromMenu(MutableWorkshopMenu menu, string name = "")
    {
        ContentPackage? core = MenuAccess.GetSelectedCore(menu) ?? ContentPackageManager.VanillaCorePackage;
        ModListEntry coreEntry = core is null ? new(ModListEntrySource.Vanilla, "Vanilla", 0) : ModListEntry.FromPackage(core);

        // Separator rows aren't packages, so OfType skips them
        List<ModListEntry> mods = MenuAccess.GetEnabledList(menu).Content.Children.Select(row => row.UserData).OfType<RegularPackage>().Select(package => ModListEntry.FromPackage(package)).ToList();

        return new(name, null, coreEntry, mods);
    }

    /// <summary>
    /// The mods the game has enabled right now, i.e. the last applied list minus anything the game disabled since
    /// </summary>

    public static ModListSnapshot FromEnabledPackages(string name = "")
    {
        ContentPackage? core = ContentPackageManager.EnabledPackages.Core ?? ContentPackageManager.VanillaCorePackage;
        ModListEntry coreEntry = core is null ? new(ModListEntrySource.Vanilla, "Vanilla", 0) : ModListEntry.FromPackage(core);
        List<ModListEntry> mods = ContentPackageManager.EnabledPackages.Regular.Select(package => ModListEntry.FromPackage(package)).ToList();
        return new(name, null, coreEntry, mods);
    }

    // SAVED LISTS //

    /// <summary>
    /// Returns a snapshot from a vanilla Barotrauma modlist file
    /// </summary>
    public static ModListSnapshot? FromPresetFile(string path)
    {
        if (XMLExtensions.TryLoadXml(path)?.Root is not XElement root)
        {
            return null;
        }

        ModListEntry core = new(ModListEntrySource.Vanilla, "Vanilla", 0);
        List<ModListEntry> mods = [];

        foreach (XElement element in root.Elements())
        {
            ModListEntrySource source = Enum.TryParse(element.Name.LocalName, ignoreCase: true, out ModListEntrySource parsedSource) ? parsedSource : ModListEntrySource.Local;
            ModListEntry entry = new(source, element.GetAttributeString("name", ""), element.GetAttributeUInt64("id", 0));

            if (source == ModListEntrySource.Vanilla)
            {
                core = entry;
                continue;
            }
            if ((source == ModListEntrySource.Workshop && entry.WorkshopId == 0) || (source == ModListEntrySource.Local && string.IsNullOrEmpty(entry.Name)))
            {
                continue;
            }

            if (entry.Resolve() is CorePackage)
            {
                core = entry;
                continue;
            }
            mods.Add(entry);
        }

        return new(root.GetAttributeString("name", ""), path, core, mods);
    }

    public static List<ModListSnapshot> LoadAllPresets()
    {
        if (!Barotrauma.IO.Directory.Exists(ModListPreset.SavePath))
        {
            return [];
        }
        return Barotrauma.IO.Directory.GetFiles(ModListPreset.SavePath).Select(path => FromPresetFile(path)).OfType<ModListSnapshot>().ToList();
    }
}
