using EFT;
using HarmonyLib;
using PlatesOverhaul.Shapes;
using System;
using System.Text;
using UnityEngine;

namespace PlatesOverhaul.Diagnostics
{
    // Formatting helpers for the diagnostic patches. Answers the open questions in
    // Realism/docs/Assembly/Armor-Plate-Colliders.md (prefab layout of plate colliders).
    internal static class PlateDump
    {
        private static readonly AccessTools.FieldRef<BodyPartCollider, Func<Vector3>> _colliderCenter =
            AccessTools.FieldRefAccess<BodyPartCollider, Func<Vector3>>("ColliderCenter");

        public static string DumpPlates(Player player)
        {
            var sb = new StringBuilder();
            PlayerBones bones = player.PlayerBones;
            sb.AppendLine($"=== Plate colliders for {Describe(player)} (frame {Time.frameCount}) ===");

            if (bones == null)
            {
                sb.AppendLine("  PlayerBones is null");
                return sb.ToString();
            }

            ArmorPlateCollider[] plates = bones.ArmorPlateColliders;
            sb.AppendLine($"  PlayerBones.ArmorPlateColliders: {plates?.Length ?? 0}, BodyPartCollidersHashSet: {bones.BodyPartCollidersHashSet.Count}");
            if (plates == null) return sb.ToString();

            Transform root = player.gameObject.transform;
            foreach (ArmorPlateCollider plate in plates)
            {
                if (plate == null)
                {
                    sb.AppendLine("  <null plate entry>");
                    continue;
                }

                Transform t = plate.transform;
                sb.AppendLine($"  [{plate.ArmorPlateColliderType}] GO '{plate.name}' activeSelf={plate.gameObject.activeSelf} layer={LayerMask.LayerToName(plate.gameObject.layer)}");
                sb.AppendLine($"    path: {PathTo(t, root)}");
                sb.AppendLine($"    parent bone: {(t.parent != null ? t.parent.name : "<none>")}");
                sb.AppendLine($"    local pos={F(t.localPosition)} rot(euler)={F(t.localEulerAngles)} scale={F(t.localScale)} lossyScale={F(t.lossyScale)}");
                sb.AppendLine($"    BodyPartType={plate.BodyPartType} BodyPartColliderType={plate.BodyPartColliderType}");
                sb.AppendLine($"    ballistics: material={plate.TypeOfMaterial} penLevel={plate.PenetrationLevel} penChance={plate.PenetrationChance} ricochet={plate.RicochetChance} penDamageMod={plate.penetrationDamageMod}");
                sb.AppendLine($"    ColliderCenter func assigned={_colliderCenter(plate) != null}");
                sb.AppendLine($"    main Collider: {DescribeCollider(plate.Collider, t)}");
                sb.AppendLine($"    main Collider in hashset={plate.Collider != null && bones.BodyPartCollidersHashSet.Contains(plate.Collider)}");

                Collider[] all = plate.GetComponentsInChildren<Collider>(true);
                sb.AppendLine($"    colliders on GO + children (incl. inactive): {all.Length}");
                foreach (Collider c in all)
                {
                    bool isMain = c == plate.Collider;
                    int depth = Depth(c.transform, t);
                    sb.AppendLine($"      - {(isMain ? "[main] " : "")}depth={depth} {DescribeCollider(c, t)} inHashset={bones.BodyPartCollidersHashSet.Contains(c)} hasBaseBallistic={c.GetComponent<BaseBallistic>() != null}");
                }
            }

            return sb.ToString();
        }

        // Body-part (soft armour zone) colliders, for the armpit hitboxes: where each sits and what shape it is.
        public static string DumpBodyParts(Player player)
        {
            var sb = new StringBuilder();
            PlayerBones bones = player.PlayerBones;
            BodyPartCollider[]? parts = bones?.BodyPartColliders;
            sb.AppendLine($"=== Body part colliders for {Describe(player)}: {parts?.Length ?? 0} ===");
            if (parts == null) return sb.ToString();

            Transform root = player.gameObject.transform;
            foreach (BodyPartCollider part in parts)
            {
                if (part == null)
                {
                    sb.AppendLine("  <null body part entry>");
                    continue;
                }

                Transform t = part.transform;
                Rigidbody? body = part.GetComponent<Rigidbody>();
                sb.AppendLine($"  [{part.BodyPartColliderType}] {part.BodyPartType} GO '{part.name}' path={PathTo(t, root)} layer={LayerMask.LayerToName(part.gameObject.layer)}");
                sb.AppendLine($"    local pos={F(t.localPosition)} rot(euler)={F(t.localEulerAngles)} lossyScale={F(t.lossyScale)} childCount={t.childCount} rigidbody={(body != null ? (body.isKinematic ? "kinematic" : "dynamic") : "none")}");
                sb.AppendLine($"    ballistics: penLevel={part.PenetrationLevel} penChance={part.PenetrationChance} penDamageMod={part.penetrationDamageMod}");
                sb.AppendLine($"    main Collider: {DescribeCollider(part.Collider, t)}");
                foreach (Collider c in part.GetComponents<Collider>())
                {
                    if (c == part.Collider) continue;
                    bool custom = BodyPartShapeBuilder.IndexOf(part, c) >= 0;
                    sb.AppendLine($"    other collider on GO{(custom ? " (ours)" : "")}: {DescribeCollider(c, t)}");
                }
            }
            return sb.ToString();
        }

        public static string Describe(Player player)
        {
            if (player == null) return "<null player>";
            string kind = player.IsYourPlayer ? "LOCAL" : (player.IsAI ? "BOT" : "OTHER");
            return $"{kind} '{player.Profile?.Nickname}' ({player.ProfileId})";
        }

        public static string DescribeCollider(Collider? c, Transform relativeTo)
        {
            if (c == null) return "<null>";
            string shape;
            switch (c)
            {
                case BoxCollider b:
                    shape = $"Box center={F(b.center)} size={F(b.size)}";
                    break;
                case SphereCollider s:
                    shape = $"Sphere center={F(s.center)} radius={s.radius:F4}";
                    break;
                case CapsuleCollider cap:
                    shape = $"Capsule center={F(cap.center)} radius={cap.radius:F4} height={cap.height:F4} dir={cap.direction}";
                    break;
                case MeshCollider m:
                    shape = $"Mesh '{(m.sharedMesh != null ? m.sharedMesh.name : "<none>")}' convex={m.convex}";
                    break;
                default:
                    shape = c.GetType().Name;
                    break;
            }

            Transform ct = c.transform;
            string where = ct == relativeTo
                ? "on plate GO"
                : $"GO '{ct.name}' localPos={F(ct.localPosition)} localRot={F(ct.localEulerAngles)} localScale={F(ct.localScale)}";
            return $"{shape} enabled={c.enabled} trigger={c.isTrigger} layer={LayerMask.LayerToName(ct.gameObject.layer)} activeInHierarchy={ct.gameObject.activeInHierarchy} {where} worldBoundsSize={F(c.bounds.size)}";
        }

        public static bool IsOwnPlateCollider(PlayerBones bones, Collider c, out ArmorPlateCollider? plate)
        {
            plate = null;
            if (bones == null || bones.ArmorPlateColliders == null || c == null) return false;
            foreach (ArmorPlateCollider p in bones.ArmorPlateColliders)
            {
                if (p != null && (c.transform == p.transform || c.transform.IsChildOf(p.transform)))
                {
                    plate = p;
                    return true;
                }
            }
            return false;
        }

        public static string PathTo(Transform t, Transform root)
        {
            var sb = new StringBuilder(t.name);
            Transform p = t.parent;
            while (p != null && p != root)
            {
                sb.Insert(0, p.name + "/");
                p = p.parent;
            }
            return sb.ToString();
        }

        private static int Depth(Transform t, Transform ancestor)
        {
            int d = 0;
            while (t != null && t != ancestor)
            {
                d++;
                t = t.parent;
            }
            return d;
        }

        public static string F(Vector3 v) => $"({v.x:F4}, {v.y:F4}, {v.z:F4})";
    }
}
