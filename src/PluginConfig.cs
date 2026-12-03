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
        public static ConfigEntry<bool> ShowBodyPartGizmos { get; set; }
#pragma warning restore CS8618

        public static void InitConfigBindings(ConfigFile config)
        {
            string debug = "Debug";

            EnableDiagnostics = config.Bind(debug, "Enable Diagnostic Logging", true,
                new ConfigDescription("Logs plate collider layout on player setup, plate activation changes, plate hits and melee self-hits on own plates."));

            DumpAllBots = config.Bind(debug, "Dump Plates For All Bots", false,
                new ConfigDescription("Full plate collider dump for every bot instead of only the first one."));

            ShowPlateGizmos = config.Bind(debug, "Show Plate Gizmos", false,
                new ConfigDescription("Draws every plate box collider as a coloured cube on the local player and bots. Chest main red, Left yellow, Right cyan, Top white, back blue, side high green, side low orange."));
            ShowPlateGizmos.SettingChanged += (_, _) => PlateGizmos.Redraw();

            ShowBodyPartGizmos = config.Bind(debug, "Show Body Part Gizmos", false,
                new ConfigDescription("Draws every body-part hitbox (soft armour zones) on the local player and bots, including custom armpit boxes. Armpits teal (left) / olive (right), front torso brown, back navy, lower sides lime, neck light blue, head pink, arms tan, legs slate, pelvis grey. Stays on corpses until the next redraw."));
            ShowBodyPartGizmos.SettingChanged += (_, _) => PlateGizmos.Redraw();

            PlateShapeEditor.Bind(config);
        }
    }
}
