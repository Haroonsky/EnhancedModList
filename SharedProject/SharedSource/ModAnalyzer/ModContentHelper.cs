using System.Xml.Linq;

namespace EnhancedModList.ModAnalyzer;

public enum FileContentType
{
    Generic,
    SingleRootPrefab,
    ChildrenKeyedByName,
    Text
}

public static class ModContentHelper
{
    //Instead of having to read these files we can simply count them 
    private static readonly HashSet<string> CountOnlyTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Submarine", "Outpost", "OutpostModule", "Wreck", "BeaconStation", "EnemySubmarine",
        "NonPlayerSubmarine", "Other", "ServerExecutable", "BackgroundCreaturePrefabs"
    };

    public static FileContentType GetContentType(string fileType) => fileType.ToLowerInvariant() switch
    {
        "character" => FileContentType.SingleRootPrefab, 
        "uistyle" => FileContentType.ChildrenKeyedByName,
        "text" => FileContentType.Text,
        _ => FileContentType.Generic
    };

    public const string ItemExtensionCollection = "itemextension";

    public static string? GetGameIdentifierForComponent(string fileType, XElement element)
    {
        string? attr(string name) => XmlUtils.GetAttribute(element, name);
        string name = element.Name.LocalName.ToLowerInvariant();

        return fileType.ToLowerInvariant() switch
        {
            // CharacterPrefab.ParseName: the deprecated "name" still wins over "speciesname"
            "character" => attr("name") ?? attr("speciesname"),
            // TalentTree(...) : base(file, element.GetAttributeIdentifier("jobIdentifier", ...))
            "talenttrees" => attr("jobidentifier"),
            // ItemAssemblyPrefab.DetermineIdentifier
            "itemassembly" => attr("identifier") ?? attr("name"),
            // WreckAIConfig.DetermineIdentifier
            "wreckaiconfig" => attr("entity") ?? attr("identifier"),
            // ItemPrefab/StructurePrefab.DetermineIdentifier: "name" is only used for items in the Legacy category
            "item" => attr("identifier") ?? GetLegacyIdentifier(element, "legacyitem_"),
            "structure" => attr("identifier") ?? GetLegacyIdentifier(element, "legacystructure_"),
            // OrderCategoryIcon(...) : base(file, element.GetAttributeIdentifier("category", ""))
            "orders" when name == "ordercategory" => attr("category"),
            // ItemRepairPriority(...) : base(file, element.GetAttributeIdentifier("tag", ...))
            "jobs" when IsRepairPriority(element) => attr("tag"),
            // CPRSettings and DamageOverlayPrefab: one global slot each (PrefabSelector) with no identifier
            "afflictions" when name is "cprsettings" or "damageoverlay" => name,
            // SoundPrefab.DetermineIdentifier: "<element>_<file name>[_<damagesoundtype>][_<type>]"
            "sounds" => attr("identifier") ?? GetSoundIdentifier(element),
            _ => attr("identifier")
        };
    }

    /// <summary>
    /// Which collection (PrefabCollection in the game) an element belongs to.
    /// Usually one per file type but a few file types can provide several collections depending on the element name
    /// </summary>
    public static string GetCollectionForType(string fileType, XElement element)
    {
        string name = element.Name.LocalName.ToLowerInvariant();
        string parent = element.Parent?.Name.LocalName.ToLowerInvariant() ?? "";

        string lowerFileType = fileType.ToLowerInvariant();
        return lowerFileType switch
        {
            "jobs" when IsRepairPriority(element) => "itemrepairpriority",
            "orders" when name == "ordercategory" => "ordercategory",
            "afflictions" when name is "cprsettings" or "damageoverlay" => name,
            // RandomEventsFile: <EventPrefabs>, <EventSprites> and <EventSet> go into three separate collections
            "randomevents" when parent == "eventprefabs" => "eventprefab",
            "randomevents" when parent == "eventsprites" => "eventsprite",
            "randomevents" when name == "eventset" => "eventset",
            // LevelGenerationParametersFile: biomes have their own collection
            "levelgenerationparameters" when parent == "biomes" => "biome",
            // NPCConversationCollection: one collection per language, so vanilla's translations don't collide with each other
            "npcconversations" => $"npcconversations:{(XmlUtils.GetAttribute(element, "language") ?? "English").ToLowerInvariant()}",
            "itemextensions" => ItemExtensionCollection,
            _ => lowerFileType
        };
    }

    public static IReadOnlyList<string> GetClearedCollections(string fileType) => fileType.ToLowerInvariant() switch
    {
        "randomevents" => ["eventprefab", "eventset", "eventsprite"],
        "orders" => ["orders", "ordercategory"],
        "levelgenerationparameters" => ["levelgenerationparameters", "biome"],
        // These loaders don't handle <clear/> (it's either ignored or read as a broken definition)
        "afflictions" or "jobs" or "character" or "text" or "uistyle" or "decals" or "skillsettings"
            or "mapgenerationparameters" or "npcconversations" => [],
        string lowerFileType => [lowerFileType == "itemextensions" ? ItemExtensionCollection : lowerFileType]
    };

    public static string GetDisplayNameForCollection(string fileType, string collection) => collection switch
    {
        "itemrepairpriority" => "Repair priority",
        "ordercategory" => "Order category",
        "cprsettings" => "CPR settings",
        "damageoverlay" => "Damage overlay",
        "eventprefab" => "Event",
        "eventsprite" => "Event sprite",
        "eventset" => "Event set",
        "biome" => "Biome",
        ItemExtensionCollection => "Item extension",
        _ => GetDisplayNameForFile(fileType)
    };

    public static string GetDisplayNameForFile(string fileType) => fileType.ToLowerInvariant() switch
    {
        "item" => "Item",
        "afflictions" => "Affliction",
        "character" => "Creature",
        "talents" => "Talent",
        "talenttrees" => "Talent tree",
        "jobs" => "Job",
        "missions" => "Mission",
        "randomevents" => "Event set",
        "structure" => "Structure",
        "itemassembly" => "Item assembly",
        "locationtypes" => "Location type",
        "factions" => "Faction",
        "corpses" => "Corpse",
        "npcsets" => "NPC set",
        "startitems" => "Start item set",
        "particles" => "Particle",
        "decals" => "Decal",
        "sounds" => "Sound",
        "levelobjectprefabs" => "Level object",
        "levelgenerationparameters" => "Level generation preset",
        "caveparameters" or "cavegenerationparameters" => "Cave preset",
        "outpostconfig" => "Outpost config",
        "ruinconfig" => "Ruin config",
        "wreckaiconfig" => "Wreck AI config",
        "eventmanagersettings" => "Event manager setting",
        "skillsettings" => "Skill settings",
        "npcconversations" => "NPC conversations",
        "npcpersonalitytraits" => "Personality trait",
        "ballastflora" => "Ballast flora",
        "containertags" => "Container tag",
        "disembarkperks" => "Disembark perk",
        "orders" => "Order",
        "uistyle" => "UI style",
        "upgrademodules" => "Upgrade",
        "mapgenerationparameters" => "Map generation preset",
        "tutorials" => "Tutorial",
        "slideshows" => "Slideshow",
        "submarine" => "Submarine",
        "outpost" => "Outpost",
        "outpostmodule" => "Outpost module",
        "wreck" => "Wreck",
        "beaconstation" => "Beacon station",
        "enemysubmarine" => "Enemy submarine",
        "nonplayersubmarine" => "Non-player submarine",
        "backgroundcreatureprefabs" => "Background creature file",
        "serverexecutable" => "Server executable",
        "other" => "Other file",
        _ => fileType
    };

    /// <summary>
    /// Gets the indentifier for a sound prefab.
    /// Edge case since the game dynamically generates these if they don't exist in the file 
    /// </summary>
    private static string? GetSoundIdentifier(XElement element)
    {
        string? stem = GetFileNameFromPath(XmlUtils.GetAttribute(element, "path")) ?? GetFileNameFromPath(XmlUtils.GetAttribute(element, "file"));
        if (stem is null) { return null; }
        string id = $"{element.Name.LocalName}_{stem}";
        if (XmlUtils.GetAttribute(element, "damagesoundtype") is { } damageType) { id += $"_{damageType}"; }
        if (XmlUtils.GetAttribute(element, "type") is { } musicType) { id += $"_{musicType}"; }
        return id;
    }

    public static bool IsSoundExclusive(string fileType, XElement element) => fileType.Equals("sounds", StringComparison.OrdinalIgnoreCase) && element.Name.LocalName.ToLowerInvariant() is "waterambiencein" or "waterambienceout" or "waterambiencemoving" or "startupsound";

    private static string? GetFileNameFromPath(string? path) => string.IsNullOrEmpty(path) ? null : System.IO.Path.GetFileNameWithoutExtension(path.Replace('\\', '/'));

    public static bool IsFileCountOnlyType(string fileType) => CountOnlyTypes.Contains(fileType);

    public static bool IsExtensionType(string fileType) => fileType.Equals("ItemExtensions", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// File types that that barotrauma threats as one global slot (PrefabSelector) instead of a collection keyed by identifier
    /// </summary>
    public static bool IsSingleSlotFile(string fileType) => fileType.ToLowerInvariant() is "skillsettings" or "mapgenerationparameters";

    /// <summary>
    /// File types that ignore an override tag placed around the entire file. Anything inside them is loaded as normal aside from its root element
    /// </summary>
    public static bool IgnoresWholeFileOverride(string fileType) => fileType.ToLowerInvariant() is "jobs" or "levelgenerationparameters";

    /// <summary>
    /// Returns true if this file type requires an identifer for its elements to be valid. Failing to provide an identifier in these will cause the mod to not load. 
    /// </summary>
    public static bool RequiresIdentifier(string fileType, XElement element) => fileType.ToLowerInvariant() switch
    {
        "item" => !element.Name.LocalName.Equals("items", StringComparison.OrdinalIgnoreCase),
        "structure" => element.Name.LocalName.ToLowerInvariant() is not ("prefabs" or "structures"),
        _ => false
    };

    private static bool IsRepairPriority(XElement element) => element.Parent?.Name.LocalName.Equals("ItemRepairPriorities", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// Handles edge cases for legacy items that get a unique identifier if their components don't have one 
    /// </summary>
    private static string? GetLegacyIdentifier(XElement element, string prefix)
    {
        if (XmlUtils.GetAttribute(element, "name") is not { } name) { return null; }

        string category = XmlUtils.GetAttribute(element, "category") ?? "";
        bool isLegacy = category.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Any(category => category.Equals("Legacy", StringComparison.OrdinalIgnoreCase));

        return isLegacy ? prefix + name.Replace(" ", "") : null;
    }

}
