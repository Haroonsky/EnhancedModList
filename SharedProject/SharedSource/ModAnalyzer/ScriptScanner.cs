using System.Xml;
using System.Xml.Linq;

namespace EnhancedModList.ModAnalyzer;


public enum ScriptPlatform { Linux, Windows, OSX }


public sealed record ScriptSummary
{
    public int RestrictedLuaFiles { get; set; }
    public int UnrestrictedLuaFiles { get; set; }
    public int CSharpSourceFiles { get; set; }
    public int Dlls { get; set; }
    public int MissingFiles { get; set; }
    public int LuaFiles => RestrictedLuaFiles + UnrestrictedLuaFiles;
    public int CSharpFiles => CSharpSourceFiles + Dlls;
    public bool HasScriptFiles => LuaFiles + CSharpFiles > 0;
}


public static class ScriptScanner
{
    public static ScriptPlatform CurrentPlatform => OperatingSystem.IsWindows() ? ScriptPlatform.Windows : OperatingSystem.IsMacOS() ? ScriptPlatform.OSX : ScriptPlatform.Linux;

    public static ScriptSummary? ScanForModScripts(string? modDirectory, string? gameDirectory, ScriptPlatform? targetPlatform = null)
    {
        if (string.IsNullOrEmpty(modDirectory) || !Directory.Exists(modDirectory)) { return null; }
        
        ScriptPlatform platform = targetPlatform ?? CurrentPlatform;
        string configFile = Path.Combine(modDirectory, "ModConfig.xml");
        ScriptSummary returnedSummary;

        if (File.Exists(configFile))
        {
            try
            {
                returnedSummary = ScanForModConfigScripts(XDocument.Load(configFile),  modDirectory, gameDirectory, platform);
            }
            catch (XmlException)
            {
                returnedSummary = new ScriptSummary { MissingFiles = 1 };
            }
        }
        else
        {
            returnedSummary = ScanForLegacyScripts(modDirectory, platform);
        }

        return returnedSummary.HasScriptFiles || returnedSummary.MissingFiles > 0 ? returnedSummary : null;
    }

    private static ScriptSummary ScanForModConfigScripts(XDocument document, string modDirectory, string? gameDirectory, ScriptPlatform targetPlatform)
    {
        ScriptSummary scanSummary = new();
        if (document.Root is null) { return scanSummary; }

        var root = document.Root;

        var elements = root.Elements()
            .Concat(
                root.Elements()
                    .Where(element => Is(element, "FileGroup"))
                    .SelectMany(group => group.Elements())
                )
            .Where(element => FlagMatches(XmlUtils.GetAttribute(element, "Platform"), targetPlatform.ToString()) && (FlagMatches(XmlUtils.GetAttribute(element, "Target"), "Client") || FlagMatches(XmlUtils.GetAttribute(element, "Target"), "Server")))
            .ToList();

        HashSet<string> countedFiles = new(StringComparer.OrdinalIgnoreCase);

        var luaElements =  elements.Where(e => Is(e, "Lua"));
        var assemblyElements = elements.Where(e => Is(e, "Assembly"));

        foreach (var element in luaElements)
        {
            int fileCount = CountFiles(element, ".lua", modDirectory, gameDirectory, scanSummary, countedFiles);
    
            if (ParseBoolAttribute(element, "RunUnrestricted"))
            {
                scanSummary.UnrestrictedLuaFiles += fileCount;
            }
            else
            {
                scanSummary.RestrictedLuaFiles += fileCount;
            }
        }

        foreach (var element in assemblyElements)
        {
            if (ParseBoolAttribute(element, "IsReferenceModeOnly")) { continue; } // These don't run in game 
            
            if (ParseBoolAttribute(element, "IsScript")) 
            {
                scanSummary.CSharpSourceFiles += CountFiles(element, ".cs", modDirectory, gameDirectory, scanSummary, countedFiles);
            }
            else 
            {
                scanSummary.Dlls += CountFiles(element, ".dll", modDirectory, gameDirectory, scanSummary, countedFiles);
            }
        }

        return scanSummary;
    }

    private static ScriptSummary ScanForLegacyScripts(string modDirectory, ScriptPlatform targetPlatform)
    {
        return new ScriptSummary
        {
            RestrictedLuaFiles = FilesIn(modDirectory, "Lua", "*.lua").Count(),
            CSharpSourceFiles = FilesIn(modDirectory, Path.Combine("CSharp", "Shared"), "*.cs").Count() + FilesIn(modDirectory, Path.Combine("CSharp", "Client"), "*.cs").Count() + FilesIn(modDirectory, Path.Combine("CSharp", "Server"), "*.cs").Count(),
            Dlls = FilesIn(modDirectory, Path.Combine("bin", "Client", targetPlatform.ToString()), "*.dll").Count() + FilesIn(modDirectory, Path.Combine("bin", "Server", targetPlatform.ToString()), "*.dll").Count()
        };
    }

    private static bool FlagMatches(string? flags, string targetString)
    {
        if (flags is null) { return true; }
        return flags.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Any(flag => flag.Equals("Any", StringComparison.OrdinalIgnoreCase) || flag.Equals(targetString, StringComparison.OrdinalIgnoreCase));
    }

    private static int CountFiles(XElement element, string fileExtension, string modDirectory, string? gameDirectory, ScriptSummary summary, HashSet<string> countedFiles)
    {
        int fileCount = 0;

        if (XmlUtils.GetAttribute(element, "File") is { } file)
        {
            string filePath = Resolve(file, modDirectory, gameDirectory);

            if (countedFiles.Add(filePath))
            {
                if (File.Exists(filePath))
                {
                    fileCount++;
                }
                else
                {
                    summary.MissingFiles++;
                }
            }
        }

        if (XmlUtils.GetAttribute(element, "Folder") is { } folder)
        {
            string searchDirectory = Resolve(folder, modDirectory, gameDirectory);

            if (countedFiles.Add(searchDirectory + "|" + fileExtension))
            {
                if (Directory.Exists(searchDirectory))
                {
                    fileCount += Directory.EnumerateFiles(searchDirectory, "*" + fileExtension, SearchOption.AllDirectories).Count();
                }
                else
                {
                    summary.MissingFiles++;
                }
            }
        }

        return fileCount;
    }

    private static IEnumerable<string> FilesIn(string modDirectory, string relativePath, string filePattern)
    {
        string searchDirectory = Path.Combine(modDirectory, relativePath);
        return Directory.Exists(searchDirectory) ? Directory.EnumerateFiles(searchDirectory, filePattern, SearchOption.AllDirectories) : [];
    }

    private static string Resolve(string path, string modDirectory, string? gameDirectory)
    {
        string resolved = path.Replace("%ModDir%", modDirectory, StringComparison.OrdinalIgnoreCase).Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        return Path.IsPathRooted(resolved) ? resolved : Path.GetFullPath(Path.Combine(gameDirectory ?? Directory.GetCurrentDirectory(), resolved));
    }

    private static bool Is(XElement element, string name) => element.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static bool ParseBoolAttribute(XElement element, string name) => bool.TryParse(XmlUtils.GetAttribute(element, name), out bool value) && value;
}
