using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace EchoDemo
{
    /// <summary>§584 The battle HUD as a native UI Toolkit panel drawn with the vector API (Painter2D): crisp at any resolution, no raster frames.
    /// Panel units are the same 900-high units the old IMGUI HUD used (reference 1600x900, match height), so MenuRect / SkillRect / uiRects keep working.
    /// Look: near-black glass slabs with a hairline gold edge and cut corners, diamond portraits, circular medallions with the project's pixel icons
    /// colour-converted to bronze, an arrow-ended selection bar, and the original segmented red / blue bars re-drawn 1:1.</summary>
    public sealed partial class EchoBattle
    {
        // ------------------------------------------------------------------ vector toolkit
        sealed class Gfx : VisualElement
        {
            public System.Action<Painter2D, float, float> draw;
            public Gfx() { pickingMode = PickingMode.Ignore; style.position = Position.Absolute; generateVisualContent += Gen; }
            void Gen(MeshGenerationContext mgc) { var r = contentRect; if (r.width > 0 && r.height > 0) draw?.Invoke(mgc.painter2D, r.width, r.height); }
            public Gfx At(float x, float y, float w, float h) { style.left = x; style.top = y; style.width = w; style.height = h; return this; }
        }

        static readonly Color Ink = new Color(.04f, .045f, .065f), Gld = new Color(1f, .8f, .38f), Crm = new Color(.96f, .93f, .85f), Bronze = new Color(.55f, .37f, .1f);
        static Color A(Color c, float a) { c.a = a; return c; }

        static List<Vector2> Cham(float x, float y, float w, float h, float tl, float tr, float br, float bl)
        {
            var l = new List<Vector2>(8);
            l.Add(new Vector2(x + tl, y)); l.Add(new Vector2(x + w - tr, y));
            if (tr > 0) l.Add(new Vector2(x + w, y + tr));
            l.Add(new Vector2(x + w, y + h - br));
            if (br > 0) l.Add(new Vector2(x + w - br, y + h));
            l.Add(new Vector2(x + bl, y + h));
            if (bl > 0) l.Add(new Vector2(x, y + h - bl));
            if (tl > 0) l.Add(new Vector2(x, y + tl)); else l[0] = new Vector2(x, y);
            if (tr == 0) l[1] = new Vector2(x + w, y);
            return l;
        }
        /// <summary>Slab with a pointed right end (the selection bar): body to x1 - tip, point at x1.</summary>
        static List<Vector2> Arrow(float x0, float y0, float x1, float y1, float tip, float cut = 0f)
        {
            float ym = (y0 + y1) * .5f; var l = new List<Vector2>(6);
            l.Add(new Vector2(x0 + cut, y0)); l.Add(new Vector2(x1 - tip, y0)); l.Add(new Vector2(x1, ym)); l.Add(new Vector2(x1 - tip, y1)); l.Add(new Vector2(x0 + cut, y1));
            if (cut > 0) { l.Add(new Vector2(x0, y1 - cut)); l.Add(new Vector2(x0, y0 + cut)); } else { l.Add(new Vector2(x0, y1)); l.Add(new Vector2(x0, y0)); }
            return l;
        }
        static List<Vector2> Dia(float cx, float cy, float r) => new List<Vector2> { new Vector2(cx, cy - r), new Vector2(cx + r, cy), new Vector2(cx, cy + r), new Vector2(cx - r, cy) };
        static void Poly(Painter2D p, List<Vector2> pts, Color fill, Color stroke, float lw)
        {
            p.BeginPath(); p.MoveTo(pts[0]); for (int i = 1; i < pts.Count; i++) p.LineTo(pts[i]); p.ClosePath();
            if (fill.a > 0f) { p.fillColor = fill; p.Fill(); }
            if (stroke.a > 0f && lw > 0f) { p.strokeColor = stroke; p.lineWidth = lw; p.lineJoin = LineJoin.Miter; p.Stroke(); }
        }
        static void Rect_(Painter2D p, float x, float y, float w, float h, Color c)
        {
            if (w <= 0f || h <= 0f) return;
            p.fillColor = c; p.BeginPath(); p.MoveTo(new Vector2(x, y)); p.LineTo(new Vector2(x + w, y)); p.LineTo(new Vector2(x + w, y + h)); p.LineTo(new Vector2(x, y + h)); p.ClosePath(); p.Fill();
        }
        static void Disc(Painter2D p, float cx, float cy, float r, Color fill, Color stroke, float lw)
        {
            p.BeginPath(); p.Arc(new Vector2(cx, cy), r, 0f, 360f);
            if (fill.a > 0f) { p.fillColor = fill; p.Fill(); }
            if (stroke.a > 0f && lw > 0f) { p.strokeColor = stroke; p.lineWidth = lw; p.Stroke(); }
        }
        /// <summary>Soft drop shadow: three growing translucent copies of the slab.</summary>
        static void Shadow(Painter2D p, float x, float y, float w, float h, float tl, float tr, float br, float bl)
        {
            for (int i = 3; i >= 1; i--) { float g = i * 2.2f; Poly(p, Cham(x - g, y - g + 3f, w + 2 * g, h + 2 * g, tl + g * .4f, tr + g * .4f * (tr > 0 ? 1 : 0), br + g * .4f, bl + g * .4f * (bl > 0 ? 1 : 0)), new Color(0, 0, 0, .07f + (3 - i) * .02f), default, 0f); }
        }

        // ------------------------------------------------------------------ the original segmented bar (HP red / MP blue), vector port of the IMGUI Bar()
        sealed class BarGfx : VisualElement
        {
            public Gauge g; public Color32[] pal; public int cells; public float bw, bh; const float Pad = 6f;
            public BarGfx() { pickingMode = PickingMode.Ignore; style.position = Position.Absolute; generateVisualContent += Gen; }
            public BarGfx At(float x, float y, float w, float h, Gauge gauge, Color32[] palette, int n)
            { g = gauge; pal = palette; cells = n; bw = w; bh = h; style.left = x - Pad; style.top = y - Pad; style.width = w + Pad * 2; style.height = h + Pad * 2; return this; }
            void Gen(MeshGenerationContext mgc)
            {
                if (g == null) return; var p = mgc.painter2D; float x = Pad, y = Pad, w = bw, h = bh;
                float k = Time.unscaledTime - g.hitT, val = g.v, gh = g.g; bool flash = k < .07f;
                if (k < .28f) { float a = (1f - k / .28f) * 2.5f; x += Mathf.Sin(k * 90f) * a; y += Mathf.Cos(k * 70f) * a * .6f; }
                Rect_(p, x - 2, y - 2, w + 4, h + 4, flash ? (Color)pal[4] : HpInk);
                Rect_(p, x, y, w, h, HpTrack); Rect_(p, x, y, w, 1, new Color32(42, 35, 56, 255));
                float fw = w * val, gw = w * gh;
                if (fw > .5f)
                {
                    Rect_(p, x, y, fw, h, pal[2]); Rect_(p, x, y, fw, Mathf.Max(1f, h * .18f), pal[0]);
                    Rect_(p, x, y + h * .18f, fw, h * .3f, pal[1]); Rect_(p, x, y + h * .72f, fw, h * .28f, pal[3]);
                }
                if (gw > fw + .5f)
                {
                    Rect_(p, fw + x, y, gw - fw, h, flash ? Color.white : (Color)pal[5]); Rect_(p, fw + x, y, gw - fw, 1, Color.white);
                    if (k > .5f) Rect_(p, x + gw - 1.5f, y - 1, 2, h + 2, Color.white);
                }
                for (int i = 1; i < cells; i++) Rect_(p, x + Mathf.Round(w * i / cells), y, 1, h, HpInk);
                if (fw > 1f && k < 1.2f) Rect_(p, x + fw - 1, y, 1, h, Color.white);
            }
        }

        /// <summary>Thin glowing line gauge for the party cards: dim track, soft glow under a 3 px core, pale chunk for the damage ghost.</summary>
        sealed class LineBar : VisualElement
        {
            public Gauge g; public Color col; public float bw; const float Pad = 8f;
            public LineBar() { pickingMode = PickingMode.Ignore; style.position = Position.Absolute; generateVisualContent += Gen; }
            public LineBar At(float x, float yc, float w, Gauge gauge, Color c) { g = gauge; col = c; bw = w; style.left = x - Pad; style.top = yc - Pad; style.width = w + Pad * 2; style.height = Pad * 2; return this; }
            void Gen(MeshGenerationContext mgc)
            {
                if (g == null) return; var p = mgc.painter2D; float x = Pad, y = Pad, w = bw, k = Time.unscaledTime - g.hitT;
                if (k < .28f) { float a = (1f - k / .28f) * 2f; x += Mathf.Sin(k * 90f) * a; }
                float fw = w * g.v, gw = w * g.g;
                Rect_(p, x, y - 1.5f, w, 3f, new Color(1, 1, 1, .15f));
                if (gw > fw + .5f) Rect_(p, x + fw, y - 1.5f, gw - fw, 3f, new Color(1, 1, 1, .75f));
                if (fw > .5f)
                {
                    Rect_(p, x, y - 4f, fw, 8f, A(col, .12f)); Rect_(p, x, y - 2.8f, fw, 5.6f, A(col, .18f));
                    Rect_(p, x, y - 1.5f, fw, 3f, col); Rect_(p, x, y - 1.5f, fw, 1f, Color.Lerp(col, Color.white, .55f));
                    Disc(p, x + fw, y, 3f, Color.Lerp(col, Color.white, .6f), default, 0f);
                }
            }
        }

        // ------------------------------------------------------------------ view state
        UIDocument hudDoc; PanelSettings hudPs; VisualElement hudRoot, hud, foeLayer, topLayer, menuLayer; Font hudFont; bool hudBuilt;
        Gfx rail, cursor, hintBg, boostBg, orderBg, orderDiv, shutterGfx; float lastShutter = -1f;
        Gfx cmdFrameBg, subFrameBg, boostPillBg, cmdPointer, subPointer;
        Label hintLab, boostLab, boostPillLab, orderLab;
        int cmdFrameState = -1, subFrameCount = -1, boostPillState = -1;
        readonly Gfx[] cmdBg = new Gfx[5]; readonly VisualElement[] cmdIcon = new VisualElement[5]; readonly Label[] cmdLab = new Label[5]; readonly int[] cmdState = { -1, -1, -1, -1, -1 };
        sealed class SkUi { public Gfx bg; public VisualElement icon; public Label name, cost; public int state = -1; }
        readonly List<SkUi> skUi = new();
        sealed class CardUi { public Gfx bg, dia, bpGfx; public VisualElement bDark, bTint, bSheen, lT, lB; public Label ini, name, hp, mp, lv, hpL, mpL, bpL; public Portrait face; public LineBar hpBar, mpBar; public int state = -1, bpState = -1; public string ch; }
        sealed class PlateUi { public Gfx bg, dia, brk, weakGfx; public VisualElement bDark, lT, lB; public Label name, shield, lv, weakCap; public Label[] chips = new Label[4]; public LineBar hp; public int state = -1, weakState = -1; public string key; }
        readonly Dictionary<Ent, CardUi> cards = new(); readonly Dictionary<Ent, PlateUi> plates = new();
        sealed class PipUi { public Gfx dia; public Label ini; public Portrait face; public int state = -1; public string ch; }
        readonly List<PipUi> pips = new(); string orderSig = "";
        readonly List<Gfx> markers = new(); readonly List<Color> markerCol = new();

        [DefaultExecutionOrder(100)] sealed class HudDriver : MonoBehaviour { void LateUpdate() { var b = I ? I : GetComponent<EchoBattle>(); if (b) b.HudUpdate(); } }

        Font HudFont() { if (!hudFont) hudFont = Resources.Load<Font>("Fonts/EchoSerif-Bold"); return hudFont; }
        Label Lab(VisualElement parent, float size, Color col, TextAnchor al, float spacing = 0f)
        {
            var l = new Label { pickingMode = PickingMode.Ignore }; var f = HudFont(); if (f) l.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromFont(f));
            l.style.position = Position.Absolute; l.style.fontSize = size; l.style.color = col; l.style.unityTextAlign = al; l.style.letterSpacing = spacing; l.style.whiteSpace = WhiteSpace.NoWrap;
            l.style.paddingLeft = 0; l.style.paddingRight = 0; l.style.paddingTop = 0; l.style.paddingBottom = 0; l.style.marginLeft = 0; l.style.marginTop = 0; l.style.marginRight = 0; l.style.marginBottom = 0;
            l.style.textShadow = new TextShadow { offset = new Vector2(0, 1.5f), blurRadius = 2f, color = new Color(0, 0, 0, .75f) };
            parent.Add(l); return l;
        }
        static void Place(VisualElement e, float x, float y, float w, float h) { e.style.left = x; e.style.top = y; e.style.width = w; e.style.height = h; }
        static Texture2D IconTex(EchoBattle b, string n, bool toned) => toned ? b.Toned(n) : b.Icon(n);
        VisualElement IconEl(VisualElement parent, float size) { var e = new VisualElement { pickingMode = PickingMode.Ignore }; e.style.position = Position.Absolute; e.style.width = size; e.style.height = size; e.style.unityBackgroundScaleMode = ScaleMode.ScaleToFit; parent.Add(e); return e; }

        // colour conversion for the dark pixel icons: luminance mapped onto a bronze-to-cream ramp so they read on the dark medallions
        Texture2D Toned(string n)
        {
            string key = n + ":t";
            if (icons.TryGetValue(key, out var done)) return done;
            var src = Icon(n); if (!src) return null;
            var rt = RenderTexture.GetTemporary(src.width, src.height, 0); Graphics.Blit(src, rt); var prev = RenderTexture.active; RenderTexture.active = rt;
            var t = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point }; t.ReadPixels(new Rect(0, 0, src.width, src.height), 0, 0); RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
            var px = t.GetPixels32(); var lo = new Color(.55f, .36f, .12f); var hi = new Color(1f, .95f, .78f);
            for (int i = 0; i < px.Length; i++) { var c = px[i]; if (c.a == 0) continue; float l = Mathf.Clamp01((c.r * .3f + c.g * .55f + c.b * .15f) / 255f * 1.5f + .15f); var m = Color.Lerp(lo, hi, l); px[i] = new Color32((byte)(m.r * 255), (byte)(m.g * 255), (byte)(m.b * 255), c.a); }
            t.SetPixels32(px); t.Apply(false, true); icons[key] = t; return t;
        }
        // portraits: the creature's own sprite (heads of the party cropped from the top, whole sprite for foes) instead of an initial
        /// <summary>A diamond window onto a sprite. UI Toolkit clips children to a straight rectangle only (a rotated or rounded overflow does not
        /// clip the picture), so the diamond is cut into the picture itself: the sprite is cropped to a square, the corners outside the diamond made
        /// transparent, and the result cached per creature texture (see Masked). The element is just that picture placed by the diamond's centre.</summary>
        sealed class Portrait : Image
        {
            public Portrait() { pickingMode = PickingMode.Ignore; scaleMode = ScaleMode.StretchToFill; style.position = Position.Absolute; }
            public void Window(float cx, float cy, float halfDiag) { style.left = cx - halfDiag; style.top = cy - halfDiag; style.width = halfDiag * 2f; style.height = halfDiag * 2f; }
        }
        Portrait NewFace(VisualElement parent = null) { var p = new Portrait(); (parent ?? topLayer ?? hud).Add(p); return p; }
        /// <summary>The creature's body on screen in HUD units, from normalized bounds per texture sheet + cell size, so plates and brackets follow it without per-frame GPU readback stalls.</summary>
        readonly Dictionary<long, Vector4> bodyBox = new Dictionary<long, Vector4>();
        static Color32[] ReadSubRectPixels(Texture tex, Rect r, int rw, int rh)
        {
            var rt = RenderTexture.GetTemporary(rw, rh, 0);
            var scale = new Vector2(r.width / tex.width, r.height / tex.height);
            var offset = new Vector2(r.x / tex.width, r.y / tex.height);
            Graphics.Blit(tex, rt, scale, offset);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var t2 = new Texture2D(rw, rh, TextureFormat.RGBA32, false);
            t2.ReadPixels(new Rect(0, 0, rw, rh), 0, 0);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            var px = t2.GetPixels32();
            Destroy(t2);
            return px;
        }
        /// <summary>Normalized pixel box (u0, v0, u1, v1) scaled to each sprite's pixel rect; computed at most once per (texture, cell size).</summary>
        Vector4 BodyBox(Sprite sp)
        {
            var tex = sp.texture;
            var r = sp.textureRect;
            int rw = Mathf.Max(1, (int)r.width), rh = Mathf.Max(1, (int)r.height);
            long key = ((long)tex.GetInstanceID() << 24) ^ ((long)rw << 12) ^ (long)rh;
            if (!bodyBox.TryGetValue(key, out var norm))
            {
                var px = ReadSubRectPixels(tex, r, rw, rh);
                var col = new int[rw]; var row = new int[rh];
                for (int y = 0; y < rh; y++) for (int x = 0; x < rw; x++) if (px[y * rw + x].a > 70) { col[x]++; row[y]++; }
                int mnx = 0, mxx = rw - 1, mny = 0, mxy = rh - 1;
                while (mnx < mxx && col[mnx] < 3) mnx++; while (mxx > mnx && col[mxx] < 3) mxx--; while (mny < mxy && row[mny] < 3) mny++; while (mxy > mny && row[mxy] < 3) mxy--;
                norm = new Vector4(mnx / (float)rw, mny / (float)rh, (mxx + 1f) / rw, (mxy + 1f) / rh);
                bodyBox[key] = norm;
            }
            return new Vector4(norm.x * rw, norm.y * rh, norm.z * rw, norm.w * rh);
        }
        /// <summary>The creature's body on screen in HUD units: the opaque pixel box of its current body sprite, taken through the sprite's own transform every frame (no smoothing), so plates and brackets stick to it.</summary>
        bool BodyRect(Ent u, Camera cam, float s, out Rect r)
        {
            r = default; if (!u.spr) u.spr = SpriteOf(u); if (!u.spr || !u.spr.sprite || !cam) return false;
            var sp = u.spr.sprite; var bx = BodyBox(sp); float ppu = sp.pixelsPerUnit; var pv = sp.pivot; var t = u.spr.transform;
            Vector2 mn = new Vector2(1e9f, 1e9f), mx = new Vector2(-1e9f, -1e9f);
            for (int i = 0; i < 4; i++)
            {
                float px = (i & 1) == 0 ? bx.x : bx.z, py = (i & 2) == 0 ? bx.y : bx.w; float lx = (px - pv.x) / ppu; if (u.spr.flipX) lx = -lx;
                var w = t.TransformPoint(new Vector3(lx, (py - pv.y) / ppu, 0f));
                var scr = cam.WorldToScreenPoint(w); if (scr.z <= 0) return false;
                var p = new Vector2(scr.x / s, (Screen.height - scr.y) / s); mn = Vector2.Min(mn, p); mx = Vector2.Max(mx, p);
            }
            r = Rect.MinMaxRect(mn.x, mn.y, mx.x, mx.y); return true;
        }
        static SpriteRenderer SpriteOf(Ent e)
        {
            if (e is Member m && m.sr) return m.sr;
            SpriteRenderer best = null; float area = 0;
            if (e.tr) foreach (var r in e.tr.GetComponentsInChildren<SpriteRenderer>()) { var sp = r.sprite; if (!sp || sp == EchoFx.Disc || r.name == "shadow" || sp.name.StartsWith("shadow")) continue; float a = sp.rect.width * sp.rect.height; if (a > area) { area = a; best = r; } }
            return best;
        }
        // the sprite cropped to a square around its body (the head and shoulders for the hero) with the diamond cut into its alpha; cached once per creature texture + head flag
        readonly Dictionary<int, Texture2D> masked = new Dictionary<int, Texture2D>();
        Texture2D Masked(Sprite sp, bool head)
        {
            int key = sp.texture.GetInstanceID() * 2 + (head ? 1 : 0);
            if (masked.TryGetValue(key, out var done) && done) return done;
            var tex = sp.texture; var r = sp.textureRect; int rw = Mathf.Max(1, (int)r.width), rh = Mathf.Max(1, (int)r.height);
            var px = ReadSubRectPixels(tex, r, rw, rh);
            var col = new int[rw]; var row = new int[rh];
            for (int y = 0; y < rh; y++) for (int x = 0; x < rw; x++) if (px[y * rw + x].a > 70) { col[x]++; row[y]++; }
            int mnx = 0, mxx = rw - 1, mny = 0, mxy = rh - 1;   // lone sparkle pixels (<3 per line) don't count: they would blow the box up around a tiny body
            while (mnx < mxx && col[mnx] < 3) mnx++; while (mxx > mnx && col[mxx] < 3) mxx--; while (mny < mxy && row[mny] < 3) mny++; while (mxy > mny && row[mxy] < 3) mxy--;
            float bw = mxx - mnx + 1, bh = mxy - mny + 1, cx = (mnx + mxx + 1) / 2f, cy, side;
            if (head) { side = Mathf.Min(bw, bh * .55f); cy = mxy + 1 - side / 2f; }
            else { side = Mathf.Max(bw, bh) * 1.08f; cy = (mny + mxy + 1) / 2f; }
            int n = Mathf.Max(8, Mathf.CeilToInt(side)); float x0 = cx - n / 2f, y0 = cy - n / 2f, h = n / 2f;
            var o = new Color32[n * n];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            {
                if (Mathf.Abs(x + .5f - h) + Mathf.Abs(y + .5f - h) > h * .97f) continue;   // outside the diamond
                int sx = Mathf.FloorToInt(x0 + x), sy = Mathf.FloorToInt(y0 + y);
                if (sx >= 0 && sx < rw && sy >= 0 && sy < rh) o[y * n + x] = px[sy * rw + sx];
            }
            var res = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp }; res.SetPixels32(o); res.Apply(false, true);
            masked[key] = res; return res;
        }
        void CleanupHudResources()
        {
            foreach (var kv in masked) if (kv.Value) Destroy(kv.Value);
            masked.Clear();
            bodyBox.Clear();
            var tonedKeys = new List<string>();
            foreach (var kv in icons)
                if (kv.Key.EndsWith(":t", System.StringComparison.Ordinal))
                {
                    if (kv.Value) Destroy(kv.Value);
                    tonedKeys.Add(kv.Key);
                }
            foreach (var k in tonedKeys) icons.Remove(k);
            if (envTex) { Destroy(envTex); envTex = null; }
            if (sheenTex) { Destroy(sheenTex); sheenTex = null; }
            if (px) { Destroy(px); px = null; }
            if (hudPs) { Destroy(hudPs); hudPs = null; }
        }
        void Face(Portrait img, Ent e, float cx0, float cy0, float halfDiag, float alpha)
        {
            if (!e.spr) e.spr = SpriteOf(e);
            var sp = e.spr ? e.spr.sprite : null;
            if (!sp || !sp.texture) { Show(img, false); return; }
            Show(img, true); img.Window(cx0, cy0, halfDiag); img.image = Masked(sp, e is Member mm && mm.hero); img.uv = new Rect(0, 0, 1, 1); img.style.opacity = alpha;
        }
        static readonly string[] CmdIco = { "sword", "star", "drop", "shield", "wind" };
        static readonly string[] CmdName = { "攻击", "魔法", "道具", "防御", "逃跑" };

        // ------------------------------------------------------------------ build
        static VisualElement MakeLayer(VisualElement parent, string layerName)
        {
            var v = new VisualElement { name = layerName, pickingMode = PickingMode.Ignore };
            v.style.position = Position.Absolute; v.style.left = 0; v.style.top = 0; v.style.right = 0; v.style.bottom = 0;
            parent.Add(v); return v;
        }

        void HudBuild()
        {
            hudBuilt = true;
            hudPs = ScriptableObject.CreateInstance<PanelSettings>(); hudPs.name = "EchoBattlePanel";
            hudPs.themeStyleSheet = Resources.Load<ThemeStyleSheet>("EchoTheme");
            hudPs.scaleMode = PanelScaleMode.ScaleWithScreenSize; hudPs.referenceResolution = new Vector2Int(1600, 900); hudPs.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight; hudPs.match = 1f; hudPs.sortingOrder = 300f; hudPs.clearColor = false;
            hudDoc = gameObject.AddComponent<UIDocument>(); hudDoc.panelSettings = hudPs;
            hudRoot = hudDoc.rootVisualElement; hudRoot.style.position = Position.Absolute; hudRoot.style.left = 0; hudRoot.style.top = 0; hudRoot.style.right = 0; hudRoot.style.bottom = 0; hudRoot.pickingMode = PickingMode.Ignore;
            hud = MakeLayer(hudRoot, "hudBody");
            foeLayer = MakeLayer(hud, "foeLayer");
            topLayer = MakeLayer(hud, "topLayer");
            menuLayer = MakeLayer(hud, "menuLayer");
            shutterGfx = new Gfx(); hudRoot.Add(shutterGfx); Show(shutterGfx, false);

            rail = new Gfx(); topLayer.Add(rail); Show(rail, false);
            orderBg = new Gfx(); topLayer.Add(orderBg);
            orderDiv = new Gfx(); topLayer.Add(orderDiv); Show(orderDiv, false);
            orderLab = Lab(topLayer, 13, A(Crm, .90f), TextAnchor.MiddleCenter, 1.5f);

            hintBg = new Gfx(); topLayer.Add(hintBg); Show(hintBg, false);
            hintLab = Lab(topLayer, 14, A(Crm, .70f), TextAnchor.MiddleLeft, 0.8f);
            boostBg = new Gfx(); topLayer.Add(boostBg); Show(boostBg, false);
            boostLab = Lab(topLayer, 16, Crm, TextAnchor.MiddleLeft, 1.5f); Show(boostLab, false);

            boostPillBg = new Gfx(); menuLayer.Add(boostPillBg);
            boostPillLab = Lab(menuLayer, 14, A(Crm, .92f), TextAnchor.MiddleCenter, 1.2f);
            cmdFrameBg = new Gfx(); menuLayer.Add(cmdFrameBg);
            for (int i = 0; i < 5; i++)
            {
                var bg = new Gfx(); menuLayer.Add(bg); cmdBg[i] = bg;
                cmdLab[i] = Lab(menuLayer, 20, Crm, TextAnchor.MiddleLeft, 1.8f);
                cmdIcon[i] = IconEl(menuLayer, 20);
            }
            cmdPointer = new Gfx(); cmdPointer.draw = DrawLeftPointer; menuLayer.Add(cmdPointer);
            subFrameBg = new Gfx(); menuLayer.Add(subFrameBg);
            subPointer = new Gfx(); subPointer.draw = DrawLeftPointer; menuLayer.Add(subPointer);

            cursor = new Gfx(); cursor.draw = (p, w, h) => { Poly(p, new List<Vector2> { new Vector2(3, 3), new Vector2(w - 3, 3), new Vector2(w * .5f, h - 3) }, Color.white, A(Ink, .9f), 2.2f); }; menuLayer.Add(cursor);
            HudBuildBuffs(); hudRoot.style.display = DisplayStyle.None; hud.style.display = DisplayStyle.None;
        }

        static void DrawShutter(Painter2D p, float W, float H, float k)
        {
            if (k <= 0.001f) return;
            Color curtain = new Color(.025f, .03f, .045f, 1f);
            if (k >= 0.998f)
            {
                Rect_(p, -4f, -4f, W + 8f, H + 8f, curtain);
                Poly(p, Dia(W * .5f, H * .5f, 16f), default, A(Gld, .55f), 1.6f);
                return;
            }
            float cx = W * .5f, cy = H * .5f, rMax = (W + H) * .53f, r = rMax * (1f - k), M = rMax + 80f;
            var top = new List<Vector2>(7) { new Vector2(-M, cy), new Vector2(cx - r, cy), new Vector2(cx, cy - r), new Vector2(cx + r, cy), new Vector2(W + M, cy), new Vector2(W + M, -M), new Vector2(-M, -M) };
            var bot = new List<Vector2>(7) { new Vector2(-M, cy), new Vector2(cx - r, cy), new Vector2(cx, cy + r), new Vector2(cx + r, cy), new Vector2(W + M, cy), new Vector2(W + M, H + M), new Vector2(-M, H + M) };
            Poly(p, top, curtain, default, 0f);
            Poly(p, bot, curtain, default, 0f);
            if (r > 3f)
            {
                Poly(p, Dia(cx, cy, r + 4f), default, A(Gld, .26f), 6f);
                Poly(p, Dia(cx, cy, r), default, A(Gld, .92f), 2.2f);
            }
        }

        // ------------------------------------------------------------------ pieces
        static float Sm(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }
        static Texture2D envTex, sheenTex;
        /// <summary>Smooth 256-step horizontal alpha envelope (0 at both ends, plateau in between) as a bilinear texture; tinted per card.</summary>
        static Texture2D Env()
        {
            if (envTex) return envTex;
            envTex = new Texture2D(256, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            for (int i = 0; i < 256; i++) { float t = i / 255f, e = Sm(0f, .3f, t) * Sm(1f, .6f, t); envTex.SetPixel(i, 0, new Color(1, 1, 1, e)); }
            envTex.Apply(false, true); return envTex;
        }
        static Texture2D Sheen()
        {
            if (sheenTex) return sheenTex;
            sheenTex = new Texture2D(256, 32, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < 32; y++) for (int i = 0; i < 256; i++) { float t = i / 255f, e = Sm(0f, .3f, t) * Sm(1f, .6f, t) * (y / 31f); sheenTex.SetPixel(i, y, new Color(1, 1, 1, e)); }
            sheenTex.Apply(false, true); return sheenTex;
        }
        static VisualElement Strip(VisualElement parent, Texture2D t) { var e = new VisualElement { pickingMode = PickingMode.Ignore }; e.style.position = Position.Absolute; e.style.backgroundImage = new StyleBackground(t); parent.Add(e); return e; }
        static void Rc(VisualElement e, float x, float y, float w, float h, Color tint) { e.style.left = x; e.style.top = y; e.style.width = w; e.style.height = h; e.style.unityBackgroundImageTintColor = tint; }
        static void DrawDia(Painter2D p, float W, float H, bool on, bool alive, float r = 30f)
        {
            float cx = W * .5f, cy = H * .5f;
            void Edge(float rr, Color a, Color b, float lw)
            {
                var T = new Vector2(cx, cy - rr); var R = new Vector2(cx + rr, cy); var B = new Vector2(cx, cy + rr); var L = new Vector2(cx - rr, cy);
                p.lineJoin = LineJoin.Miter; p.lineWidth = lw;
                p.strokeColor = a; p.BeginPath(); p.MoveTo(B); p.LineTo(L); p.LineTo(T); p.Stroke();      // lit upper-left edges
                p.strokeColor = b; p.BeginPath(); p.MoveTo(L + new Vector2(0, 0)); p.MoveTo(T); p.LineTo(R); p.LineTo(B); p.Stroke();   // shaded lower-right edges
            }
            if (on)
            {
                float tm = Time.unscaledTime, br = .5f + .5f * Mathf.Sin(tm * 2.2f);
                for (int i = 10; i >= 1; i--) Poly(p, Dia(cx, cy, r + 3f + i * 1.1f), default, A(Gld, (.02f + (10 - i) * .007f) * (.75f + .25f * br)), 2.2f);
                Poly(p, Dia(cx, cy, r + 5f), default, A(Gld, .75f), 1.1f);
                Poly(p, Dia(cx, cy, r), A(new Color(.02f, .03f, .05f), .58f), default, 0f);
                Poly(p, Dia(cx, cy, r - 4f), default, A(new Color(1f, .78f, .3f), .35f), 3.4f);
                Vector2 P(float u) { u = u - Mathf.Floor(u); float q = u * 4f; int e = (int)q; float f2 = q - e; var v = new[] { new Vector2(cx, cy - r), new Vector2(cx + r, cy), new Vector2(cx, cy + r), new Vector2(cx - r, cy) }; return Vector2.Lerp(v[e % 4], v[(e + 1) % 4], f2); }
                // champagne-gold frame: colour and brightness vary round the perimeter (broad light from the upper left, a hard glint on that edge, a faint one low right) instead of one flat gold
                {
                    var champ = new Color(1f, .94f, .7f); var gold = new Color(.9f, .66f, .22f); var bronze = new Color(.5f, .31f, .09f);
                    p.lineCap = LineCap.Butt; p.lineWidth = 3.0f; const int M = 100; float rr = r - 1f;
                    Vector2 Q(float u) { u -= Mathf.Floor(u); float q = u * 4f; int e = (int)q; float f2 = q - e; var v = new[] { new Vector2(cx, cy - rr), new Vector2(cx + rr, cy), new Vector2(cx, cy + rr), new Vector2(cx - rr, cy) }; return Vector2.Lerp(v[e % 4], v[(e + 1) % 4], f2); }
                    for (int k = 0; k < M; k++)
                    {
                        float u0 = k / (float)M, u1 = (k + 1) / (float)M, um = (u0 + u1) * .5f;
                        float broad = .5f + .5f * Mathf.Cos((um - .875f) * Mathf.PI * 2f);
                        float glint = Mathf.Pow(Mathf.Max(0f, Mathf.Cos((um - .875f) * Mathf.PI * 2f * 2.2f)), 26f) + .35f * Mathf.Pow(Mathf.Max(0f, Mathf.Cos((um - .39f) * Mathf.PI * 2f * 2.6f)), 30f);
                        float edgeTick = Mathf.Pow(Mathf.Abs(Mathf.Cos(um * Mathf.PI * 4f)), 40f) * .35f;   // tiny glints on the four corners
                        Color c = broad < .5f ? Color.Lerp(bronze, gold, broad * 2f) : Color.Lerp(gold, champ, (broad - .5f) * 2f);
                        c = Color.Lerp(c, Color.white, Mathf.Clamp01(glint * .9f + edgeTick)); c.a = 1f;
                        p.strokeColor = c; p.BeginPath(); p.MoveTo(Q(u0)); p.LineTo(Q(u1)); p.Stroke();
                    }
                }
                Poly(p, Dia(cx, cy, r - 3.5f), default, A(Color.black, .55f), 1f);
                // a short comet of light running round the frame, plus a slow breathing of the halo
                float head = tm * .2f; const int N = 60; const float len = .34f;
                float[] gw = { 12f, 8f, 5f }, ga = { .09f, .16f, .3f };
                p.lineCap = LineCap.Butt;
                for (int g = 0; g < 4; g++)
                    for (int k = 0; k < N; k++)
                    {
                        float a = Mathf.Pow(1f - k / (float)N, 1.4f), u0 = head - len * k / N, u1 = head - len * (k + 1) / N;
                        p.strokeColor = g < 3 ? A(new Color(1f, .85f, .45f), ga[g] * a) : new Color(1f, .98f, .86f, Mathf.Min(1f, a * 1.3f)); p.lineWidth = (g < 3 ? gw[g] : 2.6f) * (.3f + .7f * a);
                        p.BeginPath(); p.MoveTo(P(u0)); p.LineTo(P(u1)); p.Stroke();
                    }
            }
            else
            {
                Poly(p, Dia(cx, cy, r + 1.5f), new Color(0, 0, 0, .25f), default, 0f);
                Poly(p, Dia(cx, cy, r), A(new Color(.02f, .03f, .05f), .56f), default, 0f);
                Edge(r, new Color(.78f, .8f, .82f, .52f), new Color(.5f, .52f, .56f, .46f), 1.3f);
            }
            if (!alive) Poly(p, Dia(cx, cy, r), new Color(0, 0, 0, .52f), default, 0f);
        }
        static List<Vector2> HexPill(float x, float y, float w, float h, float tip)
        {
            float ym = y + h * .5f;
            return new List<Vector2>(6)
            {
                new Vector2(x + tip, y), new Vector2(x + w - tip, y), new Vector2(x + w, ym),
                new Vector2(x + w - tip, y + h), new Vector2(x + tip, y + h), new Vector2(x, ym)
            };
        }

        static void DrawLeftPointer(Painter2D p, float W, float H)
        {
            float cy = H * .5f;
            var pts = new List<Vector2>(4) { new Vector2(2f, cy), new Vector2(W - 2f, 2.5f), new Vector2(W - 4.2f, cy), new Vector2(W - 2f, H - 2.5f) };
            Poly(p, pts, new Color(1f, .96f, .84f, 1f), A(Ink, .95f), 1.6f);
        }

        static void DrawObsidianFrame(Painter2D p, float W, float H)
        {
            const float pd = 10f;
            float x = pd, y = pd, w = W - pd * 2f, h = H - pd * 2f;
            Shadow(p, x, y, w, h, 3, 3, 3, 3);
            Poly(p, Cham(x, y, w, h, 3, 3, 3, 3), new Color(.04f, .045f, .06f, .80f), new Color(.84f, .82f, .74f, .86f), 1.2f);
            Rect_(p, x + 2f, y + 2f, w - 4f, Mathf.Min(26f, h * .28f), new Color(.65f, .75f, .95f, .045f));
            Poly(p, Cham(x + 3f, y + 3f, w - 6f, h - 6f, 2, 2, 2, 2), default, new Color(.74f, .70f, .58f, .44f), 0.8f);
        }

        static void DrawBoostHeaderPill(Painter2D p, float W, float H, bool boosted)
        {
            const float pd = 6f;
            float x = pd, y = pd, w = W - pd * 2f, h = H - pd * 2f;
            if (boosted)
            {
                Poly(p, HexPill(x - 3f, y - 2.5f, w + 6f, h + 5f, 10f), new Color(1f, .72f, .18f, .16f), default, 0f);
                Poly(p, HexPill(x - 1.5f, y - 1.2f, w + 3f, h + 2.4f, 9.5f), new Color(1f, .80f, .28f, .24f), default, 0f);
            }
            else
            {
                Poly(p, HexPill(x, y + 2f, w, h, 8.5f), new Color(0f, 0f, 0f, .28f), default, 0f);
            }
            Color fill = boosted ? new Color(.20f, .12f, .03f, .94f) : A(Ink, .88f);
            Color rim = boosted ? new Color(1f, .84f, .34f, 1f) : new Color(.86f, .78f, .58f, .78f);
            Poly(p, HexPill(x, y, w, h, 8.5f), fill, rim, boosted ? 1.8f : 1.2f);
            Poly(p, HexPill(x + 2.5f, y + 2.5f, w - 5f, h - 5f, 6.5f), default, boosted ? new Color(1f, .94f, .68f, .52f) : new Color(.76f, .68f, .50f, .28f), 0.8f);
        }

        static void DrawCmdRow(Painter2D p, float W, float H, bool on, bool act, bool sep)
        {
            if (on)
            {
                Color fill = act ? new Color(.16f, .24f, .44f, .95f) : new Color(.12f, .18f, .34f, .92f);
                Color stroke = new Color(.96f, .94f, .84f, .96f);
                Poly(p, Cham(1f, 1f, W - 2f, H - 2f, 2f, 2f, 2f, 2f), fill, stroke, 1.4f);
                Rect_(p, 2.5f, 2.5f, W - 5f, H * .44f, new Color(.55f, .72f, 1f, .11f));
                Poly(p, Cham(3.2f, 3.2f, W - 6.4f, H - 6.4f, 1f, 1f, 1f, 1f), default, new Color(1f, .92f, .68f, .28f), 0.8f);
            }
            else if (sep)
            {
                Rect_(p, 8f, H - 1f, W - 16f, 1f, new Color(1f, 1f, 1f, .06f));
            }
        }

        static void DrawBpGems(Painter2D p, float W, float H, int bpCount, int boostSpend, float alpha)
        {
            float cy = H * .5f;
            float pulse = .78f + .22f * Mathf.Sin(Time.unscaledTime * 6.5f);
            for (int i = 0; i < 3; i++)
            {
                float cx = 10f + i * 16f;
                bool filled = i < bpCount;
                bool spending = filled && boostSpend > 0 && i >= bpCount - boostSpend;
                if (filled)
                {
                    Color halo = spending ? new Color(1f, .88f, .35f, .42f * pulse * alpha) : new Color(1f, .40f, .12f, .28f * alpha);
                    Poly(p, Dia(cx, cy, 7.6f), halo, default, 0f);
                    Color core = spending ? new Color(1f, .92f, .48f, alpha) : new Color(1f, .48f, .18f, alpha);
                    Color rim = spending ? new Color(1f, .98f, .85f, alpha) : new Color(1f, .84f, .52f, alpha);
                    Poly(p, Dia(cx, cy, 5.2f), core, rim, 1.1f);
                    Poly(p, Dia(cx, cy - .6f, 2.1f), new Color(1f, .95f, .80f, .65f * alpha), default, 0f);
                }
                else
                {
                    Poly(p, Dia(cx, cy, 4.8f), new Color(.05f, .055f, .08f, .78f * alpha), new Color(.55f, .50f, .42f, .55f * alpha), 1.0f);
                }
            }
        }

        static List<Vector2> ShieldPoly(float cx, float y0, float w, float h)
        {
            float hw = w * .5f;
            return new List<Vector2>(8)
            {
                new Vector2(cx - hw * .76f, y0 + 2f),
                new Vector2(cx, y0),
                new Vector2(cx + hw * .76f, y0 + 2f),
                new Vector2(cx + hw, y0 + h * .18f),
                new Vector2(cx + hw * .90f, y0 + h * .58f),
                new Vector2(cx, y0 + h),
                new Vector2(cx - hw * .90f, y0 + h * .58f),
                new Vector2(cx - hw, y0 + h * .18f)
            };
        }

        static void DrawShieldCrest(Painter2D p, float W, float H, bool broken)
        {
            float cx = W * .5f, y0 = 4f, sw = 34f, sh = 40f;
            Poly(p, ShieldPoly(cx, y0 + 2.2f, sw + 2f, sh + 1f), new Color(0f, 0f, 0f, .46f), default, 0f);
            var outer = ShieldPoly(cx, y0, sw, sh);
            if (!broken)
            {
                Poly(p, outer, new Color(.14f, .34f, .68f, .96f), default, 0f);
                // Right-side deep royal sapphire facet
                var rightFacet = new List<Vector2>(5)
                {
                    new Vector2(cx, y0), new Vector2(cx + sw * .38f, y0 + 2f), new Vector2(cx + sw * .5f, y0 + sh * .18f),
                    new Vector2(cx + sw * .45f, y0 + sh * .58f), new Vector2(cx, y0 + sh)
                };
                Poly(p, rightFacet, new Color(.08f, .20f, .46f, .62f), default, 0f);
                // Upper-left bright steel-crystal facet highlight
                var leftFacet = new List<Vector2>(5)
                {
                    new Vector2(cx - sw * .36f, y0 + 2.5f), new Vector2(cx, y0 + 1f), new Vector2(cx, y0 + sh * .50f),
                    new Vector2(cx - sw * .42f, y0 + sh * .50f), new Vector2(cx - sw * .47f, y0 + sh * .18f)
                };
                Poly(p, leftFacet, new Color(.44f, .70f, .98f, .38f), default, 0f);
                Poly(p, ShieldPoly(cx, y0 + 3f, sw - 6f, sh - 6f), default, new Color(.04f, .08f, .18f, .86f), 1.2f);
                Poly(p, outer, default, new Color(.92f, .94f, .98f, .96f), 2.0f);
            }
            else
            {
                Poly(p, outer, new Color(.16f, .07f, .09f, .93f), new Color(.64f, .32f, .34f, .84f), 1.7f);
                Poly(p, ShieldPoly(cx, y0 + 3f, sw - 6f, sh - 6f), new Color(.38f, .10f, .13f, .34f), default, 0f);
                p.lineCap = LineCap.Round; p.lineJoin = LineJoin.Miter;
                p.strokeColor = new Color(.04f, .02f, .03f, .95f); p.lineWidth = 2.8f;
                p.BeginPath(); p.MoveTo(new Vector2(cx - 11f, y0 + 8f)); p.LineTo(new Vector2(cx - 2f, y0 + 18f)); p.LineTo(new Vector2(cx + 3f, y0 + 21f)); p.LineTo(new Vector2(cx + 11f, y0 + 31f)); p.Stroke();
                p.strokeColor = new Color(1f, .48f, .44f, .82f); p.lineWidth = 1.1f;
                p.BeginPath(); p.MoveTo(new Vector2(cx - 10f, y0 + 7.5f)); p.LineTo(new Vector2(cx - 1f, y0 + 17.5f)); p.LineTo(new Vector2(cx + 4f, y0 + 20.5f)); p.LineTo(new Vector2(cx + 11.5f, y0 + 30.5f)); p.Stroke();
            }
        }

        static void DrawWeakBoxes(Painter2D p, int weakMask, int knownMask)
        {
            int slot = 0;
            for (int e = 0; e < 4; e++)
            {
                if ((weakMask & (1 << e)) == 0) continue;
                bool known = (knownMask & (1 << e)) != 0;
                float x = 2f + slot * 24f, y = 2f;
                Rect_(p, x + 1f, y + 2f, 22f, 22f, new Color(0f, 0f, 0f, .42f));
                Color fill = known
                    ? Color.Lerp(new Color(.05f, .055f, .075f, .94f), ElemCol[e], .15f)
                    : new Color(.05f, .055f, .075f, .92f);
                Color outerRim = known
                    ? A(Color.Lerp(Gld, ElemCol[e], .32f), .95f)
                    : new Color(.64f, .60f, .52f, .86f);
                Poly(p, Cham(x, y, 22f, 22f, 1.5f, 1.5f, 1.5f, 1.5f), fill, outerRim, 1.2f);
                if (known)
                {
                    Poly(p, Cham(x + 2.2f, y + 2.2f, 17.6f, 17.6f, 1f, 1f, 1f, 1f), default, A(Color.Lerp(Crm, ElemCol[e], .40f), .45f), 0.8f);
                }
                slot++;
            }
        }

        CardUi Card(Member m)
        {
            if (cards.TryGetValue(m, out var c)) return c;
            c = new CardUi(); c.bg = new Gfx(); topLayer.Add(c.bg);
            c.bDark = Strip(topLayer, Env()); c.bTint = Strip(topLayer, Env()); c.bSheen = Strip(topLayer, Sheen());
            c.lT = Strip(topLayer, Env()); c.lB = Strip(topLayer, Env());
            c.dia = new Gfx(); topLayer.Add(c.dia);
            c.face = NewFace(topLayer); c.ini = Lab(topLayer, 20, Crm, TextAnchor.MiddleCenter);
            c.name = Lab(topLayer, 16, Crm, TextAnchor.MiddleLeft, 1.2f);
            c.bpL = Lab(topLayer, 12, new Color(.94f, .78f, .52f), TextAnchor.MiddleLeft, 0.8f);
            c.bpGfx = new Gfx(); topLayer.Add(c.bpGfx);
            c.hp = Lab(topLayer, 19, Crm, TextAnchor.MiddleRight, 0.8f);
            c.mp = Lab(topLayer, 18, new Color(.86f, .93f, 1f), TextAnchor.MiddleRight, 0.8f);
            c.hpBar = new LineBar(); c.mpBar = new LineBar(); topLayer.Add(c.hpBar); topLayer.Add(c.mpBar);
            c.lv = Lab(topLayer, 14, new Color(.78f, .66f, .4f), TextAnchor.MiddleLeft, 1f);
            c.hpL = Lab(topLayer, 12, new Color(.62f, .92f, .68f), TextAnchor.MiddleLeft, 0.8f);
            c.mpL = Lab(topLayer, 12, new Color(.60f, .80f, 1f), TextAnchor.MiddleLeft, 0.8f);
            cards[m] = c; return c;
        }
        PlateUi Plate(Foe f)
        {
            if (plates.TryGetValue(f, out var c)) return c;
            c = new PlateUi(); c.bg = new Gfx(); foeLayer.Add(c.bg);
            c.bDark = Strip(foeLayer, Env()); c.lT = Strip(foeLayer, Env()); c.lB = Strip(foeLayer, Env());
            c.brk = new Gfx(); foeLayer.Add(c.brk);
            c.brk.draw = (p, w, h) => DrawBrackets(p, w, h);
            c.dia = new Gfx(); foeLayer.Add(c.dia);
            c.weakGfx = new Gfx(); foeLayer.Add(c.weakGfx);
            c.weakCap = Lab(foeLayer, 12, A(Crm, .85f), TextAnchor.MiddleLeft, 1f);
            c.name = Lab(foeLayer, 18, Crm, TextAnchor.MiddleLeft, 1f);
            c.lv = Lab(foeLayer, 14, new Color(.78f, .66f, .4f), TextAnchor.MiddleLeft, 1f);
            c.shield = Lab(foeLayer, 20, Color.white, TextAnchor.MiddleCenter, 0f);
            for (int i = 0; i < 4; i++) { c.chips[i] = Lab(foeLayer, 15, Crm, TextAnchor.MiddleCenter); }
            c.hp = new LineBar(); foeLayer.Add(c.hp); Show(c.hp, false);
            plates[f] = c; return c;
        }
        static void DrawBrackets(Painter2D p, float W, float H)
        {
            float x0 = 20f, y0 = 16f, x1 = W - 20f, y1 = H - 16f, L = 17f, pulse = .8f + .2f * Mathf.Sin(Time.unscaledTime * 5f);
            for (int pass = 0; pass < 3; pass++)
            {
                p.strokeColor = pass == 0 ? new Color(1f, .6f, .2f, .12f * pulse) : pass == 1 ? new Color(1f, .68f, .28f, .28f * pulse) : new Color(1f, .82f, .5f, pulse);
                p.lineWidth = pass == 0 ? 10f : pass == 1 ? 6f : 3f; p.lineJoin = LineJoin.Miter; p.lineCap = LineCap.Butt;
                p.BeginPath(); p.MoveTo(new Vector2(x0, y0 + L)); p.LineTo(new Vector2(x0, y0)); p.LineTo(new Vector2(x0 + L, y0));
                p.MoveTo(new Vector2(x1 - L, y0)); p.LineTo(new Vector2(x1, y0)); p.LineTo(new Vector2(x1, y0 + L));
                p.MoveTo(new Vector2(x1, y1 - L)); p.LineTo(new Vector2(x1, y1)); p.LineTo(new Vector2(x1 - L, y1));
                p.MoveTo(new Vector2(x0 + L, y1)); p.LineTo(new Vector2(x0, y1)); p.LineTo(new Vector2(x0, y1 - L)); p.Stroke();
            }
        }
        Gfx Marker(int i)
        {
            while (markers.Count <= i) { var g = new Gfx(); int k = markers.Count; markers.Add(g); markerCol.Add(Color.white); g.draw = (p, w, h) => Poly(p, new List<Vector2> { new Vector2(3, 3), new Vector2(w - 3, 3), new Vector2(w * .5f, h - 3) }, markerCol[k], A(Ink, .9f), 2.2f); topLayer.Add(g); g.style.display = DisplayStyle.None; }
            return markers[i];
        }

        static void Show(VisualElement e, bool on) { if (e == null) return; var d = on ? DisplayStyle.Flex : DisplayStyle.None; if (e.style.display != d) e.style.display = d; }
        static void Txt_(Label l, string s) { if (l.text != s) l.text = s; }

        // ------------------------------------------------------------------ per frame
        void HudUpdate()
        {
            if (!Active || !pl) { if (hudBuilt) { Show(hudRoot, false); Show(hud, false); Show(shutterGfx, false); } return; }
            if (!hudBuilt) HudBuild();
            Show(hudRoot, true);
            float s = Mathf.Max(0.01f, Screen.height / 900f), W = Screen.width / s, H = 900f, dt = Time.unscaledDeltaTime, k = 1f - Mathf.Exp(-16f * dt);
            bool showShut = shutter > 0.001f;
            Show(shutterGfx, showShut);
            if (showShut)
            {
                shutterGfx.At(0, 0, W, H);
                if (Mathf.Abs(shutter - lastShutter) > 0.0005f) { lastShutter = shutter; float sk = shutter; shutterGfx.draw = (p, w, h) => DrawShutter(p, w, h, sk); shutterGfx.MarkDirtyRepaint(); }
            }
            else lastShutter = -1f;

            var cam = Camera.main; uiRects.Clear();
            Ent hov = phase == Phase.Target && targetSel >= 0 && targetSel < cands.Count ? cands[targetSel] : null;
            hitFlash = Mathf.MoveTowards(hitFlash, 0f, dt * 1.6f);
            foreach (var u in foes) { Smooth(u, k); Track(u.gHp, u.HpNow / (float)Mathf.Max(1, u.HpMax), dt); }
            foreach (var m in party) { Smooth(m, k); Track(m.gHp, m.HpNow / (float)Mathf.Max(1, m.HpMax), dt); Track(m.gMp, m.Mana / (float)Mathf.Max(1, m.ManaMax), dt); }
            if (cam && hov != null && hov.tr)
            {
                var sp = cam.WorldToScreenPoint(Anc(hov)); var tp = new Vector2(sp.x / s, (Screen.height - sp.y) / s - 30f);
                if (hov is Foe && BodyRect(hov, cam, s, out var hr)) tp = new Vector2(hr.center.x, hr.yMin - 24f);
                if (!curOn || curEnt != hov && Vector2.Distance(curPos, tp) > 900f) curPos = tp; else curPos = curEnt == hov ? tp : Vector2.Lerp(curPos, tp, 1f - Mathf.Exp(-22f * dt));
                curOn = true; curEnt = hov;
            }
            else curOn = false;
            bool hide = introK > 0.001f || bars > 0.001f || shutter > 0.001f || phase == Phase.None;   // opening / transition shots have no HUD cards
            Show(hud, !hide); if (hide) return;
            hud.style.opacity = 1f;

            // Fixed left circular rail & old bottom-left boost slab stay hidden in OT2 spatial HUD
            bool menuOn = (phase == Phase.Menu || phase == Phase.Magic || phase == Phase.Target) && cur != null;
            Show(rail, false);
            Show(boostBg, false); Show(boostLab, false);

            // ---- Top-Right Compact Party Status Stack (OT2 Shots #6/#7/#9; leaves bottom-left foreground cliff 100% unobstructed)
            if (cards.Count > party.Count)
            {
                var stale = new List<Ent>();
                foreach (var kv in cards)
                {
                    if (!party.Contains((Member)kv.Key))
                    {
                        var oldCard = kv.Value;
                        oldCard.bg.RemoveFromHierarchy(); oldCard.bDark.RemoveFromHierarchy(); oldCard.bTint.RemoveFromHierarchy(); oldCard.bSheen.RemoveFromHierarchy();
                        oldCard.lT.RemoveFromHierarchy(); oldCard.lB.RemoveFromHierarchy(); oldCard.dia.RemoveFromHierarchy(); oldCard.face.RemoveFromHierarchy();
                        oldCard.ini.RemoveFromHierarchy(); oldCard.name.RemoveFromHierarchy(); oldCard.bpL.RemoveFromHierarchy(); oldCard.bpGfx.RemoveFromHierarchy();
                        oldCard.hp.RemoveFromHierarchy(); oldCard.mp.RemoveFromHierarchy();
                        oldCard.hpBar.RemoveFromHierarchy(); oldCard.mpBar.RemoveFromHierarchy(); oldCard.lv.RemoveFromHierarchy(); oldCard.hpL.RemoveFromHierarchy(); oldCard.mpL.RemoveFromHierarchy();
                        stale.Add(kv.Key);
                    }
                }
                foreach (var oldKey in stale) cards.Remove(oldKey);
            }
            int n = party.Count;
            for (int i = 0; i < n; i++)
            {
                var m = party[i]; var c = Card(m);
                bool on = cur == m || (n == 1 && m.Alive);
                float cx = W - 266f, cy = 20f + i * 66f, cw = 244f, ch = 58f;
                uiRects.Add(new Rect(cx, cy, cw, ch));

                Show(c.bg, false); Show(c.dia, false); Show(c.face, false); Show(c.ini, false); Show(c.lv, false);
                Show(c.hpL, true); Show(c.mpL, true); Show(c.bpL, true); Show(c.bpGfx, true);

                float ta = m.Alive ? (on ? 1f : .88f) : .42f, ba = m.Alive ? 1f : .68f;
                Rc(c.bDark, cx, cy, cw, ch, A(Ink, (on ? .72f : .52f) * ba));
                Rc(c.bTint, cx, cy, cw, ch, A(Gld, on ? .10f : 0f));
                Rc(c.bSheen, cx, cy, cw, ch * .45f, new Color(1f, .96f, .82f, on ? .10f : .03f));
                Rc(c.lT, cx, cy, cw, on ? 1.4f : 1f, A(Gld, on ? .88f : .14f));
                Rc(c.lB, cx, cy + ch - (on ? 1.4f : 1f), cw, on ? 1.4f : 1f, A(Gld, on ? .62f : .18f));

                float ix = cx + 12f, iw = cw - 24f;
                // Top row (y + 2): Name on left + BP glowing coral-orange diamond pips right next to name
                c.name.style.fontSize = 16;
                Txt_(c.name, m.name + (m.defend ? "·防" : ""));
                Place(c.name, ix, cy + 1f, 114f, 18f);
                c.name.style.color = A(!m.Alive ? new Color(.6f, .5f, .5f) : (on ? Gld : Crm), ta);

                Txt_(c.bpL, "BP");
                Place(c.bpL, ix + 116f, cy + 2f, 24f, 16f);
                c.bpL.style.color = new Color(.94f, .78f, .52f, ta);

                int bpNow = Mathf.Clamp(Bp, 0, 3);
                int bpSpend = (on && menuOn) ? Mathf.Clamp(boostLvl, 0, bpNow) : 0;
                int bpSig = bpNow | (bpSpend << 3) | (m.Alive ? 64 : 0) | (on ? 128 : 0);
                c.bpGfx.At(ix + 140f, cy + 1f, 64f, 18f);
                if (c.bpState != bpSig || bpSpend > 0)
                {
                    c.bpState = bpSig; int b0 = bpNow, bs = bpSpend; float a0 = ta;
                    c.bpGfx.draw = (p, w, h) => DrawBpGems(p, w, h, b0, bs, a0);
                    c.bpGfx.MarkDirtyRepaint();
                }

                // Middle row (y + 20): small HP label + crisp right-aligned 19px serif numbers sitting right on thin 3px sage-emerald LineBar
                float hpRatio = m.HpNow / (float)Mathf.Max(1, m.HpMax);
                Txt_(c.hpL, "HP"); Place(c.hpL, ix, cy + 20f, 28f, 15f); c.hpL.style.color = new Color(.62f, .92f, .68f, ta);
                c.hp.style.fontSize = 19;
                Txt_(c.hp, m.HpNow + "/" + m.HpMax); Place(c.hp, ix + 28f, cy + 16f, iw - 28f, 19f);
                Color hpNumCol = hpRatio <= 0.25f ? new Color(1f, .44f, .38f) : (hpRatio <= 0.50f ? new Color(1f, .84f, .36f) : Crm);
                c.hp.style.color = A(hpNumCol, ta);
                c.hpBar.At(ix, cy + 36f, iw, m.gHp, new Color(.42f, .88f, .54f, ta)); c.hpBar.MarkDirtyRepaint();

                // Bottom row (y + 39): small MP label + crisp right-aligned 18px serif numbers sitting right on thin 3px cerulean-blue LineBar
                Txt_(c.mpL, "MP"); Place(c.mpL, ix, cy + 39f, 28f, 15f); c.mpL.style.color = new Color(.60f, .80f, 1f, ta);
                c.mp.style.fontSize = 18;
                Txt_(c.mp, m.Mana + "/" + m.ManaMax); Place(c.mp, ix + 28f, cy + 36f, iw - 28f, 18f);
                c.mp.style.color = new Color(.86f, .93f, 1f, ta);
                c.mpBar.At(ix, cy + 55f, iw, m.gMp, new Color(.36f, .70f, 1f, ta)); c.mpBar.MarkDirtyRepaint();
            }

            // ---- Top-Left Current Turn (r=32 at 56,50) + horizontal silver-gold timeline + Top-Center 下一回合 Tray
            Show(orderDiv, false);
            if (phase != Phase.None)
            {
                var order = new List<Ent>();
                if (acting != null && acting.Alive) order.Add(acting);
                else if (cur != null && cur.Alive) order.Add(cur);
                for (int i = queueCursor; i < roundQueue.Count; i++)
                {
                    var e = roundQueue[i];
                    if (e != null && e.Alive && !order.Contains(e)) order.Add(e);
                }
                int roundSplit = order.Count;
                var nextPreview = new List<(Ent e, int score)>();
                for (int i = 0; i < party.Count; i++) if (party[i].Alive) nextPreview.Add((party[i], (party[i].defendNextFirst ? 1000 : 0) + party[i].speed * 4 + (party.Count - i)));
                for (int i = 0; i < foes.Count; i++) if (foes[i].Alive) nextPreview.Add((foes[i], foes[i].speed * 4 + (foes.Count - i)));
                nextPreview.Sort((a, b) => b.score.CompareTo(a.score));
                foreach (var it in nextPreview) if (order.Count < roundSplit + 6) order.Add(it.e);

                int nextCount = Mathf.Max(0, order.Count - roundSplit);
                float curLastCx = roundSplit > 1 ? (114f + (roundSplit - 2) * 44f) : 56f;
                float curRight = roundSplit > 1 ? (curLastCx + 20f) : 88f;
                float trayX = curRight + 22f;
                float trayW = nextCount > 0 ? Mathf.Max(88f, 52f + (nextCount - 1) * 40f) : 0f;
                float firstNextCx = trayX + (trayW - Mathf.Max(0, nextCount - 1) * 40f) * 0.5f;

                Show(orderBg, roundSplit > 1 || nextCount > 0);
                if (roundSplit > 1 || nextCount > 0)
                {
                    float bgW = (nextCount > 0 ? trayX + trayW : curRight) + 24f;
                    orderBg.At(0f, 0f, bgW, 92f);
                    string layoutSig = $"{roundSplit}|{nextCount}|{curLastCx:0}";
                    if (orderSig != layoutSig)
                    {
                        orderSig = layoutSig;
                        int rs = roundSplit, nc = nextCount; float clx = curLastCx, tx0 = trayX, tw0 = trayW;
                        orderBg.draw = (p, w, h) => DrawTimelineAndTray(p, rs, nc, clx, tx0, tw0);
                        orderBg.MarkDirtyRepaint();
                    }
                }

                Show(orderLab, nextCount > 0);
                if (nextCount > 0)
                {
                    Txt_(orderLab, "下一回合");
                    Place(orderLab, trayX, 14f, trayW, 18f);
                    orderLab.style.fontSize = 13;
                }

                for (int i = 0; i < order.Count; i++)
                {
                    while (pips.Count <= i) { var pu = new PipUi { dia = new Gfx() }; topLayer.Add(pu.dia); pu.face = NewFace(topLayer); pu.ini = Lab(topLayer, 14, Crm, TextAnchor.MiddleCenter); pips.Add(pu); }
                    var pp = pips[i];
                    bool inNext = i >= roundSplit;
                    float r = i == 0 ? 32f : (inNext ? 18f : 20f);
                    float cx = i == 0 ? 56f : (inNext ? (firstNextCx + (i - roundSplit) * 40f) : (114f + (i - 1) * 44f));
                    float cy = inNext ? 52f : 50f;
                    bool isFoe = order[i] is Foe;
                    bool isBrk = isFoe && ((Foe)order[i]).broken && !inNext;
                    int st = (i == 0 ? 1 : 0) | (isFoe ? 2 : 0) | (isBrk ? 4 : 0) | (inNext ? 8 : 0);
                    pp.dia.At(cx - r - 7f, cy - r - 7f, r * 2f + 14f, r * 2f + 14f);
                    if (pp.state != st)
                    {
                        pp.state = st; bool on = i == 0, foe = isFoe, brk = isBrk; float rr = r;
                        pp.dia.draw = (p, w, h) => DrawPip(p, w, h, on, foe, brk, rr);
                        pp.dia.MarkDirtyRepaint();
                    }
                    Face(pp.face, order[i], cx, cy, r - 4f, isBrk ? .42f : (inNext ? .82f : 1f));
                    if (isBrk)
                    {
                        Txt_(pp.ini, "破"); Place(pp.ini, cx - 12f, cy + r - 13f, 24f, 18f); pp.ini.style.fontSize = 12;
                        pp.ini.style.color = new Color(1f, .52f, .45f); Show(pp.ini, true);
                    }
                    else { Txt_(pp.ini, ""); Show(pp.ini, false); }
                    Show(pp.dia, true);
                }
                for (int i = order.Count; i < pips.Count; i++) { Show(pips[i].dia, false); Show(pips[i].ini, false); Show(pips[i].face, false); }
            }
            else { Show(orderBg, false); Show(orderLab, false); foreach (var pp in pips) { Show(pp.dia, false); Show(pp.ini, false); Show(pp.face, false); } orderSig = ""; }

            // ---- World-Anchored Floating Command Menu beside Acting Character + Top Boost Header Pill + Submenu
            bool subOpen = menuOn && (phase == Phase.Magic || (phase == Phase.Target && pendingSkill != null));
            Show(cmdFrameBg, menuOn);
            Show(boostPillBg, menuOn); Show(boostPillLab, menuOn);
            Show(cmdPointer, menuOn && phase == Phase.Menu);
            if (menuOn)
            {
                var orig = AnchorMenuOrigin(W, H);
                float bx = orig.x, by = orig.y;

                // Top Boost Header Pill (bx + 24, by - 30, 168, 26)
                var bpRect = BoostPillRect(W, H);
                uiRects.Add(bpRect);
                boostPillBg.At(bpRect.x - 6f, bpRect.y - 6f, bpRect.width + 12f, bpRect.height + 12f);
                int bState = (boostLvl > 0 ? 1 : 0);
                if (boostPillState != bState)
                {
                    boostPillState = bState; bool bOn = boostLvl > 0;
                    boostPillBg.draw = (p, w, h) => DrawBoostHeaderPill(p, w, h, bOn);
                    boostPillBg.MarkDirtyRepaint();
                }
                string bpTxt = boostLvl > 0
                    ? ("增幅 ×" + (boostLvl + 1))
                    : ("增幅  Q  " + new string('◆', Mathf.Clamp(Bp, 0, 3)) + new string('◇', Mathf.Clamp(3 - Bp, 0, 3)));
                Txt_(boostPillLab, bpTxt);
                Place(boostPillLab, bpRect.x, bpRect.y, bpRect.width, bpRect.height);
                boostPillLab.style.fontSize = boostLvl > 0 ? 15 : 14;
                boostPillLab.style.color = boostLvl > 0 ? new Color(1f, .92f, .52f, 1f) : A(Crm, .92f);

                // Main Command Frame (216 x 192, double hairline metallic silver-gold border)
                uiRects.Add(new Rect(bx, by, CmdBoxW, CmdBoxH));
                cmdFrameBg.At(bx - 10f, by - 10f, CmdBoxW + 20f, CmdBoxH + 20f);
                if (cmdFrameState != 1) { cmdFrameState = 1; cmdFrameBg.draw = DrawObsidianFrame; cmdFrameBg.MarkDirtyRepaint(); }
                cmdFrameBg.style.opacity = subOpen ? 0.82f : 1f;

                // Left-pointing pointer arrow on selected row pointing toward acting character
                if (phase == Phase.Menu)
                {
                    float bob = Mathf.Sin(Time.unscaledTime * 6.5f) * 1.8f;
                    cmdPointer.At(bx - 12f + bob, by + CmdPad + menu * CmdRowH + (CmdRowH - 18f) * 0.5f, 14f, 18f);
                }
            }

            for (int i = 0; i < 5; i++)
            {
                Show(cmdBg[i], menuOn); Show(cmdIcon[i], menuOn); Show(cmdLab[i], menuOn); if (!menuOn) continue;
                var mr = MenuRect(i); bool on = menu == i;
                bool act = on && phase != Phase.Menu && (phase == Phase.Magic || (i == 0 && pendingSkill == null) || (i == 1 && pendingSkill != null && !pendingSkill.isItem) || (i == 2 && pendingSkill != null && pendingSkill.isItem));
                uiRects.Add(mr);
                cmdBg[i].At(mr.x + 5f, mr.y + 1f, mr.width - 10f, mr.height - 2f);
                int st = (on ? 1 : 0) | (act ? 2 : 0) | (i < 4 ? 4 : 0);
                if (cmdState[i] != st)
                {
                    cmdState[i] = st; bool o = on, a = act, sep = i < 4;
                    cmdBg[i].draw = (p, w, h) => DrawCmdRow(p, w, h, o, a, sep);
                    cmdBg[i].MarkDirtyRepaint();
                    cmdIcon[i].style.backgroundImage = IconTex(this, CmdIco[i], true);
                }
                cmdLab[i].style.color = on ? Color.white : A(Crm, .88f);
                cmdIcon[i].style.unityBackgroundImageTintColor = on ? Color.white : new Color(.88f, .84f, .74f, .86f);
                float rowAlpha = subOpen ? (on ? 1f : .44f) : 1f;
                cmdBg[i].style.opacity = rowAlpha; cmdIcon[i].style.opacity = rowAlpha; cmdLab[i].style.opacity = rowAlpha;
                Txt_(cmdLab[i], HeroCmdName(cur, i)); Place(cmdLab[i], mr.x + 16f, mr.y, 148f, mr.height);
                Place(cmdIcon[i], mr.x + mr.width - 34f, mr.y + (mr.height - 20f) * 0.5f, 20f, 20f);
            }

            var subList = ActiveSubSkills();
            int sc = subOpen ? subList.Length : 0;
            Show(subFrameBg, sc > 0);
            Show(subPointer, sc > 0 && phase == Phase.Magic);
            if (sc > 0)
            {
                var orig = AnchorMenuOrigin(W, H);
                float sx0 = orig.x + SubBoxOffset, sy0 = orig.y, sh0 = sc * SubRowH + SubPad * 2f;
                uiRects.Add(new Rect(sx0, sy0, SubBoxW, sh0));
                subFrameBg.At(sx0 - 10f, sy0 - 10f, SubBoxW + 20f, sh0 + 20f);
                if (subFrameCount != sc) { subFrameCount = sc; subFrameBg.draw = DrawObsidianFrame; subFrameBg.MarkDirtyRepaint(); }
                if (phase == Phase.Magic)
                {
                    float bob = Mathf.Sin(Time.unscaledTime * 6.5f) * 1.6f;
                    subPointer.At(sx0 - 10f + bob, sy0 + SubPad + magicSel * SubRowH + (SubRowH - 18f) * 0.5f, 14f, 18f);
                }
            }
            for (int i = 0; i < sc; i++)
            {
                while (skUi.Count <= i) { var su = new SkUi { bg = new Gfx() }; menuLayer.Add(su.bg); su.icon = IconEl(menuLayer, 20); su.name = Lab(menuLayer, 18, Crm, TextAnchor.MiddleLeft, 1.2f); su.cost = Lab(menuLayer, 15, Crm, TextAnchor.MiddleRight, 0.8f); skUi.Add(su); }
                var u = skUi[i]; var sk = subList[i]; var r = SkillRect(i); bool on = magicSel == i, act = on && phase == Phase.Target; uiRects.Add(r);
                u.bg.At(r.x + 5f, r.y + 1f, r.width - 10f, r.height - 2f);
                bool canAfford = sk.isItem ? sk.cost > 0 : cur.Mana >= sk.cost;
                bool hitsKnownWeak = !sk.heal && !sk.isItem && foes.Exists(f => f.Alive && (f.known & (1 << sk.elem)) != 0);
                int st = (on ? 1 : 0) | (act ? 2 : 0) | (i + 1 < sc ? 4 : 0);
                if (u.state != st) { u.state = st; bool o = on, a = act, sep = i + 1 < sc; u.bg.draw = (p, w, h) => DrawCmdRow(p, w, h, o, a, sep); u.bg.MarkDirtyRepaint(); }
                string icoName = sk.itemId == "trap" ? "wind" : sk.heal ? "heal" : sk.elem == Fire ? "fire" : sk.elem == Water ? "drop" : "wind";
                u.icon.style.backgroundImage = IconTex(this, icoName, false);
                Place(u.icon, r.x + 12f, r.y + (r.height - 20f) * 0.5f, 20f, 20f);
                Txt_(u.name, sk.name + (hitsKnownWeak ? " ·弱" : "")); Place(u.name, r.x + 38f, r.y + 2f, 124f, r.height - 4f);
                u.name.style.color = !canAfford ? new Color(.55f, .55f, .58f) : (on ? Color.white : A(hitsKnownWeak ? Gld : Crm, .92f));
                Txt_(u.cost, sk.isItem ? ("×" + sk.cost) : (sk.cost + " MP")); Place(u.cost, r.x + 158f, r.y + 2f, 56f, r.height - 4f);
                u.cost.style.color = canAfford ? (sk.isItem ? new Color(.72f, .96f, .78f) : new Color(.8f, .9f, 1f)) : new Color(1f, .48f, .48f);
            }
            for (int i = 0; i < skUi.Count; i++) { bool v = i < sc; Show(skUi[i].bg, v); Show(skUi[i].icon, v); Show(skUi[i].name, v); Show(skUi[i].cost, v); }

            // ---- Subtle bottom-left control hint (leaving center foreground cliff completely clean)
            Show(hintBg, false); Show(hintLab, menuOn);
            if (menuOn)
            {
                string hint = phase == Phase.Target ? "方向键 选目标   Enter 确定   Q 增幅   Esc 返回" : phase == Phase.Magic ? "↑↓ 选择   Enter 确定   ← / Esc 返回" : "↑↓ 选择   Enter 确定   Q 增幅";
                Place(hintLab, 28f, H - 34f, 520f, 24f); Txt_(hintLab, hint);
                hintLab.style.textShadow = new TextShadow { offset = new Vector2(0, 1.5f), blurRadius = 2.5f, color = new Color(0, 0, 0, .88f) };
            }

            // ---- Enemy Feet-Anchored Shield Crest + Square [?] Weakness Row (NO overhead red HP bar)
            if (plates.Count > foes.Count)
            {
                var staleP = new List<Ent>();
                foreach (var kv in plates)
                {
                    if (!foes.Contains((Foe)kv.Key))
                    {
                        var op = kv.Value;
                        op.bg.RemoveFromHierarchy(); op.bDark.RemoveFromHierarchy(); op.lT.RemoveFromHierarchy(); op.lB.RemoveFromHierarchy();
                        op.dia.RemoveFromHierarchy(); op.brk.RemoveFromHierarchy(); op.weakGfx.RemoveFromHierarchy(); op.weakCap.RemoveFromHierarchy();
                        op.name.RemoveFromHierarchy(); op.lv.RemoveFromHierarchy(); op.shield.RemoveFromHierarchy(); op.hp.RemoveFromHierarchy();
                        foreach (var ch in op.chips) ch.RemoveFromHierarchy();
                        staleP.Add(kv.Key);
                    }
                }
                foreach (var oldKey in staleP) plates.Remove(oldKey);
            }
            foreach (var kv in plates) { bool live = kv.Key.Alive && kv.Key.tr && foes.Contains((Foe)kv.Key); if (!live) HidePlate(kv.Value); }
            if (cam) foreach (var u in foes)
            {
                if (!u.Alive || !u.tr) continue; var pu = Plate(u);
                if (!BodyRect(u, cam, s, out var br)) { HidePlate(pu); continue; }
                float fx = br.center.x, fy = Mathf.Min(H - 54f, br.yMax + 8f);
                bool tgt = hov == u, showName = tgt || acting == u;

                // Strictly hide overhead bars & legacy box elements
                Show(pu.hp, false); Show(pu.bg, false); Show(pu.bDark, false); Show(pu.lT, false); Show(pu.lB, false); Show(pu.lv, false);

                // OT2 Faceted Shield Crest (34 x 40 at fx - 54, fy)
                Show(pu.dia, true); Show(pu.shield, true);
                pu.dia.At(fx - 54f - 4f, fy - 4f, 42f, 48f);
                int shSt = u.broken ? 2 : 1;
                if (pu.state != shSt)
                {
                    pu.state = shSt; bool bk = u.broken;
                    pu.dia.draw = (p, w, h) => DrawShieldCrest(p, w, h, bk);
                    pu.dia.MarkDirtyRepaint();
                }
                Txt_(pu.shield, u.broken ? "破" : u.shield.ToString());
                Place(pu.shield, fx - 54f, fy - 1f, 34f, 38f);
                pu.shield.style.fontSize = u.broken ? 17 : 20;
                pu.shield.style.color = u.broken ? new Color(.96f, .52f, .48f) : Color.white;

                // 弱点 caption + horizontal row of 22 x 22 dark-slate square boxes on ALL living foes
                Show(pu.weakCap, true); Txt_(pu.weakCap, "弱点"); Place(pu.weakCap, fx - 14f, fy - 2f, 48f, 15f);
                int wCount = 0; for (int e = 0; e < 4; e++) if ((u.weak & (1 << e)) != 0) wCount++;
                Show(pu.weakGfx, wCount > 0);
                if (wCount > 0)
                {
                    pu.weakGfx.At(fx - 14f - 2f, fy + 14f - 2f, wCount * 24f + 4f, 26f);
                    int wSig = u.weak | (u.known << 8);
                    if (pu.weakState != wSig)
                    {
                        pu.weakState = wSig; int wm = u.weak, km = u.known;
                        pu.weakGfx.draw = (p, w, h) => DrawWeakBoxes(p, wm, km);
                        pu.weakGfx.MarkDirtyRepaint();
                    }
                }
                int slot = 0;
                for (int e = 0; e < 4; e++)
                {
                    var chip = pu.chips[e];
                    bool hasWeak = (u.weak & (1 << e)) != 0;
                    Show(chip, hasWeak);
                    if (!hasWeak) continue;
                    bool known = (u.known & (1 << e)) != 0;
                    Txt_(chip, known ? ElemName[e] : "?");
                    chip.style.fontSize = known ? 14 : 15;
                    chip.style.color = known ? Color.Lerp(Crm, ElemCol[e], .52f) : new Color(.78f, .80f, .84f, .92f);
                    Place(chip, fx - 14f + slot * 24f, fy + 14f, 22f, 22f);
                    slot++;
                }

                // Targeted / Acting Foe Emphasis: pulsing corner brackets + HP-ratio color-coded monster name above weakness row
                Show(pu.brk, tgt);
                if (tgt) { pu.brk.At(br.x - 24f, br.yMin - 20f, br.width + 48f, br.height + 40f); pu.brk.MarkDirtyRepaint(); }
                Show(pu.name, showName);
                if (showName)
                {
                    float hpRatio = u.HpNow / (float)Mathf.Max(1, u.HpMax);
                    pu.name.style.fontSize = 18;
                    pu.name.style.color = hpRatio > 0.5f ? Crm : (hpRatio > 0.25f ? new Color(1f, .84f, .35f) : new Color(1f, .42f, .38f));
                    Txt_(pu.name, u.name);
                    Place(pu.name, fx - 54f, fy - 24f, 168f, 22f);
                }
            }

            // ---- cursor over the hovered target, subtle acting marker only during busy animations
            Show(cursor, cam && curOn && hov != null);
            if (cursor.resolvedStyle.display != DisplayStyle.None) { cursor.At(curPos.x - 15, curPos.y - 6 + 5f * Mathf.Sin(Time.unscaledTime * 7f), 30, 26); }
            int mk = 0;
            if (cam && !menuOn) foreach (var m in party)
            {
                if (!m.Alive || !m.tr || hov == m || acting != m) continue;
                var sp = cam.WorldToScreenPoint(Anc(m)); if (sp.z <= 0) continue;
                var g = Marker(mk++); markerCol[mk - 1] = Gld; Show(g, true); g.At(sp.x / s - 11, (Screen.height - sp.y) / s - 28, 22, 18); g.MarkDirtyRepaint();
            }
            for (int i = mk; i < markers.Count; i++) Show(markers[i], false);
            HudUpdateBuffs(W, H, cam, s);
        }

        void HidePlate(PlateUi p)
        {
            Show(p.bg, false); Show(p.bDark, false); Show(p.lT, false); Show(p.lB, false);
            Show(p.dia, false); Show(p.brk, false); Show(p.weakGfx, false); Show(p.weakCap, false);
            Show(p.name, false); Show(p.lv, false); Show(p.shield, false); Show(p.hp, false);
            foreach (var c in p.chips) Show(c, false);
        }

        static void DrawTimelineAndTray(Painter2D p, int roundSplit, int nextCount, float curLastCx, float trayX, float trayW)
        {
            if (roundSplit > 1 && curLastCx > 88f)
            {
                Rect_(p, 86f, 48.3f, curLastCx - 86f, 3.4f, A(Ink, .78f));
                Rect_(p, 88f, 49.3f, curLastCx - 88f, 1.4f, new Color(.86f, .80f, .64f, .74f));
            }
            if (nextCount > 0)
            {
                Shadow(p, trayX, 24f, trayW, 54f, 6, 6, 6, 6);
                Poly(p, Cham(trayX, 24f, trayW, 54f, 6, 6, 6, 6), new Color(.035f, .04f, .058f, .68f), new Color(.80f, .76f, .66f, .44f), 1.0f);
                Poly(p, Cham(trayX + 2.5f, 26.5f, trayW - 5f, 49f, 4, 4, 4, 4), default, new Color(.70f, .66f, .54f, .18f), 0.7f);
                float hw = 36f, hcx = trayX + trayW * .5f;
                Poly(p, HexPill(hcx - hw, 15f, hw * 2f, 16f, 6f), new Color(.04f, .045f, .065f, .92f), new Color(.82f, .76f, .62f, .52f), 0.9f);
            }
        }

        static void DrawPip(Painter2D p, float W, float H, bool on, bool foe, bool broken = false, float r = 20f)
        {
            float cx = W * .5f, cy = H * .5f;
            if (on)
            {
                Poly(p, Dia(cx, cy + 2.5f, r + 4.5f), new Color(0, 0, 0, .32f), default, 0f);
                Poly(p, Dia(cx, cy, r + 4f), default, A(Gld, .62f), 1.1f);
                Color mainFill = foe ? new Color(.18f, .06f, .07f, .96f) : new Color(.06f, .075f, .11f, .96f);
                Color mainRim = foe ? new Color(.95f, .52f, .46f, 1f) : new Color(1f, .86f, .52f, 1f);
                Poly(p, Dia(cx, cy, r), mainFill, mainRim, 2.6f);
                Poly(p, Dia(cx, cy, r - 3.2f), default, A(Color.black, .65f), 1.0f);
                Poly(p, Dia(cx, cy, r - 5.2f), default, A(new Color(1f, .94f, .76f), .58f), 1.1f);
                return;
            }
            Poly(p, Dia(cx, cy + 2f, r + 2.8f), new Color(0, 0, 0, .24f), default, 0f);
            Poly(p, Dia(cx, cy + 1f, r + 1.4f), new Color(0, 0, 0, .36f), default, 0f);
            Color fill = broken ? new Color(.14f, .08f, .14f, .88f) : foe ? new Color(.16f, .06f, .07f, .95f) : new Color(.07f, .08f, .11f, .95f);
            Color stroke = broken ? new Color(.75f, .35f, .42f, .72f) : (foe ? new Color(.85f, .42f, .38f, .76f) : new Color(.84f, .80f, .68f, .74f));
            Poly(p, Dia(cx, cy, r), fill, stroke, 1.5f);
            Poly(p, Dia(cx, cy, r - 3.2f), default, new Color(1f, 1f, 1f, .14f), 0.7f);
        }
    }
}
