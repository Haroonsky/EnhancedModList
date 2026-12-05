using System.Xml;
using System.Xml.Linq;

namespace EnhancedModList.ModAnalyzer;

public sealed record ScanOptions()
{
    public static readonly ScanOptions Default = new();

    /// <summary>Only scan text files in this language. Null scans all languages.</summary>
    public string? TextLanguage { get; init; } = "English";

    /// <summary>Game folder for resolving paths in ModConfig.xml that don't start with %ModDir%. Null = current directory.</summary>
    public string? GameDirectory { get; init; }

    /// <summary>Count only Lua/C# scripts that load on this operating system (default: the one we're running on).</summary>
    public ScriptPlatform Platform { get; init; } = ScriptScanner.CurrentPlatform;
}

public static class ModScanner
{
    public const string WholeFileIdentifier = "(whole file)";

    // SCAN FUNCTIONS //

    public static PackageScan ScanModPackage(ModPackage package, ScanOptions? options = null)
    {
        options ??= ScanOptions.Default;
        var scan = new PackageScan(package);

        foreach (var file in package.ModFiles)
        {
            try
            {
                ScanPackageFile(scan, file, options);
            }
            catch (Exception e) when (e is IOException or XmlException or UnauthorizedAccessException)
            {
                scan.Warnings.Add($"{Path.GetFileName(file.FullPath)}: {e.Message}");
            }
        }

        try
        {
            scan.Scripts = ScriptScanner.ScanForModScripts(package.Directory, options.GameDirectory, options.Platform);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            scan.Warnings.Add($"Script scan failed: {e.Message}");
        }
        return scan;
    }

    private static void ScanPackageFile(PackageScan scan, ModfileReference file, ScanOptions options)
    {
        string type = file.Type;

        // Barotrauma checks every file in filelist.xml up front and prevents the whole mod from loading if one is missing.
        if (!File.Exists(file.FullPath))
        {
            scan.LoadErrors.Add($"a file is missing ({(scan.Package.Directory is { } directory ? Path.GetRelativePath(directory, file.FullPath) : file.FullPath)})");
            return;
        }

        if (type.Equals("PluginInfo", StringComparison.OrdinalIgnoreCase))
        {
            scan.HasCode = true;
            return;
        }

        if (ModContentHelper.IsFileCountOnlyType(type) || !file.FullPath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
        {
            scan.ComponentFileCounts[type] = scan.ComponentFileCounts.GetValueOrDefault(type) + 1;
            return;
        }

        XDocument doc = XDocument.Load(file.FullPath);
        if (doc.Root is null) { return; }

        int before = scan.ModComponents.Count;
        var ctx = new FileContext(scan, file, options);
        bool rootOverride = XmlUtils.IsOverrideElement(doc.Root);
        bool rootOverrideIgnored = rootOverride && ModContentHelper.IgnoresWholeFileOverride(type);

        switch (ModContentHelper.GetContentType(type))
        {
            case FileContentType.SingleRootPrefab:
                ScanSingleRootComponentFile(ctx, doc.Root);
                break;
            case FileContentType.ChildrenKeyedByName:
                ScanNamedChildrenFile(ctx, doc.Root, ModContentHelper.GetCollectionForType(type, doc.Root));
                break;
            case FileContentType.Text:
                ScanText(ctx, doc.Root);
                break;
            case FileContentType.Generic when rootOverrideIgnored:
                // JobsFile/LevelGenerationParametersFile skip straight to the root's children so everything inside a whole-file <Override> loads as a normal definition
                scan.Warnings.Add($"{Path.GetFileName(file.FullPath)}: an <Override> around the whole file has no effect here, so its content counts as new");
                foreach (var child in doc.Root.Elements()) { ScanGenericFile(ctx, child, overriding: false, depth: 1); }
                break;
            default:
                ScanGenericFile(ctx, doc.Root, overriding: false, depth: 0);
                break;
        }

        if (ModContentHelper.IsSingleSlotFile(type))
        {
            // SkillSettings and MapGenerationParameters fill one global slot causing barotrauma mods without an override to not load
            ctx.AddComponent(doc.Root, ModContentHelper.GetDisplayNameForFile(type), WholeFileIdentifier, rootOverride ? DefinitionType.Override : DefinitionType.Base, type);
        }
        else if (scan.ModComponents.Count == before && rootOverride && !rootOverrideIgnored && ModContentHelper.GetContentType(type) != FileContentType.Text)
        {
            // If the whole file is wrapped in <Override> treat it as overriding the entire type so two mods that replace it show up as conflicting
            ctx.AddComponent(doc.Root, ModContentHelper.GetDisplayNameForFile(type), WholeFileIdentifier, DefinitionType.Override, type);
        }
    }


     private static void ScanGenericFile(FileContext ctx, XElement element, bool overriding, int depth)
    {
        const int MaxDepth = 4;
        string type = ctx.File.Type;
        string name = element.Name.LocalName;

        if (XmlUtils.IsOverrideElement(element))
        {
            foreach (var child in element.Elements()) {
                ScanGenericFile(ctx, child, overriding: true, depth + 1);
            }

            return;
        }

        if (name.Equals("clear", StringComparison.OrdinalIgnoreCase))
        {
            foreach (string collection in ModContentHelper.GetClearedCollections(type))
            {
                ctx.Scan.ClearedCollectionNames[collection] = ModContentHelper.GetDisplayNameForCollection(type, collection);
                if (!ctx.Scan.ClearedCollections.TryGetValue(collection, out var clearingFiles))
                {
                    ctx.Scan.ClearedCollections[collection] = clearingFiles = new(StringComparer.OrdinalIgnoreCase);
                }
                clearingFiles.Add(ctx.File.FullPath);
            }
            return;
        }

        if (ModContentHelper.IsExtensionType(type) && !name.Equals("ItemExtensions", StringComparison.OrdinalIgnoreCase))
        {
            if (ModContentHelper.GetGameIdentifierForComponent(type, element) is not string extId)
            {
                ctx.Scan.LoadErrors.Add($"{Path.GetFileName(ctx.File.FullPath)}: an item extension has no identifier");
                return;
            }
            var targets = XmlUtils.GetAttribute(element, "items") is string items ? items.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [extId];
            var tags = XmlUtils.GetAttribute(element, "tags") is string tagList ? tagList.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];

            ctx.AddComponent(element, ModContentHelper.GetDisplayNameForCollection(type, ModContentHelper.ItemExtensionCollection), extId,overriding ? DefinitionType.Override : DefinitionType.Base, ModContentHelper.ItemExtensionCollection, targets, extensionTags: tags);
            return;
        }

        string? id = ModContentHelper.GetGameIdentifierForComponent(type, element);

        if (id is null && ModContentHelper.RequiresIdentifier(type, element))
        {
            ctx.Scan.LoadErrors.Add($"{Path.GetFileName(ctx.File.FullPath)}: {ModContentHelper.GetDisplayNameForFile(type)} definition without an identifier (<{name}>)");
            return;
        }

        if (id is not null)
        {
            string collection = ModContentHelper.GetCollectionForType(type, element);
            var kind = overriding ? DefinitionType.Override : DefinitionType.Base;

            ctx.AddComponent(element, ModContentHelper.GetDisplayNameForCollection(type, collection), id, kind, collection);

            if (ModContentHelper.IsSoundExclusive(type, element))
            {
                ctx.AddComponent(element, "Sound slot", element.Name.LocalName, kind, "soundslot");
            }
            return; 
        }

        if (depth < MaxDepth && !element.Attributes().Any(a => !a.IsNamespaceDeclaration))
        {
            foreach (var child in element.Elements()) { ScanGenericFile(ctx, child, overriding, depth + 1); }
        }
    }
    
    // FILE TYPES //

    private static void ScanSingleRootComponentFile(FileContext ctx, XElement root)
    {
        bool overriding = XmlUtils.IsOverrideElement(root);

        XElement? main = overriding ? root.Elements().FirstOrDefault() : root;
        if (main is null) { return; }

        string? id = ModContentHelper.GetGameIdentifierForComponent(ctx.File.Type, main);
        if (id is null)
        {
            // CharacterPrefab.CheckSpeciesName logs an error, which makes the game refuse the mod
            ctx.Scan.LoadErrors.Add($"{Path.GetFileName(ctx.File.FullPath)}: the creature has no species name");
            return;
        }

        ctx.AddComponent(main, ModContentHelper.GetDisplayNameForFile(ctx.File.Type), id, overriding ? DefinitionType.Override : DefinitionType.Base, ctx.File.Type);
    }

    private static void ScanNamedChildrenFile(FileContext ctx, XElement root, string collection)
    {
        bool rootOverride = XmlUtils.IsOverrideElement(root);
        IEnumerable<XElement> top = rootOverride ? root.Elements().SelectMany(e => e.Elements()) : root.Elements();
        foreach (var element in top)
        {
            if (XmlUtils.IsOverrideElement(element))
            {
                foreach (var child in element.Elements())
                {
                    ctx.AddComponent(child, collection, child.Name.LocalName, DefinitionType.Override, collection);
                }
                continue;
            }
            ctx.AddComponent(element, collection, element.Name.LocalName, rootOverride ? DefinitionType.Override : DefinitionType.Base, collection);
        }
    }

    private static void ScanText(FileContext ctx, XElement root)
    {
        bool rootOverride = XmlUtils.IsOverrideElement(root);

        // Once again another edge case
        // TextFile reads the language from the outermost element and TextPack treats each of its direct children as a text tag, even when the outermost element is <Override>.
        string language = XmlUtils.GetAttribute(root, "language") ?? "English";

        if (ctx.Options.TextLanguage is { } wanted && !wanted.Equals(language, StringComparison.OrdinalIgnoreCase)) { return; }

        string collection = $"text:{language}";
        string label(XElement e) => language.Equals("English", StringComparison.OrdinalIgnoreCase) ? e.Name.LocalName : $"{language}/{e.Name.LocalName}";

        if (rootOverride && root.Elements().Any(e => e.HasElements && !XmlUtils.IsOverrideElement(e)))
        {
            // e.g. <Override><infotexts>...</infotexts></Override>: the game reads <infotexts> as one text tag so none of the texts inside apply.
            ctx.Scan.Warnings.Add($"{Path.GetFileName(ctx.File.FullPath)}: the texts in this file are ignored by the game (put <Override> inside the root element instead)");
            return;
        }

        foreach (var element in root.Elements())
        {
            if (XmlUtils.IsOverrideElement(element))
            {
                foreach (var child in element.Elements())
                {
                    ctx.AddComponent(child, "Text", label(child), DefinitionType.Override, collection, keyIdentifier: child.Name.LocalName);
                }
            }
            else
            {
                ctx.AddComponent(element, "Text", label(element), rootOverride ? DefinitionType.Override : DefinitionType.Base, collection, keyIdentifier: element.Name.LocalName);
            }
        }
    }

    // HELPERS //

    private sealed class FileContext(PackageScan scan, ModfileReference file, ScanOptions options)
    {
        public PackageScan Scan { get; } = scan;        

        public ModfileReference File { get; } = file;
        
        public ScanOptions Options { get; } = options;

        public void AddComponent(XElement element, string displayCollection, string identifier, DefinitionType kind, string collection, IReadOnlyList<string>? extensionTargets = null, string? keyIdentifier = null, IReadOnlyList<string>? extensionTags = null)
        {
            var key = new ComponentKey(collection, keyIdentifier ?? identifier);
            var component = new ModComponentDefinition(Scan.Package, key, displayCollection, identifier, kind, File.FullPath, File.Conditional)
            {
                VariantOf = XmlUtils.GetAttribute(element, "inherit") ?? XmlUtils.GetAttribute(element, "variantof"),
                ExtensionTargets = extensionTargets ?? Array.Empty<string>(),
                ExtensionTags = extensionTags ?? Array.Empty<string>(),
   
                Tags = collection == ModContentHelper.ItemExtensionCollection || XmlUtils.GetAttribute(element, "tags") is not { } tags ? [] : tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            };

            Scan.ModComponents.Add(component);
        }
    }
}