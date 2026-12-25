using System;
using System.Xml.Linq;

namespace EnhancedModList.SavedLists;

/// <summary>
/// Which entry of a saved list is its core package
/// </summary>

public sealed class CorePackageExtra : IListExtra
{
    public string ElementName => "CorePackage";

    public ModListEntry? Core { get; set; }

    public void Read(XElement element)
    {
        ModListEntrySource source = Enum.TryParse(element.Attribute("source")?.Value, ignoreCase: true, out ModListEntrySource parsedSource) ? parsedSource : ModListEntrySource.Vanilla;
        ulong workshopId = ulong.TryParse(element.Attribute("id")?.Value, out ulong parsedId) ? parsedId : 0;
        Core = new ModListEntry(source, element.Attribute("name")?.Value ?? "", workshopId);
    }

    public XElement Write() => new(ElementName,
        new XAttribute("source", Core?.Source ?? ModListEntrySource.Vanilla),
        new XAttribute("name", Core?.Name ?? ""),
        new XAttribute("id", Core?.WorkshopId ?? 0));

    /// <summary>Whether a list entry is the one this extra names</summary>
    public bool Matches(ModListEntry entry) => Core is { } core && (core.Source == ModListEntrySource.Workshop && core.WorkshopId != 0
        ? entry.WorkshopId == core.WorkshopId
        : string.Equals(entry.Name, core.Name, StringComparison.OrdinalIgnoreCase));
}
