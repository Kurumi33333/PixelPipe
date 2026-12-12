using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>
    /// Minimal SceneView HD-2D Grid Brush for rapid blockout &amp; edge-dressing:
    /// - Paint/Erase snapped 1m×1m (or 2m×2m) ground &amp; cliff blocks at discrete elevation tiers.
    /// - Stamp edge-dressing prefabs (rocks, bushes, railings, boardwalks) onto block corners to break up the blocky look.
    /// - One-click HD-2D Camera preset (35–40° FOV, 35–45° pitch) &amp; SceneView framing sync.
    /// </summary>
    public sealed class EchoGridBrushWindow : EditorWindow
    {
        enum BrushMode
        {
            PaintBlock,
            EraseBlock,
            StampEdgeProp
        }

        const string StageRootName = "[GridBrush_Stage]";
        const string PropsRootName = "[GridBrush_EdgeProps]";

        BrushMode mode = BrushMode.PaintBlock;
        float cellSize = 1.0f;
        float tierHeight = 1.2f;
        int currentTier = 0;
        Material blockMaterial;
        bool paintingActive;

        // Edge dressing stamps
        readonly List<GameObject> stampPrefabs = new List<GameObject>();
        int selectedStampIndex;
        bool snapYaw90 = true;
        bool randomFreeYaw;
        Vector2 scaleJitter = new Vector2(0.92f, 1.12f);
        float embedDepth = 0.05f;
        Vector2 scrollPos;

        // Camera preset settings
        float camFov = 37f;
        float camPitch = 38f;

        [MenuItem("Echo/Assets/HD-2D Grid Brush")]
        public static void Open()
        {
            var win = GetWindow<EchoGridBrushWindow>("HD-2D Grid Brush");
            win.minSize = new Vector2(300f, 440f);
            win.Show();
        }

        void OnEnable()
        {
            SceneView.duringSceneGui += OnSceneGUI;
            if (!blockMaterial)
                blockMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Valley/TerrainLit.mat");
            if (stampPrefabs.Count == 0)
                AutoPopulateEdgeProps();
        }

        void OnDisable()
        {
            SceneView.duringSceneGui -= OnSceneGUI;
        }

        void OnGUI()
        {
            scrollPos = EditorGUILayout.BeginScrollView(scrollPos);

            EditorGUILayout.LabelField("HD-2D 极简网格刷子", EditorStyles.boldLabel);
            paintingActive = EditorGUILayout.ToggleLeft("启用 Scene 视图绘制 (开启后左键点击绘制)", paintingActive, EditorStyles.boldLabel);

            EditorGUILayout.Space(4);
            mode = (BrushMode)GUILayout.Toolbar((int)mode, new[] { "刷方块 (Paint)", "擦除 (Erase)", "遮挡边角 (Stamp)" });

            EditorGUILayout.Space(6);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("网格与高差设置", EditorStyles.boldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    cellSize = EditorGUILayout.FloatField("格子大小 (m)", cellSize);
                    if (GUILayout.Button("1m", GUILayout.Width(36))) cellSize = 1.0f;
                    if (GUILayout.Button("2m", GUILayout.Width(36))) cellSize = 2.0f;
                }
                cellSize = Mathf.Max(0.25f, cellSize);
                tierHeight = Mathf.Max(0.2f, EditorGUILayout.FloatField("单层高差 (m)", tierHeight));

                using (new EditorGUILayout.HorizontalScope())
                {
                    currentTier = EditorGUILayout.IntSlider("当前层高 (Tier)", currentTier, -2, 8);
                    if (GUILayout.Button("-", GUILayout.Width(26))) currentTier = Mathf.Max(-2, currentTier - 1);
                    if (GUILayout.Button("+", GUILayout.Width(26))) currentTier = Mathf.Min(8, currentTier + 1);
                }
                blockMaterial = (Material)EditorGUILayout.ObjectField("白模材质", blockMaterial, typeof(Material), false);
            }

            EditorGUILayout.Space(6);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("去方块感：边角遮挡 Prefab (石头/灌木/木栈道)", EditorStyles.boldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("自动搜集 Valley 边角资产"))
                        AutoPopulateEdgeProps();
                    if (GUILayout.Button("清空", GUILayout.Width(52)))
                        stampPrefabs.Clear();
                }

                snapYaw90 = EditorGUILayout.Toggle("90° 正交旋转", snapYaw90);
                if (!snapYaw90)
                    randomFreeYaw = EditorGUILayout.Toggle("随机自由旋转", randomFreeYaw);
                scaleJitter = EditorGUILayout.Vector2Field("随机缩放范围", scaleJitter);
                embedDepth = EditorGUILayout.Slider("埋入深度 (m)", embedDepth, 0f, 0.3f);

                for (int i = 0; i < stampPrefabs.Count; i++)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        bool selected = selectedStampIndex == i;
                        if (GUILayout.Toggle(selected, $"#{i + 1}", "Button", GUILayout.Width(34)))
                            selectedStampIndex = i;
                        stampPrefabs[i] = (GameObject)EditorGUILayout.ObjectField(stampPrefabs[i], typeof(GameObject), false);
                        if (GUILayout.Button("×", GUILayout.Width(22)))
                        {
                            stampPrefabs.RemoveAt(i);
                            if (selectedStampIndex >= stampPrefabs.Count) selectedStampIndex = Mathf.Max(0, stampPrefabs.Count - 1);
                            break;
                        }
                    }
                }
                if (GUILayout.Button("+ 添加 Prefab 槽位"))
                    stampPrefabs.Add(null);
            }

            EditorGUILayout.Space(6);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("HD-2D 窄视角摄像机预设 (35–40° FOV)", EditorStyles.boldLabel);
                camFov = EditorGUILayout.Slider("FOV (°)", camFov, 25f, 45f);
                camPitch = EditorGUILayout.Slider("俯角 Pitch (°)", camPitch, 25f, 50f);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("应用到 Main Camera"))
                        ApplyCameraPreset();
                    if (GUILayout.Button("Scene 视角对齐主相机"))
                        SyncSceneViewToMainCamera();
                }
            }

            EditorGUILayout.HelpBox(
                "快捷键：开启绘制后，Scene 视图中：\n" +
                "• 左键点击/拖拽：绘制或擦除当前层方块 / 放置边角装饰\n" +
                "• Shift + 左键：临时擦除方块\n" +
                "• [ / ] ：降低 / 升高当前层高",
                MessageType.Info);

            EditorGUILayout.EndScrollView();
        }

        void OnSceneGUI(SceneView sv)
        {
            if (!paintingActive) return;

            Event e = Event.current;
            if (e.type == EventType.KeyDown)
            {
                if (e.keyCode == KeyCode.LeftBracket) { currentTier = Mathf.Max(-2, currentTier - 1); Repaint(); e.Use(); }
                else if (e.keyCode == KeyCode.RightBracket) { currentTier = Mathf.Min(8, currentTier + 1); Repaint(); e.Use(); }
            }

            int controlId = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type == EventType.Layout)
                HandleUtility.AddDefaultControl(controlId);

            Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            if (!TryGetPlacementHit(ray, out Vector3 hitPoint, out GameObject hitObject))
                return;

            Vector3 snappedCenter = SnapToGrid(hitPoint);
            DrawPreviewGizmo(snappedCenter);

            if ((e.type == EventType.MouseDown || e.type == EventType.MouseDrag) && e.button == 0 && !e.alt)
            {
                bool erase = mode == BrushMode.EraseBlock || e.shift;
                if (erase)
                    EraseBlockAt(snappedCenter, hitObject);
                else if (mode == BrushMode.PaintBlock)
                    PaintBlockAt(snappedCenter);
                else if (mode == BrushMode.StampEdgeProp && e.type == EventType.MouseDown)
                    StampPropAt(hitPoint);

                e.Use();
            }

            sv.Repaint();
        }

        bool TryGetPlacementHit(Ray ray, out Vector3 hitPoint, out GameObject hitObj)
        {
            if (Physics.Raycast(ray, out RaycastHit hit, 500f))
            {
                hitPoint = hit.point;
                hitObj = hit.collider ? hit.collider.gameObject : null;
                return true;
            }

            float planeY = currentTier * tierHeight;
            Plane plane = new Plane(Vector3.up, new Vector3(0f, planeY, 0f));
            if (plane.Raycast(ray, out float enter))
            {
                hitPoint = ray.GetPoint(enter);
                hitObj = null;
                return true;
            }

            hitPoint = Vector3.zero;
            hitObj = null;
            return false;
        }

        Vector3 SnapToGrid(Vector3 worldPos)
        {
            float gx = Mathf.Round(worldPos.x / cellSize) * cellSize;
            float gz = Mathf.Round(worldPos.z / cellSize) * cellSize;
            float gy = currentTier * tierHeight;
            return new Vector3(gx, gy, gz);
        }

        void DrawPreviewGizmo(Vector3 center)
        {
            Color c = mode == BrushMode.EraseBlock
                ? new Color(1f, 0.3f, 0.25f, 0.85f)
                : mode == BrushMode.StampEdgeProp
                    ? new Color(0.25f, 0.95f, 0.55f, 0.85f)
                    : new Color(0.25f, 0.75f, 1f, 0.85f);

            Handles.color = c;
            float h = Mathf.Max(tierHeight, 0.4f);
            Vector3 boxCenter = center + new Vector3(0f, h * 0.5f, 0f);
            Handles.DrawWireCube(boxCenter, new Vector3(cellSize, h, cellSize));
        }

        void PaintBlockAt(Vector3 baseCenter)
        {
            Transform root = GetOrCreateRoot(StageRootName);
            int ix = Mathf.RoundToInt(baseCenter.x / cellSize);
            int iz = Mathf.RoundToInt(baseCenter.z / cellSize);
            string cellName = $"Cell_{ix}_{iz}_T{currentTier}";
            Transform existing = root.Find(cellName);
            if (existing) return;

            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = cellName;
            go.transform.SetParent(root, true);

            float totalHeight = Mathf.Max(tierHeight, (currentTier + 1) * tierHeight);
            go.transform.position = new Vector3(baseCenter.x, baseCenter.y + tierHeight - totalHeight * 0.5f, baseCenter.z);
            go.transform.localScale = new Vector3(cellSize, totalHeight, cellSize);

            if (blockMaterial)
            {
                var mr = go.GetComponent<MeshRenderer>();
                if (mr) mr.sharedMaterial = blockMaterial;
            }
            go.isStatic = true;
            Undo.RegisterCreatedObjectUndo(go, "Paint HD-2D Grid Block");
        }

        void EraseBlockAt(Vector3 baseCenter, GameObject hitObj)
        {
            Transform root = GameObject.Find(StageRootName)?.transform;
            if (hitObj && root && hitObj.transform.IsChildOf(root))
            {
                Undo.DestroyObjectImmediate(hitObj);
                return;
            }

            if (!root) return;
            int ix = Mathf.RoundToInt(baseCenter.x / cellSize);
            int iz = Mathf.RoundToInt(baseCenter.z / cellSize);
            string cellName = $"Cell_{ix}_{iz}_T{currentTier}";
            Transform existing = root.Find(cellName);
            if (existing)
                Undo.DestroyObjectImmediate(existing.gameObject);
        }

        void StampPropAt(Vector3 hitPoint)
        {
            if (stampPrefabs.Count == 0 || selectedStampIndex < 0 || selectedStampIndex >= stampPrefabs.Count)
                return;
            GameObject prefab = stampPrefabs[selectedStampIndex];
            if (!prefab) return;

            Transform root = GetOrCreateRoot(PropsRootName);
            var inst = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            if (!inst) return;

            float yaw = snapYaw90
                ? UnityEngine.Random.Range(0, 4) * 90f
                : (randomFreeYaw ? UnityEngine.Random.Range(0f, 360f) : 0f);
            float scale = UnityEngine.Random.Range(Mathf.Min(scaleJitter.x, scaleJitter.y), Mathf.Max(scaleJitter.x, scaleJitter.y));

            inst.transform.SetParent(root, true);
            inst.transform.position = hitPoint - new Vector3(0f, embedDepth, 0f);
            inst.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            inst.transform.localScale = Vector3.one * scale;
            Undo.RegisterCreatedObjectUndo(inst, "Stamp Edge Prop");
        }

        static Transform GetOrCreateRoot(string name)
        {
            var go = GameObject.Find(name);
            if (!go)
            {
                go = new GameObject(name);
                Undo.RegisterCreatedObjectUndo(go, $"Create {name}");
            }
            return go.transform;
        }

        void AutoPopulateEdgeProps()
        {
            stampPrefabs.Clear();
            string[] keywords = { "rock", "stone", "bush", "shrub", "fence", "railing", "stair", "plank", "石", "灌木", "围栏", "木" };
            string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Valley", "Assets/Echo" });
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                string lower = path.ToLowerInvariant();
                bool match = false;
                for (int i = 0; i < keywords.Length; i++)
                {
                    if (lower.Contains(keywords[i])) { match = true; break; }
                }
                if (!match) continue;
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab && !stampPrefabs.Contains(prefab))
                {
                    stampPrefabs.Add(prefab);
                    if (stampPrefabs.Count >= 12) break;
                }
            }
        }

        void ApplyCameraPreset()
        {
            var cam = Camera.main ?? FindFirstObjectByType<Camera>();
            if (!cam)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                cam = go.AddComponent<Camera>();
                go.AddComponent<UniversalAdditionalCameraData>();
                Undo.RegisterCreatedObjectUndo(go, "Create Main Camera");
            }

            Undo.RecordObject(cam, "Apply HD-2D Camera Preset");
            Undo.RecordObject(cam.transform, "Apply HD-2D Camera Transform");
            cam.orthographic = false;
            cam.fieldOfView = camFov;
            cam.transparencySortMode = TransparencySortMode.CustomAxis;
            cam.transparencySortAxis = Vector3.forward;

            Vector3 euler = cam.transform.eulerAngles;
            cam.transform.rotation = Quaternion.Euler(camPitch, euler.y, 0f);

            var urpData = cam.GetComponent<UniversalAdditionalCameraData>();
            if (urpData)
            {
                urpData.renderPostProcessing = true;
                urpData.requiresDepthOption = CameraOverrideOption.On;
            }
            EditorUtility.SetDirty(cam);
        }

        static void SyncSceneViewToMainCamera()
        {
            var cam = Camera.main ?? FindFirstObjectByType<Camera>();
            var sv = SceneView.lastActiveSceneView;
            if (!cam || !sv) return;
            sv.AlignViewToObject(cam.transform);
            sv.Repaint();
        }
    }
}
