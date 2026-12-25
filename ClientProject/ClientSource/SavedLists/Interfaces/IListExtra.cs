using System.Xml.Linq;

namespace EnhancedModList.SavedLists;

/// <summary>
/// Interface for any EML specific mod list save data kept alongside Barotraumas default mod list order 
/// </summary>
 
public interface IListExtra
{
    /// <summary>The name of this extra's element in the sidecar file.</summary>
    string ElementName { get; }

    void Read(XElement element);

    XElement Write();
}