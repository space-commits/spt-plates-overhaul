using Comfort.Common;
using EFT;
using System.Collections.Generic;
using UnityEngine;

namespace PlatesOverhaul.Shapes
{
    // Turns PlateShapeStore data into colliders on a player's plates (Realism/docs/Assembly/Armor-Plate-Colliders.md, Modding notes):
    // new boxes are direct children of the plate GameObject, on its layer, registered in BodyPartCollidersHashSet, with no BaseBallistic,
    // so hits resolve to the plate and EFT's own SetActive on the plate turns them on and off.
    internal static class PlateShapeBuilder
    {
        public const string Prefix = "PO_";

        // Vanilla children we turned off, so Reset only re-enables those.
        private static readonly HashSet<GameObject> _disabledChildren = new HashSet<GameObject>();

        // Builds every plate of the player from the data. Idempotent: each plate is reset first (pooled/reused bodies, rebuilds).
        public static void Apply(Player player)
        {
            PlayerBones? bones = player?.PlayerBones;
            if (bones == null || bones.ArmorPlateColliders == null || bones.ArmorPlateColliders.Length == 0) return;

            if (player!.IsYourPlayer) _disabledChildren.RemoveWhere(go => go == null);

            foreach (ArmorPlateCollider plate in bones.ArmorPlateColliders)
            {
                if (plate != null) ApplyPlate(bones, plate);
            }
        }

        // Rebuilds one plate type on every live player (dev editor).
        public static void Rebuild(EArmorPlateCollider type)
        {
            foreach (Player player in AlivePlayers())
            {
                PlayerBones? bones = player.PlayerBones;
                if (bones == null || bones.ArmorPlateColliders == null) continue;

                foreach (ArmorPlateCollider plate in bones.ArmorPlateColliders)
                {
                    if (plate != null && plate.ArmorPlateColliderType == type) ApplyPlate(bones, plate);
                }
            }
        }

        public static void RebuildAll()
        {
            foreach (Player player in AlivePlayers()) Apply(player);
        }

        // Any live player's plate of this type (to read the vanilla main box).
        public static ArmorPlateCollider? FindPlate(EArmorPlateCollider type)
        {
            foreach (Player player in AlivePlayers())
            {
                ArmorPlateCollider[]? plates = player.PlayerBones?.ArmorPlateColliders;
                if (plates == null) continue;
                foreach (ArmorPlateCollider plate in plates)
                {
                    if (plate != null && plate.ArmorPlateColliderType == type) return plate;
                }
            }
            return null;
        }

        // Box index from the "PO_<index>_<name>" GameObject name.
        public static bool TryGetBoxIndex(Transform t, out int index)
        {
            index = -1;
            string name = t.name;
            if (!name.StartsWith(Prefix)) return false;
            int end = name.IndexOf('_', Prefix.Length);
            return end > Prefix.Length && int.TryParse(name.Substring(Prefix.Length, end - Prefix.Length), out index);
        }

        private static void ApplyPlate(PlayerBones bones, ArmorPlateCollider plate)
        {
            ResetPlate(bones, plate);

            if (!PlateShapeStore.Shapes.TryGetValue(plate.ArmorPlateColliderType, out PlateShape shape)) return;

            Transform plateTransform = plate.transform;

            if (shape.removeVanillaChildren)
            {
                for (int i = 0; i < plateTransform.childCount; i++)
                {
                    GameObject child = plateTransform.GetChild(i).gameObject;
                    if (child.activeSelf && child.GetComponent<Collider>() != null)
                    {
                        child.SetActive(false);
                        _disabledChildren.Add(child);
                    }
                }
            }

            if (shape.boxes.Count == 0) return;

            Collider main = plate.Collider;
            if (main != null) main.enabled = false;

            for (int i = 0; i < shape.boxes.Count; i++)
            {
                BoxShape box = shape.boxes[i];

                var go = new GameObject($"{Prefix}{i}_{box.name}");
                go.layer = plate.gameObject.layer;
                go.transform.SetParent(plateTransform, false);
                go.transform.localPosition = box.Position;
                go.transform.localRotation = Quaternion.Euler(box.Rotation);
                go.transform.localScale = Vector3.one;

                var collider = go.AddComponent<BoxCollider>();
                collider.center = Vector3.zero;
                collider.size = box.Size;
                if (main != null) collider.isTrigger = main.isTrigger;

                bones.BodyPartCollidersHashSet.Add(collider);
            }
        }

        // Undoes ApplyPlate: removes our boxes, re-enables the main box and the vanilla children we turned off.
        private static void ResetPlate(PlayerBones bones, ArmorPlateCollider plate)
        {
            Transform plateTransform = plate.transform;
            for (int i = plateTransform.childCount - 1; i >= 0; i--)
            {
                GameObject child = plateTransform.GetChild(i).gameObject;
                if (child.name.StartsWith(Prefix))
                {
                    foreach (Collider collider in child.GetComponents<Collider>())
                    {
                        bones.BodyPartCollidersHashSet.Remove(collider);
                    }
                    // Immediate, so a gizmo redraw in the same frame can't find a dying collider.
                    Object.DestroyImmediate(child);
                }
                else if (_disabledChildren.Remove(child))
                {
                    child.SetActive(true);
                }
            }

            if (plate.Collider != null) plate.Collider.enabled = true;
        }

        private static IEnumerable<Player> AlivePlayers()
        {
            GameWorld gameWorld = Singleton<GameWorld>.Instance;
            if (gameWorld == null || gameWorld.AllAlivePlayersList == null) yield break;
            foreach (Player player in gameWorld.AllAlivePlayersList)
            {
                if (player != null) yield return player;
            }
        }
    }
}
