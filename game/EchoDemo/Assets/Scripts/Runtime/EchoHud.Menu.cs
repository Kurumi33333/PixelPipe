using UnityEngine;

namespace EchoDemo
{
    /// <summary>The pause menu: Tab / I opens a travel-journal page with three tabs (bag, map, quests). A/D or the arrow keys switch
    /// tabs, W/S pick an item, Esc / Tab closes. The map is the same top-down render as the minimap, drawn big with area names.</summary>
    public partial class EchoHud
    {
        static readonly string[] Tabs = { "背包", "地图", "任务" };
        bool menuOpen; int tab, sel; Camera mapCam; RenderTexture mapRt;
        const float MapSize = 24f; static readonly Vector2 MapCenter = new(0, 3);   // ortho half-height and world centre of the big map
        static readonly (string name, float x, float z)[] Places =
        {
            ("中央广场", 0, -1.5f), ("回响遗迹", 28, -3), ("运河步道", -17, -12.8f), ("村落", -17, 12.5f), ("风啸城堡", 0, 23.5f), ("东街", 36, 5), ("西街", -36, 4),
        };

        public static bool MenuOpen => I && I.menuOpen;

        void ToggleMenu(bool on)
        {
            menuOpen = on; EchoPlayer.Locked = on; tab = on ? tab : tab; sel = 0;
            if (on) RenderMap();
        }

        void RenderMap()
        {
            if (!EchoTerrain.Active) return;
            if (!mapCam)
            {
                var g = new GameObject("MapCam"); g.transform.SetParent(transform, false);
                mapCam = g.AddComponent<Camera>(); mapCam.orthographic = true; mapCam.orthographicSize = MapSize; mapCam.cullingMask = 1 << 8;
                mapCam.clearFlags = CameraClearFlags.SolidColor; mapCam.backgroundColor = new Color(0.16f, 0.2f, 0.14f); mapCam.farClipPlane = 140; mapCam.nearClipPlane = 0.5f;
                mapCam.allowHDR = false; mapCam.allowMSAA = false; mapCam.enabled = false;
                mapRt = new RenderTexture(1280, 720, 16) { filterMode = FilterMode.Bilinear }; mapCam.targetTexture = mapRt;
                g.transform.rotation = Quaternion.Euler(90, 0, 0); g.transform.position = new Vector3(MapCenter.x, 70, MapCenter.y);
            }
            mapCam.Render();
        }

        /// <summary>Returns true while the menu is open (the HUD skips the rest of its input).</summary>
        bool MenuUpdate()
        {
            if (!talking && (Input.GetKeyDown(KeyCode.Tab) || Input.GetKeyDown(KeyCode.I) || (menuOpen && Input.GetKeyDown(KeyCode.Escape)))) ToggleMenu(!menuOpen);
            if (!menuOpen) return false;
            if (Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.RightArrow)) { tab = (tab + 1) % Tabs.Length; sel = 0; }
            if (Input.GetKeyDown(KeyCode.A) || Input.GetKeyDown(KeyCode.LeftArrow)) { tab = (tab + Tabs.Length - 1) % Tabs.Length; sel = 0; }
            for (int i = 0; i < Tabs.Length; i++) if (Input.GetKeyDown(KeyCode.Alpha1 + i)) { tab = i; sel = 0; }
            int n = EchoStory.Inventory().Count;
            if (Input.GetKeyDown(KeyCode.S) || Input.GetKeyDown(KeyCode.DownArrow)) sel = Mathf.Min(sel + 1, n - 1);
            if (Input.GetKeyDown(KeyCode.W) || Input.GetKeyDown(KeyCode.UpArrow)) sel = Mathf.Max(sel - 1, 0);
            return true;
        }

        // test hooks for the capture run
        public static void OpenMenu(int tabIndex) { if (I) { I.tab = tabIndex; I.sel = 0; if (!I.menuOpen) I.ToggleMenu(true); } }
        public static void CloseMenu() { if (I && I.menuOpen) I.ToggleMenu(false); }

        void DrawMenu(float W, float H)
        {
            Fill(new Rect(0, 0, W, H), new Color(0.02f, 0.02f, 0.05f, 0.62f));
            var P = new Rect(W / 2 - 760, 70, 1520, 940);
            Fill(new Rect(P.x, P.y + 8, P.width, P.height), new Color(0, 0, 0, 0.4f), 20);
            Fill(P, Parch, 20); Line(P, Brown, 6, 20); Line(new Rect(P.x + 12, P.y + 12, P.width - 24, P.height - 24), new Color(Brown.r, Brown.g, Brown.b, 0.4f), 2, 14);

            // tabs
            float tx = P.x + 60;
            for (int i = 0; i < Tabs.Length; i++)
            {
                var r = new Rect(tx, P.y + 36, 190, 62); bool on = i == tab;
                if (on) { Fill(r, Brown, 14); Text(r, Tabs[i], 38, Cream, TextAnchor.MiddleCenter, false); }
                else Text(r, Tabs[i], 36, new Color(BrownText.r, BrownText.g, BrownText.b, 0.55f), TextAnchor.MiddleCenter, false);
                tx += 210;
            }
            Text(new Rect(P.xMax - 520, P.y + 36, 460, 62), "A / D 切换页面     Esc 关闭", 24, new Color(BrownText.r, BrownText.g, BrownText.b, 0.65f), TextAnchor.MiddleRight, false);
            Fill(new Rect(P.x + 50, P.y + 112, P.width - 100, 3), new Color(Brown.r, Brown.g, Brown.b, 0.55f));

            var body = new Rect(P.x + 50, P.y + 135, P.width - 100, P.height - 175);
            if (tab == 0) DrawBag(body); else if (tab == 1) DrawMap(body); else DrawQuests(body);
        }

        void DrawBag(Rect b)
        {
            var items = EchoStory.Inventory(); sel = Mathf.Clamp(sel, 0, items.Count - 1);
            float y = b.y + 6;
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i]; var row = new Rect(b.x, y, 640, 84);
                if (i == sel) { Fill(row, new Color(0.86f, 0.68f, 0.34f, 0.5f), 12); Line(row, Brown, 3, 12); Diamond(new Vector2(row.x - 22, row.center.y), 9, Brown); }
                var ic = new Rect(row.x + 14, row.y + 12, 60, 60); Fill(ic, it.tint, 12); Line(ic, Brown, 3, 12);
                Text(ic, it.name.Substring(0, 1), 34, Color.white, TextAnchor.MiddleCenter);
                Text(new Rect(row.x + 94, row.y, 380, row.height), it.name, 34, BrownText, TextAnchor.MiddleLeft, false);
                Text(new Rect(row.xMax - 140, row.y, 120, row.height), "× " + it.count, 30, BrownText, TextAnchor.MiddleRight, false);
                y += 92;
            }
            // detail
            var d = items[sel]; float dx = b.x + 720;
            var big = new Rect(dx, b.y + 20, 160, 160); Fill(big, d.tint, 20); Line(big, Brown, 5, 20); Text(big, d.name.Substring(0, 1), 90, Color.white, TextAnchor.MiddleCenter);
            Text(new Rect(dx + 200, b.y + 24, 520, 70), d.name, 52, BrownText, TextAnchor.MiddleLeft, false);
            var tag = new Rect(dx + 200, b.y + 108, 40 + d.kind.Length * 28, 46); Fill(tag, Brown, 10); Text(tag, d.kind, 26, Cream, TextAnchor.MiddleCenter, false);
            Fill(new Rect(dx, b.y + 210, 710, 3), new Color(Brown.r, Brown.g, Brown.b, 0.4f));
            Text(new Rect(dx, b.y + 232, 710, 300), d.desc, 34, BrownText, TextAnchor.UpperLeft, false, true);
        }

        Vector2 MapPoint(Rect m, float x, float z)
        {
            float hw = MapSize * (m.width / m.height);
            return new Vector2(m.x + ((x - MapCenter.x) / (2 * hw) + 0.5f) * m.width, m.yMax - ((z - MapCenter.y) / (2 * MapSize) + 0.5f) * m.height);
        }

        void DrawMap(Rect b)
        {
            var m = new Rect(b.x, b.y + 4, 1100, 619);
            Fill(new Rect(m.x - 6, m.y - 6, m.width + 12, m.height + 12), Brown, 10);
            if (mapRt) GUI.DrawTexture(m, mapRt, ScaleMode.StretchToFill, false); else Fill(m, new Color(0.2f, 0.26f, 0.18f));
            foreach (var (name, x, z) in Places)
            {
                var p = MapPoint(m, x, z); if (!m.Contains(p)) continue;
                Text(new Rect(p.x - 110, p.y - 20, 220, 40), name, 30, Cream, TextAnchor.MiddleCenter);
            }
            if (player)
            {
                foreach (var i in EchoInteractable.All)
                {
                    if (!i.Pickup) continue;
                    var p = MapPoint(m, i.transform.position.x, i.transform.position.z); Fill(new Rect(p.x - 13, p.y - 13, 26, 26), new Color(0.4f, 1f, 0.9f, 0.35f), 13); Fill(new Rect(p.x - 6, p.y - 6, 12, 12), new Color(0.5f, 1f, 0.92f), 6);
                }
                var cur = EchoStory.Current();
                if (cur.HasValue && Target(cur.Value.step.target, out var tp)) { var p = MapPoint(m, tp.x, tp.z); Diamond(p, 17, Gold); Diamond(p, 8, Ink); }
                var pp = MapPoint(m, player.position.x, player.position.z); float pulse = 1 + Mathf.Sin(Time.unscaledTime * 4) * 0.15f;
                Fill(new Rect(pp.x - 14 * pulse, pp.y - 14 * pulse, 28 * pulse, 28 * pulse), Color.white, 14); Fill(new Rect(pp.x - 9, pp.y - 9, 18, 18), new Color(0.88f, 0.3f, 0.25f), 9);
            }
            // legend
            float lx = m.xMax + 40, ly = b.y + 20;
            Text(new Rect(lx, ly, 260, 50), "图例", 36, BrownText, TextAnchor.MiddleLeft, false);
            Fill(new Rect(lx + 4, ly + 66, 20, 20), Color.white, 10); Fill(new Rect(lx + 8, ly + 70, 12, 12), new Color(0.88f, 0.3f, 0.25f), 6); Text(new Rect(lx + 44, ly + 56, 220, 40), "你的位置", 28, BrownText, TextAnchor.MiddleLeft, false);
            Diamond(new Vector2(lx + 14, ly + 120), 11, Gold); Diamond(new Vector2(lx + 14, ly + 120), 5, Ink); Text(new Rect(lx + 44, ly + 100, 220, 40), "当前目标", 28, BrownText, TextAnchor.MiddleLeft, false);
            Fill(new Rect(lx + 6, ly + 154, 16, 16), new Color(0.35f, 0.85f, 0.78f), 8); Text(new Rect(lx + 44, ly + 142, 220, 40), "回响草", 28, BrownText, TextAnchor.MiddleLeft, false);
            Fill(new Rect(lx, ly + 220, 240, 3), new Color(Brown.r, Brown.g, Brown.b, 0.4f));
            Text(new Rect(lx, ly + 240, 250, 40), "所在区域", 26, new Color(BrownText.r, BrownText.g, BrownText.b, 0.65f), TextAnchor.MiddleLeft, false);
            Text(new Rect(lx, ly + 282, 250, 90), zone ?? "—", 32, BrownText, TextAnchor.UpperLeft, false, true);
        }

        void DrawQuests(Rect b)
        {
            float y = b.y + 8;
            foreach (var q in EchoStory.Quests)
            {
                if (q.startsAfter != null && !EchoStory.Has(q.startsAfter)) continue;
                bool all = true; foreach (var s in q.steps) all &= EchoStory.Has(s.flag);
                var head = new Rect(b.x, y, 900, 60); Diamond(new Vector2(head.x + 20, head.center.y), 11, Brown);
                Text(new Rect(head.x + 50, head.y, 700, 60), q.title + (all ? "（已完成）" : ""), 40, all ? new Color(BrownText.r, BrownText.g, BrownText.b, 0.5f) : BrownText, TextAnchor.MiddleLeft, false);
                y += 70;
                var cur = EchoStory.Current(); bool curQ = cur.HasValue && cur.Value.quest == q;
                for (int i = 0; i < q.steps.Length; i++)
                {
                    var s = q.steps[i]; bool done = EchoStory.Has(s.flag), now = curQ && cur.Value.index == i;
                    var c = done ? new Color(BrownText.r, BrownText.g, BrownText.b, 0.45f) : BrownText;
                    if (done) Fill(new Rect(b.x + 62, y + 17, 18, 18), new Color(0.38f, 0.6f, 0.34f), 9); else if (now) Diamond(new Vector2(b.x + 71, y + 26), 9, Brown); else Line(new Rect(b.x + 62, y + 17, 18, 18), new Color(Brown.r, Brown.g, Brown.b, 0.5f), 2, 9);
                    string t = s.text; if (s.counter != null && !done) t += $"（{Mathf.Min(EchoStory.Count(s.counter), s.need)}/{s.need}）";
                    Text(new Rect(b.x + 100, y, 1100, 52), t, 32, c, TextAnchor.MiddleLeft, false);
                    y += 56;
                }
                y += 34;
            }
        }
    }
}
