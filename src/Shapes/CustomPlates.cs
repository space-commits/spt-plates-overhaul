using EFT;
using RealismCommonLib.ItemStats;
using RealismCommonLib.Schema;
using System;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PlatesOverhaul.Shapes
{
    // Creates the plate GameObjects for the custom plate types (added to EArmorPlateCollider by the common-lib prepatcher).
    // The body prefab only has the 12 vanilla plates, so each custom type is a clone of a vanilla plate, made in a
    // Player.SetupHitColliders prefix (docs/implementation-plans/New-Plate-Types.md, step 3):
    // - The clone keeps the base plate's bone, local transform, ballistic values, BodyPartType/BodyPartColliderType and
    //   vanilla children; it is inactive like the original, so BodyPartCollider.Awake runs when EFT first activates it.
    // - PlayerBones.Awake has already run, so the clone is added to ArmorPlateColliders, ArmorPlateCollidersDict and
    //   BodyPartCollidersHashSet by hand.
    // - Vanilla SetupHitColliders then finds it (GetComponentsInChildren<ArmorPlateCollider>(true)) and sets the bridge,
    //   profile ID and HitCollider layer. Activation, corpse disabling, explosions and melee all iterate ArmorPlateColliders.
    internal static class CustomPlates
    {
        // Custom type -> vanilla plate it is cloned from.
        private static readonly (EArmorPlateCollider Type, EArmorPlateCollider Base)[] Clones =
        {
            (EArmorPlateCollider.Plate_Granit_SAPI_chest_low, EArmorPlateCollider.Plate_Granit_SAPI_chest),
            (EArmorPlateCollider.Plate_6B13_front, EArmorPlateCollider.Plate_Korund_chest),
            (EArmorPlateCollider.Plate_Korund_back, EArmorPlateCollider.Plate_Granit_SAPI_back),
        };

        // Enum constants compile to numbers, so the code above runs without the prepatcher too; only names would be missing.
        public static bool PrepatcherInstalled =>
            ArmorPlateColliderTypes.All.All(t => Enum.IsDefined(typeof(EArmorPlateCollider), (EArmorPlateCollider)t.Value));

        // Zone tooltip labels ("Armor Zone <type>"): each custom type shows its source plate's vanilla label.
        public static void AddZoneLabels()
        {
            foreach ((EArmorPlateCollider type, EArmorPlateCollider baseType) in Clones)
            {
                RealismLocales.AddAlias(ZoneLocalePrefix + Name(type), ZoneLocalePrefix + baseType);
            }
        }

        private const string ZoneLocalePrefix = "Armor Zone ";

        public static void Create(Player player)
        {
            PlayerBones? bones = player?.PlayerBones;
            if (bones == null || bones.ArmorPlateColliders == null || bones.ArmorPlateColliders.Length == 0) return;

            foreach ((EArmorPlateCollider type, EArmorPlateCollider baseType) in Clones)
            {
                // Reused bodies already have the clone.
                if (bones.ArmorPlateColliders.Any(p => p != null && p.ArmorPlateColliderType == type)) continue;

                ArmorPlateCollider? source = bones.ArmorPlateColliders.FirstOrDefault(p => p != null && p.ArmorPlateColliderType == baseType);
                if (source == null)
                {
                    Plugin.Log.LogWarning($"Custom plate {Name(type)}: no {baseType} plate to clone on {player!.ProfileId}, skipped.");
                    continue;
                }

                ArmorPlateCollider plate = Clone(source, type);

                bones.ArmorPlateColliders = bones.ArmorPlateColliders.Append(plate).ToArray();
                bones.ArmorPlateCollidersDict[type] = plate;
                foreach (Collider collider in plate.GetComponentsInChildren<Collider>(true))
                {
                    bones.BodyPartCollidersHashSet.Add(collider);
                }
            }
        }

        private static ArmorPlateCollider Clone(ArmorPlateCollider source, EArmorPlateCollider type)
        {
            // Instantiate under the same parent keeps the local transform, and the clone stays inactive like the source.
            GameObject go = Object.Instantiate(source.gameObject, source.transform.parent, false);
            go.name = Name(type);

            // Drop anything of ours copied from the source (custom boxes, gizmo cubes), in case the source was already built.
            for (int i = go.transform.childCount - 1; i >= 0; i--)
            {
                GameObject child = go.transform.GetChild(i).gameObject;
                if (child.name.StartsWith(PlateShapeBuilder.Prefix) || child.name.StartsWith("Gizmo_")) Object.DestroyImmediate(child);
            }

            ArmorPlateCollider plate = go.GetComponent<ArmorPlateCollider>();
            plate.ArmorPlateColliderType = type;
            if (plate.Collider != null) plate.Collider.enabled = true;
            return plate;
        }

        // The enum name with the prepatcher installed; the table name otherwise (ToString would give the number).
        private static string Name(EArmorPlateCollider type) =>
            ArmorPlateColliderTypes.All.FirstOrDefault(t => t.Value == (short)type).Name ?? type.ToString();
    }
}
