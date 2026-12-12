using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Splines;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>
    /// Custom Inspector &amp; MenuItems for EchoTerraceCliff:
    /// - Drag polygon control points directly in SceneView (or attach a SplineContainer).
    /// - One-click create stratified cliff terrace with pixel grass &amp; cliff materials.
    /// </summary>
    [CustomEditor(typeof(EchoTerraceCliff))]
    public sealed class EchoTerraceCliffEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var cliff = (EchoTerraceCliff)target;
            EditorGUILayout.Space(6);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("重新生成台地 Mesh"))
                {
                    Undo.RecordObject(cliff, "Rebuild Terrace Mesh");
                    cliff.Rebuild();
                    EditorUtility.SetDirty(cliff);
                }
                if (GUILayout.Button("附加 Spline 轮廓"))
                {
                    if (!cliff.GetComponent<SplineContainer>())
                    {
                        var sc = Undo.AddComponent<SplineContainer>(cliff.gameObject);
                        var spline = sc.Spline;
                        spline.Closed = true;
                        foreach (var p in cliff.polygonPoints)
                            spline.Add(new BezierKnot(new Vector3(p.x, cliff.totalHeight, p.y)));
                        cliff.preferSplineContainer = true;
                        cliff.Rebuild();
                    }
                }
            }
        }

        void OnSceneGUI()
        {
            var cliff = (EchoTerraceCliff)target;
            if (cliff.preferSplineContainer && cliff.GetComponent<SplineContainer>()) return;
            if (cliff.polygonPoints == null || cliff.polygonPoints.Count < 3) return;

            Transform tr = cliff.transform;
            Handles.color = new Color(0.45f, 0.95f, 0.55f, 0.9f);
            for (int i = 0; i < cliff.polygonPoints.Count; i++)
            {
                Vector2 p2 = cliff.polygonPoints[i];
                Vector3 wp = tr.TransformPoint(new Vector3(p2.x, cliff.totalHeight, p2.y));
                EditorGUI.BeginChangeCheck();
                Vector3 moved = Handles.PositionHandle(wp, Quaternion.identity);
                if (EditorGUI.EndChangeCheck())
                {
                    Undo.RecordObject(cliff, "Move Terrace Contour Point");
                    Vector3 lp = tr.InverseTransformPoint(moved);
                    cliff.polygonPoints[i] = new Vector2(lp.x, lp.z);
                    cliff.Rebuild();
                }

                Vector2 next2 = cliff.polygonPoints[(i + 1) % cliff.polygonPoints.Count];
                Vector3 nwp = tr.TransformPoint(new Vector3(next2.x, cliff.totalHeight, next2.y));
                Handles.DrawLine(wp, nwp);
            }
        }

        [MenuItem("Echo/Build/Create Stratified Terrace Cliff")]
        public static EchoTerraceCliff CreateTerraceMenu()
        {
            var go = new GameObject("StratifiedTerraceCliff");
            var sv = SceneView.lastActiveSceneView;
            if (sv) go.transform.position = sv.pivot;

            var cliff = go.AddComponent<EchoTerraceCliff>();
            AssignDefaultMaterials(go.GetComponent<MeshRenderer>());
            cliff.Rebuild();

            Undo.RegisterCreatedObjectUndo(go, "Create Stratified Terrace Cliff");
            Selection.activeGameObject = go;
            return cliff;
        }

        public static void AssignDefaultMaterials(MeshRenderer mr)
        {
            if (!mr) return;
            const string dir = "Assets/Valley/Pcg/Rooms/MatOverrides";
            if (!AssetDatabase.IsValidFolder(dir))
                AssetDatabase.CreateFolder("Assets/Valley/Pcg/Rooms", "MatOverrides");

            string matPath = $"{dir}/StratifiedTerrace_BlendMat.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            var sh = Shader.Find("Echo/TerraceCliffBlend");
            if (sh)
            {
                if (!mat || mat.shader != sh)
                {
                    if (mat) AssetDatabase.DeleteAsset(matPath);
                    mat = new Material(sh) { name = "StratifiedTerrace_BlendMat" };
                    AssetDatabase.CreateAsset(mat, matPath);
                }
                var grassD = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Resources/EchoGround/grass_d.png");
                var grassN = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Resources/EchoGround/grass_n.png");
                var cliffD = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Resources/EchoGround/cliff_d.png");
                var cliffN = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Resources/EchoGround/cliff_n.png");
                if (grassD) mat.SetTexture("_GrassMap", grassD);
                if (grassN) mat.SetTexture("_GrassBump", grassN);
                if (cliffD) mat.SetTexture("_CliffMap", cliffD);
                if (cliffN) mat.SetTexture("_CliffBump", cliffN);
                mat.SetColor("_GrassColor", new Color(0.86f, 0.90f, 0.80f));
                mat.SetColor("_CliffColor", new Color(0.68f, 0.72f, 0.76f));
                mat.SetFloat("_BumpScale", 0.72f);
                mat.SetFloat("_BlendSharpness", 0.22f);
                mat.SetFloat("_Smoothness", 0.12f);
                EditorUtility.SetDirty(mat);
                mr.sharedMaterials = new[] { mat };
                return;
            }

            Material topMat = LoadOrCreateUrpPixelMat("StratifiedTerrace_TopMat", "Assets/Resources/EchoGround/grass_d.png", "Assets/Resources/EchoGround/grass_n.png", new Color(0.86f, 0.90f, 0.80f));
            Material cliffMat = LoadOrCreateUrpPixelMat("StratifiedTerrace_CliffMat", "Assets/Resources/EchoGround/cliff_d.png", "Assets/Resources/EchoGround/cliff_n.png", new Color(0.68f, 0.72f, 0.76f));
            mr.sharedMaterials = new[] { topMat, cliffMat };
        }

        static Material LoadOrCreateUrpPixelMat(string matName, string diffPath, string normPath, Color tint)
        {
            const string dir = "Assets/Valley/Pcg/Rooms/MatOverrides";
            if (!AssetDatabase.IsValidFolder(dir))
                AssetDatabase.CreateFolder("Assets/Valley/Pcg/Rooms", "MatOverrides");

            string matPath = $"{dir}/{matName}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            var sh = Shader.Find("Universal Render Pipeline/Lit");
            if (!sh) return AssetDatabase.LoadAssetAtPath<Material>("Assets/Valley/TerrainLit.mat");

            if (!mat || mat.shader != sh)
            {
                if (mat) AssetDatabase.DeleteAsset(matPath);
                mat = new Material(sh) { name = matName };
                AssetDatabase.CreateAsset(mat, matPath);
            }
            var diff = AssetDatabase.LoadAssetAtPath<Texture2D>(diffPath);
            var norm = AssetDatabase.LoadAssetAtPath<Texture2D>(normPath);
            if (diff) mat.SetTexture("_BaseMap", diff);
            if (norm)
            {
                mat.SetTexture("_BumpMap", norm);
                mat.EnableKeyword("_NORMALMAP");
                mat.SetFloat("_BumpScale", 0.65f);
            }
            mat.SetColor("_BaseColor", tint);
            mat.SetFloat("_Smoothness", 0.12f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        [MenuItem("Echo/Diagnostics/Test Stratified Cliff in Room 01")]
        public static void TestInRoom01AndCapture()
        {
            GridRoomBuilder.BuildRoom01();

            var existing = GameObject.Find("Test_StratifiedTerrace");
            if (existing) Object.DestroyImmediate(existing);

            var go = new GameObject("Test_StratifiedTerrace");
            // Place on the left flank off the main brick road so it frames naturally without blocking the path
            go.transform.position = new Vector3(-13.8f, 0.0f, 18.2f);
            var cliff = go.AddComponent<EchoTerraceCliff>();
            cliff.profileMode = EchoCliffProfileMode.Composite;
            cliff.verticalRings = 18;
            cliff.totalHeight = 4.2f;
            cliff.baseFlareWidth = 2.8f;
            cliff.macroNoiseAmp = 1.05f;
            cliff.strataRidgeAmp = 0.24f;
            cliff.erosionNotchAmp = 0.36f;
            AssignDefaultMaterials(go.GetComponent<MeshRenderer>());
            cliff.Rebuild();

            CaptureRoom01Now();
        }

        [MenuItem("Echo/Build/Open Terrace Showcase Scene")]
        public static void BuildTerraceShowcaseScene()
        {
            const string showcasePath = "Assets/Valley/TerraceShowcase.unity";
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewScene(
                UnityEditor.SceneManagement.NewSceneSetup.EmptyScene,
                UnityEditor.SceneManagement.NewSceneMode.Single);

            // Clean ground plane
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "ShowcaseGround";
            ground.transform.position = Vector3.zero;
            ground.transform.localScale = new Vector3(8f, 1f, 8f);
            var gMr = ground.GetComponent<MeshRenderer>();
            if (gMr)
            {
                var gMat = LoadOrCreateUrpPixelMat("Showcase_GroundMat", "Assets/Resources/EchoGround/moss_d.png", "Assets/Resources/EchoGround/moss_n.png", new Color(0.75f, 0.78f, 0.68f));
                gMr.sharedMaterial = gMat;
            }

            // Spawn 5 distinct formations showing all EchoTerraceCliff profile modes + compound overlap
            SpawnShowcaseCliff("01_Composite_Main", new Vector3(0f, 0f, 4f), EchoCliffProfileMode.Composite, 4.6f, 3.0f, 3072, 1.15f);
            SpawnShowcaseCliff("02_SteppedLedge_Outcrop", new Vector3(-6.2f, 0f, -0.8f), EchoCliffProfileMode.SteppedLedge, 2.6f, 2.4f, 4108, 0.90f);
            SpawnShowcaseCliff("03_VerticalCliff_Left", new Vector3(-13.5f, 0f, 3.5f), EchoCliffProfileMode.VerticalCliff, 4.2f, 2.2f, 5201, 1.05f);
            SpawnShowcaseCliff("04_FlaredTalus_Right", new Vector3(13.0f, 0f, 3.0f), EchoCliffProfileMode.FlaredTalus, 3.8f, 3.4f, 6312, 1.00f);
            SpawnShowcaseCliff("05_GentleSlope_Rear", new Vector3(6.8f, 0f, -1.2f), EchoCliffProfileMode.GentleSlope, 2.4f, 2.8f, 7420, 0.85f);

            // Locked HD-2D Sun + Forest Sky + Zone Volume + Camera
            var sunGo = new GameObject("ShowcaseSun");
            sunGo.transform.rotation = Quaternion.Euler(35f, 46f, 0f);
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1.0f, 0.92f, 0.78f);
            sun.intensity = 4.15f;
            sun.shadows = LightShadows.Soft;
            sun.shadowResolution = UnityEngine.Rendering.LightShadowResolution.VeryHigh;
            sun.shadowStrength = 0.80f;
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.30f, 0.40f, 0.54f);
            RenderSettings.ambientEquatorColor = new Color(0.24f, 0.27f, 0.29f);
            RenderSettings.ambientGroundColor = new Color(0.15f, 0.15f, 0.14f);
            RenderSettings.ambientIntensity = 0.36f;

            var skyMat = EchoForestSkyEditor.GetOrCreateForestSkyMaterial();
            if (skyMat) RenderSettings.skybox = skyMat;

            var volGo = new GameObject("ShowcaseVolume");
            var vol = volGo.AddComponent<UnityEngine.Rendering.Volume>();
            vol.isGlobal = true;
            vol.priority = 20f;
            vol.sharedProfile = EchoZoneVolumeEditor.GetOrCreateProfile(EchoZoneKind.Outdoor);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            camGo.transform.position = new Vector3(0f, 16.5f, -22.5f);
            camGo.transform.rotation = Quaternion.Euler(35.1f, 0f, 0f);
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 38.0f;
            cam.nearClipPlane = 0.5f;
            cam.farClipPlane = 200f;
            var urp = camGo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            urp.renderPostProcessing = true;

            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene, showcasePath);
            CaptureCameraToPath(cam, "local/grid-room/terrace_showcase.png");
            Debug.Log($"[EchoTerraceCliff] Built isolated showcase scene at {showcasePath}");
        }

        [MenuItem("Echo/Diagnostics/Verify Terrace UV Fix")]
        public static void VerifyTerraceUvFix()
        {
            BuildTerraceShowcaseScene();
            var cam = Camera.main ?? Object.FindFirstObjectByType<Camera>();
            var cliffs = Object.FindObjectsByType<EchoTerraceCliff>(FindObjectsSortMode.None);

            // A. UV Checker pass (square world-consistent checkerboard)
            var checkerMat = CreateCheckerboardTestMaterial();
            var savedMats = new System.Collections.Generic.Dictionary<MeshRenderer, Material[]>();
            foreach (var c in cliffs)
            {
                var mr = c.GetComponent<MeshRenderer>();
                if (!mr) continue;
                savedMats[mr] = mr.sharedMaterials;
                var arr = (Material[])mr.sharedMaterials.Clone();
                if (arr.Length > 1) arr[1] = checkerMat;
                mr.sharedMaterials = arr;
            }
            CaptureCameraToPath(cam, "local/grid-room/terrace_uv_checker_v2.png");

            // B. UV Density Heatmap pass (Blue=compressed <0.75, Green=ideal 1.0, Red=stretched >1.35)
            var heatMat = CreateVertexColorMaterial();
            var savedMeshes = new System.Collections.Generic.Dictionary<MeshFilter, Mesh>();
            var tempMeshes = new System.Collections.Generic.List<Mesh>();
            foreach (var c in cliffs)
            {
                var mf = c.GetComponent<MeshFilter>();
                var mr = c.GetComponent<MeshRenderer>();
                if (!mf || !mf.sharedMesh || !mr) continue;
                savedMeshes[mf] = mf.sharedMesh;
                var heatMesh = BuildUvDensityHeatmapMesh(mf.sharedMesh, c.textureWorldSize, out float idealPct, out float maxStretch);
                tempMeshes.Add(heatMesh);
                mf.sharedMesh = heatMesh;
                var arr = (Material[])mr.sharedMaterials.Clone();
                for (int i = 0; i < arr.Length; i++) arr[i] = heatMat;
                mr.sharedMaterials = arr;
                Debug.Log($"[UV Density] {c.name}: Ideal(0.75..1.35)={idealPct:F1}% | MaxStretch={maxStretch:F2}x");
            }
            CaptureCameraToPath(cam, "local/grid-room/terrace_uv_density_heatmap.png");

            // Restore meshes & EchoGround rock materials
            foreach (var kv in savedMeshes) kv.Key.sharedMesh = kv.Value;
            foreach (var m in tempMeshes) Object.DestroyImmediate(m);
            foreach (var kv in savedMats) kv.Key.sharedMaterials = kv.Value;

            // C. Actual EchoGround Rock Texture pass (front + side/seam/corner)
            CaptureCameraToPath(cam, "local/grid-room/terrace_uv_rock_v2.png");

            Vector3 oldPos = cam.transform.position;
            Quaternion oldRot = cam.transform.rotation;
            cam.transform.position = new Vector3(-16.5f, 11.5f, -12.5f);
            cam.transform.LookAt(new Vector3(-1.5f, 1.8f, 3.0f));
            CaptureCameraToPath(cam, "local/grid-room/terrace_uv_seam_v2.png");
            cam.transform.position = oldPos;
            cam.transform.rotation = oldRot;

            Object.DestroyImmediate(checkerMat);
            Object.DestroyImmediate(heatMat);

            // D. Room 01 actual terrain verification
            TestInRoom01AndCapture();
            GridRoomBuilder.BuildValidateAndCaptureRoom01();
        }

        static Material CreateVertexColorMaterial()
        {
            var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
            var mat = new Material(sh) { name = "Temp_UvDensityHeatMat" };
            mat.SetColor("_BaseColor", Color.white);
            return mat;
        }

        static Mesh BuildUvDensityHeatmapMesh(Mesh src, float texWorldSize, out float idealPct, out float maxStretch)
        {
            var m = Object.Instantiate(src);
            var verts = m.vertices;
            var uvs = m.uv;
            var colors = new Color[verts.Length];
            for (int i = 0; i < colors.Length; i++) colors[i] = new Color(0.25f, 0.35f, 0.25f, 1f);

            int[] cliffTris = m.GetTriangles(1);
            float scale2 = texWorldSize * texWorldSize;
            int totalTri = 0, idealTri = 0;
            maxStretch = 0f;

            for (int i = 0; i + 2 < cliffTris.Length; i += 3)
            {
                int i0 = cliffTris[i], i1 = cliffTris[i + 1], i2 = cliffTris[i + 2];
                float worldArea = 0.5f * Vector3.Cross(verts[i1] - verts[i0], verts[i2] - verts[i0]).magnitude;
                Vector2 du1 = uvs[i1] - uvs[i0];
                Vector2 du2 = uvs[i2] - uvs[i0];
                float uvArea = 0.5f * Mathf.Abs(du1.x * du2.y - du1.y * du2.x) * scale2;
                float ratio = worldArea / Mathf.Max(1e-5f, uvArea);
                totalTri++;
                if (ratio >= 0.75f && ratio <= 1.35f) idealTri++;
                if (ratio > maxStretch) maxStretch = ratio;

                Color c;
                if (ratio < 1f)
                    c = Color.Lerp(new Color(0.15f, 0.45f, 1.0f), new Color(0.20f, 0.90f, 0.35f), Mathf.InverseLerp(0.45f, 1.0f, ratio));
                else
                    c = Color.Lerp(new Color(0.20f, 0.90f, 0.35f), new Color(1.0f, 0.20f, 0.15f), Mathf.InverseLerp(1.0f, 1.75f, ratio));

                colors[i0] = c; colors[i1] = c; colors[i2] = c;
            }
            idealPct = totalTri > 0 ? (idealTri * 100f / totalTri) : 100f;
            m.colors = colors;
            return m;
        }

        static Material CreateCheckerboardTestMaterial()
        {
            const int sz = 128;
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, true);
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Repeat;
            for (int y = 0; y < sz; y++)
            for (int x = 0; x < sz; x++)
            {
                bool even = ((x / 16) + (y / 16)) % 2 == 0;
                Color c = even ? new Color(0.92f, 0.92f, 0.92f) : new Color(0.18f, 0.22f, 0.28f);
                // Highlight tile border (u=0 / v=0 seam line) in warm orange
                if (x < 3 || y < 3) c = new Color(1.0f, 0.45f, 0.12f);
                tex.SetPixel(x, y, c);
            }
            tex.Apply();

            var sh = Shader.Find("Universal Render Pipeline/Lit");
            var mat = new Material(sh) { name = "Temp_CheckerTestMat" };
            mat.SetTexture("_BaseMap", tex);
            mat.SetFloat("_Smoothness", 0.1f);
            return mat;
        }

        static EchoTerraceCliff SpawnShowcaseCliff(string name, Vector3 pos, EchoCliffProfileMode mode, float height, float flare, int seed, float macroAmp)
        {
            var go = new GameObject(name);
            go.transform.position = pos;
            var cliff = go.AddComponent<EchoTerraceCliff>();
            cliff.profileMode = mode;
            cliff.verticalRings = 18;
            cliff.totalHeight = height;
            cliff.baseFlareWidth = flare;
            cliff.seed = seed;
            cliff.macroNoiseAmp = macroAmp;
            cliff.strataRidgeAmp = 0.26f;
            cliff.erosionNotchAmp = 0.38f;
            cliff.grassSlopeThreshold = 0.90f;
            AssignDefaultMaterials(go.GetComponent<MeshRenderer>());
            cliff.Rebuild();
            return cliff;
        }

        static void CaptureCameraToPath(Camera cam, string repoRelativePath)
        {
            if (!cam) return;
            string fullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", repoRelativePath));
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
            var rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32) { antiAliasing = 2 };
            var tex = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;
            try
            {
                Physics.SyncTransforms();
                UnityEngine.Rendering.VolumeManager.instance.Update(cam.transform, ~0);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0);
                tex.Apply();
                File.WriteAllBytes(fullPath, tex.EncodeToPNG());
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                Object.DestroyImmediate(tex);
                rt.Release();
                Object.DestroyImmediate(rt);
            }
        }

        static void CaptureRoom01Now()
        {
            var cam = Camera.main ?? Object.FindFirstObjectByType<Camera>();
            if (!cam)
            {
                Debug.LogError("[EchoTerraceCliff] No Camera found in Room 01.");
                return;
            }
            string fullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "local/grid-room/test_stratified_cliff.png"));
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
            var rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32) { antiAliasing = 2 };
            var tex = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;
            try
            {
                Physics.SyncTransforms();
                foreach (var zv in Object.FindObjectsByType<EchoZoneVolume>(FindObjectsSortMode.None))
                    zv.ApplySettings();
                UnityEngine.Rendering.VolumeManager.instance.Update(cam.transform, ~0);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0);
                tex.Apply();
                File.WriteAllBytes(fullPath, tex.EncodeToPNG());
                Debug.Log($"[EchoTerraceCliff] Captured test terrace -> {fullPath}");
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                Object.DestroyImmediate(tex);
                rt.Release();
                Object.DestroyImmediate(rt);
            }
        }
    }
}
