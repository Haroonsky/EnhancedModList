using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Barotrauma;
using Barotrauma.Steam;

namespace EnhancedModList.SavedLists;

/// <summary>
/// Stores what would change if a new mod list replaced the current one
/// </summary>

public sealed class ModListComparison
{
    /// <summary>Installed mods in the snapshot that aren't enabled right now</summary>
    public IReadOnlyList<ContentPackage> ToEnable { get; }

    /// <summary>Enabled mods that the snapshot doesn't contain</summary>
    public IReadOnlyList<ContentPackage> ToDisable { get; }

    /// <summary>Mods in the snapshot that aren't installed</summary>
    public IReadOnlyList<ModListEntry> Missing { get; }

    /// <summary>The snapshot's core package if it isn't installed</summary>
    public ModListEntry? MissingCore { get; }

    /// <summary>The snapshot's core package if it doesn't match the currently selected one</summary>
    public bool CoreChanged { get; }

    /// <summary>Both mod lists contain the same mods but are ordered differently</summary>
    public bool OrderChanged { get; }

    /// <summary>Loading the snapshot would change nothing</summary>
    public bool IsIdentical => ToEnable.Count == 0 && ToDisable.Count == 0 && Missing.Count == 0 && MissingCore is null && !CoreChanged && !OrderChanged;

    private ModListComparison(IReadOnlyList<ContentPackage> toEnable, IReadOnlyList<ContentPackage> toDisable, IReadOnlyList<ModListEntry> missing, ModListEntry? missingCore, bool coreChanged, bool orderChanged)
    {
        ToEnable = toEnable;
        ToDisable = toDisable;
        Missing = missing;
        MissingCore = missingCore;
        CoreChanged = coreChanged;
        OrderChanged = orderChanged;
    }

    public static ModListComparison Compare(ModListSnapshot target, ModListSnapshot current)
    {
        List<ModListEntry> missing = [];
        List<ContentPackage> targetPackages = [];
        foreach (ModListEntry entry in target.Mods)
        {
            if (entry.Resolve() is ContentPackage package)
            {
                targetPackages.Add(package);
            }
            else
            {
                missing.Add(entry);
            }
        }
        List<ContentPackage> currentPackages = current.Mods.Select(entry => entry.Resolve()).OfType<ContentPackage>().ToList();

        HashSet<ContentPackage> targetSet = [.. targetPackages];
        HashSet<ContentPackage> currentSet = [.. currentPackages];

        List<ContentPackage> toEnable = targetPackages.Where(package => !currentSet.Contains(package)).ToList();
        List<ContentPackage> toDisable = currentPackages.Where(package => !targetSet.Contains(package)).ToList();

        bool orderChanged = !targetPackages.Where(package => currentSet.Contains(package)).SequenceEqual(currentPackages.Where(package => targetSet.Contains(package)));

        ContentPackage? targetCore = target.Core.Resolve();
        ModListEntry? missingCore = targetCore is null ? target.Core : null;
        
        bool coreChanged = targetCore is not null && targetCore != current.Core.Resolve();

        return new(toEnable, toDisable, missing, missingCore, coreChanged, orderChanged);
    }
}
