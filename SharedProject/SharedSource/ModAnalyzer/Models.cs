namespace EnhancedModList.ModAnalyzer;

/// <summary>
/// Contains gathered information about a mod packages contents 
/// </summary>

public sealed class PackageScan(ModPackage package)
{
    public ModPackage Package { get; } = package;

    public List<ModComponentDefinition> ModComponents { get; } = [];

    /// <summary>Collections this mod uses clear on mapped to the files the clears are in unless the file is in an inactive FileGroup.</summary>
    public Dictionary<string, HashSet<string>> ClearedCollections { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, string> ClearedCollectionNames { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Any component types that just need to be counted</summary>
    public Dictionary<string, int> ComponentFileCounts { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Lua/C# scripts if the mod has any</summary>
    public ScriptSummary? Scripts { get; set; }

    /// <summary>True if the mod has a PluginInfo file</summary>
    public bool HasCode { get; set; }

    public List<string> Warnings { get; } = [];

    /// <summary>Problems that make the game refuse to enable the whole mod (missing files, definitions without an identifier, ...).</summary>
    public List<string> LoadErrors { get; } = [];
}

/// <summary>
/// Mod item definition type
/// </summary>

public enum DefinitionType
{
    /// <summary>Defined normally. A second Base definition of the same key fails to load.</summary>
    Base,
    /// <summary>The override from the highest mod in the list wins.</summary>
    Override
}

/// <summary>
/// Contains information about a single component defined by a mod.
/// </summary>

public sealed class ModComponentDefinition(ModPackage package, ComponentKey key, string displayCollection, string displayIdentifier, DefinitionType type, string filePath, bool conditional)
{
    public ModPackage Package { get; } = package;
    
    public ComponentKey Key { get; } = key;

    public string DisplayCollection { get; } = displayCollection;

    public string DisplayIdentifier { get; } = displayIdentifier;

    public DefinitionType Type { get; } = type;

    public string FilePath { get; } = filePath;

    public bool Conditional { get; } = conditional;

    public string? VariantOf { get; init; }

    /// <summary>The element's "tags" attribute (used to find the items an ItemExtension with "tags" applies to).</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>For ItemExtensions: identifiers of the items the extension is added to.</summary>
    public IReadOnlyList<string> ExtensionTargets { get; init; } = [];

    /// <summary>For ItemExtensions: the extension is also added to every item with one of these tags.</summary>
    public IReadOnlyList<string> ExtensionTags { get; init; } = [];

    /// <summary>
    /// ItemExtensions are keyed by their own identifier like any other definition (two with the same identifier
    /// collide or override each other), and extensions with different identifiers stack.
    /// </summary>
    public bool IsExtension => Key.Collection == ModContentHelper.ItemExtensionCollection;
}

/// <summary>
/// Identifier for a single mod component
/// </summary>

public sealed record ComponentKey(string Collection, string Identifier)
{
    public string Collection { get; } = Collection.ToLowerInvariant();

    public string Identifier { get; } = Identifier.ToLowerInvariant();
}

/// <summary>
/// Contains information about a single mods source map and content.
/// </summary>

public sealed class ModPackage(string fileKey, string packageName, bool isCorePackage, IReadOnlyList<ModfileReference> modFiles)
{
    public string FileKey { get; } = fileKey;

    public string Name { get; } = packageName;

    public bool IsCorePackage { get; } = isCorePackage;

    public IReadOnlyList<ModfileReference> ModFiles { get; } = modFiles; 

    public string ContentHash { get; init; } = "";

    public string? Directory { get; init; }

    public string? WorkshopId { get; init; }

    /// <summary>Other names dependencies can refer to this mod by (filelist "altnames").</summary>
    public IReadOnlyList<string> AltNames { get; init; } = [];

    /// <summary> Steam app id of a dlc package to resolve mods that depend on dlc content like home & harbor </summary>
    public string? SteamAppId { get; init; }

    /// <summary>Mod dependencies as introduced in the plugin/home&harbor patch</summary>
    public IReadOnlyList<ModDependency> Dependencies { get; init; } = [];

    public object? Tag { get; init; }

    public bool DefinesGameVersion;
}

/// <summary>
/// Where a mod wants to be in the list relative to one of its dependencies
/// </summary>

public enum DependencyOrder
{
    None,
    Below,
    Above
}

/// <summary>
/// A single mod dependency from a mods filelist.xml matched by name, Workshop id or DLC app id
/// </summary>

public sealed class ModDependency
{
    public string? Identifier { get; init; }

    public IReadOnlyList<string> Names { get; init; } = [];

    public IReadOnlyList<string> WorkshopIds { get; init; } = [];

    public IReadOnlyList<string> SteamAppIds { get; init; } = [];

    //Optional dependencies don't stop the mod from loading when they're missing
    public bool IsOptional { get; init; }

    public DependencyOrder Order { get; init; }

    public bool Matches(ModPackage package)
        => (package.SteamAppId is { } appId && SteamAppIds.Contains(appId))
        || Names.Any(name => name.Equals(package.Name, StringComparison.OrdinalIgnoreCase) || package.AltNames.Contains(name, StringComparer.OrdinalIgnoreCase))
        || (package.WorkshopId is { } workshopId && WorkshopIds.Contains(workshopId));

    /// <summary>Text for the tooltip</summary>
    public string DisplayName => Names.FirstOrDefault() ?? (WorkshopIds.FirstOrDefault() is { } id ? $"Workshop item {id}" : null) ?? (SteamAppIds.Count > 0 ? "a DLC" : "an unknown mod");
}

public sealed class FileConditional(IReadOnlyList<string> dependencyIdentifiers, bool requireAll)
{
    /// <summary>Dependency identifiers.</summary>
    public IReadOnlyList<string> DependencyIdentifiers { get; } = dependencyIdentifiers;

    /// <summary>True for And, false for the default Or.</summary>
    public bool RequireAll { get; } = requireAll;

    public bool Matches(IReadOnlySet<string> presentIdentifiers)
    {
        foreach (string entry in DependencyIdentifiers)
        {
            string identifier = entry;
            bool negate = false;
            int space = entry.IndexOf(' ');
            if (space >= 0 && entry[..space].ToLowerInvariant() is "ne" or "neq" or "notequals" or "!" or "!e" or "!eq" or "!equals")
            {
                identifier = entry[(space + 1)..].Trim();
                negate = true;
            }

            bool condition = presentIdentifiers.Contains(identifier) ^ negate;
            if (RequireAll && !condition) { return false; }
            if (!RequireAll && condition) { return true; }
        }
        return RequireAll;
    }
}

/// <summary>
/// Reference to a single mods component source xml file
/// </summary>

public sealed record ModfileReference(string Type, string FullPath, bool Conditional = false)
{
    public IReadOnlyList<FileConditional> Conditionals { get; init; } = [];
}


