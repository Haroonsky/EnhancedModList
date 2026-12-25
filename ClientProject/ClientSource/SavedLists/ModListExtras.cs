using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace EnhancedModList.SavedLists;

/// <summary>
/// All extras of one saved list, read from and written to the vanilla mod list saves EML sidecar file
/// </summary>
 
public sealed class ModListExtras
{
    public const int FormatVersion = 1;
    private const string RootName = "EnhancedModListData";

    // REGISTRY //

    private static readonly Func<IListExtra>[] extraFactories =
    [
        () => new SeparatorsExtra(),
        () => new LocalWorkshopIdsExtra(),
        () => new RequiredDlcsExtra(),
        () => new CorePackageExtra(),
        () => new AutoOrderExtra(),
        () => new BackupInfoExtra()
    ];

    private static readonly Dictionary<string, Func<IListExtra>> factoriesByElement = extraFactories.ToDictionary(factory => factory().ElementName, StringComparer.OrdinalIgnoreCase);

    // DATA //
    private readonly List<IListExtra> extras = [];
    private readonly List<XElement> unknownElements = [];

    // Used to delete/avoid creating files that contain no data at all
    public bool IsEmpty => extras.Count == 0 && unknownElements.Count == 0;

    public T? Get<T>() where T : class, IListExtra => extras.OfType<T>().FirstOrDefault();

    public void Set(IListExtra extra)
    {
        extras.RemoveAll(existing => string.Equals(existing.ElementName, extra.ElementName, StringComparison.OrdinalIgnoreCase));
        extras.Add(extra);
    }

    public void Remove<T>() where T : IListExtra => extras.RemoveAll(extra => extra is T);

    public ModListExtras Clone() => FromXml(ToXml());

    // XML //
    public XDocument ToXml() => new(new XElement(RootName,
        new XAttribute("version", FormatVersion),
        extras.Select(extra => extra.Write()),
        unknownElements.Select(element => new XElement(element))));

    public static ModListExtras FromXml(XDocument doc)
    {
        ModListExtras result = new();
        foreach (XElement element in doc.Root?.Elements() ?? [])
        {
            if (factoriesByElement.TryGetValue(element.Name.LocalName, out Func<IListExtra>? factory))
            {
                IListExtra extra = factory();
                extra.Read(element);
                result.extras.Add(extra);
            }
            else
            {
                result.unknownElements.Add(new XElement(element));
            }
        }
        return result;
    }

    // FILES //

    /// <summary>Reads a sidecar file or returns empty extras if it doesn't exist or can't be read</summary>
    public static ModListExtras Load(string path)
    {
        if (!File.Exists(path))
        {
            return new();
        }

        try
        {
            return FromXml(XDocument.Load(path));
        }
        catch (Exception exception)
        {
            Plugin.DebugConsole.AddWarning($"Enhanced Mod List: couldn't read \"{path}\" ({exception.Message}).");
            return new();
        }
    }

    public void Save(string path)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
        ToXml().Save(path);
    }
}