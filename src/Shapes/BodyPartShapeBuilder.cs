using EFT;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace PlatesOverhaul.Shapes
{
    // Turns PlateShapeStore.BodyPartShapes into colliders on a player's body parts (Realism/docs/Assembly/Body-Part-Colliders.md).
    // Unlike plate boxes, these are extra BoxColliders on the body part's own GameObject, not child GameObjects: melee only
    // looks for the BallisticCollider on the hit collider's own GameObject, so a child box would never take melee damage.
    // Same GameObject also means the HitCollider layer, KnifeCollider's "own collider" check and the spirit pass just work.
    internal static class BodyPartShapeBuilder
    {
        // Soft armour never lists these zones (no item in the server database does), so they are the torso's armour gap.
        public static readonly EBodyPartColliderType[] EditableTypes =
        {
            EBodyPartColliderType.LeftSideChestUp,
            EBodyPartColliderType.RightSideChestUp,
        };

        // Our boxes per body part, in data order (list index = box index).
        private static readonly Dictionary<BodyPartCollider, List<BoxCollider>> _added = new Dictionary<BodyPartCollider, List<BoxCollider>>();
        // Vanilla colliders we turned off, so Reset never re-enables one EFT turned off itself.
        private static readonly HashSet<Collider> _disabledVanilla = new HashSet<Collider>();

        public static void Apply(Player player)
        {
            PlayerBones? bones = player?.PlayerBones;
            if (bones == null || bones.BodyPartColliders == null) return;

            if (player!.IsYourPlayer) Prune();

            foreach (BodyPartCollider part in bones.BodyPartColliders)
            {
                if (part != null) ApplyPart(bones, part);
            }
        }

        // Rebuilds one body part type on every live player (dev editor).
        public static void Rebuild(EBodyPartColliderType type)
        {
            foreach (Player player in PlateShapeBuilder.AlivePlayers())
            {
                PlayerBones? bones = player.PlayerBones;
                if (bones == null || bones.BodyPartColliders == null) continue;

                foreach (BodyPartCollider part in bones.BodyPartColliders)
                {
                    if (part != null && part.BodyPartColliderType == type) ApplyPart(bones, part);
                }
            }
        }

        public static void RebuildAll()
        {
            foreach (Player player in PlateShapeBuilder.AlivePlayers()) Apply(player);
        }

        public static bool IsDrawn(EBodyPartColliderType type) => EditableTypes.Contains(type) || PlateShapeStore.BodyPartShapes.ContainsKey(type);

        // What currently takes hits for this body part: our boxes if it has any, else the vanilla collider.
        public static IEnumerable<Collider> ActiveColliders(BodyPartCollider part)
        {
            if (_added.TryGetValue(part, out List<BoxCollider> boxes))
            {
                foreach (BoxCollider box in boxes)
                {
                    if (box != null) yield return box;
                }
            }
            else if (part.Collider != null && part.Collider.enabled)
            {
                yield return part.Collider;
            }
        }

        public static int IndexOf(BodyPartCollider part, Collider collider) =>
            _added.TryGetValue(part, out List<BoxCollider> boxes) && collider is BoxCollider box ? boxes.IndexOf(box) : -1;

        // The vanilla collider of this type as a data box (its bounds in the body part's local space), from any live player.
        public static BoxShape? VanillaBox(EBodyPartColliderType type)
        {
            foreach (Player player in PlateShapeBuilder.AlivePlayers())
            {
                BodyPartCollider? part = player.PlayerBones?.BodyPartColliders?.FirstOrDefault(p => p != null && p.BodyPartColliderType == type);
                Collider? vanilla = part?.Collider;
                if (vanilla == null) continue;

                Vector3 center = vanilla switch
                {
                    BoxCollider b => b.center,
                    SphereCollider s => s.center,
                    CapsuleCollider c => c.center,
                    _ => Vector3.zero
                };
                // If the collider sits on another GameObject, move its centre into the body part's space (size ignores any rotation between them).
                if (vanilla.transform != part!.transform) center = part.transform.InverseTransformPoint(vanilla.transform.TransformPoint(center));

                return new BoxShape { position = BoxShape.FromVector(center), size = BoxShape.FromVector(BodyPartCollider.GetBounds(vanilla).size) };
            }
            return null;
        }

        private static void ApplyPart(PlayerBones bones, BodyPartCollider part)
        {
            ResetPart(bones, part);

            if (!PlateShapeStore.BodyPartShapes.TryGetValue(part.BodyPartColliderType, out BodyPartShape shape) || shape.boxes.Count == 0) return;

            Collider vanilla = part.Collider;
            var boxes = new List<BoxCollider>(shape.boxes.Count);
            foreach (BoxShape box in shape.boxes)
            {
                var collider = part.gameObject.AddComponent<BoxCollider>();
                collider.center = box.Position;
                collider.size = box.Size;
                if (vanilla != null)
                {
                    collider.isTrigger = vanilla.isTrigger;
                    collider.sharedMaterial = vanilla.sharedMaterial;
                }

                bones.BodyPartCollidersHashSet.Add(collider);
                boxes.Add(collider);
            }
            _added[part] = boxes;

            if (vanilla != null && vanilla.enabled)
            {
                vanilla.enabled = false;
                _disabledVanilla.Add(vanilla);
            }
        }

        private static void ResetPart(PlayerBones bones, BodyPartCollider part)
        {
            if (_added.TryGetValue(part, out List<BoxCollider> boxes))
            {
                foreach (BoxCollider box in boxes)
                {
                    if (box == null) continue;
                    bones.BodyPartCollidersHashSet.Remove(box);
                    // Immediate, so a gizmo redraw in the same frame can't find a dying collider.
                    Object.DestroyImmediate(box);
                }
                _added.Remove(part);
            }

            Collider vanilla = part.Collider;
            if (vanilla != null && _disabledVanilla.Remove(vanilla)) vanilla.enabled = true;
        }

        // The local player is set up first in a raid: drop references left over from the previous raid.
        private static void Prune()
        {
            foreach (BodyPartCollider dead in _added.Keys.Where(p => p == null).ToList()) _added.Remove(dead);
            _disabledVanilla.RemoveWhere(c => c == null);
        }
    }
}
