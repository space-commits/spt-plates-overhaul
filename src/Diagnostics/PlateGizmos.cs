using Comfort.Common;
using EFT;
using PlatesOverhaul.Shapes;
using RealismCommonLib.Utils;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace PlatesOverhaul.Diagnostics
{
    // Draws every plate BoxCollider as a coloured cube (see docs/implementation-plans/Plate-Collider-Gizmos.md).
    // Cubes are parented to the box, so they follow the bone and hide/destroy with the plate GameObject; no per-frame work.
    internal static class PlateGizmos
    {
        private const float Alpha = 0.6f;

        private static readonly Dictionary<Player, List<GameObject>> _gizmos = new Dictionary<Player, List<GameObject>>();
        private static bool _loggedShader;

        public static bool AnyOn => PluginConfig.ShowPlateGizmos.Value || PluginConfig.ShowBodyPartGizmos.Value;

        // (Re)draws one player's plates and/or body parts, per their toggles: removes that player's existing gizmos first,
        // so it is safe after a rebuild.
        public static void Draw(Player player)
        {
            if (player == null) return;

            // The local player is set up first in a raid: drop references left over from the previous raid.
            if (player.IsYourPlayer) Prune();

            Remove(player);

            PlayerBones? bones = player.PlayerBones;
            if (bones == null || !AnyOn) return;

            var cubes = new List<GameObject>();
            _gizmos[player] = cubes;

            if (PluginConfig.ShowBodyPartGizmos.Value) DrawBodyParts(bones, cubes);

            ArmorPlateCollider[]? plates = bones.ArmorPlateColliders;
            if (!PluginConfig.ShowPlateGizmos.Value || plates == null) return;

            foreach (ArmorPlateCollider plate in plates)
            {
                if (plate == null) continue;

                // includeInactive: plates start inactive; their cubes stay hidden until EFT activates the plate.
                foreach (BoxCollider box in plate.GetComponentsInChildren<BoxCollider>(true))
                {
                    // Skip the replaced main box and vanilla children turned off by the shape data.
                    if (!box.enabled) continue;
                    if (box.transform != plate.transform && !box.gameObject.activeSelf) continue;

                    GameObject cube = DebugGizmos.SingleObjects.VisualizeBoxCollider(box, box.name, ColorFor(plate, box));
                    cubes.Add(cube);

                    if (!_loggedShader)
                    {
                        _loggedShader = true;
                        Shader? shader = cube.GetComponent<Renderer>().sharedMaterial?.shader;
                        Plugin.Log.LogInfo($"Plate gizmo shader: {(shader != null ? shader.name : "<none>")}");
                    }
                }
            }
        }

        // Every body-part hitbox: our boxes if it has any, else the vanilla collider.
        // Body parts stay active on a corpse, so these stay visible on bodies until the next redraw or toggle-off.
        private static void DrawBodyParts(PlayerBones bones, List<GameObject> gizmos)
        {
            if (bones.BodyPartColliders == null) return;

            foreach (BodyPartCollider part in bones.BodyPartColliders)
            {
                if (part == null || part is ArmorPlateCollider) continue;

                foreach (Collider collider in BodyPartShapeBuilder.ActiveColliders(part))
                {
                    int index = BodyPartShapeBuilder.IndexOf(part, collider);
                    Color color = index >= 0 && PlateShapeEditor.IsSelected(part.BodyPartColliderType, index)
                        ? new Color(1f, 0f, 1f, 0.8f)
                        : ColorFor(part.BodyPartColliderType);
                    string name = part.BodyPartColliderType.ToString();

                    GameObject? gizmo = collider switch
                    {
                        BoxCollider box => DebugGizmos.SingleObjects.VisualizeBoxCollider(box, name, color),
                        CapsuleCollider capsule => DebugGizmos.SingleObjects.VisualizeCapsuleCollider(capsule, name, color),
                        SphereCollider sphere => DebugGizmos.SingleObjects.VisualizeSphereCollider(sphere, name, color),
                        _ => null
                    };
                    if (gizmo != null) gizmos.Add(gizmo);
                }
            }
        }

        public static void DrawAllAlive()
        {
            GameWorld gameWorld = Singleton<GameWorld>.Instance;
            if (gameWorld == null || gameWorld.AllAlivePlayersList == null) return;

            foreach (Player player in gameWorld.AllAlivePlayersList)
            {
                Draw(player);
            }
        }

        // Redraws every live player per the toggles (after shape edits or a toggle change; cube scale is baked in at creation).
        public static void Redraw()
        {
            Clear();
            if (AnyOn) DrawAllAlive();
        }

        public static void Clear()
        {
            foreach (List<GameObject> cubes in _gizmos.Values)
            {
                Destroy(cubes);
            }
            _gizmos.Clear();
        }

        private static void Remove(Player player)
        {
            if (_gizmos.TryGetValue(player, out List<GameObject> cubes))
            {
                Destroy(cubes);
                _gizmos.Remove(player);
            }
        }

        private static void Destroy(List<GameObject> cubes)
        {
            foreach (GameObject cube in cubes)
            {
                if (cube != null) Object.DestroyImmediate(cube);
            }
        }

        private static void Prune()
        {
            foreach (Player dead in _gizmos.Keys.Where(p => p == null).ToList())
            {
                _gizmos.Remove(dead);
            }
        }

        // By region: armpits teal (left) / olive (right), front torso brown, back navy, lower sides lime, neck light blue,
        // head pink, arms tan, legs slate, pelvis grey.
        private static Color ColorFor(EBodyPartColliderType part)
        {
            switch (part)
            {
                case EBodyPartColliderType.LeftSideChestUp: return new Color(0f, 0.6f, 0.6f, Alpha);
                case EBodyPartColliderType.RightSideChestUp: return new Color(0.6f, 0.6f, 0f, Alpha);
                case EBodyPartColliderType.RibcageUp:
                case EBodyPartColliderType.RibcageLow: return new Color(0.6f, 0.3f, 0.1f, Alpha);
                case EBodyPartColliderType.SpineTop:
                case EBodyPartColliderType.SpineDown: return new Color(0.1f, 0.1f, 0.5f, Alpha);
                case EBodyPartColliderType.LeftSideChestDown:
                case EBodyPartColliderType.RightSideChestDown: return new Color(0.6f, 1f, 0.2f, Alpha);
                case EBodyPartColliderType.NeckFront:
                case EBodyPartColliderType.NeckBack: return new Color(0.5f, 0.8f, 1f, Alpha);
                case EBodyPartColliderType.HeadCommon:
                case EBodyPartColliderType.ParietalHead:
                case EBodyPartColliderType.BackHead:
                case EBodyPartColliderType.Ears:
                case EBodyPartColliderType.Eyes:
                case EBodyPartColliderType.Jaw: return new Color(1f, 0.6f, 0.8f, Alpha);
                case EBodyPartColliderType.LeftUpperArm:
                case EBodyPartColliderType.LeftForearm:
                case EBodyPartColliderType.RightUpperArm:
                case EBodyPartColliderType.RightForearm: return new Color(1f, 0.8f, 0.6f, Alpha);
                case EBodyPartColliderType.LeftThigh:
                case EBodyPartColliderType.LeftCalf:
                case EBodyPartColliderType.RightThigh:
                case EBodyPartColliderType.RightCalf: return new Color(0.4f, 0.4f, 0.8f, Alpha);
                default: return new Color(0.5f, 0.5f, 0.5f, Alpha);
            }
        }

        // By role: chest main red, Left yellow, Right cyan, Top white, back blue, side high green, side low orange.
        // Custom (PO_) boxes take their group's colour; the editor's selected box is magenta.
        private static Color ColorFor(ArmorPlateCollider plate, BoxCollider box)
        {
            EArmorPlateCollider plateType = plate.ArmorPlateColliderType;
            string type = plateType.ToString();
            bool isMain = box.transform == plate.transform;
            bool isCustom = PlateShapeBuilder.TryGetBoxIndex(box.transform, out int index);

            if (isCustom && PlateShapeEditor.IsSelected(plateType, index)) return new Color(1f, 0f, 1f, 0.6f);

            if (type.Contains("_chest") || type.EndsWith("_front"))
            {
                if (isMain || isCustom) return new Color(1f, 0f, 0f, Alpha);
                switch (box.name.ToLowerInvariant())
                {
                    case "left": return new Color(1f, 1f, 0f, Alpha);
                    case "right": return new Color(0f, 1f, 1f, Alpha);
                    case "top": return new Color(1f, 1f, 1f, Alpha);
                    default: return new Color(0.5f, 0f, 0.5f, Alpha);
                }
            }
            if (type.Contains("_back")) return new Color(0f, 0.3f, 1f, Alpha);
            if (type.EndsWith("_high")) return new Color(0f, 1f, 0f, Alpha);
            if (type.EndsWith("_low")) return new Color(1f, 0.5f, 0f, Alpha);
            return new Color(0.5f, 0f, 0.5f, Alpha);
        }
    }
}
