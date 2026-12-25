using System.Globalization;
using System.Xml.Linq;

namespace EnhancedModList.SavedLists;

public sealed class BackupInfoExtra : IListExtra
{
    public string ElementName => "BackupInfo";

    public string LoadedListName { get; set; } = "";

    public string Reason { get; set; } = "";

    public DateTime SavedAt { get; set; }

    public void Read(XElement element)
    {
        LoadedListName = element.Attribute("loaded")?.Value ?? "";
        Reason = element.Attribute("reason")?.Value ?? "";
        SavedAt = DateTime.TryParse(element.Attribute("time")?.Value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime savedAt) ? savedAt : DateTime.MinValue;
    }

    public XElement Write() => new(ElementName, new XAttribute("loaded", LoadedListName), Reason.Length == 0 ? null : new XAttribute("reason", Reason), new XAttribute("time", SavedAt.ToString("o", CultureInfo.InvariantCulture)));
}
