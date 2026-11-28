using BepInEx;
using BepInEx.Logging;
using PlatesOverhaul.Patches;
using PlatesOverhaul.Shapes;

namespace PlatesOverhaul
{
    [BepInDependency(RealismCommonLib.Plugin.MOD_GUID)]
    [BepInPlugin(MOD_GUID, MOD_NAME, MOD_VERSION)]
    public class Plugin : BaseUnityPlugin
    {
        public const string MOD_GUID = "com.fontaine.spt-plates-overhaul";
        public const string MOD_NAME = "Fontaine-SPTPlatesOverhaul";
        public const string MOD_VERSION = "0.1.0";

#pragma warning disable CS8618
        internal static ManualLogSource Log;
#pragma warning restore CS8618

        void Awake()
        {
            Log = Logger;

            PluginConfig.InitConfigBindings(Config);
            if (!CustomPlates.PrepatcherInstalled)
            {
                Log.LogWarning("spt-realism-common-lib-prepatch.dll is not in BepInEx/patchers: the custom plate types are not real EArmorPlateCollider members, so the game will not accept them by name.");
            }
            CustomPlates.AddZoneLabels();
            PlateShapeStore.Load();

            EnablePatches();
        }

        void EnablePatches()
        {
            //Diagnostics (log only)
            new PlayerBonesAwakePatch().Enable();
            new SetupHitCollidersPatch().Enable();
            new SetArmorPlateCollidersStatePatch().Enable();
            new PlateApplyHitPatch().Enable();
            new PlayerApplyShotPatch().Enable();
            new ArmorApplyDamagePatch().Enable();
            new KnifeAllCollidersNotYoursPatch().Enable();

            //Plate shapes + debug visualisation
            new PlateSetupPatch().Enable();
        }
    }
}
