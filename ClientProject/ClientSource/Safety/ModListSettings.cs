using Barotrauma;
using Barotrauma.Plugins;

namespace EnhancedModList.Safety;

/// <summary>
/// The plugin's settings, shown in the game's Settings > Mod Settings tab and saved by the game to this plugin's ModData folder.
/// None of them are synced in multiplayer: they only affect this player's mod menu.
/// </summary>

internal static class ModListSettings
{
    private static readonly ISettingsService SettingsService = PluginServiceProvider.GetService<ISettingsService>();

    public static readonly BooleanSetting Enabled = new("enabled".ToIdentifier(), defaultValue: true, label: "Enable Enhanced Mod List")
    {
        ShowInUI = true,
        SyncMode = SettingSyncMode.NoSync,
        ToolTip = "Adds conflict symbols, tooltips, highlights and separators to the mod list."
    };

    public static readonly BooleanSetting AllowUntestedGameVersions = new("allowuntestedgameversions".ToIdentifier(), defaultValue: false, label: "Run on untested game versions (at your own risk)")
    {
        ShowInUI = true,
        SyncMode = SettingSyncMode.NoSync,
        ToolTip = "Enhanced Mod List turns itself off after a major game update until it's been tested with that version. Enable to use the mod anyway."
    };

    /// <summary>Why the plugin last turned itself off. Not shown in the settings menu, but kept in the settings file and shown by "modlistinfo".</summary>
    public static readonly StringSetting LastError = new("lasterror".ToIdentifier(), defaultValue: "", label: "Last error")
    {
        ShowInUI = false,
        SyncMode = SettingSyncMode.NoSync,
        MaxSize = 1024
    };

    /// <summary>The last game version the player was told about the plugin being off</summary>
    public static readonly StringSetting NotifiedGameVersion = new("notifiedgameversion".ToIdentifier(), defaultValue: "", label: "Notified game version")
    {
        ShowInUI = false,
        SyncMode = SettingSyncMode.NoSync,
        MaxSize = 64
    };

    /// <summary>A folder only this plugin uses, kept across mod updates (the Workshop replaces the mod's own folder).</summary>
    public static string SaveFolder => SettingsService.SaveFolder;

    public static void RegisterAndLoad()
    {
        SettingsService.RegisterSetting(Enabled);
        SettingsService.RegisterSetting(AllowUntestedGameVersions);
        SettingsService.RegisterSetting(LastError);
        SettingsService.RegisterSetting(NotifiedGameVersion);
        
        SettingsService.Load();
    }

    public static void Save()
    {
        try
        {
            SettingsService.Save();
        }
        catch (Exception exception)
        {
            Plugin.DebugConsole.AddWarning($"Enhanced Mod List: couldn't save its settings ({exception.Message}).");
        }
    }
}
