using System.IO;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor.WorldPcg
{
    public static partial class Room01LightingLabEditor
    {
        // Rebuild derived texture data only. Smoothness, tint and bump scale stay on the material.
        [MenuItem("Echo/Lighting/Environment/Bake Room 01 Prop Surface Maps")]
        public static void BakePropSurfaceMaps()
        {
            foreach (var slot in new[] { "planks03", "wood_detail", "stone02", "metal02" })
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>($"{ValleyKit.MatRoot}/Props/RoomProp_{slot}.mat");
                if (!mat || !mat.GetTexture("_BaseMap"))
                    throw new InvalidDataException($"Missing base map for {slot}");
                BakeSurface(mat, slot);
            }
            BakeLanternPane();
        }

        // The lantern cube uses the full UV square on every face. A narrow opaque
        // frame keeps the silhouette legible even when the halo is behind it.
        static void BakeLanternPane()
        {
            const string root = "Assets/Valley/Pcg/Rooms/LightingLab/";
            var glass = AssetDatabase.LoadAssetAtPath<Material>(root + "LanternPost_GlassMat.mat");
            if (!glass) throw new InvalidDataException("Missing lantern glass material");
            var pane = new Color32[32 * 32];
            for (int y = 0; y < 32; ++y)
            for (int x = 0; x < 32; ++x)
            {
                int edge = Mathf.Min(Mathf.Min(x, 31-x), Mathf.Min(y, 31-y));
                bool glint = (x == 4 || x == 5) && y > 8 && y < 26;
                float radius = Vector2.Distance(new Vector2(x, y), new Vector2(15.5f, 15.5f));
                pane[y * 32 + x] = edge < 3 ? new Color(.17f, .105f, .06f, .96f)
                    : glint ? new Color(1f, .96f, .84f, .82f)
                    : new Color(1f, .83f, .55f, Mathf.Lerp(.18f, .68f, radius / 16));
            }
            glass.SetTexture("_BaseMap", SaveSurfaceMap(root + "LanternPost_Pane.png", pane, false, 32));
            EditorUtility.SetDirty(glass);
            AssetDatabase.SaveAssetIfDirty(glass);
        }

        static void BakeSurface(Material mat, string slot)
        {
            var path = AssetDatabase.GetAssetPath(mat.GetTexture("_BaseMap"));
            var source = new Texture2D(2, 2, TextureFormat.RGBA32, true, true);
            try
            {
                // Decode the original, independent of platform compression and readable flags.
                if (!source.LoadImage(File.ReadAllBytes(path)) || source.width != source.height ||
                    !Mathf.IsPowerOfTwo(source.width) || source.width < 512)
                    throw new InvalidDataException(path);
                int mip = Mathf.RoundToInt(Mathf.Log(source.width / 512f, 2));
                var pixels = source.GetPixels32(mip);
                var low = source.GetPixels32(mip + 3);
                var normal = new Color32[pixels.Length];
                var mask = new Color32[pixels.Length];
                bool metal = slot == "metal02";
                bool stone = slot == "stone02";
                float relief = stone ? 2.8f : metal ? 1.15f : 1.75f;
                float Height(int x, int y) => Value(pixels[(y & 511) * 512 + (x & 511)]);
                for (int y = 0; y < 512; ++y)
                for (int x = 0; x < 512; ++x)
                {
                    int i = y * 512 + x;
                    float dx = Height(x - 1, y) - Height(x + 1, y);
                    float dy = Height(x, y - 1) - Height(x, y + 1);
                    var n = new Vector3(dx * relief, dy * relief, 1f).normalized;
                    normal[i] = new Color(.5f + .5f * n.x, .5f + .5f * n.y, .5f + .5f * n.z);
                    // Compare against a local average so dark timber is not treated as a cavity.
                    float u = (x + .5f) / 8f - .5f, v = (y + .5f) / 8f - .5f;
                    int a = Mathf.FloorToInt(u), b = Mathf.FloorToInt(v);
                    float Mean(int col, int row) => Value(low[(row & 63) * 64 + (col & 63)]);
                    float avg = Mathf.Lerp(Mathf.Lerp(Mean(a,b), Mean(a+1,b), u-a),
                        Mathf.Lerp(Mean(a,b+1), Mean(a+1,b+1), u-a), v-b);
                    float grain = (Height(x,y) - avg) / Mathf.Max(.16f, avg);
                    float ridge = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(-.28f, .33f, grain));
                    float cavity = Mathf.Clamp01(-grain * 1.7f);
                    // URP Lit reads metallic in R, occlusion in G and smoothness in A.
                    mask[i] = new Color(metal ? Mathf.Lerp(.48f, .94f, ridge) : 0f,
                        1f - cavity * (stone ? .65f : .44f), 0f,
                        Mathf.Lerp(metal ? .52f : .22f, 1f, ridge));
                }
                var stem = Path.ChangeExtension(path, null);
                mat.SetTexture("_BumpMap", SaveSurfaceMap(stem + "_Relief.png", normal, true));
                var packed = SaveSurfaceMap(stem + "_Surface.png", mask, false);
                mat.SetTexture("_MetallicGlossMap", packed);
                mat.SetTexture("_OcclusionMap", packed);
                mat.EnableKeyword("_NORMALMAP");
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
                mat.EnableKeyword("_OCCLUSIONMAP");
                EditorUtility.SetDirty(mat);
                AssetDatabase.SaveAssetIfDirty(mat);
            }
            finally { Object.DestroyImmediate(source); }
        }

        static float Value(Color32 c) => (c.r * .21f + c.g * .72f + c.b * .07f) / 255f;

        static Texture2D SaveSurfaceMap(string path, Color32[] data, bool normal, int size = 512)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            try
            {
                tex.SetPixels32(data);
                tex.Apply();
                File.WriteAllBytes(path, tex.EncodeToPNG());
            }
            finally { Object.DestroyImmediate(tex); }
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.sRGBTexture = false;
            importer.mipmapEnabled = true;
            importer.alphaIsTransparency = false;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
    }
}
