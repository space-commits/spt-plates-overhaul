using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PlatesOverhaul.Shapes
{
    // Loads, validates and saves plate_shapes.json (next to the dll). The in-memory Shapes are what the builder applies
    // and what the dev editor edits. A missing/broken file, or a type without an entry, means vanilla for that plate.
    internal static class PlateShapeStore
    {
        public const string FileName = "plate_shapes.json";

        public static Dictionary<EArmorPlateCollider, PlateShape> Shapes { get; private set; } = new Dictionary<EArmorPlateCollider, PlateShape>();

        public static Dictionary<EBodyPartColliderType, BodyPartShape> BodyPartShapes { get; private set; } = new Dictionary<EBodyPartColliderType, BodyPartShape>();

        public static string PluginDirectory => Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? string.Empty;

        // The editor's "Shapes File Directory" if set, else the plugin folder.
        public static string FilePath
        {
            get
            {
                string directory = PlateShapeEditor.FileDirectory.Trim().Trim('"');
                return Path.Combine(string.IsNullOrWhiteSpace(directory) ? PluginDirectory : directory, FileName);
            }
        }

        public static void Load()
        {
            var shapes = new Dictionary<EArmorPlateCollider, PlateShape>();
            Shapes = shapes;
            var bodyParts = new Dictionary<EBodyPartColliderType, BodyPartShape>();
            BodyPartShapes = bodyParts;

            string path = FilePath;
            if (!File.Exists(path))
            {
                Plugin.Log.LogWarning($"Plate shapes file not found ({path}); all plates stay vanilla.");
                return;
            }

            PlateShapeFile? file;
            try
            {
                file = JsonConvert.DeserializeObject<PlateShapeFile>(File.ReadAllText(path));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Plate shapes file could not be read ({path}); all plates stay vanilla. {e.Message}");
                return;
            }

            foreach (KeyValuePair<string, BodyPartShape> entry in file?.bodyParts ?? new Dictionary<string, BodyPartShape>())
            {
                if (!Enum.TryParse(entry.Key, out EBodyPartColliderType part) || !Enum.IsDefined(typeof(EBodyPartColliderType), part) || part == EBodyPartColliderType.None)
                {
                    Plugin.Log.LogWarning($"Plate shapes: unknown body part '{entry.Key}', skipped.");
                    continue;
                }

                BodyPartShape shape = entry.Value ?? new BodyPartShape();
                shape.boxes = (shape.boxes ?? new List<BoxShape>()).Where(box => IsValid(entry.Key, box)).ToList();
                bodyParts[part] = shape;
            }

            foreach (KeyValuePair<string, PlateShape> entry in file?.plates ?? new Dictionary<string, PlateShape>())
            {
                if (!Enum.TryParse(entry.Key, out EArmorPlateCollider type) || !Enum.IsDefined(typeof(EArmorPlateCollider), type))
                {
                    Plugin.Log.LogWarning($"Plate shapes: unknown plate type '{entry.Key}', skipped.");
                    continue;
                }

                PlateShape shape = entry.Value ?? new PlateShape();
                shape.boxes = (shape.boxes ?? new List<BoxShape>()).Where(box => IsValid(entry.Key, box)).ToList();
                shapes[type] = shape;
            }

            Plugin.Log.LogInfo($"Plate shapes loaded: {shapes.Count} type(s), {shapes.Values.Sum(s => s.boxes.Count)} box(es); {bodyParts.Count} body part(s), {bodyParts.Values.Sum(s => s.boxes.Count)} box(es).");
        }

        public static void Save()
        {
            var file = new PlateShapeFile();
            foreach (KeyValuePair<EArmorPlateCollider, PlateShape> entry in Shapes.OrderBy(e => (short)e.Key))
            {
                // Rounded copy so the file stays readable; the in-memory shapes keep full precision.
                file.plates[entry.Key.ToString()] = new PlateShape
                {
                    removeVanillaChildren = entry.Value.removeVanillaChildren,
                    boxes = entry.Value.boxes.Select(RoundedCopy).ToList()
                };
            }
            foreach (KeyValuePair<EBodyPartColliderType, BodyPartShape> entry in BodyPartShapes.OrderBy(e => (int)e.Key))
            {
                file.bodyParts[entry.Key.ToString()] = new BodyPartShape { boxes = entry.Value.boxes.Select(RoundedCopy).ToList() };
            }

            string path = FilePath;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? string.Empty);
                File.WriteAllText(path, JsonConvert.SerializeObject(file, Formatting.Indented));
                Plugin.Log.LogInfo($"Plate shapes saved to {path}.");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Plate shapes could not be saved to {path}: {e.Message}");
            }
        }

        public static PlateShape GetOrCreate(EArmorPlateCollider type)
        {
            if (!Shapes.TryGetValue(type, out PlateShape shape))
            {
                shape = new PlateShape();
                Shapes[type] = shape;
            }
            return shape;
        }

        public static BodyPartShape GetOrCreate(EBodyPartColliderType part)
        {
            if (!BodyPartShapes.TryGetValue(part, out BodyPartShape shape))
            {
                shape = new BodyPartShape();
                BodyPartShapes[part] = shape;
            }
            return shape;
        }

        private static BoxShape RoundedCopy(BoxShape box) => new BoxShape
        {
            name = box.name,
            position = Round(box.position),
            rotation = Round(box.rotation),
            size = Round(box.size)
        };

        private static bool IsValid(string type, BoxShape? box)
        {
            bool valid = box != null
                && IsVector(box.position) && IsVector(box.rotation) && IsVector(box.size)
                && box.size.All(v => v > 0f);
            if (!valid) Plugin.Log.LogWarning($"Plate shapes: invalid box '{box?.name}' on {type} (needs 3-component position/rotation/size, size > 0), skipped.");
            return valid;
        }

        private static float[] Round(float[] v) => v.Select(c => (float)Math.Round(c, 5)).ToArray();

        private static bool IsVector(float[]? v) => v != null && v.Length == 3 && v.All(c => !float.IsNaN(c) && !float.IsInfinity(c));
    }
}
