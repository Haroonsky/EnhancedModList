using Barotrauma.Plugins;
using EnhancedModList.ModList;
using EnhancedModList.Safety;
using EnhancedModList.SavedLists;
using Microsoft.Xna.Framework;

namespace EnhancedModList;

public partial class Plugin
{
    private static readonly IHarmonyProvider HarmonyProvider = PluginServiceProvider.GetService<IHarmonyProvider>();

    public partial void InitProjectSpecific()
    {
        RegisterCommands();
        ModListSettings.RegisterAndLoad();

        // Errors are logged as warnings to prevent the plugin from being disabled by the game instead of being disabled by the plugin itself
        var missingMembers = GameCompatibility.FindMissingGameMembers();
        if (missingMembers.Count > 0)
        {
            DebugConsole.AddWarning($"Enhanced Mod List: plugin interface is incompatible with the current game version\nMissing: {string.Join(", ", missingMembers)})");
            return;
        }

        try
        {
            ModListPatches.Apply(HarmonyProvider.GetHarmony());
        }
        catch (Exception exception)
        {
            DebugConsole.AddWarning($"Enhanced Mod List: couldn't patch the mod menu ({exception.Message})");
            return;
        }

        PluginGuard.MarkCompatible();
        if (PluginGuard.GetInactiveReason() is { } reason)
        {
            DebugConsole.NewMessage("Enhanced Mod List: " + reason, Color.Orange);
            return;
        }

        // Check for mods that were disabled before EML ran
        PluginGuard.Run("checking for disabled mods", DisabledModsCheck.OnStartup);
    }

    private static void RegisterCommands()
    {
        // DoNotRelayToServer: these only read the local mod menu so they must run on the client even in multiplayer
        DebugConsole.RegisterCommand(
            command: "modlistdisable",
            helpMessage: "modlistdisable: turn Enhanced Mod List off (same as unticking it in Settings > Mod Settings). The mod menu goes back to vanilla.",
            flags: CommandFlags.DoNotRelayToServer,
            onCommandExecuted: _ => SetEnabled(false));

        DebugConsole.RegisterCommand(
            command: "modlistenable",
            helpMessage: "modlistenable: turn Enhanced Mod List back on. Takes effect the next time the mod list is opened or refreshed.",
            flags: CommandFlags.DoNotRelayToServer,
            onCommandExecuted: _ => SetEnabled(true));

        //DebugConsole.RegisterCommand(
        //    command: "modlistreload",
        //    helpMessage: "modlistReload: forces a reload of EnhancedModList's cache. It's unlikely you need to use this, the mod list should refresh automatically when it detects changes.",
        //    flags: CommandFlags.DoNotRelayToServer,
        //    onCommandExecuted: _ => ModListDecorator.Rescan()
        //);
    }

    private static void SetEnabled(bool enabled)
    {
        ModListSettings.Enabled.Value = enabled;
        ModListSettings.Save();

        if (!enabled)
        {
            ModListDecorator.DetachAll();
            SeparatorRows.DetachAll();
        }

        string state = PluginGuard.GetInactiveReason() ?? "On. Reopen or refresh the mod list to see it.";
        DebugConsole.NewMessage("Enhanced Mod List: " + state, enabled ? Color.LightGreen : Color.Orange);
    }

    public partial void DisposeProjectSpecific()
    {
        ModListDecorator.DetachAll();
        SeparatorRows.DetachAll();
    }
}
