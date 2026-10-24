using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Exploration HUD in the "travel journal" style of the concept art (05_ui_hud): quest tracker top left, round minimap
    /// with area name and clock top right, an "E" prompt over whatever can be talked to, parchment dialogue box with typewriter text,
    /// area banner, item toasts and the key hints. Drawn with IMGUI on a 1080-high virtual canvas (no UI package needed); text uses the
    /// system CJK font.</summary>
    public partial class EchoHud : MonoBehaviour
    {
        public Transform player; public Camera main; public EchoTimeOfDay timeOfDay;
        public static bool Visible = true;
        static EchoHud I;
        public static Vector3? PlayerPos => I && I.player ? I.player.position : (Vector3?)null;

        // ------------------------------------------------------------------ palette
        static readonly Color Ink = new(0.07f, 0.08f, 0.13f, 0.78f), Gold = new(0.93f, 0.76f, 0.38f), GoldDim = new(0.93f, 0.76f, 0.38f, 0.45f),
            Cream = new(0.96f, 0.92f, 0.82f), Parch = new(0.94f, 0.89f, 0.77f, 0.97f), Brown = new(0.36f, 0.24f, 0.14f), BrownText = new(0.22f, 0.14f, 0.09f);

        Font font; GUIStyle st; Texture2D white; Texture2D glow;

        // ------------------------------------------------------------------ state
        EchoInteractable near, talking; EchoStory.Entry entry; string[] lines; int li; float typed; bool typing;
        string zone, bannerText; float bannerT = -10f;
        readonly List<(string text, float t)> toasts = new();
        bool questFull, lastDusk; float clock = 9 * 60 + 20; string lastStep;
        Camera mini; RenderTexture miniRt; const float MiniR = 20f;

        public static bool InDialogue => I && I.talking;

        public static void Toast(string text) { if (I) I.toasts.Add((text, Time.time)); }
        public static void Banner(string text) { if (I) { I.bannerText = text; I.bannerT = Time.time; } }

        void Awake() { I = this; }
        void OnDestroy() { if (I == this) I = null; EchoPlayer.Locked = false; if (miniRt) miniRt.Release(); }

        void Start()
        {
            font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Arial" }, 32);
            white = Texture2D.whiteTexture;
            if (!main) main = Camera.main;
            var a = System.Environment.GetCommandLineArgs(); if (System.Array.IndexOf(a, "-nohud") >= 0) Visible = false;
            if (EchoTerrain.Active) MakeMini();
            EchoStory.Fired += OnFlag;
            if (timeOfDay) { lastDusk = timeOfDay.Dusk; clock = lastDusk ? 18 * 60 + 40 : 9 * 60 + 20; }
        }

        void MakeMini()
        {
            var g = new GameObject("MiniMapCam"); g.transform.SetParent(transform, false);
            mini = g.AddComponent<Camera>(); mini.orthographic = true; mini.orthographicSize = MiniR; mini.cullingMask = 1 << 8;
            mini.clearFlags = CameraClearFlags.SolidColor; mini.backgroundColor = new Color(0.1f, 0.13f, 0.1f); mini.farClipPlane = 140; mini.nearClipPlane = 0.5f;
            mini.allowHDR = false; mini.allowMSAA = false; mini.depth = -10;
            miniRt = new RenderTexture(384, 384, 16) { filterMode = FilterMode.Bilinear }; mini.targetTexture = miniRt;
            g.transform.rotation = Quaternion.Euler(90, 0, 0);
        }

        // ------------------------------------------------------------------ logic
        void OnFlag(string flag)
        {
            if (flag == "quest1_done") { Banner("任务完成  旅途的起点"); Toast("获得  回响护符"); }
            else if (flag == "zone_castle") Banner("任务完成  祭坛的低语");
        }

        void Update()
        {
            if (!player) return;
            if (timeOfDay && (timeOfDay.Blend > 0f && timeOfDay.Blend < 1f || timeOfDay.Dusk != lastDusk)) { lastDusk = timeOfDay.Dusk; clock = Mathf.Lerp(9 * 60 + 20, 18 * 60 + 40, timeOfDay.Blend); }
            else clock += Time.deltaTime / 3f; if (clock >= 24 * 60) clock -= 24 * 60;
            if (mini) mini.transform.position = new Vector3(player.position.x, 70, player.position.z);
            var z = EchoStory.ZoneAt(player.position.x, player.position.z);
            if (z != null && z != zone) { zone = z; Banner(z); }
            var cur = EchoStory.Current(); string key = cur.HasValue ? cur.Value.step.flag : "";
            if (lastStep != null && key != lastStep && cur.HasValue) Toast("新目标  " + cur.Value.step.text);
            lastStep = key;
            toasts.RemoveAll(t => Time.time - t.t > 3.6f);
            if (Input.GetKeyDown(KeyCode.J)) questFull = !questFull;
            if (MenuUpdate()) return;

            if (talking)
            {
                if (typing) { typed += Time.deltaTime * 38f; if (typed >= lines[li].Length) { typed = lines[li].Length; typing = false; } }
                if (Input.GetKeyDown(KeyCode.E) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space) || Input.GetMouseButtonDown(0)) Advance();
                return;
            }
            near = EchoInteractable.Nearest(player.position);
            if (near && Visible && Input.GetKeyDown(KeyCode.E)) Begin(near);
        }

        public static void Interact() { if (I && !I.talking) { I.near = EchoInteractable.Nearest(I.player.position); if (I.near) I.Begin(I.near); } }

        public static void Close() { if (I && I.talking) { var w = I.talking; I.talking = null; EchoPlayer.Locked = false; w.Hold(false, I.player.position); I.entry = null; } }

        void Begin(EchoInteractable who)
        {
            entry = EchoStory.Pick(who.id); if (entry == null) return;
            talking = who; lines = entry.lines; li = 0; typed = 0; typing = true; EchoPlayer.Locked = true;
            who.Hold(true, player.position);
            var pl = player.GetComponent<EchoPlayer>(); if (pl) pl.Face(who.transform.position);
        }

        void Advance()
        {
            if (typing) { typed = lines[li].Length; typing = false; return; }
            if (++li < lines.Length) { typed = 0; typing = true; return; }
            var who = talking; talking = null; EchoPlayer.Locked = false; who.Hold(false, player.position);
            EchoStory.Fire(entry.fire); entry = null;
        }

        // ------------------------------------------------------------------ drawing helpers
        float S => Screen.height / 1080f;

        void Fill(Rect r, Color c, float rad = 0f)
        {
            GUI.DrawTexture(r, white, ScaleMode.StretchToFill, true, 0, c, Vector4.zero, new Vector4(rad, rad, rad, rad));
        }
        void Line(Rect r, Color c, float w, float rad = 0f)
        {
            GUI.DrawTexture(r, white, ScaleMode.StretchToFill, true, 0, c, new Vector4(w, w, w, w), new Vector4(rad, rad, rad, rad));
        }
        void Diamond(Vector2 c, float r, Color col)
        {
            var m = GUI.matrix; GUIUtility.RotateAroundPivot(45, c);
            Fill(new Rect(c.x - r * 0.72f, c.y - r * 0.72f, r * 1.44f, r * 1.44f), col); GUI.matrix = m;
        }
        void Text(Rect r, string s, int size, Color c, TextAnchor a = TextAnchor.MiddleLeft, bool shadow = true, bool wrap = false, FontStyle fs = FontStyle.Normal)
        {
            st.font = font; st.fontSize = size; st.alignment = a; st.wordWrap = wrap; st.fontStyle = fs; st.richText = false; st.clipping = TextClipping.Overflow;
            if (shadow) { st.normal.textColor = new Color(0, 0, 0, c.a * 0.8f); GUI.Label(new Rect(r.x + 1.5f, r.y + 1.5f, r.width, r.height), s, st); }
            st.normal.textColor = c; GUI.Label(r, s, st);
        }
        void Key(Vector2 p, string k, float h = 34)
        {
            float w = k.Length == 1 ? h : 24 + k.Length * 18;
            var r = new Rect(p.x, p.y, w, h);
            Fill(new Rect(r.x, r.y + 3, r.width, r.height), new Color(0, 0, 0, 0.45f), 7); Fill(r, Cream, 7); Line(r, Brown, 2, 7);
            Text(r, k, 22, BrownText, TextAnchor.MiddleCenter, false, false, FontStyle.Bold);
        }

        // ------------------------------------------------------------------ OnGUI
        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || !Visible || font == null) return;
            if (st == null) st = new GUIStyle(GUI.skin.label);
            float s = S; GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1));
            float W = Screen.width / s, H = 1080f;
            if (menuOpen) { DrawMenu(W, H); GUI.matrix = Matrix4x4.identity; return; }
            DrawQuest(); DrawMini(W); DrawBanner(W); DrawToasts(H); if (!talking) { DrawCard(H); DrawHints(W, H); }
            if (talking) DrawDialogue(W, H); else if (near) DrawPrompt(s);
            GUI.matrix = Matrix4x4.identity;
        }

        void DrawQuest()
        {
            var cur = EchoStory.Current(); if (!cur.HasValue) return;
            var (q, step, idx) = cur.Value;
            int rows = questFull ? q.steps.Length : 1; float w = 430, h = 112 + rows * 40;
            var r = new Rect(36, 36, w, h);
            Fill(r, Ink, 6); Fill(new Rect(r.x, r.y, 4, r.height), Gold, 2); Line(r, GoldDim, 1.5f, 6);
            Diamond(new Vector2(r.x + 30, r.y + 30), 10, Gold);
            Text(new Rect(r.x + 52, r.y + 10, w - 60, 40), q.title, 30, Gold);
            float y = r.y + 58;
            for (int i = questFull ? 0 : idx; i < (questFull ? q.steps.Length : idx + 1); i++)
            {
                var sp = q.steps[i]; bool done = EchoStory.Has(sp.flag), now = i == idx;
                var col = done ? new Color(1, 1, 1, 0.38f) : Color.white;
                if (done) Fill(new Rect(r.x + 28, y + 14, 10, 10), new Color(0.55f, 0.8f, 0.5f, 0.8f), 5); else if (now) Diamond(new Vector2(r.x + 33, y + 19), 6, Gold); else Line(new Rect(r.x + 28, y + 14, 10, 10), GoldDim, 1.5f, 5);
                string t = sp.text; if (sp.counter != null && !done) t += $"（{Mathf.Min(EchoStory.Count(sp.counter), sp.need)}/{sp.need}）";
                Text(new Rect(r.x + 52, y, w - 60, 38), t, 26, col);
                y += 40;
            }
            Key(new Vector2(r.x + 18, r.yMax - 46), "J", 30);
            Text(new Rect(r.x + 58, r.yMax - 46, 200, 30), questFull ? "收起" : "查看详情", 21, new Color(1, 1, 1, 0.7f));
        }

        void DrawMini(float W)
        {
            const float D = 230; var c = new Vector2(W - 36 - D / 2, 36 + D / 2); var r = new Rect(c.x - D / 2, c.y - D / 2, D, D);
            Fill(new Rect(r.x - 6, r.y - 6, D + 12, D + 12), new Color(0.05f, 0.05f, 0.08f, 0.8f), (D + 12) / 2);
            if (miniRt) GUI.DrawTexture(r, miniRt, ScaleMode.StretchToFill, false, 0, Color.white, Vector4.zero, new Vector4(D / 2, D / 2, D / 2, D / 2));
            else Fill(r, new Color(0.15f, 0.2f, 0.15f), D / 2);
            Line(new Rect(r.x - 6, r.y - 6, D + 12, D + 12), Gold, 3, (D + 12) / 2);
            // north tick
            Text(new Rect(c.x - 12, r.y - 30, 24, 24), "N", 20, Gold, TextAnchor.MiddleCenter);
            if (player)
            {
                var cur = EchoStory.Current();
                if (cur.HasValue && Target(cur.Value.step.target, out var tp))
                {
                    var d = new Vector2(tp.x - player.position.x, tp.z - player.position.z) / MiniR * (D / 2); bool out_ = d.magnitude > D / 2 - 14;
                    if (out_) d = d.normalized * (D / 2 - 12);
                    Diamond(new Vector2(c.x + d.x, c.y - d.y), out_ ? 8 : 11, Gold); if (!out_) Diamond(new Vector2(c.x + d.x, c.y - d.y), 5, Ink);
                }
                Fill(new Rect(c.x - 7, c.y - 7, 14, 14), Color.white, 7); Fill(new Rect(c.x - 4.5f, c.y - 4.5f, 9, 9), new Color(0.88f, 0.3f, 0.25f), 5);
            }
            // area name + clock
            float y = r.yMax + 14;
            Text(new Rect(W - 36 - 360, y, 360, 36), zone ?? "", 28, Cream, TextAnchor.MiddleRight);
            int hh = (int)(clock / 60) % 24, mm = (int)clock % 60; bool dusk = timeOfDay && timeOfDay.Dusk;
            Text(new Rect(W - 36 - 360, y + 38, 360, 34), $"{hh:00}:{mm:00}", 28, Cream, TextAnchor.MiddleRight);
            var sun = new Vector2(W - 36 - 360 + 322 - 78, y + 55);
            Fill(new Rect(sun.x - 9, sun.y - 9, 18, 18), dusk ? new Color(0.98f, 0.62f, 0.32f) : new Color(1f, 0.85f, 0.35f), 9);
        }

        bool Target(string t, out Vector3 pos)
        {
            pos = default; if (string.IsNullOrEmpty(t)) return false;
            if (t[0] == '@') { var p = t.Substring(1).Split(','); pos = new Vector3(float.Parse(p[0]), 0, float.Parse(p[1])); return true; }
            if (t == "herb") { float bd = float.MaxValue; foreach (var i in EchoInteractable.All) { if (!i.Pickup) continue; float d = (i.transform.position - player.position).sqrMagnitude; if (d < bd) { bd = d; pos = i.transform.position; } } return bd < float.MaxValue; }
            var it = EchoInteractable.Find(t); if (!it) return false; pos = it.transform.position; return true;
        }

        void DrawBanner(float W)
        {
            float t = Time.time - bannerT; if (bannerText == null || t > 3.8f) return;
            float a = Mathf.Clamp01(Mathf.Min(t / 0.6f, (3.8f - t) / 0.8f));
            var g = Gold; g.a = a * 0.85f; var cr = Cream; cr.a = a;
            float cx = W / 2, y = 150;
            Text(new Rect(cx - 500, y, 1000, 70), bannerText, 52, cr, TextAnchor.MiddleCenter);
            float half = 110 + bannerText.Length * 26;
            Fill(new Rect(cx - half - 140, y + 35, 120 * a + 20, 2), g); Fill(new Rect(cx + half + 20 - 120 * a, y + 35, 120 * a + 20, 2), g);
            Diamond(new Vector2(cx - half - 150, y + 36), 6, g); Diamond(new Vector2(cx + half + 150, y + 36), 6, g);
        }

        void DrawToasts(float H)
        {
            float y = 560;
            foreach (var (text, t) in toasts)
            {
                float age = Time.time - t, a = Mathf.Clamp01(Mathf.Min(age / 0.25f, (3.6f - age) / 0.6f));
                var r = new Rect(36 - (1 - a) * 40, y, 460, 48);
                Fill(r, new Color(Ink.r, Ink.g, Ink.b, 0.78f * a), 6); Fill(new Rect(r.x, r.y, 4, r.height), new Color(Gold.r, Gold.g, Gold.b, a), 2);
                var c = Color.white; c.a = a; Text(new Rect(r.x + 22, r.y, r.width - 28, r.height), text, 25, c);
                y += 56;
            }
        }

        void DrawCard(float H)
        {
            var r = new Rect(36, H - 36 - 92, 330, 92);
            Fill(r, Ink, 8); Line(r, GoldDim, 1.5f, 8);
            Fill(new Rect(r.x + 10, r.y + 10, 72, 72), new Color(0.1f, 0.12f, 0.2f), 8);
            if (portrait) Head(new Rect(r.x + 10, r.y + 10, 72, 72), portrait);
            Text(new Rect(r.x + 96, r.y + 8, 220, 30), "旅人", 26, Cream);
            Text(new Rect(r.x + 232, r.y + 8, 90, 30), "Lv.12", 21, new Color(1, 1, 1, 0.7f), TextAnchor.MiddleRight);
            Bar(new Rect(r.x + 96, r.y + 46, 220, 10), 1240f / 1240, new Color(0.45f, 0.82f, 0.4f));
            Bar(new Rect(r.x + 96, r.y + 66, 220, 10), 0.7f, new Color(0.35f, 0.62f, 0.95f));
        }
        void Bar(Rect r, float v, Color c) { Fill(r, new Color(0, 0, 0, 0.55f), 5); Fill(new Rect(r.x, r.y, r.width * v, r.height), c, 5); }

        public Sprite portrait;
        void Head(Rect r, Sprite sp)
        {
            var t = sp.texture; var tr = sp.textureRect; float tw = t.width, th = t.height;
            // the head: upper part of the frame, a square about half the frame width, centred on the sprite
            float side = tr.width * 0.62f, cx = tr.x + tr.width / 2f, top = tr.y + tr.height * 0.98f;
            var uv = new Rect((cx - side / 2) / tw, (top - side) / th, side / tw, side / th);
            GUI.DrawTextureWithTexCoords(r, t, uv);
        }

        void DrawHints(float W, float H)
        {
            string[] k = { "E", "Shift", "滚轮", "T", "J", "Tab" }, v = { near ? near.verb : "交谈 / 调查", "奔跑", "镜头远近", "昼夜", "任务详情", "背包 / 地图" };
            float y = H - 36 - 40 * 6 + 6;
            for (int i = 0; i < 6; i++)
            {
                float yy = y + i * 40, kw = k[i].Length == 1 ? 32 : 24 + k[i].Length * 18, kx = W - 36 - kw;
                Text(new Rect(kx - 12 - 200, yy, 200, 32), v[i], 22, new Color(1, 1, 1, 0.8f), TextAnchor.MiddleRight);
                Key(new Vector2(kx, yy), k[i], 32);
            }
        }

        void DrawPrompt(float s)
        {
            var sp = main.WorldToScreenPoint(near.PromptPoint); if (sp.z < 0) return;
            float bob = Mathf.Sin(Time.time * 3f) * 4f;
            var p = new Vector2(sp.x / s, (Screen.height - sp.y) / s + bob);
            var label = near.verb; float w = 54 + label.Length * 28 + 24; var r = new Rect(p.x - w / 2, p.y - 24, w, 48);
            Fill(new Rect(r.x, r.y + 3, r.width, r.height), new Color(0, 0, 0, 0.35f), 10); Fill(r, Ink, 10); Line(r, Gold, 2, 10);
            Key(new Vector2(r.x + 10, r.y + 7), "E", 34); Text(new Rect(r.x + 56, r.y, r.width - 62, r.height), label, 26, Color.white);
        }

        void DrawDialogue(float W, float H)
        {
            var box = new Rect(W / 2 - 700, H - 40 - 250, 1400, 250);
            Fill(new Rect(box.x, box.y + 6, box.width, box.height), new Color(0, 0, 0, 0.35f), 16);
            Fill(box, Parch, 16); Line(box, Brown, 5, 16); Line(new Rect(box.x + 10, box.y + 10, box.width - 20, box.height - 20), new Color(Brown.r, Brown.g, Brown.b, 0.4f), 2, 10);
            string raw = lines[li]; int bar = raw.IndexOf('|'); string who = bar > 0 ? raw.Substring(0, bar) : talking.title; string body = bar > 0 ? raw.Substring(bar + 1) : raw;
            bool narr = bar < 0 && string.IsNullOrEmpty(talking.title);
            float tx = box.x + 56;
            var spr = talking.GetComponentInChildren<SpriteRenderer>();
            if (spr && spr.sprite && !narr && talking.verb == "交谈")
            {
                var pr = new Rect(box.x + 36, box.y + 40, 160, 160);
                Fill(pr, new Color(0.22f, 0.2f, 0.28f), 14); Head(pr, spr.sprite); Line(pr, Brown, 4, 14); tx = box.x + 230;
            }
            if (!narr)
            {
                var tab = new Rect(box.x + 40, box.y - 28, 60 + who.Length * 30, 52);
                Fill(tab, Brown, 12); Line(tab, Gold, 2, 12); Text(tab, who, 30, Cream, TextAnchor.MiddleCenter, false);
            }
            int n = Mathf.Min(body.Length, Mathf.FloorToInt(typed));
            Text(new Rect(tx, box.y + 36, box.xMax - tx - 56, box.height - 70), body.Substring(0, n), 36, BrownText, TextAnchor.UpperLeft, false, true);
            if (!typing) { float b = Mathf.Abs(Mathf.Sin(Time.time * 3f)) * 6; Diamond(new Vector2(box.xMax - 52, box.yMax - 42 + b), 9, Brown); }
        }
    }
}
