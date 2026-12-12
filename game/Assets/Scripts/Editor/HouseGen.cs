using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>Places the protagonist's house (Kimi "鲁迪童年住宅" GLB, handbook §222) into the valley scene: exterior model
    /// plus the floor-1 cutaway used when the player walks in. Also puts the camera occlusion fader on the main camera.
    /// Run headless: Unity -batchmode -projectPath game/EchoDemo -executeMethod EchoDemo.Editor.HouseGen.Build -quit</summary>
    public static class HouseGen
    {
        const string Dir = "Assets/Valley/House";
        const string MatDir = Dir + "/Materials";
        const string ExtPath = Dir + "/鲁迪童年住宅.glb";
        const string IntPath = Dir + "/鲁迪童年住宅_一层剖切.glb";

        public static Vector3 At = new Vector3(-2f, 0f, -30f);
        public static float Scale = 1f, Yaw = 180f;
        // The joined GLB keeps the first mesh's rotation as its node transform (export_optimized.py joins with that object
        // active), so the whole house arrives tilted; undoing it restores the upright Blender scene.
        static readonly Quaternion Q0 = new Quaternion(0.2243274f, -0.6705797f, 0.2243275f, 0.6705797f);

        /// <summary>Find flat, empty ground near the village for the house (logs candidates; no scene change).</summary>
        [MenuItem("Echo/Legacy/Valley/Probe House Spots")]
        public static void Probe()
        {
            EditorSceneManager.OpenScene(EchoBuilder.ScenePath);
            var t = Terrain.activeTerrain; var sb = new StringBuilder();
            for (float z = -34f; z <= 4f; z += 2f)
                for (float x = -34f; x <= 26f; x += 2f)
                {
                    float h = t.SampleHeight(new Vector3(x, 0, z)) + t.transform.position.y, maxd = 0f;
                    foreach (var o in new[] { new Vector2(7, 0), new Vector2(-7, 0), new Vector2(0, 7), new Vector2(0, -7), new Vector2(6, 5), new Vector2(-6, -5) })
                        maxd = Mathf.Max(maxd, Mathf.Abs(t.SampleHeight(new Vector3(x + o.x, 0, z + o.y)) + t.transform.position.y - h));
                    bool free = true;
                    foreach (var c in Physics.OverlapBox(new Vector3(x, h + 2.5f, z), new Vector3(7f, 2.5f, 6f), Quaternion.identity, ~0, QueryTriggerInteraction.Ignore))
                        if (!(c is TerrainCollider)) { free = false; break; }
                    if (maxd < 1.0f && free) sb.AppendLine($"{x},{z} h={h:F2} d={maxd:F2}");
                }
            Debug.Log("[HouseProbe]\n" + sb);
        }

        [MenuItem("Echo/Legacy/Valley/Build House")]
        public static void Build()
        {
            var scene = EditorSceneManager.OpenScene(EchoBuilder.ScenePath);
            BuildCore(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Debug.Log("[House] scene saved");
        }

        /// <summary>Place the house into the scene that is already open (keeps unsaved hand edits; does not save).</summary>
        public static void BuildHere(Vector3 at, float yaw)
        {
            At = at; Yaw = yaw;
            BuildCore(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
            EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        }

        static void BuildCore(UnityEngine.SceneManagement.Scene scene)
        {
            var old = GameObject.Find("House_Home"); if (old) Object.DestroyImmediate(old);
            if (AssetDatabase.IsValidFolder(MatDir)) AssetDatabase.DeleteAsset(MatDir);

            var root = new GameObject("House_Home");
            var t = Terrain.activeTerrain;
            float y = t ? t.SampleHeight(new Vector3(At.x, 0f, At.z)) + t.transform.position.y : 0f;
            root.transform.position = new Vector3(At.x, y, At.z);
            root.transform.rotation = Quaternion.Euler(0f, Yaw, 0f);
            root.transform.localScale = Vector3.one * Scale;

            var ext = Place(ExtPath, root.transform, "Exterior", true);
            var inside = Place(IntPath, root.transform, "Interior", false);
            if (!ext || !inside) { Debug.LogError("[House] import failed"); return; }

            // The exterior GLB carries a deep studio/foundation slab below the plot (its min.y is ~5 m under the ground),
            // so the cutaway is not aligned to the exterior's bounds: its floor goes straight onto the terrain the player
            // walks on. The exterior is hidden while inside, so the two never have to agree on a foundation height.
            float intLocalMin = root.transform.InverseTransformPoint(BoundsOf(inside).min).y;
            inside.localPosition += Vector3.up * (-intLocalMin);
            Debug.Log($"[House] interior floor local min {intLocalMin:F2} -> raised to the terrain");

            HideSlab(ext); Upright(ext, inside, root.transform);
            var house = root.AddComponent<EchoHouse>();
            house.exterior = ext; house.interior = inside;

            var b = new Bounds(); bool first = true;
            foreach (var r in inside.GetComponentsInChildren<Renderer>(true)) { if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds); }
            var c = root.transform.InverseTransformPoint(b.center);
            var size = b.size / Scale;
            house.insideCenter = c;
            house.insideSize = new Vector3(size.x, size.y, size.z);
            house.doorCenter = DoorFor(ext, root.transform, c);
            house.doorSize = new Vector3(3.5f, 3f, 3f);
            Debug.Log($"[House] placed at {At} y={y:F2}; inside c={c} size={size}; exterior renderers={ext.GetComponentsInChildren<Renderer>(true).Length}");

            var cam = Camera.main;
            if (cam)
            {
                var occ = cam.GetComponent<EchoOcclusion>();
                if (!occ) occ = cam.gameObject.AddComponent<EchoOcclusion>();
                var pl = Object.FindFirstObjectByType<EchoPlayer>();
                if (pl) occ.target = pl.transform;
            }
            else Debug.LogWarning("[House] no main camera");
        }

        /// <summary>The exterior GLB has a 44-triangle studio ground slab (submesh 25) that hangs in front of the house as a dark block.
        /// It is one submesh of a merged mesh, so it is hidden with a fully transparent material instead of editing the mesh.</summary>
        const int SlabSubmesh = 25;
        static void HideSlab(Transform ext)
        {
            var r = ext ? ext.GetComponentInChildren<Renderer>(true) : null; if (!r) return;
            string path = MatDir + "/Hidden.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) { m = new Material(Shader.Find("Sprites/Default")) { color = new Color(0, 0, 0, 0), name = "Hidden" }; AssetDatabase.CreateAsset(m, path); }
            var mats = r.sharedMaterials; if (mats.Length > SlabSubmesh) { mats[SlabSubmesh] = m; r.sharedMaterials = mats; }
        }

        /// <summary>The exterior GLB is tipped forward by atan(3/4) = 36.87 deg about X (its ground slab normal is (0,-0.8,0.6)), so the whole
        /// house leans back. Stand it upright, turn the facade to local +z (toward the default camera), put the plot ground on the
        /// root origin and centre the plot on the interior cutaway.</summary>
        static void Upright(Transform ext, Transform inside, Transform root)
        {
            ext.localRotation = Quaternion.Euler(0f, 90f, 0f) * Quaternion.Euler(36.87f, 0f, 0f); ext.localPosition = Vector3.zero;
            var r = ext.GetComponentInChildren<Renderer>(true); var mf = r ? r.GetComponent<MeshFilter>() : null; if (!mf || !mf.sharedMesh) return;
            var me = mf.sharedMesh; var vs = me.vertices; var slab = new Bounds(); bool first = true;
            foreach (int i in me.GetIndices(SlabSubmesh)) { var p = root.InverseTransformPoint(r.transform.TransformPoint(vs[i])); if (first) { slab = new Bounds(p, Vector3.zero); first = false; } else slab.Encapsulate(p); }
            var ib = BoundsOf(inside); var ic = root.InverseTransformPoint(ib.center);
            ext.localPosition = new Vector3(ic.x - slab.center.x, -slab.max.y, ic.z - slab.center.z);
            Debug.Log($"[House] exterior upright; slab top {slab.max.y:F2}, plot centre {slab.center} -> interior centre {ic}");
        }

        /// <summary>Door prompt point: on the porch, 0.4 m in front of the house door (the door face is at local z about -0.2), inside the
        /// stone wall whose picket gate (EchoHouseGate) is at z 2.8. It used to be 15 m out in the street.</summary>
        static Vector3 DoorFor(Transform ext, Transform root, Vector3 c)
        {
            return new Vector3(0f, 1.5f, 0.4f);
        }

        /// <summary>Patch the existing scene house (no rebuild): stand the exterior upright, hide the slab, move the door trigger.</summary>
        public static void FixUpright()
        {
            var scene = EditorSceneManager.OpenScene(EchoBuilder.ScenePath);
            var root = GameObject.Find("House_Home"); var ext = root ? root.transform.Find("Exterior") : null; var inside = root ? root.transform.Find("Interior") : null;
            if (!ext || !inside) { Debug.LogError("[House] no Exterior/Interior"); return; }
            var house = root.GetComponent<EchoHouse>();
            HideSlab(ext); Upright(ext, inside, root.transform);
            var ib = BoundsOf(inside); var c = root.transform.InverseTransformPoint(ib.center); house.doorCenter = DoorFor(ext, root.transform, c);
            EditorUtility.SetDirty(house); EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); AssetDatabase.SaveAssets();
            Debug.Log($"[House] fixed; door {house.doorCenter} insideCenter {house.insideCenter} size {house.insideSize}");
        }

        /// <summary>Patch the slab out of the scene's existing house without rebuilding it.</summary>
        public static void FixSlab()
        {
            var scene = EditorSceneManager.OpenScene(EchoBuilder.ScenePath);
            var root = GameObject.Find("House_Home"); var ext = root ? root.transform.Find("Exterior") : null;
            if (!ext) { Debug.LogError("[House] no Exterior"); return; }
            HideSlab(ext); EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); AssetDatabase.SaveAssets(); Debug.Log("[House] slab hidden");
        }

        /// <summary>Quick look at the placed house without building the player: render it from the game's camera angle.</summary>
        [MenuItem("Echo/Legacy/Valley/Render House Preview")]
        public static void RenderPreview()
        {
            EditorSceneManager.OpenScene(EchoBuilder.ScenePath);
            var root = GameObject.Find("House_Home");
            if (!root) { Debug.LogError("[House] no House_Home in scene"); return; }
            var b = BoundsOf(root.transform);
            Debug.Log($"[House] bounds center={b.center} size={b.size}");
            var go = new GameObject("PreviewCam");
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 30f; cam.nearClipPlane = 0.3f; cam.farClipPlane = 400f;
            cam.transform.position = b.center + new Vector3(0f, 26f, -42f);
            cam.transform.LookAt(b.center);
            var rt = new RenderTexture(1280, 960, 24); cam.targetTexture = rt; cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1280, 960, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 960), 0, 0); tex.Apply();
            RenderTexture.active = null;
            File.WriteAllBytes(EchoShots.OutputPath("house", "preview_house.png"), tex.EncodeToPNG());
            Object.DestroyImmediate(go);
            Debug.Log("[House] preview written");
        }

        /// <summary>Try a few upright rotations for the imported exterior and render each, to pick the right one.</summary>
        [MenuItem("Echo/Legacy/Valley/House Orient Test")]
        public static void OrientTest()
        {
            EditorSceneManager.OpenScene(EchoBuilder.ScenePath);
            var root = GameObject.Find("House_Home");
            var ext = root.transform.Find("Exterior");
            Debug.Log($"[House] imported localRotation {ext.localRotation.eulerAngles} pos {ext.localPosition}");
            Dump(ext, 0);
            var variants = new (string name, Quaternion q)[]
            {
                ("asis", ext.localRotation), ("identity", Quaternion.identity),
                ("inv", Quaternion.Inverse(Q0)), ("inv180", Quaternion.Inverse(Q0) * Quaternion.Euler(0, 180, 0)),
                ("inv90", Quaternion.Inverse(Q0) * Quaternion.Euler(0, 90, 0)),
            };
            foreach (var v in variants)
            {
                ext.localRotation = v.q;
                RenderShot(BoundsOf(root.transform), EchoShots.OutputPath("house", $"orient_{v.name}.png"));
                Debug.Log($"[House] {v.name} euler {ext.localRotation.eulerAngles}");
            }
        }

        static void RenderShot(Bounds b, string path)
        {
            var go = new GameObject("PreviewCam");
            var cam = go.AddComponent<Camera>();
            cam.fieldOfView = 30f; cam.nearClipPlane = 0.3f; cam.farClipPlane = 400f;
            cam.transform.position = b.center + new Vector3(0f, 26f, -42f);
            cam.transform.LookAt(b.center);
            var rt = new RenderTexture(1280, 960, 24); cam.targetTexture = rt; cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1280, 960, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 960), 0, 0); tex.Apply();
            RenderTexture.active = null;
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(go);
        }

        static void Dump(Transform t, int depth)
        {
            if (depth > 3) return;
            Debug.Log($"[House] {new string(' ', depth * 2)}{t.name} pos={t.localPosition} rot={t.localRotation.eulerAngles} scale={t.localScale}");
            foreach (Transform c in t) Dump(c, depth + 1);
        }

        [MenuItem("Echo/Legacy/Valley/House Dump")]
        public static void DumpScene()
        {
            EditorSceneManager.OpenScene(EchoBuilder.ScenePath);
            var root = GameObject.Find("House_Home");
            if (root) Dump(root.transform, 0);
            else Debug.LogError("[House] no House_Home");
        }

        /// <summary>Front and top views, to judge whether the imported house stands upright and where its floor is.</summary>
        [MenuItem("Echo/Legacy/Valley/House Views")]
        public static void HouseViews()
        {
            EditorSceneManager.OpenScene(EchoBuilder.ScenePath);
            var root = GameObject.Find("House_Home");
            if (!root) { Debug.LogError("[House] no House_Home"); return; }
            var b = BoundsOf(root.transform);
            Debug.Log($"[House] bounds center={b.center} size={b.size} min={b.min} max={b.max}");
            var cam = new GameObject("PreviewCam").AddComponent<Camera>();
            cam.fieldOfView = 40f; cam.nearClipPlane = 0.2f; cam.farClipPlane = 400f;
            cam.transform.position = new Vector3(b.center.x, b.center.y + 1.2f, b.min.z - 30f);
            cam.transform.LookAt(new Vector3(b.center.x, b.center.y, b.center.z));
            RenderWith(cam, EchoShots.OutputPath("house", "view_front.png"));
            cam.transform.position = new Vector3(b.center.x, b.max.y + 35f, b.center.z);
            cam.transform.LookAt(new Vector3(b.center.x, b.center.y, b.center.z));
            RenderWith(cam, EchoShots.OutputPath("house", "view_top.png"));
            Object.DestroyImmediate(cam.gameObject);
        }

        static void RenderWith(Camera cam, string path)
        {
            var rt = new RenderTexture(1280, 960, 24); cam.targetTexture = rt; cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1280, 960, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 960), 0, 0); tex.Apply();
            RenderTexture.active = null;
            File.WriteAllBytes(path, tex.EncodeToPNG());
        }

        /// <summary>Look at the interior cutaway alone (what the player sees after walking in).</summary>
        [MenuItem("Echo/Legacy/Valley/House Inside View")]
        public static void HouseInsideView()
        {
            EditorSceneManager.OpenScene(EchoBuilder.ScenePath);
            var root = GameObject.Find("House_Home");
            if (!root) { Debug.LogError("[House] no House_Home"); return; }
            var ext = root.transform.Find("Exterior"); var ins = root.transform.Find("Interior");
            if (ext) ext.gameObject.SetActive(false);
            if (ins) ins.gameObject.SetActive(true);
            var b = BoundsOf(ins);
            Debug.Log($"[House] interior bounds center={b.center} size={b.size} min={b.min} max={b.max}");
            var cam = new GameObject("PreviewCam").AddComponent<Camera>();
            cam.fieldOfView = 35f; cam.nearClipPlane = 0.2f; cam.farClipPlane = 400f;
            cam.transform.position = b.center + new Vector3(0f, 18f, -22f);
            cam.transform.LookAt(b.center);
            RenderWith(cam, EchoShots.OutputPath("house", "view_inside.png"));
            Object.DestroyImmediate(cam.gameObject);
        }

        static Bounds BoundsOf(Transform t)
        {
            var b = new Bounds(); bool first = true;
            foreach (var r in t.GetComponentsInChildren<Renderer>(true)) { if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds); }
            return b;
        }

        static Transform Place(string path, Transform parent, string name, bool active)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (!asset) { Debug.LogError("[House] missing asset " + path); return null; }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
            go.name = name;
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            ConvertMaterials(go, name);
            AddColliders(go);
            go.SetActive(active);
            return go.transform;
        }

        static void ConvertMaterials(GameObject go, string prefix)
        {
            if (!AssetDatabase.IsValidFolder(MatDir))
            {
                if (!AssetDatabase.IsValidFolder(Dir)) AssetDatabase.CreateFolder("Assets/Valley", "House");
                AssetDatabase.CreateFolder(Dir, "Materials");
            }
            var kit = Shader.Find("Echo/KitLit");
            int n = 0;
            foreach (var r in go.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    var src = mats[i]; if (!src) continue;
                    string file = $"{MatDir}/{prefix}_{n++}.mat";
                    var m = AssetDatabase.LoadAssetAtPath<Material>(file);
                    if (!m) { m = new Material(kit); AssetDatabase.CreateAsset(m, file); }
                    m.shader = kit;
                    var tex = src.HasProperty("_BaseMap") ? src.GetTexture("_BaseMap") : src.mainTexture;
                    if (tex) m.SetTexture("_BaseMap", tex);
                    if (src.HasProperty("_BaseColor")) m.SetColor("_BaseColor", src.GetColor("_BaseColor"));
                    else if (src.HasProperty("baseColorFactor")) m.SetColor("_BaseColor", src.GetColor("baseColorFactor"));   // glTF shader graph names it baseColorFactor; without it every untextured material (thatch bundles, leaves) came out white
                    m.SetFloat("_Smoothness", 0.15f); m.SetFloat("_Metallic", 0f); m.SetFloat("_Dither", 1f);
                    EditorUtility.SetDirty(m);
                    mats[i] = m;
                }
                r.sharedMaterials = mats;
            }
            AssetDatabase.SaveAssets();
        }

        static void AddColliders(GameObject go)
        {
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf.sharedMesh) continue;
                var mc = mf.GetComponent<MeshCollider>();
                if (!mc) mc = mf.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mf.sharedMesh;
                mc.convex = false;
            }
        }
    }
}
