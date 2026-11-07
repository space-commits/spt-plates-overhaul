using EFT;
using HarmonyLib;
using PlatesOverhaul.Diagnostics;
using PlatesOverhaul.Shapes;
using SPT.Reflection.Patching;
using System;
using System.Reflection;

namespace PlatesOverhaul.Patches
{
    // Builds the custom plate shapes for every player (local and bots) once their hit colliders are set up, then draws
    // the gizmos so they show the final boxes. Kept apart from the diagnostic SetupHitCollidersPatch.
    public class PlateSetupPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(Player), nameof(Player.SetupHitColliders));
        }

        [PatchPostfix]
        private static void PatchPostfix(Player __instance)
        {
            // Never let a shape problem break player setup: on failure the plates are left as they are.
            try
            {
                PlateShapeBuilder.Apply(__instance);
            }
            catch (Exception e)
            {
                Logger.LogError($"Plate shapes could not be applied to {__instance?.ProfileId}: {e}");
            }

            if (PluginConfig.ShowPlateGizmos.Value) PlateGizmos.Draw(__instance!);
        }
    }
}
