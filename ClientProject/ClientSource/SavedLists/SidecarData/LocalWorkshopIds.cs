using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace EnhancedModList.SavedLists;

/// <summary>
/// The Workshop IDs of local mods with a workshop id definition 
/// </summary>

public sealed class LocalWorkshopIdsExtra : IListExtra
{
    public string ElementName => "LocalWorkshopIds";

    public Dictionary<string, ulong> IdsByName { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void Read(XElement element)
    {
        foreach (XElement mod in element.Elements("Mod"))
        {
            if (mod.Attribute("name")?.Value is { } name && ulong.TryParse(mod.Attribute("id")?.Value, out ulong id) && id != 0)
            {
                IdsByName[name] = id;
            }
        }
    }

    public XElement Write() => new(ElementName, IdsByName.Select(pair => new XElement("Mod", new XAttribute("name", pair.Key), new XAttribute("id", pair.Value))));
}
