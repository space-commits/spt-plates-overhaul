using EFT;
using HarmonyLib;
using PlatesOverhaul.Diagnostics;
using PlatesOverhaul.Shapes;
using SPT.Reflection.Patching;
using System;
using System.Reflection;

namespace PlatesOverhaul.Patches
{
    // Creates the custom plate types first (prefix), then builds the custom plate and armpit shapes for every player (local
    // and bots) once their hit colliders are set up, then draws the gizmos so they show the final boxes. Kept apart from the
    // diagnostic SetupHitCollidersPatch.
    public class PlateSetupPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(Player), nameof(Player.SetupHitColliders));
        }

        // Before vanilla setup, so the custom plate clones get their bridge, profile ID and layers from it.
        [PatchPrefix]
        private static void PatchPrefix(Player __instance)
        {
            try
            {
                CustomPlates.Create(__instance);
            }
            catch (Exception e)
            {
                Logger.LogError($"Custom plates could not be created on {__instance?.ProfileId}: {e}");
            }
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

            try
            {
                BodyPartShapeBuilder.Apply(__instance!);
            }
            catch (Exception e)
            {
                Logger.LogError($"Body part shapes could not be applied to {__instance?.ProfileId}: {e}");
            }

            if (PluginConfig.ShowPlateGizmos.Value) PlateGizmos.Draw(__instance!);
        }
    }
}
