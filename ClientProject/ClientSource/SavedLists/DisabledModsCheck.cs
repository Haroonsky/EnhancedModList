using Barotrauma;
using EnhancedModList.Safety;

namespace EnhancedModList.SavedLists;

/// <summary>
/// Verifies that the previously applied mod list matches the current one. This resolves mods that get disabled after an update before startup or ingame. 
/// </summary>

internal static class DisabledModsCheck
{
    public sealed record DisabledMod(string Name, string Reason);

    private static string Folder => Path.Combine(ModListSettings.SaveFolder, "LastApplied");

    private static VanillaListStorage Record => new("Last applied.xml", folder: Folder, sidecarFolder: Path.Combine(Folder, "Data"));

    private const int MaxListedMods = 10;

    private static bool applying;
    
    public static IReadOnlyList<DisabledMod> Disabled { get; private set; } = [];

    public static int Version { get; private set; }

    // ENTRY POINTS //
    public static void OnStartup() => Check();

    public static void BeforeApply() => applying = true;

    public static void AfterApply(bool succeeded)
    {
        applying = false;

        if (!succeeded || IsInServerSession)
        {
            return;
        }
        WriteRecord(ModListSnapshot.FromEnabledPackages());
        Clear();
    }

    public static void AfterEnabledModsSet()
    {
        if (applying)
        {
            return;
        }
        Check();
    }

    public static void Clear()
    {
        if (Disabled.Count == 0)
        {
            return;
        }
        Disabled = [];
        Version++;
    }

    // Makes sure joining a server as a client doesn't trigger the alert
    private static bool IsInServerSession => ContentPackageManager.EnabledPackages.BackupPackages.Regular is not null || ContentPackageManager.EnabledPackages.BackupPackages.Core is not null;

    // CHECKING //

    private static void Check()
    {
        if (IsInServerSession)
        {
            return;
        }

        ModListSnapshot current = ModListSnapshot.FromEnabledPackages();
        if (Record.Read() is not { } record)
        {
            WriteRecord(current);
            return;
        }

        List<DisabledMod> found = FindDisabled(record.Snapshot, current);
        if (found.Count == 0)
        {
            return;
        }

        if (Disabled.Count == 0)
        {
            try
            {
                PreviousListBackup.Save(record.Snapshot, record.Extras, "", reason: found.Count == 1 ? "Barotrauma disabled one of its mods" : $"Barotrauma disabled {found.Count} of its mods");
            }
            catch (Exception exception)
            {
                Plugin.DebugConsole.AddWarning($"Enhanced Mod List: couldn't save the mod list from before mods were disabled: {exception.Message}");
            }
        }

        WriteRecord(current);

        Disabled = [.. Disabled, .. found.Where(mod => !Disabled.Any(shown => shown.Name == mod.Name))];
        Version++;
        
        CoroutineManager.StartCoroutine(ShowPopupAtMainMenu(found), "EnhancedModList.DisabledModsPopup");
    }

    private static List<DisabledMod> FindDisabled(ModListSnapshot record, ModListSnapshot current)
    {
        HashSet<ulong> enabledIds = [.. current.Mods.Where(entry => entry.WorkshopId != 0).Select(entry => entry.WorkshopId)];
        HashSet<string> enabledNames = new(current.Mods.Select(entry => entry.Name), StringComparer.OrdinalIgnoreCase);

        bool IsEnabled(ModListEntry entry) => entry.Source == ModListEntrySource.Workshop && entry.WorkshopId != 0 ? enabledIds.Contains(entry.WorkshopId) : enabledNames.Contains(entry.Name);

        List<DisabledMod> disabled = [.. record.Mods.Where(entry => !IsEnabled(entry)).Select(entry => new DisabledMod(entry.Name, GetReason(entry)))];

        if (!IsSameCore(record.Core, current.Core))
        {
            disabled.Insert(0, new DisabledMod($"{(record.Core.Name.Length > 0 ? record.Core.Name : "Vanilla")} (core package)", GetReason(record.Core)));
        }
        return disabled;
    }

    private static bool IsSameCore(ModListEntry recorded, ModListEntry current) => recorded.Source == current.Source && recorded.Source switch
    {
        ModListEntrySource.Vanilla => true,
        ModListEntrySource.Workshop => recorded.WorkshopId == current.WorkshopId,
        _ => string.Equals(recorded.Name, current.Name, StringComparison.OrdinalIgnoreCase)
    };

    private static string GetReason(ModListEntry entry) => entry.Resolve() switch
    {
        null => "is no longer installed",
        { FatalLoadErrors.Length: > 0 } => "has errors that stop it from loading",
        { } package when package.MissingDependencies.FirstOrDefault() is { } dependency => $" needs {DescribeDependency(dependency)}, which isn't enabled",
        _ => "Barotrauma disabled it"
    };

    private static string DescribeDependency(ContentPackage.Dependency dependency) => dependency.PackageNames.FirstOrDefault() is { IsEmpty: false } name ? name.Value : "another mod";

    // RECORD //

    private static void WriteRecord(ModListSnapshot current)
    {
        try
        {
            Record.Write(new SavedList(new ModListSnapshot("Last applied", null, current.Core, current.Mods), ModListsWindow.WithListData(new ModListExtras(), current)));
        }
        catch (Exception exception)
        {
            Plugin.DebugConsole.AddWarning($"Enhanced Mod List: couldn't save the applied mod list. Disabled mods might not be detected after updates: {exception.Message}");
        }
    }

    // POPUP //

    private static IEnumerable<CoroutineStatus> ShowPopupAtMainMenu(List<DisabledMod> found)
    {
        while (Screen.Selected != GameMain.MainMenuScreen)
        {
            yield return CoroutineStatus.Running;
        }
        PluginGuard.Run("showing the disabled mods popup", () => ShowPopup(found));
        yield return CoroutineStatus.Success;
    }

    public static string ListMods(IReadOnlyList<DisabledMod> mods)
    {
        string list = string.Join("\n", mods.Take(MaxListedMods).Select(mod => $"- {mod.Name}: {mod.Reason}"));
        return mods.Count > MaxListedMods ? $"{list}\n...and {mods.Count - MaxListedMods} more" : list;
    }

    private static void ShowPopup(List<DisabledMod> found)
    {
        GUIMessageBox box = new("Mods were disabled", $"{(found.Count == 1 ? "A previously enabled mod was" : $"{found.Count} previously enabled mods were")} removed from your mod list:\n\n{ListMods(found)}\n\n"
            + $"Your list from before has been saved as \"{PreviousListBackup.Name}\". You can restore it using the MOD LISTS menu or by clicking on the warning in the mod list.",
            new LocalizedString[] { "OK" });
        box.Buttons[0].OnClicked = box.Close;
    }
}
