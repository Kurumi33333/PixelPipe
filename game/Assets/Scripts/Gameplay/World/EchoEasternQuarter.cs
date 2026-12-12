using System.Collections;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>The east bank of the river, south of the caravan camp (handbook §559): a small Chinese-style quarter built from the user's picked
    /// models (Resources/Eastern/*.glb, decimated to 6-30k triangles and 1K textures): a two-storey temple with a paved courtyard, a pavilion by the
    /// water, a stilt house under the cliff, a wall house, a ruin and bamboo groves. Everything is placed at runtime on the flat meadow
    /// (x 28..62, z -70..-44), trees in the way are switched off, the scene file is not touched. `-noeastern` turns it off.</summary>
    public static class EchoEasternQuarter
    {
        public static void Boot()
        {
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked() || GameObject.Find("EasternQuarter-pieces")) return;
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-noeastern") >= 0) return;
            new GameObject("EasternQuarter").AddComponent<Runner>();   // the runner does nothing when the quarter was baked into the scene (Tools/Echo/Bake Eastern Quarter)
        }

        public static Transform BakeInEditor() { return Runner.BuildInEditor(); }

        sealed class Runner : MonoBehaviour
        {
            Transform root; readonly System.Collections.Generic.List<Bounds> keep = new System.Collections.Generic.List<Bounds>();

            IEnumerator Start()
            {
                for (int i = 0; i < 4; i++) yield return null;
                if (GameObject.Find("EasternQuarter-pieces")) { Destroy(gameObject); yield break; }
                Build();
                Destroy(gameObject);
            }

            /// <summary>Places every piece under a root called EasternQuarter-pieces. In the editor (not playing) pieces are prefab instances of the glb files.</summary>
            public Transform Build()
            {
                root = new GameObject("EasternQuarter-pieces").transform;
                var rnd = new System.Random(5917);
                keep.Clear();
                // Composition for the fixed game camera (looks north, pitch ~30): fronts face south, so the camera sees the faces, not the backs.
                // The tall temple stands at the back as the focal point, the paved court spreads in front of it, lower buildings flank it
                // (pavilion on the water side, stilt house under the cliff), and bamboo groves frame the picture: a big one behind and beside
                // the stilt house, a small one on the river bank, one in the south-east foreground. The path comes down from the caravan camp
                // along the west side and enters the court from its corner, so it never cuts through the picture's centre.
                Piece("temple", 44f, -52f, 0f, 0.85f);
                Piece("pavilion", 31f, -57f, 0f, 0.95f);
                Piece("stilt", 57f, -56f, 0f, 0.5f);
                Piece("wallhouse", 55.5f, -67f, 0f, 0.8f);
                Piece("ruin", 47f, -76f, 10f, 0.7f);
                Court(44f, -63.5f, 13f, 9f);
                var way = new[] { new Vector2(43f, -27f), new Vector2(37.5f, -37f), new Vector2(36.5f, -50f), new Vector2(39f, -61f) };
                for (int i = 0; i + 1 < way.Length; i++) Path(way[i], way[i + 1], 2.2f);
                Grove(rnd, 58.5f, -45f, 4.5f, 17);   // behind and beside the stilt house, under the cliff
                Grove(rnd, 29.5f, -65f, 3.2f, 9);    // river bank, south of the pavilion
                Grove(rnd, 60f, -74f, 3.2f, 8);      // south-east, the foreground frame
                Grove(rnd, 36f, -45f, 2.0f, 5);      // small clump where the path leaves the camp
                return root;
            }

            GameObject Spawn(GameObject src)
            {
#if UNITY_EDITOR
                if (!Application.isPlaying) return (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(src, root);
#endif
                return Instantiate(src, root);
            }

            public static Transform BuildInEditor()
            {
                var h = new GameObject("EasternQuarter-builder"); var r = h.AddComponent<Runner>(); var t = r.Build(); Object.DestroyImmediate(h); return t;
            }

            static float Ground(float x, float z) { return EchoTerrain.Ground(x, z); }

            GameObject Piece(string name, float x, float z, float yaw, float scale)
            {
                var src = Resources.Load<GameObject>("Eastern/" + name); if (!src) return null;
                var o = Spawn(src); o.name = "East_" + name;
                o.transform.SetPositionAndRotation(new Vector3(x, 0f, z), Quaternion.Euler(0f, yaw, 0f)); o.transform.localScale = Vector3.one * scale;
                var b = Bounds(o);
                float g = Mathf.Min(Ground(b.min.x, b.min.z), Ground(b.max.x, b.min.z), Ground(b.min.x, b.max.z), Ground(b.max.x, b.max.z), Ground(x, z));
                o.transform.position += Vector3.up * (g - b.min.y - 0.05f);
                b = Bounds(o);
                ClearTrees(b, 1.0f);
                var col = o.AddComponent<BoxCollider>();
                col.center = o.transform.InverseTransformPoint(b.center);
                col.size = new Vector3(b.size.x * 0.8f, b.size.y, b.size.z * 0.8f) / scale;
                b.Expand(new Vector3(1.2f, 0f, 1.2f)); keep.Add(b);
                return o;
            }

            /// <summary>A bamboo grove: clumps scattered in a disc, denser and taller in the middle, never closer than ~1.3 m to each other
            /// and never inside a building, the court or the path.</summary>
            void Grove(System.Random rnd, float cx, float cz, float radius, int count)
            {
                var placed = new System.Collections.Generic.List<Vector2>();
                for (int tries = 0; tries < count * 40 && placed.Count < count; tries++)
                {
                    float a = (float)rnd.NextDouble() * 6.2832f, r = radius * Mathf.Pow((float)rnd.NextDouble(), 0.7f);
                    var p = new Vector2(cx + Mathf.Cos(a) * r * 1.2f, cz + Mathf.Sin(a) * r);
                    bool ok = true;
                    foreach (var q in placed) if ((q - p).sqrMagnitude < 1.3f * 1.3f) { ok = false; break; }
                    if (ok) foreach (var k in keep) if (p.x > k.min.x && p.x < k.max.x && p.y > k.min.z && p.y < k.max.z) { ok = false; break; }
                    if (!ok) continue;
                    placed.Add(p);
                    float centre = 1f - r / radius;
                    Bamboo(rnd, p.x, p.y, 3.0f + centre * 1.6f + (float)rnd.NextDouble() * 0.8f);
                }
            }

            void Bamboo(System.Random rnd, float x, float z, float s)
            {
                var src = Resources.Load<GameObject>("Eastern/bamboo"); if (!src) return;
                var o = Spawn(src); o.name = "East_bamboo";
                o.transform.SetPositionAndRotation(new Vector3(x, Ground(x, z), z), Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f)); o.transform.localScale = Vector3.one * s;
                var b = Bounds(o); o.transform.position += Vector3.up * (Ground(x, z) - b.min.y - 0.05f);
                ClearTrees(Bounds(o), 0.3f);
            }

            static Bounds Bounds(GameObject o)
            {
                var rs = o.GetComponentsInChildren<Renderer>(); var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds); return b;
            }

            Transform[] plants;

            /// <summary>Switches off the forest trees and bushes (tree_*, bush_*, nothing else) whose position falls inside the footprint.</summary>
            void ClearTrees(Bounds b, float margin)
            {
                if (plants == null)
                {
                    var l = new System.Collections.Generic.List<Transform>();
                    foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsSortMode.None)) if (t.name.StartsWith("tree_") || t.name.StartsWith("bush_")) l.Add(t);
                    plants = l.ToArray();
                }
                b.Expand(new Vector3(margin * 2f, 100f, margin * 2f));
                foreach (var t in plants)
                    if (t && t.gameObject.activeSelf && b.Contains(new Vector3(t.position.x, b.center.y, t.position.z))) t.gameObject.SetActive(false);
            }

            /// <summary>A flat tile quad (Kenney Retro Textures, CC0) laid just above the meadow, point-filtered like the rest of the pixel look.</summary>
            void Slab(string tex, string name, Vector3 centre, Vector2 size, float yaw)
            {
                var t = Resources.Load<Texture2D>("Eastern/" + tex); if (!t) return;
                t.filterMode = FilterMode.Point; t.wrapMode = TextureWrapMode.Repeat;
                var o = GameObject.CreatePrimitive(PrimitiveType.Quad); o.name = name; o.transform.SetParent(root, false);
                DestroyImmediate(o.GetComponent<Collider>());
                o.transform.SetPositionAndRotation(centre, Quaternion.Euler(90f, yaw, 0f)); o.transform.localScale = new Vector3(size.x, size.y, 1f);
                var sh = Shader.Find("Universal Render Pipeline/Lit");
                Material m = null;
#if UNITY_EDITOR
                m = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/Eastern/east_slab_" + tex + ".mat");
                if (!m) { m = new Material(sh) { name = "east_slab_" + tex }; UnityEditor.AssetDatabase.CreateAsset(m, "Assets/Resources/Eastern/east_slab_" + tex + ".mat"); }
#endif
                if (!m) m = new Material(sh) { name = "east_slab" };
                m.SetTexture("_BaseMap", t); m.SetTextureScale("_BaseMap", new Vector2(size.x / 2f, size.y / 2f));
                m.SetColor("_BaseColor", new Color(0.78f, 0.74f, 0.68f)); m.SetFloat("_Smoothness", 0f);
                o.GetComponent<MeshRenderer>().sharedMaterial = m;
            }

            void Court(float x, float z, float w, float d)
            {
                Slab("floor_stone_pattern_small", "East_court", new Vector3(x, Ground(x, z) + 0.1f, z), new Vector2(w, d), 0f);
                var b = new Bounds(new Vector3(x, 0f, z), new Vector3(w, 4f, d)); ClearTrees(b, 1.2f); b.Expand(new Vector3(0.6f, 0f, 0.6f)); keep.Add(b);
            }

            void Path(Vector2 a, Vector2 b, float width)
            {
                var mid = new Vector3((a.x + b.x) * 0.5f, 0f, (a.y + b.y) * 0.5f); mid.y = Ground(mid.x, mid.z) + 0.09f;
                float len = Vector2.Distance(a, b) + 0.4f;
                Slab("floor_stone_sand_random", "East_path", mid, new Vector2(width, len), Mathf.Atan2(b.x - a.x, b.y - a.y) * Mathf.Rad2Deg);
                // clear trees along the segment and keep bamboo off it
                for (float t = 0f; t <= 1f; t += 0.1f)
                {
                    var q = Vector2.Lerp(a, b, t); var bb = new Bounds(new Vector3(q.x, 0f, q.y), new Vector3(width + 1.4f, 4f, width + 1.4f)); ClearTrees(bb, 0.3f); keep.Add(bb);
                }
            }
        }
    }
}
