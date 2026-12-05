using System.Xml;
using System.Xml.Linq;

namespace EnhancedModList.ModAnalyzer;

public static class XmlUtils
{
    internal static string? GetAttribute(XElement element, string targetAttribute)
    {
        foreach (var attribute in element.Attributes())
        {
            if (attribute.Name.LocalName.Equals(targetAttribute, StringComparison.OrdinalIgnoreCase))
            {
                string trimmedAttribute = attribute.Value.Trim();
                return trimmedAttribute.Length == 0 ? null : trimmedAttribute;
            }
        }
        return null;
    }

    internal static bool IsOverrideElement(XElement element) => element.Name.LocalName.Equals("override", StringComparison.OrdinalIgnoreCase);
}