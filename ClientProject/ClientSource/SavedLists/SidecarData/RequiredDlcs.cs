using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace EnhancedModList.SavedLists;

/// <summary>
/// The DLCs a saved list enables and their Steam App ID + name
/// </summary>

public sealed class RequiredDlcsExtra : IListExtra
{
    public string ElementName => "RequiredDlcs";

    public Dictionary<string, uint> AppIdsByName { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void Read(XElement element)
    {
        foreach (XElement dlc in element.Elements("Dlc"))
        {
            if (dlc.Attribute("name")?.Value is { } name && uint.TryParse(dlc.Attribute("appid")?.Value, out uint appId) && appId != 0)
            {
                AppIdsByName[name] = appId;
            }
        }
    }

    public XElement Write() => new(ElementName, AppIdsByName.Select(pair => new XElement("Dlc", new XAttribute("name", pair.Key), new XAttribute("appid", pair.Value))));
}
