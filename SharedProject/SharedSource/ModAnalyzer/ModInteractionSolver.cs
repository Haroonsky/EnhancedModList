namespace EnhancedModList.ModAnalyzer;

/// <summary>
/// How one identifier resolves for a given load order
/// </summary>

public sealed class KeyResolution(ComponentKey key)
{
    public ComponentKey Key { get; } = key;
    public List<(ModComponentDefinition Def, int Index)> Entries { get; } = [];

    public List<(ModComponentDefinition Def, int Index)> RefusedEntries { get; } = [];

    /// <summary>The definition the game ends up using, before clear is applied. Null for merged texts.</summary>
    public ModComponentDefinition? Winner { get; internal set; }

    /// <summary>Set if the winner is hidden by a clear in a mod lower in the list.</summary>
    public ModPackage? ClearedBy { get; internal set; }

    /// <summary>
    /// True for texts defined by several mods without Override
    /// </summary>
    public bool IsMerged { get; internal set; }

    public IEnumerable<ModPackage> Mods => Entries.Select(entry => entry.Def.Package).Distinct();
}

/// <summary>
/// Bit flags describing how two mods relate,from the point of view of the first one
/// </summary>

[Flags]
public enum ModRelation
{
    None = 0,
    /// <summary>The first mods content replaces some of the second mods content</summary>
    Overwrites = 1,
    /// <summary>Some of the first mods content is replaced by the second mod</summary>
    OverwrittenBy = 2,
    /// <summary>Both define the same thing without Override so the game refuses to enable one of them.</summary>
    HardConflict = 4,
    /// <summary>The first mods clear removes content from the second one.</summary>
    Removes = 8,
    /// <summary>The second mods clear removes content from the first one</summary>
    RemovedBy = 16,
    /// <summary>The first mod extends or makes variants of content owned by the second</summary>
    BuildsOn = 32,
    /// <summary>The second mod extends or makes variants of content owned by the first</summary>
    BuiltOnBy = 64
}

/// <summary>
/// Represents a base definition causing a mod to fail to load
/// </summary>
public sealed record Collision(ModComponentDefinition Definition, ModComponentDefinition Existing);

/// <summary>
/// What one mod does given the current load order
/// </summary>

public sealed class ModReport(PackageScan scan, int index)
{
    public PackageScan Scan { get; } = scan;

    public ModPackage Package => Scan.Package;

    /// <summary>Position in the load order</summary>
    public int Index { get; } = index;

    /// <summary>
    /// True if the game refuses to enable this mod for one reason or another like an inccorrect filelist.xml
    /// </summary>
    public bool IsRefused { get; internal set; }

    /// <summary>One of this mod's definitions collides with content that was already loaded and isn't wrapped in &lt;Override&gt;.</summary>
    public Collision? RefusedBecause { get; internal set; }

    /// <summary>Required dependencies that aren't enabled</summary>
    public List<ModDependency> MissingDependencies { get; } = [];

    /// <summary>
    /// Set when we originally expected the mod to fail loading but the game managed to loag it anyways
    /// This is used to display a small icon to the user in the mod list so they can report any issues with the mod
    /// </summary>
    public string? UnexpectedlyLoaded { get; internal set; }

    /// <summary>Other mods the game refuses to enable because they collide with this mods content</summary>
    public Dictionary<ModPackage, List<ModComponentDefinition>> Blocks { get; } = [];

    /// <summary>New content nobody else defines grouped by display collection.</summary>
    public Dictionary<string, List<string>> Adds { get; } = [];

    /// <summary>File types this mod replaces wholesale (SkillSettings file etc) that nobody else touches</summary>
    public List<string> WholeFileOverrides { get; } = [];

    /// <summary>Other mod (or vanilla) -> keys where this mods content wins</summary>
    public Dictionary<ModPackage, List<ModComponentDefinition>> WinsOver { get; } = [];

    /// <summary>Other mod -> keys where the other mods content wins over this one</summary>
    public Dictionary<ModPackage, List<ModComponentDefinition>> LosesTo { get; } = [];

    /// <summary>Other mod -> keys this mod's clear/ hides.</summary>
    public Dictionary<ModPackage, List<ModComponentDefinition>> Removes { get; } = [];

    /// <summary>Other mod -> keys of this mod that the other mods clear hides.</summary>
    public Dictionary<ModPackage, List<ModComponentDefinition>> RemovedBy { get; } = [];

    /// <summary>Other mod -> text tags both define without Override (Edge case since the game keeps both for text).</summary>
    public Dictionary<ModPackage, List<ModComponentDefinition>> SharesText { get; } = [];

    /// <summary>Other mod -> items this mod adds ItemExtensions to</summary>
    public Dictionary<ModPackage, List<string>> Extends { get; } = [];

    /// <summary>Other mod -> prefabs this mod makes variants of</summary>
    public Dictionary<ModPackage, List<string>> VariantsOf { get; } = [];

    /// <summary>Other mod -> this mods items it adds ItemExtensions to</summary>
    public Dictionary<ModPackage, List<string>> ExtendedBy { get; } = [];

    /// <summary>Other mod -> this mods prefabs it makes variants of</summary>
    public Dictionary<ModPackage, List<string>> VariantsMadeBy { get; } = [];

    /// <summary>Items/parents this mod refers to that nothing in the load order defines</summary>
    public List<string> MissingReferences { get; } = [];

    /// <summary>True if Lua For Barotrauma is enabled and loads so this mod's scripts can run</summary>
    public bool ScriptRuntimeEnabled { get; internal set; }

    /// <summary>True if this mod is Lua For Barotrauma itself</summary>
    public bool IsScriptRuntime { get; internal set; }

    /// <summary>
    /// This mod's order rules (order="Above"/"Below" on a dependency) whose other mod is in the list, and where this mod wants to be relative to it.
    /// Only filled when auto ordering is on, since the game ignores the rules otherwise
    /// </summary>
    public List<(ModPackage Other, DependencyOrder Order)> OrderRules { get; } = [];

    /// <summary>The other mods whose order rules form a loop with this one, so auto ordering can't sort the list. Only filled when auto ordering is on</summary>
    public List<ModPackage> OrderCycle { get; } = [];

    public bool HasAnyOverlapWithMods => !Package.IsCorePackage && (IsRefused || UnexpectedlyLoaded is not null || Blocks.Count > 0 || WinsOver.Keys.Any(mod => !mod.IsCorePackage) || LosesTo.Count > 0 || Removes.Keys.Any(mod => !mod.IsCorePackage) || RemovedBy.Count > 0);
}

public sealed class ModInteractionSolver
{
    /// <summary>Workshop id of Lua For Barotrauma (LuaCsForBarotrauma) from its filelist.xml.</summary>
    public const string LuaCsWorkshopId = "2559634234";

    private readonly Dictionary<ModPackage, ModReport> reports = [];
    private readonly Dictionary<(ModPackage, ModPackage), ModRelation> relations = [];
    private readonly Dictionary<ModPackage, HashSet<string>> inactiveFiles = [];
    private readonly List<PackageScan> loaded = [];
    private readonly IReadOnlyCollection<ModPackage> knownLoaded;

    public IReadOnlyList<PackageScan> Order { get; }

    public bool AutoOrderFailed { get; }

    /// <summary>Groups of mods whose order rules form a loop, each in list order. Empty unless auto ordering failed</summary>
    public IReadOnlyList<IReadOnlyList<ModPackage>> OrderCycles { get; } = [];

    public Dictionary<ComponentKey, KeyResolution> Keys { get; } = [];

    public IReadOnlyDictionary<ModPackage, ModReport> Reports => reports;

    public ModInteractionSolver(IReadOnlyList<PackageScan> order, IReadOnlyCollection<ModPackage>? knownLoaded = null, bool autoOrder = true)
    {
        this.knownLoaded = knownLoaded ?? [];

        var regular = order.Skip(1).ToList();
        var orderEdges = autoOrder ? GetOrderEdges(regular) : new HashSet<(PackageScan Upper, PackageScan Lower)>();
        if (autoOrder)
        {
            if (TrySortByDependencies(regular, [.. orderEdges], out var sorted))
            {
                regular = sorted;
            }
            else {
                AutoOrderFailed = true;
                OrderCycles = FindOrderCycles(regular, orderEdges);
            }
        }
        Order = order.Take(1).Concat(regular).ToList();

        for (int i = 0; i < Order.Count; i++)
        {
            reports[Order[i].Package] = new ModReport(Order[i], i);
        }

        if (autoOrder) { AddOrderRules(); }

        CheckDependencies();
        SimulateLoading();

        bool runtime = loaded.Any(scan => IsScriptRuntime(scan.Package));
        foreach (var report in reports.Values)
        {
            report.ScriptRuntimeEnabled = runtime;
            report.IsScriptRuntime = IsScriptRuntime(report.Package);
        }

        CollectEntries();
        ResolveKeys();
        ApplyClears();
        Classify();
        ResolveReferences();
    }

    public ModReport? GetReportForPackage(ModPackage package) => reports.GetValueOrDefault(package);

    public ModRelation GetRelationBetween(ModPackage a, ModPackage b) => relations.GetValueOrDefault((a, b));

    /// <summary>
    /// Returns True if the mod is Lua For Barotrauma, checks via Workshop id and by name to include local copies
    /// </summary>
    public static bool IsScriptRuntime(ModPackage package)
    {
        if (package.WorkshopId == LuaCsWorkshopId) { return true; }
        string name = new string(package.Name.Where(char.IsLetter).ToArray()).ToLowerInvariant();
        return name.Contains("luacs") || (name.Contains("lua") && name.Contains("barotrauma"));
    }

    /// <summary>
    /// Mirror of Barotraumas internal ToolBox.TryTopologicalSort for resolving mod load orders
    /// </summary>
    private static bool TrySortByDependencies(List<PackageScan> regular, HashSet<(PackageScan Upper, PackageScan Lower)> edges, out List<PackageScan> sorted)
    {
        sorted = [];
        var available = regular.Where(node => edges.All(edge => edge.Lower != node)).ToList();
        while (available.Count > 0)
        {
            // Take the first node in the original order
            var current = available[0];
            available.RemoveAt(0);
            sorted.Add(current);

            foreach (var edge in edges.Where(edge => edge.Upper == current).ToList())
            {
                edges.Remove(edge);
                var next = edge.Lower;
                if (edges.Any(other => other.Lower == next) || sorted.Contains(next) || available.Contains(next)) { continue; }

                int originalIndex = regular.IndexOf(next);
                int position = available.FindIndex(node => regular.IndexOf(node) > originalIndex);
                if (position >= 0) { available.Insert(position, next); }
                else { available.Add(next); }
            }
        }

        // Desired load order causes a cycle
        return edges.Count == 0;
    }

    /// <summary>Which mod each order rule wants higher in the list, the same pairs the game sorts by</summary>
    private static HashSet<(PackageScan Upper, PackageScan Lower)> GetOrderEdges(List<PackageScan> regular)
    {
        var edges = new HashSet<(PackageScan Upper, PackageScan Lower)>();
        foreach (var scan in regular)
        {
            foreach (var dependency in scan.Package.Dependencies)
            {
                if (FindOrderTarget(regular, scan, dependency) is not { } target) { continue; }
                if (dependency.Order == DependencyOrder.Below) { edges.Add((target, scan)); }
                if (dependency.Order == DependencyOrder.Above) { edges.Add((scan, target)); }
            }
        }
        return edges;
    }

    /// <summary>The mod in the list an order rule refers to, or null if it isn't in the list or the rule has no order</summary>
    private static PackageScan? FindOrderTarget(List<PackageScan> regular, PackageScan scan, ModDependency dependency)
    {
        if (dependency.Order == DependencyOrder.None) { return null; }
        var target = regular.FirstOrDefault(other => dependency.Matches(other.Package));
        return target == scan ? null : target;
    }

    private void AddOrderRules()
    {
        var regular = Order.Skip(1).ToList();
        foreach (var scan in regular)
        {
            var rules = reports[scan.Package].OrderRules;
            foreach (var dependency in scan.Package.Dependencies)
            {
                if (FindOrderTarget(regular, scan, dependency) is { } target && !rules.Contains((target.Package, dependency.Order)))
                {
                    rules.Add((target.Package, dependency.Order));
                }
            }
        }

        foreach (var cycle in OrderCycles)
        {
            foreach (var package in cycle) { reports[package].OrderCycle.AddRange(cycle.Where(other => other != package)); }
        }
    }

    /// <summary>
    /// The groups of mods whose rules lead back to themselves (strongly connected components with more than one mod).
    /// Mods that are only stuck below a loop aren't part of it, so they aren't marked
    /// </summary>
    private static List<IReadOnlyList<ModPackage>> FindOrderCycles(List<PackageScan> regular, HashSet<(PackageScan Upper, PackageScan Lower)> edges)
    {
        var next = regular.ToDictionary(scan => scan, _ => new List<PackageScan>());
        foreach (var (upper, lower) in edges) { next[upper].Add(lower); }

        // Tarjan's algorithm
        var indices = new Dictionary<PackageScan, int>();
        var lowLinks = new Dictionary<PackageScan, int>();
        var stack = new Stack<PackageScan>();
        var onStack = new HashSet<PackageScan>();
        var components = new List<List<PackageScan>>();

        void Visit(PackageScan scan)
        {
            indices[scan] = lowLinks[scan] = indices.Count;
            stack.Push(scan);
            onStack.Add(scan);

            foreach (var other in next[scan])
            {
                if (!indices.ContainsKey(other))
                {
                    Visit(other);
                    lowLinks[scan] = Math.Min(lowLinks[scan], lowLinks[other]);
                }
                else if (onStack.Contains(other))
                {
                    lowLinks[scan] = Math.Min(lowLinks[scan], indices[other]);
                }
            }

            if (lowLinks[scan] != indices[scan]) { return; }

            var component = new List<PackageScan>();
            PackageScan member;
            do
            {
                member = stack.Pop();
                onStack.Remove(member);
                component.Add(member);
            }
            while (member != scan);
            components.Add(component);
        }

        foreach (var scan in regular)
        {
            if (!indices.ContainsKey(scan)) { Visit(scan); }
        }

        return components
            .Where(component => component.Count > 1)
            .Select(component => (IReadOnlyList<ModPackage>)component.OrderBy(regular.IndexOf).Select(scan => scan.Package).ToList())
            .OrderBy(cycle => regular.FindIndex(scan => scan.Package == cycle[0]))
            .ToList();
    }

    private void CheckDependencies()
    {
        var regularPackages = Order.Skip(1).Select(scan => scan.Package).ToList();

        foreach (var scan in Order)
        {
            var presentIdentifiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var dependency in scan.Package.Dependencies)
            {
                if (regularPackages.Any(dependency.Matches))
                {
                    if (dependency.Identifier is { } identifier) { presentIdentifiers.Add(identifier); }
                }
                else if (!dependency.IsOptional)
                {
                    reports[scan.Package].MissingDependencies.Add(dependency);
                }
            }

            inactiveFiles[scan.Package] = scan.Package.ModFiles
                .Where(file => !file.Conditionals.All(conditional => conditional.Matches(presentIdentifiers)))
                .Select(file => file.FullPath)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void SimulateLoading()
    {
        var loadedBase = new Dictionary<ComponentKey, ModComponentDefinition>();
        var loadedAny = new Dictionary<ComponentKey, ModComponentDefinition>();

        // Core first, then regular mods from the bottom of the list up.
        var loadSequence = Order.Take(1).Concat(Order.Skip(1).Reverse());

        foreach (var scan in loadSequence)
        {
            var report = reports[scan.Package];
            // A mod with missing dependencies or broken files is refused before it loads anything so it can't cause conflicts
            Collision? collision = report.MissingDependencies.Count > 0 || scan.LoadErrors.Count > 0 ? null : FindCollision(scan, loadedBase, loadedAny);
            bool refused = report.MissingDependencies.Count > 0 || scan.LoadErrors.Count > 0 || collision is not null;

            if (refused && (scan.Package.IsCorePackage || knownLoaded.Contains(scan.Package)))
            {
                // Report a load mismatch and why 
                report.UnexpectedlyLoaded = collision is not null ? $"{collision.Definition.DisplayCollection} \"{collision.Definition.DisplayIdentifier}\" looked like a duplicate" : report.MissingDependencies.Count > 0 ? "a required dependency looked missing" : scan.LoadErrors[0];
                refused = false;
            }

            if (refused)
            {
                report.IsRefused = true;
                report.RefusedBecause = collision;

                if (collision is not null && collision.Existing.Package != scan.Package)
                {
                    var blocker = collision.Existing.Package;
                    AddToBucket(reports[blocker].Blocks, scan.Package, collision.Existing);
                    Relate(scan.Package, blocker, ModRelation.HardConflict);
                    Relate(blocker, scan.Package, ModRelation.HardConflict);
                }
                continue; // the game unloads the whole mod
            }

            loaded.Add(scan);
            foreach (var definition in GetActiveComponents(scan))
            {
                loadedAny.TryAdd(definition.Key, definition);
                if (definition.Type == DefinitionType.Base) { loadedBase.TryAdd(definition.Key, definition); }
            }
        }
    }

    private Collision? FindCollision(PackageScan scan, Dictionary<ComponentKey, ModComponentDefinition> loadedBase, Dictionary<ComponentKey, ModComponentDefinition> loadedAny)
    {
        var ownBase = new Dictionary<ComponentKey, ModComponentDefinition>();

        foreach (var definition in GetActiveComponents(scan))
        {
            if (definition.Type != DefinitionType.Base || IsText(definition.Key)) { continue; }

            if (ownBase.TryGetValue(definition.Key, out var ownExisting)) { return new Collision(definition, ownExisting); }

            if (loadedBase.TryGetValue(definition.Key, out var existing) ||
                (definition.Key.Collection == "afflictions" && loadedAny.TryGetValue(definition.Key, out existing)))
            {
                return new Collision(definition, existing);
            }
            ownBase[definition.Key] = definition;
        }
        return null;
    }

    private void CollectEntries()
    {
        var loadedPackages = loaded.Select(scan => scan.Package).ToHashSet();

        for (int i = 0; i < Order.Count; i++)
        {
            bool isLoaded = loadedPackages.Contains(Order[i].Package);
            foreach (var definition in GetActiveComponents(Order[i]))
            {
                if (!Keys.TryGetValue(definition.Key, out var resolution))
                {
                    Keys[definition.Key] = resolution = new KeyResolution(definition.Key);
                }
                (isLoaded ? resolution.Entries : resolution.RefusedEntries).Add((definition, i));
            }
        }
    }

    private void ResolveKeys()
    {
        foreach (var resolution in Keys.Values)
        {
            if (resolution.Entries.Count == 0) { continue; }

            // Overrides in a FileGroup take priority in the same mod (PrefabSelector.SortInternal)
            var firstOverride = resolution.Entries
                .Where(entry => entry.Def.Type == DefinitionType.Override)
                .OrderBy(entry => entry.Index)
                .ThenByDescending(entry => entry.Def.Conditional)
                .Select(entry => entry.Def)
                .FirstOrDefault();

            if (firstOverride is not null)
            {
                resolution.Winner = firstOverride;
            }
            else if (IsText(resolution.Key) && resolution.Mods.Count() > 1)
            {
                resolution.IsMerged = true;
            }
            else
            {
                // After the load simulation theres at most one base definition (excluding text).
                resolution.Winner = resolution.Entries.OrderBy(entry => entry.Index).First().Def;
            }
        }
    }

    private void ApplyClears()
    {
        // For each collection the clearing mod lowest in the list is the one that counts
        var lowestClear = new Dictionary<string, (ModPackage Package, int Index)>(StringComparer.OrdinalIgnoreCase);
        foreach (var scan in loaded)
        {
            int index = reports[scan.Package].Index;
            foreach (var (collection, clearingFiles) in scan.ClearedCollections)
            {
                // A clear only counts if one of the files it's in actually loads
                if (clearingFiles.All(inactiveFiles[scan.Package].Contains)) { continue; }

                if (!lowestClear.TryGetValue(collection, out var current) || index > current.Index)
                {
                    lowestClear[collection] = (scan.Package, index);
                }
            }
        }
        if (lowestClear.Count == 0) { return; }

        foreach (var resolution in Keys.Values)
        {
            if (resolution.Winner is not { } winner) { continue; }
            if (!lowestClear.TryGetValue(resolution.Key.Collection, out var clear)) { continue; }

            if (reports[winner.Package].Index < clear.Index)
            {
                resolution.ClearedBy = clear.Package;
            }
        }
    }

    private void Classify()
    {
        foreach (var resolution in Keys.Values)
        {
            if (resolution.IsMerged)
            {
                var mods = resolution.Mods.ToList();
                foreach (var mod in mods)
                {
                    var definition = resolution.Entries.First(entry => entry.Def.Package == mod).Def;
                    foreach (var other in mods.Where(other => other != mod)) { AddToBucket(reports[mod].SharesText, other, definition); }
                }
                continue;
            }

            if (resolution.Winner is not { } winner) { continue; }
            var winnerPackage = winner.Package;

            if (resolution.ClearedBy is { } clearer)
            {
                foreach (var mod in resolution.Mods.Where(mod => mod != clearer))
                {
                    var definition = resolution.Entries.First(entry => entry.Def.Package == mod).Def;
                    AddToBucket(reports[clearer].Removes, mod, definition);
                    AddToBucket(reports[mod].RemovedBy, clearer, definition);
                    Relate(clearer, mod, ModRelation.Removes);
                    Relate(mod, clearer, ModRelation.RemovedBy);
                }
                continue;
            }

            var otherMods = resolution.Mods.Where(mod => mod != winnerPackage).ToList();
            if (otherMods.Count == 0)
            {
                if (winnerPackage.IsCorePackage || winner.IsExtension) { continue; }

                if (winner.DisplayIdentifier == ModScanner.WholeFileIdentifier)
                {
                    reports[winnerPackage].WholeFileOverrides.Add(winner.DisplayCollection);
                }
                else
                {
                    var adds = reports[winnerPackage].Adds;
                    if (!adds.TryGetValue(winner.DisplayCollection, out var list))
                    {
                        adds[winner.DisplayCollection] = list = [];
                    }
                    list.Add(winner.DisplayIdentifier);
                }
                continue;
            }

            foreach (var other in otherMods)
            {
                var otherDefinition = resolution.Entries.First(entry => entry.Def.Package == other).Def;
                AddToBucket(reports[winnerPackage].WinsOver, other, winner);
                AddToBucket(reports[other].LosesTo, winnerPackage, otherDefinition);
                Relate(winnerPackage, other, ModRelation.Overwrites);
                Relate(other, winnerPackage, ModRelation.OverwrittenBy);
            }
        }
    }

    private void ResolveReferences()
    {
        var itemsByTag = GetItemsByTag();

        foreach (var scan in loaded)
        {
            var report = reports[scan.Package];
            foreach (var definition in GetActiveComponents(scan))
            {
                // Only the version of an extension or variant that wins does anything
                var resolution = Keys[definition.Key];
                if (resolution.Winner != definition || resolution.ClearedBy is not null) { continue; }

                if (definition.IsExtension)
                {
                    foreach (string target in definition.ExtensionTargets)
                    {
                       NoteReference(report, new ComponentKey("item", target), target, report.Extends, owner => owner.ExtendedBy);
                    }
                    // ItemExtensionPrefab.Tags: also applied to every item with one of these tags. No match isn't an error.
                    foreach (string tag in definition.ExtensionTags)
                    {
                        if (!itemsByTag.TryGetValue(tag, out var items)) { continue; }
                        foreach (var item in items) { NoteReference(report, item.Key, item.DisplayIdentifier, report.Extends, owner => owner.ExtendedBy); }
                    }
                }
                else if (definition.VariantOf is { } parent)
                {
                    NoteReference(report, new ComponentKey(definition.Key.Collection, parent), definition.DisplayIdentifier, report.VariantsOf, owner => owner.VariantsMadeBy);
                }
            }
        }
    }

      private void NoteReference(ModReport report, ComponentKey target, string label, Dictionary<ModPackage, List<string>> bucket, Func<ModReport, Dictionary<ModPackage, List<string>>> ownerBucket)
    {
        if (!Keys.TryGetValue(target, out var resolution) || resolution.Winner is null || resolution.ClearedBy is not null)
        {
            report.MissingReferences.Add($"{target.Identifier} ({target.Collection})");
            return;
        }

        var owner = resolution.Winner.Package;
        if (owner == report.Package) { return; }

        if (!bucket.TryGetValue(owner, out var list)) { bucket[owner] = list = []; }
        if (!list.Contains(label)) { list.Add(label); }

        var ownerReportBucket = ownerBucket(reports[owner]);
        if (!ownerReportBucket.TryGetValue(report.Package, out var ownerList)) { ownerReportBucket[report.Package] = ownerList = []; }
        if (!ownerList.Contains(resolution.Winner.DisplayIdentifier)) { ownerList.Add(resolution.Winner.DisplayIdentifier); }

        Relate(report.Package, owner, ModRelation.BuildsOn);
        Relate(owner, report.Package, ModRelation.BuiltOnBy);
    }

    private Dictionary<string, List<ModComponentDefinition>> GetItemsByTag()
    {
        var itemsByTag = new Dictionary<string, List<ModComponentDefinition>>(StringComparer.OrdinalIgnoreCase);
        foreach (var resolution in Keys.Values)
        {
            if (resolution.Key.Collection != "item" || resolution.Winner is not { } item || resolution.ClearedBy is not null) { continue; }

            foreach (string tag in GetItemTags(item))
            {
                if (!itemsByTag.TryGetValue(tag, out var items)) { itemsByTag[tag] = items = []; }
                items.Add(item);
            }
        }
        return itemsByTag;
    }

    //TODO: Should probably be moved to GetItemsByTag
    private IReadOnlyList<string> GetItemTags(ModComponentDefinition item)
    {
        // Follow the variant chain up to the first item that sets "tags"
        for (int depth = 0; depth < 16; depth++)
        {
            if (item.Tags.Count > 0 || item.VariantOf is not { } parent) { return item.Tags; }
            if (!Keys.TryGetValue(new ComponentKey("item", parent), out var resolution) || resolution.Winner is not { } parentItem) { return []; }
            item = parentItem;
        }
        return [];
    }

    // HELPERS //

    private IEnumerable<ModComponentDefinition> GetActiveComponents(PackageScan scan)
    {
        var inactive = inactiveFiles[scan.Package];
        return inactive.Count == 0 ? scan.ModComponents : scan.ModComponents.Where(definition => !inactive.Contains(definition.FilePath));
    }
    
    private static bool IsText(ComponentKey key) => key.Collection.StartsWith("text:", StringComparison.Ordinal);

    private void Relate(ModPackage a, ModPackage b, ModRelation flag) => relations[(a, b)] = relations.GetValueOrDefault((a, b)) | flag;

    private static void AddToBucket<T>(Dictionary<ModPackage, List<T>> bucket, ModPackage package, T value)
    {
        if (!bucket.TryGetValue(package, out var list)) { bucket[package] = list = []; }
        list.Add(value);
    }
}
