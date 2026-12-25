using System.Xml.Linq;

namespace EnhancedModList.SavedLists;

/// <summary>
/// Whether the game's auto ordering was on when the list was saved
/// </summary>

public sealed class AutoOrderExtra : IListExtra
{
    public string ElementName => "AutoOrder";

    public bool Enabled { get; set; }

    public void Read(XElement element) => Enabled = bool.TryParse(element.Attribute("enabled")?.Value, out bool enabled) && enabled;

    public XElement Write() => new(ElementName, new XAttribute("enabled", Enabled));
}
