# Plates Overhaul – Requirements

**Status:** draft (2026-11-07)
**Project:** `spt-plates-overhaul` (BepInEx client plugin, SPT 4.1.x, depends on `spt-realism-common-lib`)
**EFT background:** [Armor Plate Colliders](../../Realism/docs/Assembly/Armor-Plate-Colliders.md) (assembly investigation)

## Goal

Bring back the armor plate hitboxes from older versions of Tarkov:

- Each plate type gets its own collider placement (higher, lower, wider and so on), instead of every plate type sharing one rectangle.
- A plate is built from **several box colliders**, so it can take a realistic plate outline (shooter's cut corners, a narrower top, a tapered bottom and so on) instead of one rectangle.

## Background (current behaviour)

- A plate hitbox is an `ArmorPlateCollider` component on the player body, one per `EArmorPlateCollider` value (12 values: Granit SAPI chest/back, Granit SSAPI side L/R high/low, Korund chest, 6B13 back, Korund side L/R high/low).
- The game turns a plate's GameObject on when the player wears armour (a plate, or a vest/rig with built-in armour) whose template lists that plate type and still has durability. A bullet hitting an active plate collider counts as a hit on that plate, and EFT handles the rest (penetration, blunt damage, durability).
- Today there are effectively only three plate shapes, confirmed by an in-game dump on 2026-11-07:
  - **Chest** (Granit SAPI and Korund, identical): one main box plus `Left`/`Right` flank panels and a `Top` cap, under `Base HumanSpine3`.
  - **Back** (SAPI and 6B13, identical): one box, under `Base HumanSpine3`.
  - **Side** (all 8 types): one identical box each, under `Base HumanSpine2`. High and low only differ for the right-low slot (3.5 cm lower).
- EFT supports a plate made of several child colliders, and the chest plate already uses this. Hits on a child collider resolve to the parent `ArmorPlateCollider`, and this was confirmed in-game. The full analysis and exact transforms are in the linked doc.
- Seen with the gizmos (2026-11-07): the chest children are not part of the plate's outline.
  - `Left`/`Right` cover the armpits.
  - `Top` sits on top of the torso and bridges the front and rear plates.

  BSG added these to seal the body completely with plate hitboxes. That isn't how it used to be, and it isn't realistic. The actual front and rear plates are each still a single box.

## Functional requirements

### FR1 – Multi-box plate shapes
- FR1.1 Each plate type (`EArmorPlateCollider`) can be given **any number** of box colliders that together form the plate shape.
- FR1.2 Each box has a configurable **size**, **position** (local offset) and **rotation**, relative to the plate's anchor.
- FR1.3 A bullet hitting any box of a plate must behave exactly as a hit on that plate does in vanilla: same armour item matched, same penetration, blunt damage, durability loss and hit effects.
- FR1.4 A single bullet must not be counted twice by boxes of the same plate (for example where two boxes overlap, or when it passes through two of them).
- FR1.5 With no custom shape defined for a plate type, that plate keeps its vanilla collider unchanged.

### FR1A – Remove the vanilla chest gap-fillers
- FR1A.1 Remove the vanilla chest plate's `Left`, `Right` and `Top` child boxes from both chest types (`Plate_Granit_SAPI_chest`, `Plate_Korund_chest`), so the armpits and the top of the torso are no longer plate hitboxes.
- FR1A.2 Removing them is set per plate type in the data file (FR3), not hard-coded, so it can be switched off to compare against vanilla.
- FR1A.3 Removing the children doesn't by itself change the main chest box. That box keeps its vanilla geometry unless a custom shape replaces it (FR1).

### FR2 – Per-plate-type placement
- FR2.1 Each plate type has its own shape and placement, so for example a Korund chest plate can sit higher or lower than a Granit SAPI chest plate.
- FR2.2 The custom boxes are only active when vanilla would activate that plate type. They follow the game's existing enable/disable logic (equip, unequip, durability reaching zero, death or corpse).

### FR3 – Configuration
- FR3.1 Shapes are defined in a **JSON file** shipped next to the dll, so they can be tuned without recompiling. Nothing about the shapes is hard-coded.
- FR3.2 Per plate type, the data holds:
  - the number of boxes;
  - each box's position, size and rotation;
  - whether the vanilla child boxes are removed (FR1A).
- FR3.3 Changes can be reloaded from the file at runtime, so shapes can be tuned in raid while visualised.
- FR3.4 A missing or invalid file, or a missing plate type entry, falls back to vanilla for the affected plates, with a logged warning. It never breaks the raid.

### FR3A – Dev-only shape editor
- FR3A.1 A developer-only set of config options edits shapes in raid. It is hidden or ignored unless a dev mode option is on, so normal users never see it or trigger it.
- FR3A.2 Select a plate type and one of its boxes, then move, rotate and resize that box. Changes apply in real time to every live player wearing that plate type.
- FR3A.3 Add a new box to the selected plate type, and delete the selected box.
- FR3A.4 Save the current shapes back to the JSON file.
- FR3A.5 With gizmos on, the selected box is highlighted so it's clear which box is being edited.

### FR4 – Debug visualisation
- FR4.1 A BepInEx config option (debug category) toggles visualisation of plate boxes using the common lib's debug gizmos (`RealismCommonLib.DebugGizmos`).
- FR4.2 The visualisation matches each box's real world size, position and rotation, and follows the body as it animates.
- FR4.3 The visualisation is only shown for active plates, and turning the option off removes it.
- FR4.4 (Desirable) Each plate type, or chest/back/side group, has its own colour.

### FR5 – Who gets the new hitboxes
- FR5.1 The new hitboxes apply to the local player **and to bots**. Bots are `Player` instances in SPT and are hit through the same code path.
- FR5.2 Corpses behave as in vanilla: EFT disables plate colliders when the ragdoll starts.

## Non-functional requirements

- NFR1 No per-frame allocation or per-frame work in the hit path. Boxes are created once per player and enabled/disabled with the vanilla plate GameObject.
- NFR2 Don't change EFT's damage maths. The mod only changes collider geometry; armour behaviour stays EFT's.
- NFR3 Same build setup as the rest of the workspace (netstandard2.1, deployed to `BepInEx\plugins\Realism`).

## Known constraints and risks (from the assembly investigation)

- The custom boxes must be **direct children** of the plate's `ArmorPlateCollider` GameObject. EFT only looks one level up from the hit collider to find the plate.
- New colliders must be added to `PlayerBones.BodyPartCollidersHashSet`. Otherwise the player's own bullets can hit their own plate, because self-hit filtering uses that set and it is only filled in `PlayerBones.Awake`.
- New colliders must be on the `HitCollider` layer. EFT only sets that layer on children that exist when it sets up hit colliders.
- Bots report `IsAI == false` when `Player.SetupHitColliders` runs, so tell bots from the local player with `IsYourPlayer`.
- Grenade/explosion plate protection aims at the plate GameObject's **pivot**, not its boxes. Moving the boxes doesn't move that point.
- `KnifeCollider.AllCollidersNotYours` only compares against the plate GameObject itself, not its children, so in theory the player's own melee could register on their own child plate boxes. *Shelved 2026-11-07: not a practical concern.* The diagnostic patch still logs it if it happens.
- ~~The common lib's `VisualizeBoxCollider` scales by `PluginConfig.test1.Value` and uses `localScale`.~~ Fixed 2026-11-07 (gizmo plan, step 1).
- The common lib's `PlayerEvents.OnPlayerInitRef` currently only fires for the local player (`PlayerInitPatch` has a `TODO` for bots), so FR5.1 needs a bot hook.

## Open questions (to decide)

1. **Per plate type or per item?** EFT picks the plate collider by `EArmorPlateCollider` value from the item template. All SAPI-class chest plates share `Plate_Granit_SAPI_chest`, for example. Is a shape per enum value enough, or should particular plate items or vests have their own shapes (needing swaps based on the equipped item)?
2. ~~**Replace or supplement?**~~ Answered 2026-11-07:
   - The chest `Left`/`Right`/`Top` children are removed (FR1A).
   - When a plate type has a custom shape, its boxes replace the vanilla main box. With no custom shape, the main box stays.
3. ~~**Anchor:** which bone each plate GameObject is parented to and its vanilla box size.~~ Answered: chest and back plates sit under `Base HumanSpine3`, side plates under `Base HumanSpine2`. Exact transforms are in the linked doc.
4. **Reference data:** what source gives the old shapes and placements (old prefab dumps, screenshots, real plate dimensions)?
5. ~~**Config format:**~~ Answered 2026-11-07: a JSON file (FR3), plus the dev-only in-raid editor that saves back to it (FR3A).
6. **Fika/observed players:** out of scope for now? `ObservedPlayerView` sets up plate colliders its own way.

## Out of scope

- Changing armour stats, armour classes, penetration or blunt damage formulas.
- Soft armour zones (`EBodyPartColliderType` body-part colliders).
- Helmets and face shields.
