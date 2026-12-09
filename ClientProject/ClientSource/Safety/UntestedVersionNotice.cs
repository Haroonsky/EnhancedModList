using Barotrauma;
using Barotrauma.Steam;
using EnhancedModList.ModList;

namespace EnhancedModList.Safety;

/// <summary>
/// Tells the player that the plugin turned itself off instead of only writing it to the console.
/// </summary>

internal static class UntestedVersionNotice
{
    public static void TryShow(MutableWorkshopMenu menu)
    {
        try
        {
            string gameVersion = GameMain.Version.ToString();

            // Only when the version check is the reason
            bool isOffBecauseOfVersion = PluginGuard.IsCompatible && ModListSettings.Enabled.Value && !GameCompatibility.IsTestedGameVersion && !ModListSettings.AllowUntestedGameVersions.Value;
            if (!isOffBecauseOfVersion || ModListSettings.NotifiedGameVersion.Value == gameVersion) { return; }

            ModListSettings.NotifiedGameVersion.Value = gameVersion;
            ModListSettings.Save();

            var messageBox = new GUIMessageBox("Enhanced Mod List is turned off",
                $"Enhanced Mod List hasn't been tested on game version {gameVersion} yet (last tested: {GameCompatibility.TestedGameVersion}), so it turned itself off to keep your mod list safe.\n\n" +
                "You can turn it on anyway or wait for an update. You can change this any time in Settings > Mod Settings.",
                ["Turn on anyway", "Keep it off"]);

            messageBox.Buttons[0].OnClicked = (_, _) =>
            {
                ModListSettings.AllowUntestedGameVersions.Value = true;
                ModListSettings.Save();
                messageBox.Close();
                ModListPatches.Decorate(menu);
                return true;
            };
            messageBox.Buttons[1].OnClicked = messageBox.Close;
        }
        catch (Exception exception)
        {
            Plugin.DebugConsole.AddWarning($"Enhanced Mod List: couldn't show the untested version notice ({exception.Message}).");
        }
    }
}