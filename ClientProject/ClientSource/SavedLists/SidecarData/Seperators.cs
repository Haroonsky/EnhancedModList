using System.Linq;
using System.Xml.Linq;
using EnhancedModList.Separators;

namespace EnhancedModList.SavedLists;

/// <summary>
/// A saved lists separators
/// </summary>

public sealed class SeparatorsExtra : IListExtra
{
    public string ElementName => "Separators";

    public SeparatorLayout Layout { get; set; } = new();

    public void Read(XElement element) => Layout = SeparatorLayout.FromXml(new XDocument(new XElement(element)));

    public XElement Write() => new(ElementName, Layout.ToXml().Root?.Elements() ?? []);
}