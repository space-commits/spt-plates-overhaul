# Plate Colliders – Implementation Plan

**Written:** 2026-11-07
**Background:** [Armor Plate Colliders](../../../Realism/docs/Assembly/Armor-Plate-Colliders.md), especially *Runtime findings*

| Part | Covers | Status |
|---|---|---|
| **Part 1 – Gizmos** (steps 1–5) | REQUIREMENTS FR4: draw the plate boxes for verification | Steps 1–3 implemented and verified in raid 2026-11-07. Step 4 (hit markers) not done. |
| [**Part 2 – Custom plate shapes**](#part-2--custom-plate-shapes) (steps 6–11) | FR1, FR1A, FR2, FR3, FR3A: remove the chest gap-fillers, JSON-defined multi-box plates, dev-only live editor | Steps 6–10 implemented 2026-11-07 (builds; not yet verified in raid) |

# Part 1 – Gizmos

## Goal

Draw every plate `BoxCollider` in raid, so we can see where the vanilla plate hitboxes actually sit before changing them. Specifically:

1. Confirm the dumped layout looks right on the body: chest main box plus `Left`/`Right`/`Top`, the back box, and the side boxes.
2. Settle the open **axis** question: does the child named `Left` sit on the character's left (local z = lateral)?
3. See whether the right-low side plate's 3.5 cm offset is visible and whether it looks intended.
4. Check that logged hits land inside the drawn boxes, especially the child-box hits.
5. Keep the same tool for tuning custom shapes later (FR4.2–FR4.4).

The tool only draws; it doesn't change any collider.

## Approach

Use `RealismCommonLib.Utils.DebugGizmos.SingleObjects.VisualizeBoxCollider`. It already fits:
- It creates a cube primitive matching the box's `center`, `size` and rotation.
- It removes the cube's collider.
- It **parents the cube to the collider's transform**.

Parenting gives us FR4.2 and FR4.3 for free:
- The cube follows the bone as the body animates.
- It hides when EFT deactivates the plate GameObject: when the plate is removed, when durability reaches 0, or when `CorpseRagdoll` disables plates on death.
- It's destroyed with the player.

So the plates project only has to decide **when** to create the cubes, **which colour** each gets, and **how to remove them** when the option is turned off.

## Step 1 – Small common-lib changes to `VisualizeBoxCollider`

File: `spt-realism-common-lib/src/Utils/Gizmos.cs` (~142). No in-scope project calls it today (checked: Realism, stance-overhaul, FOV-Fix, plates-overhaul), so these changes are safe.

| Change | Why |
|---|---|
| Return the created `GameObject` instead of `void` | We need a handle to destroy the cubes when the option is turned off |
| Optional `Color? color = null` parameter (falls back to `GetColor(colliderName)`) | `GetColor` returns opaque magenta for every plate name, including `left`/`right`/`top`, so main and child boxes would look the same |
| Use `DestroyImmediate` for the cube's collider instead of `Destroy` | `Destroy` is deferred to the end of the frame. If a plate is already active when the cube is created (option turned on mid-raid), the main box's cube would have a live `BoxCollider` for one frame. Its parent is the plate GameObject, so `Shot.TryGetBallisticCollider` would treat it as a plate hit |
| Scale from `lossyScale` and drop the `* PluginConfig.test1.Value` factor | `test1` is a dev slider (default 1). If it's changed, the drawn boxes silently go out of scale. The dump showed scale 1 throughout, so this is a correctness fix rather than a visible one |
| Name the cube (`"Gizmo_" + colliderName`) and turn off shadow casting | Easier to find in hierarchy dumps, and the cube doesn't cast shadows on the body |

Risk to check on the first run: `Shader.Find("Transparent/Diffuse")` might not be included in EFT's build. If it returns null, `new Material(null)` throws. `VisualizeSphereCollider` uses `"Standard"`, so fall back to that (opaque but fine) if the transparent shader is missing. Log once which one was used.

Sketch:
```csharp
public static GameObject VisualizeBoxCollider(BoxCollider boxCollider, string colliderName, Color? color = null)
{
    GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
    cube.name = "Gizmo_" + colliderName;
    UnityEngine.Object.DestroyImmediate(cube.GetComponent<Collider>());

    Transform t = boxCollider.transform;
    cube.transform.position = t.TransformPoint(boxCollider.center);
    cube.transform.rotation = t.rotation;
    cube.transform.localScale = Vector3.Scale(t.lossyScale, boxCollider.size);

    Shader shader = Shader.Find("Transparent/Diffuse") ?? Shader.Find("Standard");
    var renderer = cube.GetComponent<Renderer>();
    renderer.material = new Material(shader) { color = color ?? GetColor(colliderName) };
    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

    cube.transform.SetParent(t, true);
    return cube;
}
```

## Step 2 – `PlateGizmos` in the plates project

New file: `src/Diagnostics/PlateGizmos.cs`, a static class with:

- `List<GameObject> _gizmos` and `HashSet<Player> _drawnPlayers`.
- `Draw(Player player)`: skip if already drawn, or if `player.PlayerBones?.ArmorPlateColliders` is null or empty (plate-less `PlayerBones` exist; see Runtime findings). For each plate, for each `BoxCollider` in `plate.GetComponentsInChildren<BoxCollider>(true)`, call `VisualizeBoxCollider(box, box.name, ColorFor(plate, box))` and store the result.
- `Clear()`: destroy every stored GameObject that isn't Unity-null, then clear both collections.
- `DrawAllAlive()`: for each player in `Singleton<GameWorld>.Instance.AllAlivePlayersList`, call `Draw`. Used when the option is turned on mid-raid.

Gizmos are created even while a plate is inactive (`includeInactive: true`). They stay hidden until EFT activates that plate, so no per-frame work is needed.

### Colours

Colours are by role, so a glance answers the layout and axis questions:

| Box | Colour |
|---|---|
| Chest main box (both chest types) | red |
| Chest child `Left` | yellow |
| Chest child `Right` | cyan |
| Chest child `Top` | white |
| Back main box | blue |
| Side boxes, `_high` types | green |
| Side boxes, `_low` types | orange |

Use semi-transparent alpha (about 0.35) if the transparent shader is available. Group by the `ArmorPlateColliderType` name: `_chest`, `_back`, `_side_*_high/low`.

Several plate types share identical geometry: both chest types, both back types, and left high and low. Their cubes overlap exactly, but only one of each set is active at a time for a given rig, so this is fine.

## Step 3 – When to draw

- **New patch** `PlateGizmoSetupPatch`, a postfix on `Player.SetupHitColliders`. Use the same target as the diagnostic patch, but keep it a separate class so the diagnostics can be removed later without touching gizmos. If the option is on, call `PlateGizmos.Draw(__instance)`. This covers the local player and bots: bots go through the same method, and filtering must not use `IsAI`, which is still false at this point.
- **Config toggle:** `PluginConfig.ShowPlateGizmos` (`bool`, Debug section, default `false`). In `SettingChanged`:
  - on: `PlateGizmos.DrawAllAlive()`
  - off: `PlateGizmos.Clear()`
- **Raid end:** clear `_gizmos` and `_drawnPlayers` when the game world is destroyed (or simply on the next `SetupHitColliders` with a new local player), so the collections don't hold dead references across raids.
  - *Implemented as:* `Draw` prunes Unity-null cubes and players whenever the local player is set up. Nothing is cleared outright, so bots that were already drawn are unaffected.

## Step 4 – Optional: hit markers

To check that hits land inside the drawn boxes, extend the existing `PlateApplyHitPatch`. When `ShowPlateGizmos` is on, spawn a small temporary sphere at `damageInfo.HitPoint` with `DebugGizmos.SingleObjects.Sphere(point, 0.02f, colourOfHitBox, temporary: true, expiretime: 10f)`. Colour it like the box that was hit (`damageInfo.HitCollider`).

Pitfall: `DebugGizmos.SingleObjects.Sphere` returns null unless `DebugGizmos.DrawGizmos` is true. That static field is initialised once from common lib's `EnableGeneralLogging`. Either set `DebugGizmos.DrawGizmos = true` when the toggle turns on, or create the sphere directly in `PlateGizmos`.

The sphere stays at the world hit point while the body moves on. That's expected; it marks where the bullet struck at that moment.

## Step 5 – Verification checklist (in raid)

Bots are the easiest targets to inspect, since the local player's torso is mostly out of view in first person. Look down for the local player's chest and side boxes.

- [ ] Boxes appear only for equipped plates. Removing a plate from the rig hides its boxes, and re-inserting shows them again (matches the `SetArmorPlateCollidersState` log).
- [ ] Boxes follow the body through crouch, prone, lean and sprint without drifting off the torso.
- [ ] Chest: red main box over the sternum, yellow `Left` on the character's **left** flank, cyan `Right` on the right, white `Top` along the upper edge. Record the result in the assembly doc (it resolves the axis question).
- [ ] Back: one blue box over the back. Check whether it covers the whole back and how far it extends.
- [ ] Sides: green/orange boxes under the arms. Compare left-low vs right-low height (the 3.5 cm offset).
- [ ] Hit markers (step 4) sit inside the box the log names, including `Left`/`Right`/`Top` hits.
- [ ] On death the boxes disappear (corpse disables plates).
- [ ] Toggling the option off removes every cube, and toggling it on mid-raid redraws all alive players.
- [ ] No errors in the log (shader lookup, null `PlayerBones`).

Write the findings, plus screenshots if useful, into `Realism/docs/Assembly/Armor-Plate-Colliders.md` under *Runtime findings*, and close the axis and right-low open questions.

## Files (part 1)

| File | Change |
|---|---|
| `spt-realism-common-lib/src/Utils/Gizmos.cs` | step 1 changes to `VisualizeBoxCollider` |
| `spt-plates-overhaul/src/Diagnostics/PlateGizmos.cs` | new: draw/clear/colour logic |
| `spt-plates-overhaul/src/Patches/GizmoPatches.cs` | new: `PlateGizmoSetupPatch` |
| `spt-plates-overhaul/src/Patches/DiagnosticPatches.cs` | optional step 4 hit marker in `PlateApplyHitPatch` |
| `spt-plates-overhaul/src/PluginConfig.cs` | `ShowPlateGizmos` + `SettingChanged` handler |
| `spt-plates-overhaul/src/Plugin.cs` | enable `PlateGizmoSetupPatch` |

## Out of scope (part 1)

- Drawing the body-part colliders (`PlayerBones.BodyPartColliders`) for context. The common lib's sphere and capsule visualisers have the same `test1`/`test2` scale factors and would need the same fixes.
- Custom shapes, the data file and runtime reload (FR1–FR3): see Part 2.
- Observed players (Fika).

---

# Part 2 – Custom plate shapes

**Status:** steps 6–10 implemented 2026-11-07. It builds but hasn't been verified in raid; step 11 is the checklist.

**Implementation notes:** changes from the plan below.
- **Patch file:** the patch lives in `src/Patches/PlateSetupPatch.cs`; `GizmoPatches.cs` is gone. `PlateShapeBuilder.Apply` is wrapped in a try/catch, so a shape error can't break player setup.
- **Box names:** box GameObjects are named `PO_<index>_<name>`. The index is how the gizmos find the editor's selected box.
- **Idempotent apply:** `Apply` resets each plate before building it, so pooled or reused bodies and rebuilds never stack boxes. Reset only re-enables the vanilla children it turned off itself.
- **Gizmos:** they're tracked per player. `Draw(player)` removes that player's cubes first, so it doubles as a redraw. The selected box is magenta, so the fallback colour for unknown boxes is now purple.
- **Sliders:** each slider writes only its own component. Values outside one slider's range, for example a rotation of 336°, aren't clamped when a different slider is moved.
- **The `Center` risk is resolved:** nothing in the assembly reads `Center`/`RealCenter`, so disabling the main collider is safe and the fallback isn't needed. See the assembly doc's Modding notes.
**Covers:**
- REQUIREMENTS FR1 (multi-box shapes), FR1A (remove the chest `Left`/`Right`/`Top`), FR2 (per-type placement)
- FR3 (JSON data, reload), FR3A (dev-only live editor)
- FR4.4 for custom boxes

## Goal

Each plate type gets its shape from a JSON file: any number of boxes, each with a position, rotation and size. The vanilla chest gap-fillers (`Left`, `Right`, `Top`) are removed. A dev-only editor lets us move, resize, add and delete boxes in raid, see the result live through the Part 1 gizmos, and save it back to the JSON file.

Everything in Part 2 follows the rules already verified in the assembly doc:
- New boxes are **direct children** of the plate GameObject.
- They are on the plate's layer (`HitCollider`).
- They are added to `PlayerBones.BodyPartCollidersHashSet`.
- They have no `BaseBallistic`.
- They're built in a `Player.SetupHitColliders` postfix.

Because they sit under the plate GameObject, EFT's own activation (equip, unequip, durability 0, corpse) turns them on and off, so no per-frame work is needed (NFR1).

## Step 6 – Data file

**Location.**
- Source: `src/Resources/plate_shapes.json`.
- Deploy: copy it next to the dll in `BepInEx\plugins\Realism`, the same way stance-overhaul does `curves.json`. That means a `Content` item, plus two more `Copy` lines in `PostBuildCopy`.

**Schema.** Entries are keyed by the `EArmorPlateCollider` name.
```json
{
  "version": 1,
  "plates": {
    "Plate_Granit_SAPI_chest": {
      "removeVanillaChildren": true,
      "boxes": [
        { "name": "upper", "position": [0.0232, 0.0150, 0.0], "rotation": [0, 0, 0], "size": [0.3855, 0.0928, 0.3100] },
        { "name": "lower", "position": [0.1500, 0.0150, 0.0], "rotation": [0, 0, 0], "size": [0.1000, 0.0928, 0.2500] }
      ]
    },
    "Plate_Korund_chest": { "removeVanillaChildren": true, "boxes": [] }
  }
}
```
The `upper`/`lower` boxes are only an example of a two-box shape, not proposed values.

**Field meaning.**

| Field | Meaning |
|---|---|
| Plate type missing | The plate stays fully vanilla (FR1.5). |
| `removeVanillaChildren` | Turns off the vanilla child boxes (the chest `Left`/`Right`/`Top`) for that type (FR1A). |
| `boxes` empty | Keep the vanilla main box. |
| `boxes` non-empty | These boxes **replace** the vanilla main box. |
| `position` | The box centre, in the plate GameObject's local space, in metres. |
| `rotation` | Local Euler angles in degrees, applied with `Quaternion.Euler`, so Unity's Z-X-Y order. |
| `size` | The full box extents, in metres. |

**Conventions.**
- The space is the plate GameObject's local space, not the bone's, so each type keeps its vanilla anchor and pivot. Explosions target that pivot.
- Each box gets its own GameObject, and the `BoxCollider` has `center = 0`. Rotating a box then turns it about its own centre, which is what the editor needs.
- Vectors are `float[3]` arrays, not `Vector3`. Newtonsoft can't serialise Unity's `Vector3` cleanly: it recurses into `normalized`.
- A vanilla main box maps exactly onto one data box: `position` = main `center`, `rotation` = 0, `size` = main `size`. The dumped values are in the assembly doc's layout table.

**Initial content.** Both chest types get `removeVanillaChildren: true` and `boxes: []`. No other types are listed.

Shipping this changes exactly one thing compared with vanilla: the armpit and torso-top boxes are gone. FR1A is met before any shape is tuned. Shapes are then built up with the editor (step 10).

## Step 7 – Loading and saving

New file: `src/Shapes/PlateShapeData.cs`.
- Plain classes: `PlateShapeFile { int version; Dictionary<string, PlateShape> plates; }`, `PlateShape { bool removeVanillaChildren; List<BoxShape> boxes; }`, and `BoxShape { string name; float[] position, rotation, size; }`.

New file: `src/Shapes/PlateShapeStore.cs`, a static class.
- `Dictionary<EArmorPlateCollider, PlateShape> Shapes` holds the in-memory data. Builder and editor both use it.
- `Load()`:
  - Reads the file next to the dll (`Path.GetDirectoryName(typeof(Plugin).Assembly.Location)`).
  - Parses the keys with `Enum.TryParse`. An unknown key logs a warning and is skipped.
  - Validates every vector: 3 components, and every size component > 0. A bad box logs a warning and is skipped.
  - A missing file or a parse error logs a warning and leaves `Shapes` empty, so every plate stays vanilla (FR3.4).
  - Called from `Plugin.Awake`.
- `Save()`: writes `Shapes` back to the same file with `Formatting.Indented`, and logs the path.

csproj: add a `Newtonsoft.Json` reference (`EscapeFromTarkov_Data\Managed\Newtonsoft.Json.dll`, `Private=false`). It ships with EFT.

## Step 8 – Building the colliders

New file: `src/Shapes/PlateShapeBuilder.cs`, a static class.

`Apply(Player player)`. Return early if `PlayerBones?.ArmorPlateColliders` is null or empty, since plate-less `PlayerBones` exist. Then, for each plate whose type is in `Shapes`:
1. **Gap-fillers:** if `removeVanillaChildren` is set, call `SetActive(false)` on each direct child that has a `Collider` and wasn't created by us.
   - EFT only ever toggles the plate GameObject, never its children, so this lasts.
   - The Part 1 gizmo cubes under those children hide with them.
2. **Main box:** if `boxes` isn't empty, set `plate.Collider.enabled = false`. This follows the existing modding note: disable, don't destroy.
3. **New boxes:** for each box:
   - Create `new GameObject("PO_" + name)`, then `SetParent(plate.transform, false)`, then set `localPosition` and `localRotation`.
   - Set `layer = plate.gameObject.layer`.
   - Add a `BoxCollider` with `center = 0` and `size` from the data.
   - Add it to `player.PlayerBones.BodyPartCollidersHashSet`.

   The plate is inactive at setup, so the new box stays inactive until EFT activates the plate.

`Reset(Player player, EArmorPlateCollider? type = null)`. This undoes `Apply` for one type or for all types, so the editor can rebuild:
- Remove every `PO_` child from the hashset, then `DestroyImmediate` it. An immediate destroy means a gizmo redraw in the same frame can't find a dying collider.
- Re-enable `plate.Collider`.
- Call `SetActive(true)` on the vanilla children.

`Rebuild(type)` runs `Reset` and then `Apply` for that one type on every player in `AllAlivePlayersList`. Bots that spawn later read the in-memory data in `Apply`, so they pick up edits automatically.

**Patch.** One postfix on `Player.SetupHitColliders`: `PlateShapeBuilder.Apply(player)`, then `PlateGizmos.Draw(player)` if gizmos are on.
- This replaces Part 1's `PlateGizmoSetupPatch`, so the order is fixed and the gizmos see the final boxes.
- Rename the class to `PlateSetupPatch`.

**Hit behaviour needs no code.**
- A hit on a `PO_` box resolves to the parent plate through `Shot.TryGetBallisticCollider`'s parent lookup, the same as the vanilla children.
- When two boxes of one plate overlap, `IsIgnoreSameCollider` skips the second collider of the same ballistic, so the bullet isn't counted twice (FR1.4).

## Step 9 – Gizmo changes

In `PlateGizmos`:
- **Skip disabled colliders** (`!box.enabled`). Otherwise the replaced main box would still be drawn.
- **Colour custom boxes by group:** chest red, back blue, side high green, side low orange. The vanilla `Left`/`Right`/`Top` colours stay for comparison when `removeVanillaChildren` is off.
- **Highlight the selected box:** the editor's selected box is drawn magenta (FR3A.5). `ColorFor` checks the box against `PlateShapeEditor.SelectedType`/`SelectedIndex`, matched by plate type and `PO_` child order.
- **`Redraw()`** = `Clear()` + `DrawAllAlive()`. The editor calls it after every change, so cubes always match the current box size. A cube's scale is baked in when it's created, so a size change needs a new cube.

## Step 10 – Dev-only shape editor

New file: `src/Shapes/PlateShapeEditor.cs`. It holds the config bindings and the handlers.

**Hiding it.**
- Config section `Dev - Plate Shape Editor`. Every entry has `ConfigurationManagerAttributes { IsAdvanced = true }`, so ConfigurationManager only lists them with *Advanced settings* ticked.
- Copy `ConfigurationManagerAttributes.cs` from stance-overhaul. The common lib's copy is `internal`.
- A master entry, `Enable Shape Editor` (default `false`), gates everything: every handler returns early unless it's on.
- Turning it on also sets `ShowPlateGizmos = true`.

**Entries.**

| Entry | Type | Behaviour |
|---|---|---|
| `Enable Shape Editor` | bool | master switch (above) |
| `Plate Type` | string, `AcceptableValueList` of the 12 enum names | selects the type, and loads the selected box into the sliders |
| `Box Index` | int, 0–15 | selects a box, clamped to the type's box count; also loads the sliders |
| `Position X/Y/Z` | float, −0.6…0.6 | edits the selected box |
| `Rotation X/Y/Z` | float, −180…180 | edits the selected box |
| `Size X/Y/Z` | float, 0.005…0.8 | edits the selected box |
| `Remove Vanilla Children` | bool | edits `removeVanillaChildren` for the selected type |
| `Add Box` | bool button | appends a box and selects it (see below) |
| `Delete Box` | bool button | removes the selected box. Deleting the last one brings back the vanilla main box. |
| `Reload From File` | bool button | `PlateShapeStore.Load()`, then rebuild all types (FR3.3) |
| `Save To File` | bool button | `PlateShapeStore.Save()` (FR3A.4) |

- **`Add Box`:** copies the selected box, offset by 2 cm along local x. If the type has no boxes yet, it copies the vanilla main box (its `center`/`size`, read from `plate.Collider`), so a new shape starts out identical to vanilla.
- **"Buttons"** are `bool` entries whose handler does the action, then sets the entry back to `false`.
- **Syncing the sliders:** when the selection changes, the selected box's values are written into the nine sliders under a `_syncing` flag. The slider handlers return early while it's set, so loading doesn't write back.
- **Live apply:** each edit goes to `PlateShapeStore.Shapes`, then `PlateShapeBuilder.Rebuild(selectedType)`, then `PlateGizmos.Redraw()`.
  - Slider drags fire many changes per second. Each rebuild touches about 12 boxes per player, which is fine for a dev tool.
- The dev values also persist in the BepInEx `.cfg` file. That's harmless, because the master switch defaults to off.

**Editing workflow.**
1. Equip a rig with the plate type you want to edit, or find a bot wearing it.
2. Turn on the editor.
3. Pick the type, then add, move and resize boxes until the shape fits.
4. Save.
5. Copy the saved file back to `src/Resources/plate_shapes.json`.

Pitfall: the next build copies `src/Resources/plate_shapes.json` over the deployed file. **Saved edits are lost if they aren't copied back before building.**

## Step 11 – Verification checklist (in raid)

- [ ] With the initial file, the chest `Left`/`Right`/`Top` boxes are gone on the local player and on bots, and shots to the armpits or the top of the torso no longer log a plate hit.
- [ ] With the file missing or broken, everything is vanilla and a warning is logged.
- [ ] A type with custom boxes hides the vanilla main box (no gizmo, no hits), and the new boxes appear only while that plate is worn.
- [ ] Hits on every `PO_` box log the correct plate type, `BodyPartType`, `Material=BodyArmor`, and blocked/deflected as expected.
- [ ] One bullet through two overlapping boxes of the same plate logs one hit.
- [ ] Own shots never hit own `PO_` boxes, for example when firing while leaning or prone. This checks the hashset.
- [ ] Removing and re-inserting a plate, durability reaching 0, and death all hide the new boxes, the same as vanilla.
- [ ] Editor: slider changes move the highlighted box live; add, delete, reload and save work; the saved JSON reloads to the same shape.
- [ ] Editor off: none of the dev entries do anything.

## Files (part 2)

| File | Change |
|---|---|
| `src/Resources/plate_shapes.json` | new: the initial data (chest `removeVanillaChildren`) |
| `spt-plates-overhaul.csproj` | Newtonsoft reference; copy the json to output and plugins |
| `src/Shapes/PlateShapeData.cs` | new: JSON classes |
| `src/Shapes/PlateShapeStore.cs` | new: load, validate, save |
| `src/Shapes/PlateShapeBuilder.cs` | new: apply, reset, rebuild |
| `src/Shapes/PlateShapeEditor.cs` | new: dev config entries and handlers |
| `src/ConfigurationManagerAttributes.cs` | copied from stance-overhaul |
| `src/Diagnostics/PlateGizmos.cs` | skip disabled colliders, group colours for `PO_` boxes, selection highlight, `Redraw()` |
| `src/Patches/PlateSetupPatch.cs` | replaces `GizmoPatches.cs`: build, then draw |
| `src/Plugin.cs` / `src/PluginConfig.cs` | load the store, bind the editor, enable `PlateSetupPatch` |

## Risks and open questions

- ~~**The disabled main collider's `Center`.**~~ Resolved 2026-11-07: there are no callers, so disabling is safe. `BodyPartCollider.Center` returns `Collider.bounds.center`, and a disabled collider's bounds are empty at the world origin.
  - Before step 8, grep the Assembly for callers that read `.Center` on plates.
  - If there are any, keep the main collider enabled and shrink it to the first data box instead. That only works when that box has no rotation, because the collider shares the plate's transform.
- **Viewing a static body.** Bots move, and in first person your own torso is mostly out of view, which makes fine tuning awkward. The options are a freecam mod, or a later dev-only way to hold a bot still. Not planned yet.
- **Explosion coverage** still aims at each plate's pivot, which doesn't move (known constraint).
- **Per-item shapes** (REQUIREMENTS open question 1) aren't covered: shapes are per `EArmorPlateCollider` value.

## Out of scope (part 2)

- Moving the plate GameObject or its pivot.
- Per-item shapes.
- Observed players (Fika).
- Melee self-hits on own boxes (shelved).
