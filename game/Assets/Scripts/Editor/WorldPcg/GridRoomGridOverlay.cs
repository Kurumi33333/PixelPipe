using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>Editor-only SceneView 2m GridRoom overlay: displays the 26x18 logical grid cells,
    /// tier heights, structure footprints (gx,gz,W×D), portals, and camera clamp bounds without
    /// adding any runtime components to the scene.</summary>
    [InitializeOnLoad]
    public static class GridRoomGridOverlay
    {
        const string PrefKey = "Echo.GridRoom.ShowGridOverlay";
        static bool showOverlay;
        static GridRoomPlan cachedPlan;

        static GridRoomGridOverlay()
        {
            showOverlay = EditorPrefs.GetBool(PrefKey, true);
            SceneView.duringSceneGui += OnSceneGUI;
        }

        [MenuItem("Echo/Assets/5. Toggle GridRoom 2m Grid Overlay")]
        public static void ToggleOverlay()
        {
            showOverlay = !showOverlay;
            EditorPrefs.SetBool(PrefKey, showOverlay);
            cachedPlan = null;
            SceneView.RepaintAll();
            Debug.Log($"[GridRoomGridOverlay] 2m Grid Overlay = {(showOverlay ? "ON" : "OFF")}");
        }

        [MenuItem("Echo/Assets/5. Toggle GridRoom 2m Grid Overlay", true)]
        static bool ToggleOverlayValidate()
        {
            Menu.SetChecked("Echo/World PCG/5. Toggle GridRoom 2m Grid Overlay", showOverlay);
            return true;
        }

        static void OnSceneGUI(SceneView sv)
        {
            if (!showOverlay) return;
            var root = GameObject.Find("[GridRoom_Room01_HomeHomestead]");
            if (!root) return;

            if (cachedPlan == null)
                cachedPlan = GridRoomPlan.LoadOrCreateRoom01();
            if (cachedPlan == null) return;

            float cs = GridRoomPlan.CellSize;
            float th = GridRoomPlan.TierHeight;
            float halfX = cachedPlan.width * cs * 0.5f;
            float maxZ = cachedPlan.depth * cs;

            Handles.zTest = UnityEngine.Rendering.CompareFunction.LessEqual;

            // 1. Draw 2m cell grid lines on top of each tier surface
            for (int gz = 0; gz < cachedPlan.depth; gz++)
            for (int gx = 0; gx < cachedPlan.width; gx++)
            {
                int lvl = cachedPlan.GetLevel(gx, gz);
                char surf = cachedPlan.GetSurface(gx, gz);
                float y = lvl * th + 0.08f;
                if (surf == 'W') y -= 0.28f;

                float x0 = -halfX + gx * cs;
                float x1 = x0 + cs;
                float z0 = gz * cs;
                float z1 = z0 + cs;

                Handles.color = surf switch
                {
                    'C' => new Color(1.0f, 0.78f, 0.30f, 0.65f),
                    'D' => new Color(0.86f, 0.58f, 0.30f, 0.60f),
                    'S' => new Color(1.0f, 0.95f, 0.40f, 0.90f),
                    'W' => new Color(0.25f, 0.80f, 1.0f, 0.70f),
                    'B' => new Color(0.75f, 0.90f, 1.0f, 0.85f),
                    _ => new Color(0.45f, 0.95f, 0.45f, 0.35f),
                };

                Vector3 p0 = new Vector3(x0, y, z0);
                Vector3 p1 = new Vector3(x1, y, z0);
                Vector3 p2 = new Vector3(x1, y, z1);
                Vector3 p3 = new Vector3(x0, y, z1);
                Handles.DrawPolyLine(p0, p1, p2, p3, p0);
            }

            // 2. Draw outer room boundary (red-orange)
            Handles.color = new Color(1.0f, 0.35f, 0.25f, 0.95f);
            float borderY = 0.25f;
            Handles.DrawPolyLine(
                new Vector3(-halfX, borderY, 0f),
                new Vector3(halfX, borderY, 0f),
                new Vector3(halfX, borderY, maxZ),
                new Vector3(-halfX, borderY, maxZ),
                new Vector3(-halfX, borderY, 0f));

            // 3. Draw structure footprints & grid labels
            var labelStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 11,
                alignment = TextAnchor.MiddleCenter,
            };
            labelStyle.normal.textColor = new Color(1f, 0.96f, 0.72f);

            foreach (var st in cachedPlan.structures)
            {
                int lvl = cachedPlan.GetLevel(
                    Mathf.Clamp(st.gx, 0, cachedPlan.width - 1),
                    Mathf.Clamp(st.gz, 0, cachedPlan.depth - 1));
                float y = lvl * th + 0.16f;
                float x0 = -halfX + st.gx * cs;
                float x1 = x0 + st.gridW * cs;
                float z0 = st.gz * cs;
                float z1 = z0 + st.gridD * cs;

                Handles.color = new Color(1.0f, 0.45f, 0.95f, 0.95f);
                Handles.DrawSolidRectangleWithOutline(
                    new[] { new Vector3(x0, y, z0), new Vector3(x1, y, z0), new Vector3(x1, y, z1), new Vector3(x0, y, z1) },
                    new Color(1.0f, 0.45f, 0.95f, 0.12f),
                    new Color(1.0f, 0.45f, 0.95f, 0.95f));

                Vector3 center = new Vector3((x0 + x1) * 0.5f, y + 0.4f, (z0 + z1) * 0.5f);
                Handles.Label(center, $"{st.id}\n({st.gx},{st.gz}) {st.gridW}x{st.gridD}", labelStyle);
            }

            // 4. Draw portal triggers (cyan)
            foreach (var pt in cachedPlan.portals)
            {
                float y = cachedPlan.GetLevel(Mathf.Clamp(pt.gx, 0, cachedPlan.width - 1), Mathf.Clamp(pt.gz, 0, cachedPlan.depth - 1)) * th + 0.2f;
                float x0 = -halfX + pt.gx * cs;
                float x1 = x0 + pt.widthCells * cs;
                float z0 = pt.gz * cs;
                float z1 = z0 + cs;
                Handles.color = new Color(0.2f, 0.95f, 1.0f, 0.95f);
                Handles.DrawSolidRectangleWithOutline(
                    new[] { new Vector3(x0, y, z0), new Vector3(x1, y, z0), new Vector3(x1, y, z1), new Vector3(x0, y, z1) },
                    new Color(0.2f, 0.95f, 1.0f, 0.18f),
                    new Color(0.2f, 0.95f, 1.0f, 0.95f));
                Handles.Label(new Vector3((x0 + x1) * 0.5f, y + 0.6f, (z0 + z1) * 0.5f), $"PORTAL: {pt.direction}", labelStyle);
            }
        }
    }
}
