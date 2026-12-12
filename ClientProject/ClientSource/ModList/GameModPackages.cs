using System.Xml;
using Barotrauma;
using EnhancedModList.ModAnalyzer;

namespace EnhancedModList.ModList;

/// <summary>
/// Turns the game's ContentPackages into the analyzers mod packages
/// </summary>

internal sealed class GameModPackages
{
    // Keyed by filelist path and not by the ContentPackage itself so old packages get relased after a reload
    private readonly Dictionary<string, ModPackage> packagesByPath = new(StringComparer.OrdinalIgnoreCase);

    public ModPackage GetOrCreate(ContentPackage package)
    {
        string hash = package.Hash?.StringRepresentation ?? "";
        if (packagesByPath.TryGetValue(package.Path, out var existing) && existing.ContentHash == hash && ReferenceEquals(existing.Tag, package))
        {
            return existing;
        }

        // All files including FileGroups whose conditionals don't match right now
        var modFiles = package.Files.Select(file => CreateFileReference(file, inFileGroup: false, [])).ToList();
        foreach (var group in package.FileGroups)
        {
            var conditionals = group.Conditionals.Select(CreateConditional).ToList();
            modFiles.AddRange(group.Files.Select(file => CreateFileReference(file, inFileGroup: true, conditionals)));
        }

        var modPackage = new ModPackage(package.Path, package.Name, package is CorePackage, modFiles)
        {
            ContentHash = hash,
            Directory = Path.GetFullPath(package.Dir),
            WorkshopId = package.UgcId.TryUnwrap(out SteamWorkshopId? workshopId) ? workshopId.Value.ToString() : null,
            SteamAppId = package.SteamDlcAppId.TryUnwrap(out var appId) ? appId.Value.ToString() : null,
            AltNames = package.AltNames.ToList(),
            Dependencies = package.Dependencies.Select(CreateDependency).ToList(),
            DefinesGameVersion = DefinesGameVersion(package.Path),
            Tag = package
        };

        packagesByPath[package.Path] = modPackage;
        return modPackage;
    }

    public static ContentPackage? GetGamePackage(ModPackage package) => package.Tag as ContentPackage;

    public void Clear() => packagesByPath.Clear();

    // CONVERSION //

    private static ModfileReference CreateFileReference(ContentFile file, bool inFileGroup, IReadOnlyList<FileConditional> conditionals)
        => new(GetFileTypeName(file), file.Path.FullPath, inFileGroup) { Conditionals = conditionals };

    private static ModDependency CreateDependency(ContentPackage.Dependency dependency) => new()
    {
        Identifier = dependency.DependencyIdentifier.IsEmpty ? null : dependency.DependencyIdentifier.Value,
        Names = dependency.PackageNames.Select(name => name.Value).ToList(),
        WorkshopIds = dependency.PackageIds.Select(id => id.StringRepresentation).ToList(),
        SteamAppIds = dependency.SteamAppIds.Select(appId => appId.Value.ToString()).ToList(),
        IsOptional = dependency.IsOptional,
        Order = dependency.Order switch
        {
            ContentPackage.Dependency.RelativeOrder.Above => DependencyOrder.Above,
            ContentPackage.Dependency.RelativeOrder.Below => DependencyOrder.Below,
            _ => DependencyOrder.None
        }
    };

    private static bool DefinesGameVersion(string fileListPath)
    {
        try
        {
            using var reader = XmlReader.Create(fileListPath);
            if (reader.MoveToContent() != XmlNodeType.Element) { return false; }
    
            while (reader.MoveToNextAttribute())
            {
                if (reader.Name.Equals("gameversion", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
        catch (Exception)
        {
            // Unreadable here means the game couldnt read it either
            return true;
        }
    }

    // Onnly readable due to the publicized assemblies
    private static FileConditional CreateConditional(ContentPackage.FileConditional conditional)
        => new(conditional.dependencyIdentifiers.Select(identifier => identifier.Value).ToList(), requireAll: conditional.logicalOperator == PropertyConditional.LogicalOperatorType.And);

    private static string GetFileTypeName(ContentFile file)
    {
        if (file is DynamicallyLoadedFile dynamicFile) { return dynamicFile.ContentName; }

        string name = file.GetType().Name;
        return name.EndsWith("File", StringComparison.Ordinal) ? name[..^4] : name;
    }
}
