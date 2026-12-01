using EFT;
using EFT.Ballistics;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using HarmonyLib;
using PlatesOverhaul.Diagnostics;
using SPT.Reflection.Patching;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace PlatesOverhaul.Patches
{
    // Diagnostic-only patches: they log, they never change behaviour.
    // Each answers an open question in Realism/docs/Assembly/Armor-Plate-Colliders.md.

    // Q: order of PlayerBones.Awake vs Player.SetupHitColliders (hashset filled before setup?).
    public class PlayerBonesAwakePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(PlayerBones), nameof(PlayerBones.Awake));
        }

        [PatchPostfix]
        private static void PatchPostfix(PlayerBones __instance)
        {
            if (!PluginConfig.EnableDiagnostics.Value) return;
            Logger.LogInfo($"[Diag] PlayerBones.Awake id={__instance.GetInstanceID()} frame={Time.frameCount} plates={__instance.ArmorPlateColliders?.Length ?? 0} hashset={__instance.BodyPartCollidersHashSet.Count}");
        }
    }

    // Q: prefab layout (parent bone, local transform, box size, child colliders, BodyPartType,
    // ColliderCenter), plus who calls SetupHitColliders (stack trace, first call only).
    public class SetupHitCollidersPatch : ModulePatch
    {
        private static bool _loggedStack;
        private static bool _dumpedBot;

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(Player), nameof(Player.SetupHitColliders));
        }

        [PatchPostfix]
        private static void PatchPostfix(Player __instance)
        {
            if (!PluginConfig.EnableDiagnostics.Value) return;

            Logger.LogInfo($"[Diag] Player.SetupHitColliders {PlateDump.Describe(__instance)} frame={Time.frameCount} PlayerBones id={(__instance.PlayerBones != null ? __instance.PlayerBones.GetInstanceID() : 0)}");

            if (!_loggedStack)
            {
                _loggedStack = true;
                Logger.LogInfo($"[Diag] SetupHitColliders call stack:\n{Environment.StackTrace}");
            }

            // Full dump for the local player and the first bot (to check bots share the layout); one line for other bots.
            bool fullDump = __instance.IsYourPlayer || !_dumpedBot;
            if (!__instance.IsYourPlayer) _dumpedBot = true;

            if (fullDump || PluginConfig.DumpAllBots.Value)
            {
                Logger.LogInfo(PlateDump.DumpPlates(__instance));
                Logger.LogInfo(PlateDump.DumpBodyParts(__instance));
            }
        }
    }

    // Verifies activation: which plates the worn armour enables (local player only, logged on change).
    public class SetArmorPlateCollidersStatePatch : ModulePatch
    {
        private static EArmorPlateCollider? _lastMask;

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(PlayerBones), nameof(PlayerBones.SetArmorPlateCollidersState));
        }

        [PatchPostfix]
        private static void PatchPostfix(PlayerBones __instance, EArmorPlateCollider activeCollidersMask)
        {
            if (!PluginConfig.EnableDiagnostics.Value) return;

            Player player = __instance.GetComponentInParent<Player>();
            if (player == null || !player.IsYourPlayer) return;
            if (_lastMask == activeCollidersMask) return;
            _lastMask = activeCollidersMask;

            var sb = new StringBuilder();
            sb.Append($"[Diag] SetArmorPlateCollidersState LOCAL mask={(short)activeCollidersMask} ({activeCollidersMask}) active:");
            foreach (ArmorPlateCollider plate in __instance.ArmorPlateColliders)
            {
                if (plate != null && plate.gameObject.activeSelf) sb.Append($" {plate.ArmorPlateColliderType}");
            }
            Logger.LogInfo(sb.ToString());
        }
    }

    // Verifies hit resolution: which Collider was hit and which plate / body part it resolved to.
    // Logs BlockedBy/DeflectedBy directly: EFT's DamageInfo.Penetrated (BlockedBy == null || DeflectedBy == null) is true for almost every hit.
    public class PlateApplyHitPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(ArmorPlateCollider), nameof(ArmorPlateCollider.ApplyHit));
        }

        [PatchPostfix]
        private static void PatchPostfix(ArmorPlateCollider __instance, DamageInfo damageInfo, PlayerHitInfo __result)
        {
            if (!PluginConfig.EnableDiagnostics.Value) return;

            Collider hit = damageInfo.HitCollider;
            string hitName = hit == null ? "<null>" : (hit == __instance.Collider ? $"main '{hit.name}'" : $"child '{hit.name}'");
            Logger.LogInfo($"[Diag] Plate hit {__instance.ArmorPlateColliderType} on {__instance.PlayerProfileID}: collider={hitName} bodyPart={__instance.BodyPartType} forward={damageInfo.IsForwardHit} blocked={damageInfo.BlockedBy != null} deflected={damageInfo.DeflectedBy != null} dmgIn={damageInfo.Damage:F1} material={(__result != null ? __result.Material.ToString() : "<no result>")}");
        }
    }

    // Logs every shot that reaches a player or bot (Player.ApplyShot, called by BodyPartCollider/ArmorPlateCollider.ApplyHit):
    // victim, shooter, hit collider, body part, collider zone, plate, damage before/after armour, penetration, blocked/deflected,
    // the armour items that matched the hit (with durability after), and the body part's health after.
    // fire = BallisticsCalculator fire index (one per round fired; fragments/ricochets of a round share it), frag = fragment index,
    // so two lines with different fire indexes are two bullets. The worn armour that did NOT match is listed with its zones and
    // plate mask, to show why it wasn't involved. ammoArmorDmg is the ammo's armour-damage stat, not damage dealt.
    // The prefix captures the values before armour; the postfix reads damageInfo after ProceedDamageThroughArmor changed it.
    // Not called for ClientPlayer (its override doesn't call base), so observed/Fika players aren't logged.
    public class PlayerApplyShotPatch : ModulePatch
    {
        private static readonly List<ArmorComponent> _armor = new List<ArmorComponent>();

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(Player), nameof(Player.ApplyShot));
        }

        [PatchPrefix]
        private static void PatchPrefix(DamageInfo damageInfo, out Vector2 __state)
        {
            __state = new Vector2(damageInfo.Damage, damageInfo.PenetrationPower);
        }

        [PatchPostfix]
        private static void PatchPostfix(Player __instance, DamageInfo damageInfo, EBodyPart bodyPartType, EBodyPartColliderType colliderType, EArmorPlateCollider armorPlateCollider, ShotId shotId, PlayerHitInfo __result, Vector2 __state)
        {
            if (!PluginConfig.EnableDiagnostics.Value) return;

            string shooter = damageInfo.Player?.iPlayer is Player p ? PlateDump.Describe(p) : "<none>";
            string collider = damageInfo.HitCollider != null ? damageInfo.HitCollider.name : "<null>";
            string plate = armorPlateCollider == 0 ? "none" : armorPlateCollider.ToString();

            var sb = new StringBuilder();
            sb.Append($"[Diag] Shot fire={damageInfo.FireIndex} frag={shotId._fragmentIndex} frame={Time.frameCount} {PlateDump.Describe(__instance)} by {shooter}: type={damageInfo.DamageType} collider='{collider}' part={bodyPartType} zone={colliderType} plate={plate} forward={damageInfo.IsForwardHit} point={PlateDump.F(damageInfo.HitPoint)}");

            if (__result == null)
            {
                // Victim already dead, or the shooting bot's ShouldApplyDamage refused it.
                sb.Append(" -> ignored (no hit info)");
                Logger.LogInfo(sb.ToString());
                return;
            }

            sb.Append($" weapon={(damageInfo.Weapon != null ? damageInfo.Weapon.LocalizedShortName() : "<none>")} pen={__state.y:F1} dmgIn={__state.x:F1} dmgOut={damageInfo.Damage:F1} ammoArmorDmg={damageInfo.ArmorDamage:F2}");
            sb.Append($" blocked={damageInfo.BlockedBy != null} deflected={damageInfo.DeflectedBy != null} material={__result.Material}");

            // Same list and match test EFT uses in ProceedDamageThroughArmor (includes soft armour inserts in vest slots).
            _armor.Clear();
            __instance.Inventory.GetPutOnArmorsNonAlloc(_armor);
            var unmatched = new StringBuilder();
            sb.Append(" armor=[");
            bool first = true;
            foreach (ArmorComponent armor in _armor)
            {
                if (!armor.ShotMatches(colliderType, armorPlateCollider))
                {
                    if (unmatched.Length > 0) unmatched.Append(", ");
                    unmatched.Append($"{armor.Item.LocalizedShortName()} zones({string.Join("/", armor.ArmorColliders)}) plates({(short)armor.ArmorPlateCollidersMask})");
                    continue;
                }
                if (!first) sb.Append(", ");
                first = false;
                sb.Append($"{armor.Item.LocalizedShortName()} class {armor.ArmorClass} dur {armor.Repairable.Durability:F1}/{armor.Repairable.MaxDurability:F0}");
            }
            sb.Append($"] notMatched=[{unmatched}]");
            _armor.Clear();

            if (__instance.HealthController != null)
            {
                ValueStruct health = __instance.HealthController.GetBodyPartHealth(bodyPartType);
                sb.Append($" health {bodyPartType}={health.Current:F1}/{health.Maximum:F0}");
            }

            Logger.LogInfo(sb.ToString());
        }
    }

    // One line per armour piece that actually processes a hit (ArmorComponent.ApplyDamage, called from
    // Player.ProceedDamageThroughArmor for each matching piece until one blocks; later matches only scale Damage by BluntThroughput
    // and aren't logged here). Logged before the [Diag] Shot line of the same hit (same fire index).
    public class ArmorApplyDamagePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(ArmorComponent), nameof(ArmorComponent.ApplyDamage));
        }

        [PatchPrefix]
        private static void PatchPrefix(ArmorComponent __instance, ref DamageInfo damageInfo, out Vector3 __state)
        {
            __state = new Vector3(damageInfo.Damage, damageInfo.PenetrationPower, __instance.Repairable.Durability);
        }

        [PatchPostfix]
        private static void PatchPostfix(ArmorComponent __instance, ref DamageInfo damageInfo, EBodyPartColliderType colliderType, EArmorPlateCollider armorPlateCollider, float __result, Vector3 __state)
        {
            if (!PluginConfig.EnableDiagnostics.Value) return;

            string id = __instance.Item.Id;
            bool blockedHere = damageInfo.BlockedBy == id;
            bool deflectedHere = damageInfo.DeflectedBy == id;
            string plate = armorPlateCollider == 0 ? "none" : armorPlateCollider.ToString();

            Logger.LogInfo($"[Diag]   Armor fire={damageInfo.FireIndex} {__instance.Item.LocalizedShortName()} class {__instance.ArmorClass} ({__instance.Template.ArmorType}, {__instance.Material}) zone={colliderType} plate={plate}: " +
                $"{(blockedHere ? "BLOCKED" : deflectedHere ? "DEFLECTED" : "penetrated")} dmg {__state.x:F1}->{damageInfo.Damage:F1} pen {__state.y:F1}->{damageInfo.PenetrationPower:F1} " +
                $"dur {__state.z:F1}->{__instance.Repairable.Durability:F1}/{__instance.Repairable.MaxDurability:F0} (returned {__result:F2})");
        }
    }

    // Q: can a melee swing register on the owner's own plate colliders?
    // AllCollidersNotYours only compares plate GameObjects, so an own child box would return true.
    // Logs whenever the knife cast touches any of the owner's plate colliders, with the result.
    public class KnifeAllCollidersNotYoursPatch : ModulePatch
    {
        private static readonly AccessTools.FieldRef<KnifeCollider, Player> _owner =
            AccessTools.FieldRefAccess<KnifeCollider, Player>("Owner");

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(KnifeCollider), nameof(KnifeCollider.AllCollidersNotYours));
        }

        [PatchPostfix]
        private static void PatchPostfix(KnifeCollider __instance, Collider hitCollider, bool __result)
        {
            if (!PluginConfig.EnableDiagnostics.Value) return;

            Player owner = _owner(__instance);
            if (owner == null) return;

            if (PlateDump.IsOwnPlateCollider(owner.PlayerBones, hitCollider, out ArmorPlateCollider? plate))
            {
                bool isChild = plate != null && hitCollider.transform != plate.transform;
                Logger.LogWarning($"[Diag] Knife cast of {PlateDump.Describe(owner)} touched OWN plate {plate?.ArmorPlateColliderType} ({(isChild ? "child" : "plate GO")} '{hitCollider.name}'), AllCollidersNotYours={__result}");
            }
        }
    }
}
