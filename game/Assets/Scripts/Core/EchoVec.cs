using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace EchoDemo
{
    /// <summary>§585 The one look of every UI Toolkit page outside the battle: near-black glass with a hairline gold edge and cut corners, a serif face, and the
    /// project's pixel icons colour-converted to bronze. Pages keep their UXML / USS (Echo.uss owns layout, type and colour); this class owns what USS cannot
    /// draw: it puts a Painter2D <see cref="Frame"/> behind every element that carries a skin class (panel, slot, tab, bar, key ...) and turns the
    /// `i-xxx` icon classes into toned textures from Assets/UI2/Resources/Icons. One shared PanelSettings (1600x900 reference, match height) for HUD and overlays.</summary>
    public static class EchoVec
    {
        public static readonly Color Ink = new Color(.04f, .045f, .065f), Gld = new Color(1f, .8f, .38f), Crm = new Color(.96f, .93f, .85f), Bronze = new Color(.55f, .37f, .1f);
        public static Color A(Color c, float a) { c.a = a; return c; }

        // ------------------------------------------------------------------ panel / font
        static PanelSettings ps; static Font serif;
        public const float RefW = 1600f, RefH = 900f;

        public static Font Serif { get { if (!serif) serif = Resources.Load<Font>("Fonts/EchoSerif-Bold"); if (!serif) serif = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "SimSun", "Noto Serif CJK SC", "Arial" }, 48); return serif; } }

        /// <summary>The shared vector panel every exploration page and the HUD render into.</summary>
        public static PanelSettings Panel()
        {
            if (ps) return ps;
            ps = ScriptableObject.CreateInstance<PanelSettings>(); ps.name = "EchoVecPanel";
            ps.themeStyleSheet = Resources.Load<ThemeStyleSheet>("EchoTheme");
            ps.scaleMode = PanelScaleMode.ScaleWithScreenSize; ps.referenceResolution = new Vector2Int(1600, 900); ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight; ps.match = 1f;
            ps.clearColor = false; return ps;
        }

        /// <summary>Screen pixel (origin bottom left, as Camera.WorldToScreenPoint) to a panel coordinate (900 high, origin top left).</summary>
        public static Vector2 ToCanvas(Vector3 screen) { float s = Screen.height / RefH; return new Vector2(screen.x / s, (Screen.height - screen.y) / s); }

        public static void FontOn(VisualElement root) { var f = Serif; if (f != null) root.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromFont(f)); }

        // ------------------------------------------------------------------ vector toolkit
        public sealed class Gfx : VisualElement
        {
            public System.Action<Painter2D, float, float> draw;
            public Gfx() { pickingMode = PickingMode.Ignore; style.position = Position.Absolute; generateVisualContent += Gen; }
            void Gen(MeshGenerationContext mgc) { var r = contentRect; if (r.width > 0 && r.height > 0) draw?.Invoke(mgc.painter2D, r.width, r.height); }
            public Gfx At(float x, float y, float w, float h) { style.left = x; style.top = y; style.width = w; style.height = h; return this; }
        }

        public static List<Vector2> Cham(float x, float y, float w, float h, float tl, float tr, float br, float bl)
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
        public static List<Vector2> Arrow(float x0, float y0, float x1, float y1, float tip, float cut = 0f)
        {
            float ym = (y0 + y1) * .5f; var l = new List<Vector2>(6);
            l.Add(new Vector2(x0 + cut, y0)); l.Add(new Vector2(x1 - tip, y0)); l.Add(new Vector2(x1, ym)); l.Add(new Vector2(x1 - tip, y1)); l.Add(new Vector2(x0 + cut, y1));
            if (cut > 0) { l.Add(new Vector2(x0, y1 - cut)); l.Add(new Vector2(x0, y0 + cut)); } else { l.Add(new Vector2(x0, y1)); l.Add(new Vector2(x0, y0)); }
            return l;
        }
        public static List<Vector2> Dia(float cx, float cy, float r) => new List<Vector2> { new Vector2(cx, cy - r), new Vector2(cx + r, cy), new Vector2(cx, cy + r), new Vector2(cx - r, cy) };
        public static void Poly(Painter2D p, List<Vector2> pts, Color fill, Color stroke, float lw)
        {
            p.BeginPath(); p.MoveTo(pts[0]); for (int i = 1; i < pts.Count; i++) p.LineTo(pts[i]); p.ClosePath();
            if (fill.a > 0f) { p.fillColor = fill; p.Fill(); }
            if (stroke.a > 0f && lw > 0f) { p.strokeColor = stroke; p.lineWidth = lw; p.lineJoin = LineJoin.Miter; p.Stroke(); }
        }
        public static void Rect_(Painter2D p, float x, float y, float w, float h, Color c)
        {
            if (w <= 0f || h <= 0f) return;
            p.fillColor = c; p.BeginPath(); p.MoveTo(new Vector2(x, y)); p.LineTo(new Vector2(x + w, y)); p.LineTo(new Vector2(x + w, y + h)); p.LineTo(new Vector2(x, y + h)); p.ClosePath(); p.Fill();
        }
        public static void Disc(Painter2D p, float cx, float cy, float r, Color fill, Color stroke, float lw)
        {
            p.BeginPath(); p.Arc(new Vector2(cx, cy), r, 0f, 360f);
            if (fill.a > 0f) { p.fillColor = fill; p.Fill(); }
            if (stroke.a > 0f && lw > 0f) { p.strokeColor = stroke; p.lineWidth = lw; p.Stroke(); }
        }
        public static void Shadow(Painter2D p, float x, float y, float w, float h, float tl, float tr, float br, float bl)
        {
            for (int i = 3; i >= 1; i--) { float g = i * 2.2f; Poly(p, Cham(x - g, y - g + 3f, w + 2 * g, h + 2 * g, tl + g * .4f, tr + g * .4f * (tr > 0 ? 1 : 0), br + g * .4f, bl + g * .4f * (bl > 0 ? 1 : 0)), new Color(0, 0, 0, .07f + (3 - i) * .02f), default, 0f); }
        }

        // ------------------------------------------------------------------ icons: library pixel art + post-processing
        static readonly Dictionary<string, Texture2D> tex = new();
        /// <summary>mode 0 = as drawn; 1 = bronze (luminance mapped onto a bronze-to-cream ramp, reads on dark glass); 2 = tinted (keeps the hue, lifts the dark outline to bronze).</summary>
        public static Texture2D IconTex(string n, int mode)
        {
            string key = n + ":" + mode; if (tex.TryGetValue(key, out var done)) return done;
            var src = Resources.Load<Texture2D>("Icons/" + n); if (!src) { tex[key] = null; return null; }
            src.filterMode = FilterMode.Point; if (mode == 0) { tex[key] = src; return src; }
            var rt = RenderTexture.GetTemporary(src.width, src.height, 0); Graphics.Blit(src, rt); var prev = RenderTexture.active; RenderTexture.active = rt;
            var t = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point }; t.ReadPixels(new Rect(0, 0, src.width, src.height), 0, 0); RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
            var px = t.GetPixels32(); var lo = new Color(.55f, .36f, .12f); var hi = new Color(1f, .95f, .78f);
            for (int i = 0; i < px.Length; i++)
            {
                var c = px[i]; if (c.a == 0) continue;
                float l = Mathf.Clamp01((c.r * .3f + c.g * .55f + c.b * .15f) / 255f * 1.5f + .15f); var m = Color.Lerp(lo, hi, l);
                if (mode == 2) { var o = new Color(c.r / 255f, c.g / 255f, c.b / 255f); o = new Color(Mathf.Clamp01(o.r * 1.3f + .12f), Mathf.Clamp01(o.g * 1.3f + .12f), Mathf.Clamp01(o.b * 1.3f + .12f)); m = Color.Lerp(m, o, .62f); }
                px[i] = new Color32((byte)(m.r * 255), (byte)(m.g * 255), (byte)(m.b * 255), c.a);
            }
            t.SetPixels32(px); t.Apply(); tex[key] = t; return t;
        }

        /// <summary>Applies the toned art named by the element's `i-xxx` class (`raw` keeps the drawn colours lifted, otherwise bronze). Safe to call again after the class changed.</summary>
        public static void Icon(VisualElement e)
        {
            string name = null; foreach (var c in e.GetClasses()) if (c.StartsWith("i-")) { name = c.Substring(2); break; }
            if (name == null) return;
            var t = IconTex(name, e.ClassListContains("raw") ? 2 : 1);
            e.style.backgroundImage = t ? new StyleBackground(t) : StyleKeyword.None; e.style.unityBackgroundScaleMode = ScaleMode.ScaleToFit;
        }

        // ------------------------------------------------------------------ skin frames
        static readonly (string cls, string kind)[] Kinds =
        {
            ("bar", "bar"), ("card", "card"), ("ringf", "ring"), ("panel", "panel"), ("panel-dark", "plate"), ("slot", "slot"), ("slot-dark", "slot"), ("tab", "tab"), ("key", "key"),
            ("chip", "chip"), ("title-plate", "titleplate"), ("prompt", "prompt"), ("banner", "banner"), ("toast", "toast"), ("set-row", "row"), ("party-row", "row"), ("card-ring", "pframe"),
        };

        /// <summary>Gives the element its skin frame (once) and its icon. Labels cannot hold a frame under their own text, so theirs sits just before them.</summary>
        public static void Dress(VisualElement e)
        {
            Icon(e);
            if (e.userData is Frame) return;
            string kind = null; foreach (var (cls, k) in Kinds) if (e.ClassListContains(cls)) { kind = k; break; }
            if (kind == null) return;
            var f = new Frame { kind = kind, host = e }; e.userData = f;
            if (e is TextElement)
            {
                void Put() { var par = e.parent; if (par != null && f.parent != par) par.Insert(par.IndexOf(e), f); Sync(e, f); }
                e.RegisterCallback<AttachToPanelEvent>(_ => Put());
                e.RegisterCallback<GeometryChangedEvent>(_ => Put());
                if (e.parent != null) Put();
            }
            else e.Insert(0, f);
            f.schedule.Execute(f.Poll).Every(30);
        }

        static void Sync(VisualElement e, Frame f) { var r = e.layout; if (float.IsNaN(r.width)) return; f.style.left = r.x; f.style.top = r.y; f.style.width = r.width; f.style.height = r.height; f.style.display = e.resolvedStyle.display; }

        public static void DressTree(VisualElement root) { foreach (var e in root.Query<VisualElement>().ToList()) Dress(e); }

        sealed class Frame : VisualElement
        {
            public string kind; public VisualElement host; int sig = int.MinValue;
            public Frame() { pickingMode = PickingMode.Ignore; style.position = Position.Absolute; style.left = 0; style.top = 0; style.right = 0; style.bottom = 0; generateVisualContent += Gen; }
            bool Has(string c) => host != null && host.ClassListContains(c);
            int Sig()
            {
                int s = (Has("on") ? 1 : 0) | (Has("pick") ? 2 : 0) | (Has("low") ? 4 : 0) | (Has("lock") ? 8 : 0);
                if (kind == "bar") { var fill = host.Q(null, "bar-fill"); if (fill != null) s |= Mathf.RoundToInt(fill.resolvedStyle.width / Mathf.Max(1f, host.resolvedStyle.width) * 200f) << 8; }
                return s;
            }
            public void Poll()
            {
                if (resolvedStyle.display == DisplayStyle.None || contentRect.width < 2f) { sig = int.MinValue; return; }
                int s = Sig(); if (s != sig) { sig = s; MarkDirtyRepaint(); }
            }
            void Gen(MeshGenerationContext m) { var r = contentRect; if (r.width < 2f || r.height < 2f || host == null) return; Paint(m.painter2D, r.width, r.height); }

            void Paint(Painter2D p, float w, float h)
            {
                bool on = Has("on") || Has("pick");
                switch (kind)
                {
                    case "panel":
                        Shadow(p, 0, 0, w, h, 22, 0, 22, 0);
                        Poly(p, Cham(0, 0, w, h, 22, 0, 22, 0), A(Ink, .93f), A(Gld, .5f), 1.5f);
                        Poly(p, Cham(3, 3, w - 6, h * .3f, 20, 0, 0, 0), new Color(1, 1, 1, .04f), default, 0f);
                        Poly(p, Cham(9, 9, w - 18, h - 18, 16, 0, 16, 0), default, A(Gld, .14f), 1f);
                        Poly(p, Dia(w - 5f, 5f, 7f), A(Gld, .9f), default, 0f); Poly(p, Dia(5f, h - 5f, 5f), A(Gld, .6f), default, 0f);
                        break;
                    case "card":
                        Shadow(p, 0, 0, w, h, 18, 0, 18, 0);
                        Poly(p, Cham(0, 0, w, h, 18, 0, 18, 0), A(Ink, .92f), A(Gld, .55f), 1.3f);
                        Poly(p, Cham(2.5f, 2.5f, w - 5f, h * .42f, 16, 0, 0, 0), new Color(1, 1, 1, .05f), default, 0f);
                        Poly(p, Cham(6f, 6f, w - 12f, h - 12f, 13, 0, 13, 0), default, A(Gld, .14f), 1f);
                        break;
                    case "plate":
                        Poly(p, Cham(0, 0, w, h, 10, 0, 10, 0), A(Ink, .9f), A(Gld, .55f), 1.3f);
                        break;
                    case "chip":
                        Poly(p, Cham(0, 0, w, h, 8, 0, 8, 0), A(Ink, .8f), A(Gld, .45f), 1.2f);
                        break;
                    case "titleplate":
                        Poly(p, Cham(0, 0, w, h, 12, 0, 12, 0), A(Ink, .92f), A(Gld, .65f), 1.4f);
                        Poly(p, Dia(14f, h * .5f, 4f), A(Gld, .9f), default, 0f); Poly(p, Dia(w - 14f, h * .5f, 4f), A(Gld, .9f), default, 0f);
                        break;
                    case "slot":
                        Poly(p, Cham(1, 1, w - 2, h - 2, 7, 0, 7, 0), on ? A(new Color(.3f, .21f, .06f), .92f) : A(new Color(.07f, .08f, .11f), .85f), A(Gld, on ? 1f : .28f), on ? 2.2f : 1.1f);
                        if (on) Poly(p, Dia(w - 6f, 6f, 4.5f), Gld, default, 0f);
                        break;
                    case "pframe":
                        Poly(p, Cham(1, 1, w - 2, h - 2, 11, 0, 11, 0), default, A(Gld, .9f), 2.2f);
                        break;
                    case "tab":
                        Poly(p, Cham(0, 0, w, h, 13, 13, 0, 0), on ? A(new Color(.62f, .42f, .08f), .96f) : A(Ink, .85f), A(Gld, on ? 1f : .3f), on ? 1.8f : 1.1f);
                        break;
                    case "key":
                        Poly(p, Cham(1, 1, w - 2, h - 2, 6, 6, 6, 6), A(Ink, .72f), A(Gld, .75f), 1.2f);
                        break;
                    case "prompt":
                        { float cx = w * .5f, r = Mathf.Min(w, h) * .5f - 3f, cy = r + 2f; Disc(p, cx, cy + 3f, r + 2f, new Color(0, 0, 0, .25f), default, 0f); Poly(p, new List<Vector2> { new Vector2(cx - 7f, cy + r - 3f), new Vector2(cx + 7f, cy + r - 3f), new Vector2(cx, h - 1f) }, A(Ink, .95f), A(Gld, .9f), 1.6f); Disc(p, cx, cy, r, A(Ink, .95f), A(Gld, .95f), 2f); }
                        break;
                    case "banner":
                        { float cx = w * .5f, half = Mathf.Min(w * .3f, 360f); for (int i = 0; i < 12; i++) { float a = (1f - i / 12f); float sw = half * 2f / 12f; Rect_(p, cx - half + i * sw * .5f, 0, sw * .5f + 1f, 1.5f, A(Gld, .55f * (i / 12f))); Rect_(p, cx + half - (i + 1) * sw * .5f, 0, sw * .5f + 1f, 1.5f, A(Gld, .55f * (i / 12f))); Rect_(p, cx - half + i * sw * .5f, h - 1.5f, sw * .5f + 1f, 1.5f, A(Gld, .55f * (i / 12f))); Rect_(p, cx + half - (i + 1) * sw * .5f, h - 1.5f, sw * .5f + 1f, 1.5f, A(Gld, .55f * (i / 12f))); } Poly(p, Dia(cx, .75f, 5f), Gld, default, 0f); Poly(p, Dia(cx, h - .75f, 5f), Gld, default, 0f); }
                        break;
                    case "toast":
                        Poly(p, Cham(0, 0, w, h, 0, 0, 12, 0), A(Ink, .78f), default, 0f); Rect_(p, 0, 0, 3.5f, h, Gld);
                        break;
                    case "row":
                        if (on) { Poly(p, Arrow(0, 1, w - 1, h - 1, 14), A(new Color(.4f, .27f, .06f), .92f), A(Gld, .9f), 1.5f); }
                        else Rect_(p, 0, h - 1, w, 1, new Color(1, 1, 1, .14f));
                        break;
                    case "ring":
                        { float cx = w * .5f, cy = h * .5f, r = Mathf.Min(w, h) * .5f; Disc(p, cx, cy + 2.5f, r - 1f, new Color(0, 0, 0, .18f), default, 0f); Disc(p, cx, cy, r - 2f, A(Ink, .92f), A(Gld, .8f), 2f); Disc(p, cx, cy, r - 12f, default, A(Gld, .35f), 1.2f); for (int i = 0; i < 4; i++) { float a = i * Mathf.PI * .5f; Poly(p, Dia(cx + Mathf.Sin(a) * (r - 7f), cy - Mathf.Cos(a) * (r - 7f), i == 0 ? 5f : 3.2f), A(Gld, i == 0 ? 1f : .7f), default, 0f); } }
                        break;
                    case "bar":
                        PaintBar(p, w, h);
                        break;
                }
            }

            void PaintBar(Painter2D p, float w, float h)
            {
                var fill = host.Q(null, "bar-fill"); float k = fill != null ? Mathf.Clamp01(fill.resolvedStyle.width / Mathf.Max(1f, host.resolvedStyle.width)) : 0f;
                Color c0, c1, c2, c3;
                if (fill != null && fill.ClassListContains("hp") || Has("bar-hp")) { c0 = new Color32(255, 160, 140, 255); c1 = new Color32(236, 76, 64, 255); c2 = new Color32(204, 42, 50, 255); c3 = new Color32(140, 24, 38, 255); if (Has("low")) { c1 = new Color32(255, 110, 90, 255); } }
                else if (Has("bar-mp") || Has("mana")) { c0 = new Color32(160, 196, 255, 255); c1 = new Color32(74, 124, 232, 255); c2 = new Color32(52, 92, 204, 255); c3 = new Color32(30, 56, 140, 255); }
                else if (Has("stam")) { c0 = new Color32(160, 244, 224, 255); c1 = new Color32(66, 204, 176, 255); c2 = new Color32(42, 164, 144, 255); c3 = new Color32(24, 100, 96, 255); }
                else { c0 = new Color32(255, 224, 150, 255); c1 = new Color32(240, 174, 64, 255); c2 = new Color32(212, 134, 44, 255); c3 = new Color32(150, 86, 30, 255); }
                Rect_(p, -2, -2, w + 4, h + 4, new Color32(8, 7, 12, 255)); Rect_(p, 0, 0, w, h, new Color32(26, 22, 36, 255)); Rect_(p, 0, 0, w, 1, new Color32(42, 35, 56, 255));
                float fw = w * k;
                if (fw > .5f) { Rect_(p, 0, 0, fw, h, c2); Rect_(p, 0, 0, fw, Mathf.Max(1f, h * .18f), c0); Rect_(p, 0, h * .18f, fw, h * .3f, c1); Rect_(p, 0, h * .72f, fw, h * .28f, c3); }
                int cells = Mathf.Max(2, Mathf.RoundToInt(w / 26f)); for (int i = 1; i < cells; i++) Rect_(p, Mathf.Round(w * i / cells), 0, 1, h, new Color32(8, 7, 12, 255));
            }
        }
    }

    /// <summary>The one face of the game (the bundled serif that already carries the CJK glyphs): UI Toolkit text and the world-space TextMesh labels.</summary>
    public static class EchoFont
    {
        public static Font Source => EchoVec.Serif;
    }
}
