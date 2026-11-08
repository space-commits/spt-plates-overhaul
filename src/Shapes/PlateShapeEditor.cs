using BepInEx.Configuration;
using PlatesOverhaul.Diagnostics;
using System;
using System.Linq;
using UnityEngine;

namespace PlatesOverhaul.Shapes
{
    // Dev-only in-raid shape editor (REQUIREMENTS FR3A). Entries are IsAdvanced (hidden in ConfigurationManager unless
    // "Advanced settings" is ticked) and every handler does nothing unless "Enable Shape Editor" is on.
    // Edits go to PlateShapeStore.Shapes, are rebuilt on every live player and redrawn; "Save To File" writes the JSON.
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

        public static EArmorPlateCollider SelectedType =>
            Enum.TryParse(_plateType.Value, out EArmorPlateCollider type) ? type : EArmorPlateCollider.Plate_Granit_SAPI_chest;

        public static int SelectedIndex => _boxIndex.Value;

        public static bool IsSelected(EArmorPlateCollider type, int index) => Enabled && type == SelectedType && index == SelectedIndex;

        public static void Bind(ConfigFile config)
        {
            int order = 100;

            _fileDirectory = config.Bind(Section, "Shapes File Directory", "", Desc("Folder plate_shapes.json is loaded from and saved to. Leave blank for the plugin folder. Set it to the project's src\\Resources folder so saves go straight into the source file (builds then deploy it). Press Reload From File after changing it.", order + 1));

            _enabled = config.Bind(Section, "Enable Shape Editor", false, Desc("Dev only. Enables every entry in this section and turns plate gizmos on. The selected box is drawn magenta.", order--));
            _enabled.SettingChanged += (_, _) =>
            {
                if (_enabled.Value)
                {
                    LoadSelection();
                    if (!PluginConfig.ShowPlateGizmos.Value) { PluginConfig.ShowPlateGizmos.Value = true; return; }
                }
                PlateGizmos.Redraw();
            };

            string[] typeNames = Enum.GetNames(typeof(EArmorPlateCollider));
            _plateType = config.Bind(Section, "Plate Type", typeNames[0], Desc("Plate type to edit.", order--, new AcceptableValueList<string>(typeNames)));
            _plateType.SettingChanged += (_, _) => OnSelectionChanged();

            _boxIndex = config.Bind(Section, "Box Index", 0, Desc("Box of the selected plate type to edit (clamped to the type's box count).", order--, new AcceptableValueRange<int>(0, MaxBoxes - 1)));
            _boxIndex.SettingChanged += (_, _) => OnSelectionChanged();

            _position = BindVector("Position", -0.6f, 0.6f, 0f, box => box.position, "Box centre in the plate's local space (m).", ref order);
            _rotation = BindVector("Rotation", -180f, 180f, 0f, box => box.rotation, "Box rotation in the plate's local space (Euler degrees).", ref order);
            _size = BindVector("Size", 0.005f, 0.8f, 0.1f, box => box.size, "Full box size (m).", ref order);

            _removeVanillaChildren = config.Bind(Section, "Remove Vanilla Children", false, Desc("Turn off the vanilla child boxes (chest Left/Right/Top) for the selected type.", order--));
            _removeVanillaChildren.SettingChanged += (_, _) =>
            {
                if (!Enabled || _syncing) return;
                PlateShapeStore.GetOrCreate(SelectedType).removeVanillaChildren = _removeVanillaChildren.Value;
                Refresh(SelectedType);
            };

            BindButton("Add Box", "Adds a box to the selected type and selects it: a copy of the selected box offset 2 cm, or of the vanilla main box if the type has none.", AddBox, ref order);
            BindButton("Delete Box", "Deletes the selected box. Deleting the last one brings back the vanilla main box.", DeleteBox, ref order);
            BindButton("Reload From File", "Reloads plate_shapes.json and rebuilds every plate.", Reload, ref order);
            BindButton("Save To File", "Writes the current shapes to plate_shapes.json in the Shapes File Directory (plugin folder if blank; a build overwrites that copy).", PlateShapeStore.Save, ref order);

            ConfigEntry<float>[] BindVector(string label, float min, float max, float fallback, Func<BoxShape, float[]> field, string description, ref int o)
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
                        BoxShape? box = SelectedBox();
                        if (box == null) return;
                        field(box)[component] = entry.Value;
                        Refresh(SelectedType);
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
            PlateGizmos.Redraw();
        }

        // Clamps the index and loads the selected type/box into the entries.
        private static void LoadSelection()
        {
            _syncing = true;
            try
            {
                PlateShapeStore.Shapes.TryGetValue(SelectedType, out PlateShape? shape);
                int count = shape?.boxes.Count ?? 0;
                if (_boxIndex.Value > Math.Max(0, count - 1)) _boxIndex.Value = Math.Max(0, count - 1);

                _removeVanillaChildren.Value = shape?.removeVanillaChildren ?? false;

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

        private static BoxShape? SelectedBox()
        {
            if (!PlateShapeStore.Shapes.TryGetValue(SelectedType, out PlateShape shape)) return null;
            int index = _boxIndex.Value;
            return index >= 0 && index < shape.boxes.Count ? shape.boxes[index] : null;
        }

        private static void Refresh(EArmorPlateCollider type)
        {
            PlateShapeBuilder.Rebuild(type);
            PlateGizmos.Redraw();
        }

        private static void AddBox()
        {
            EArmorPlateCollider type = SelectedType;
            PlateShape shape = PlateShapeStore.GetOrCreate(type);
            if (shape.boxes.Count >= MaxBoxes)
            {
                Plugin.Log.LogWarning($"Shape editor: {type} already has {MaxBoxes} boxes.");
                return;
            }

            BoxShape box;
            BoxShape? selected = SelectedBox();
            if (selected != null)
            {
                box = selected.Clone();
                box.position[0] += 0.02f;
            }
            else if (shape.boxes.Count > 0)
            {
                box = shape.boxes[shape.boxes.Count - 1].Clone();
                box.position[0] += 0.02f;
            }
            else
            {
                box = VanillaMainBox(type);
            }
            box.name = shape.boxes.Count == 0 ? "main" : $"box{shape.boxes.Count}";
            shape.boxes.Add(box);

            _syncing = true;
            _boxIndex.Value = shape.boxes.Count - 1;
            _syncing = false;

            LoadSelection();
            Refresh(type);
            Plugin.Log.LogInfo($"Shape editor: added box {shape.boxes.Count - 1} to {type}.");
        }

        private static void DeleteBox()
        {
            EArmorPlateCollider type = SelectedType;
            if (!PlateShapeStore.Shapes.TryGetValue(type, out PlateShape shape)) return;
            int index = _boxIndex.Value;
            if (index < 0 || index >= shape.boxes.Count) return;

            shape.boxes.RemoveAt(index);
            LoadSelection();
            Refresh(type);
            Plugin.Log.LogInfo($"Shape editor: deleted box {index} from {type} ({shape.boxes.Count} left).");
        }

        private static void Reload()
        {
            PlateShapeStore.Load();
            PlateShapeBuilder.RebuildAll();
            LoadSelection();
            PlateGizmos.Redraw();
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
