using BepInEx.Configuration;
using PlatesOverhaul.Diagnostics;
using PlatesOverhaul.Shapes;

namespace PlatesOverhaul
{
    internal static class PluginConfig
    {
#pragma warning disable CS8618
        public static ConfigEntry<bool> EnableDiagnostics { get; set; }
        public static ConfigEntry<bool> DumpAllBots { get; set; }
        public static ConfigEntry<bool> ShowPlateGizmos { get; set; }
#pragma warning restore CS8618

        public static void InitConfigBindings(ConfigFile config)
        {
            string debug = "Debug";

            EnableDiagnostics = config.Bind(debug, "Enable Diagnostic Logging", true,
                new ConfigDescription("Logs plate collider layout on player setup, plate activation changes, plate hits and melee self-hits on own plates."));

            DumpAllBots = config.Bind(debug, "Dump Plates For All Bots", false,
                new ConfigDescription("Full plate collider dump for every bot instead of only the first one."));

            ShowPlateGizmos = config.Bind(debug, "Show Plate Gizmos", false,
                new ConfigDescription("Draws every plate box collider as a coloured cube on the local player and bots, plus the armpit hitboxes (which soft armour never covers). Chest main red, Left yellow, Right cyan, Top white, back blue, side high green, side low orange, left armpit teal, right armpit olive."));
            ShowPlateGizmos.SettingChanged += (_, _) =>
            {
                if (ShowPlateGizmos.Value) PlateGizmos.DrawAllAlive();
                else PlateGizmos.Clear();
            };

            PlateShapeEditor.Bind(config);
        }
    }
}
