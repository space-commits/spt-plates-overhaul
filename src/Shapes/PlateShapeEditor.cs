using BepInEx.Configuration;
using PlatesOverhaul.Diagnostics;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace PlatesOverhaul.Shapes
{
    // Dev-only in-raid shape editor (REQUIREMENTS FR3A). Entries are IsAdvanced (hidden in ConfigurationManager unless
    // "Advanced settings" is ticked) and every handler does nothing unless "Enable Shape Editor" is on.
    // Edits go to PlateShapeStore (plates, or the armpit body parts), are rebuilt on every live player and redrawn;
    // "Save To File" writes the JSON.
    internal static class PlateShapeEditor
    {
        private const string Section = "Dev - Plate Shape Editor";
        private const int MaxBoxes = 16;

#pragma warning disable CS8618
        private static ConfigEntry<string> _fileDirectory;
        private static ConfigEntry<bool> _enabled;
        private static ConfigEntry<string> _plateType;
        private static ConfigEntry<int> _boxIndex;
        private static ConfigEntry<bool> _removeVanillaChildren;
        private static ConfigEntry<float>[] _position;
        private static ConfigEntry<float>[] _rotation;
        private static ConfigEntry<float>[] _size;
#pragma warning restore CS8618

        // Set while loading the selection into the entries, so their handlers don't write back.
        private static bool _syncing;

        public static bool Enabled => _enabled != null && _enabled.Value;

        // Directory plate_shapes.json is loaded from and saved to; blank = plugin folder (same convention as common lib's curve file path).
        public static string FileDirectory => _fileDirectory?.Value ?? string.Empty;

        // The "Plate Type" entry also lists the armpit body parts; plate and body part enum names don't overlap.
        private static EBodyPartColliderType? SelectedBodyPart =>
            Enum.TryParse(_plateType.Value, out EBodyPartColliderType part) && BodyPartShapeBuilder.EditableTypes.Contains(part) ? part : (EBodyPartColliderType?)null;

        public static EArmorPlateCollider SelectedType =>
            Enum.TryParse(_plateType.Value, out EArmorPlateCollider type) ? type : EArmorPlateCollider.Plate_Granit_SAPI_chest;

        public static int SelectedIndex => _boxIndex.Value;

        public static bool IsSelected(EArmorPlateCollider type, int index) => Enabled && SelectedBodyPart == null && type == SelectedType && index == SelectedIndex;

        public static bool IsSelected(EBodyPartColliderType part, int index) => Enabled && SelectedBodyPart == part && index == SelectedIndex;

        public static void Bind(ConfigFile config)
        {
            int order = 100;

            _fileDirectory = config.Bind(Section, "Shapes File Directory", "", Desc("Folder plate_shapes.json is loaded from and saved to. Leave blank for the plugin folder. Set it to the project's src\\Resources folder so saves go straight into the source file (builds then deploy it). Press Reload From File after changing it.", order + 1));

            _enabled = config.Bind(Section, "Enable Shape Editor", false, Desc("Dev only. Enables every entry in this section and turns on the gizmos for the selected target (plate or body part gizmos). The selected box is drawn magenta.", order--));
            _enabled.SettingChanged += (_, _) =>
            {
                if (_enabled.Value)
                {
                    LoadSelection();
                    ShowSelectionGizmos();
                }
                PlateGizmos.Redraw();
            };

            string[] typeNames = Enum.GetNames(typeof(EArmorPlateCollider))
                .Concat(BodyPartShapeBuilder.EditableTypes.Select(p => p.ToString()))
                .ToArray();
            _plateType = config.Bind(Section, "Plate Type", typeNames[0], Desc("Plate type to edit, or an armpit hitbox (LeftSideChestUp, RightSideChestUp). Armpit boxes can't be rotated: they share the body part's rotation.", order--, new AcceptableValueList<string>(typeNames)));
            _plateType.SettingChanged += (_, _) => OnSelectionChanged();

            _boxIndex = config.Bind(Section, "Box Index", 0, Desc("Box of the selected plate type to edit (clamped to the type's box count).", order--, new AcceptableValueRange<int>(0, MaxBoxes - 1)));
            _boxIndex.SettingChanged += (_, _) => OnSelectionChanged();

            _position = BindVector("Position", -0.6f, 0.6f, 0f, box => box.position, true, "Box centre in the plate's (or body part's) local space (m).", ref order);
            _rotation = BindVector("Rotation", -180f, 180f, 0f, box => box.rotation, false, "Box rotation in the plate's local space (Euler degrees). Ignored for armpit boxes.", ref order);
            _size = BindVector("Size", 0.005f, 0.8f, 0.1f, box => box.size, true, "Full box size (m).", ref order);

            _removeVanillaChildren = config.Bind(Section, "Remove Vanilla Children", false, Desc("Turn off the vanilla child boxes (chest Left/Right/Top) for the selected type. Plates only.", order--));
            _removeVanillaChildren.SettingChanged += (_, _) =>
            {
                if (!Enabled || _syncing || SelectedBodyPart != null) return;
                PlateShapeStore.GetOrCreate(SelectedType).removeVanillaChildren = _removeVanillaChildren.Value;
                Refresh();
            };

            BindButton("Add Box", "Adds a box to the selected type and selects it: a copy of the selected box offset 2 cm, or of the vanilla main box (armpit: the vanilla collider's bounds) if the type has none.", AddBox, ref order);
            BindButton("Delete Box", "Deletes the selected box. Deleting the last one brings back the vanilla main box (armpit: the vanilla collider).", DeleteBox, ref order);
            BindButton("Reload From File", "Reloads plate_shapes.json and rebuilds every plate.", Reload, ref order);
            BindButton("Save To File", "Writes the current shapes to plate_shapes.json in the Shapes File Directory (plugin folder if blank; a build overwrites that copy).", PlateShapeStore.Save, ref order);

            ConfigEntry<float>[] BindVector(string label, float min, float max, float fallback, Func<BoxShape, float[]> field, bool bodyParts, string description, ref int o)
            {
                var entries = new ConfigEntry<float>[3];
                string[] axes = { "X", "Y", "Z" };
                for (int i = 0; i < 3; i++)
                {
                    int component = i;
                    ConfigEntry<float> entry = config.Bind(Section, $"{label} {axes[i]}", fallback, Desc(description, o--, new AcceptableValueRange<float>(min, max)));
                    // Writes only its own component, so values outside a slider's range elsewhere in the box aren't clamped.
                    entry.SettingChanged += (_, _) =>
                    {
                        if (!Enabled || _syncing) return;
                        if (!bodyParts && SelectedBodyPart != null) return;
                        BoxShape? box = SelectedBox();
                        if (box == null) return;
                        field(box)[component] = entry.Value;
                        Refresh();
                    };
                    entries[i] = entry;
                }
                return entries;
            }

            void BindButton(string name, string description, Action action, ref int o)
            {
                ConfigEntry<bool> entry = config.Bind(Section, name, false, Desc(description, o--));
                entry.SettingChanged += (_, _) =>
                {
                    if (!entry.Value) return;
                    entry.Value = false;
                    if (Enabled) action();
                };
            }
        }

        private static void OnSelectionChanged()
        {
            if (!Enabled || _syncing) return;
            LoadSelection();
            ShowSelectionGizmos();
            PlateGizmos.Redraw();
        }

        // Turns on the gizmo toggle the selected target needs (each toggle's handler redraws too, harmless for a dev tool).
        private static void ShowSelectionGizmos()
        {
            if (SelectedBodyPart != null) PluginConfig.ShowBodyPartGizmos.Value = true;
            else PluginConfig.ShowPlateGizmos.Value = true;
        }

        // Clamps the index and loads the selected type/box into the entries.
        private static void LoadSelection()
        {
            _syncing = true;
            try
            {
                int count = SelectedBoxes(false)?.Count ?? 0;
                if (_boxIndex.Value > Math.Max(0, count - 1)) _boxIndex.Value = Math.Max(0, count - 1);

                PlateShape? plate = null;
                if (SelectedBodyPart == null) PlateShapeStore.Shapes.TryGetValue(SelectedType, out plate);
                _removeVanillaChildren.Value = plate?.removeVanillaChildren ?? false;

                BoxShape? box = SelectedBox();
                if (box == null) return;
                for (int i = 0; i < 3; i++)
                {
                    _position[i].Value = box.position[i];
                    _rotation[i].Value = box.rotation[i];
                    _size[i].Value = box.size[i];
                }
            }
            finally
            {
                _syncing = false;
            }
        }

        private static string SelectedName => SelectedBodyPart?.ToString() ?? SelectedType.ToString();

        // Box list of the selected plate type or body part; create adds an empty entry if there is none.
        private static List<BoxShape>? SelectedBoxes(bool create)
        {
            if (SelectedBodyPart is EBodyPartColliderType part)
            {
                if (create) return PlateShapeStore.GetOrCreate(part).boxes;
                return PlateShapeStore.BodyPartShapes.TryGetValue(part, out BodyPartShape bodyPart) ? bodyPart.boxes : null;
            }
            if (create) return PlateShapeStore.GetOrCreate(SelectedType).boxes;
            return PlateShapeStore.Shapes.TryGetValue(SelectedType, out PlateShape plate) ? plate.boxes : null;
        }

        private static BoxShape? SelectedBox()
        {
            List<BoxShape>? boxes = SelectedBoxes(false);
            int index = _boxIndex.Value;
            return boxes != null && index >= 0 && index < boxes.Count ? boxes[index] : null;
        }

        private static void Refresh()
        {
            if (SelectedBodyPart is EBodyPartColliderType part) BodyPartShapeBuilder.Rebuild(part);
            else PlateShapeBuilder.Rebuild(SelectedType);
            PlateGizmos.Redraw();
        }

        private static void AddBox()
        {
            List<BoxShape> boxes = SelectedBoxes(true)!;
            if (boxes.Count >= MaxBoxes)
            {
                Plugin.Log.LogWarning($"Shape editor: {SelectedName} already has {MaxBoxes} boxes.");
                return;
            }

            BoxShape box;
            BoxShape? selected = SelectedBox();
            if (selected != null)
            {
                box = selected.Clone();
                box.position[0] += 0.02f;
            }
            else if (boxes.Count > 0)
            {
                box = boxes[boxes.Count - 1].Clone();
                box.position[0] += 0.02f;
            }
            else
            {
                box = SelectedBodyPart is EBodyPartColliderType part ? VanillaBodyPartBox(part) : VanillaMainBox(SelectedType);
            }
            box.name = boxes.Count == 0 ? "main" : $"box{boxes.Count}";
            boxes.Add(box);

            _syncing = true;
            _boxIndex.Value = boxes.Count - 1;
            _syncing = false;

            LoadSelection();
            Refresh();
            Plugin.Log.LogInfo($"Shape editor: added box {boxes.Count - 1} to {SelectedName}.");
        }

        private static void DeleteBox()
        {
            List<BoxShape>? boxes = SelectedBoxes(false);
            int index = _boxIndex.Value;
            if (boxes == null || index < 0 || index >= boxes.Count) return;

            boxes.RemoveAt(index);
            LoadSelection();
            Refresh();
            Plugin.Log.LogInfo($"Shape editor: deleted box {index} from {SelectedName} ({boxes.Count} left).");
        }

        private static void Reload()
        {
            PlateShapeStore.Load();
            PlateShapeBuilder.RebuildAll();
            BodyPartShapeBuilder.RebuildAll();
            LoadSelection();
            PlateGizmos.Redraw();
        }

        private static BoxShape VanillaBodyPartBox(EBodyPartColliderType part)
        {
            BoxShape? box = BodyPartShapeBuilder.VanillaBox(part);
            if (box != null) return box;
            Plugin.Log.LogWarning($"Shape editor: no live {part} collider to copy the vanilla bounds from; using a 10 cm cube.");
            return new BoxShape();
        }

        // The vanilla main box of this type as a data box (position = collider centre, no rotation), from any live player.
        private static BoxShape VanillaMainBox(EArmorPlateCollider type)
        {
            if (PlateShapeBuilder.FindPlate(type)?.Collider is BoxCollider main)
            {
                return new BoxShape { position = BoxShape.FromVector(main.center), size = BoxShape.FromVector(main.size) };
            }
            Plugin.Log.LogWarning($"Shape editor: no live {type} plate to copy the vanilla box from; using a 10 cm cube.");
            return new BoxShape();
        }

        private static ConfigDescription Desc(string description, int order, AcceptableValueBase? range = null)
        {
            return new ConfigDescription(description, range, new ConfigurationManagerAttributes { IsAdvanced = true, Order = order });
        }
    }
}
