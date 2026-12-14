using Newtonsoft.Json;
using System.Collections.Generic;
using UnityEngine;

namespace PlatesOverhaul.Shapes
{
    // JSON model of src/Resources/plate_shapes.json. Vectors are float[3]: Newtonsoft can't serialise Unity's Vector3 cleanly.
    // All values are in the plate GameObject's local space (metres, Euler degrees applied with Quaternion.Euler).
    public class PlateShapeFile
    {
        public int version = 1;
        public Dictionary<string, PlateShape> plates = new Dictionary<string, PlateShape>();
        // Body-part hitboxes (armpits), keyed by EBodyPartColliderType name.
        public Dictionary<string, BodyPartShape> bodyParts = new Dictionary<string, BodyPartShape>();
    }

    // Boxes live on the body part's own GameObject (melee only finds the BodyPartCollider there), so they share its
    // rotation: a box's rotation is ignored. Position is the BoxCollider centre in that GameObject's local space.
    // Empty: keep the vanilla collider. Non-empty: these boxes replace it.
    public class BodyPartShape
    {
        public List<BoxShape> boxes = new List<BoxShape>();
    }

    public class PlateShape
    {
        // Turn off the vanilla child boxes (chest Left/Right/Top).
        public bool removeVanillaChildren;
        // Empty: keep the vanilla main box. Non-empty: these boxes replace it.
        public List<BoxShape> boxes = new List<BoxShape>();
    }

    public class BoxShape
    {
        public string name = "box";
        public float[] position = { 0f, 0f, 0f };
        public float[] rotation = { 0f, 0f, 0f };
        public float[] size = { 0.1f, 0.1f, 0.1f };

        [JsonIgnore] public Vector3 Position => ToVector(position);
        [JsonIgnore] public Vector3 Rotation => ToVector(rotation);
        [JsonIgnore] public Vector3 Size => ToVector(size);

        public BoxShape Clone()
        {
            return new BoxShape
            {
                name = name,
                position = (float[])position.Clone(),
                rotation = (float[])rotation.Clone(),
                size = (float[])size.Clone()
            };
        }

        public static float[] FromVector(Vector3 v) => new[] { v.x, v.y, v.z };

        private static Vector3 ToVector(float[] a) => new Vector3(a[0], a[1], a[2]);
    }
}
