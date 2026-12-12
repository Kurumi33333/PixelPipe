using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace EchoDemo
{
    /// <summary>The Octopath-inspired start screen (handbook §566, §680). While the valley loads behind it the screen is black;
    /// then it fades into a low, slow camera drift around the protagonist with a heavy bokeh depth of field, the ECHO VALLEY logo,
    /// and a clean 3-item main menu (NEW GAME / CONTINUE / QUIT). Choosing NEW GAME opens a separate Octopath-style chamfered
    /// "旅人名录 · 镌刻姓名" modal slate before resetting the playthrough at House_Home and gliding the camera into the world;
    /// choosing CONTINUE loads the saved playthrough directly. `-notitle` skips it.</summary>
    public sealed class EchoTitle : MonoBehaviour
    {
        public static float ViewHeight = 8.5f, Pitch = 11f, Aperture = 1.25f, LookK = .30f;          // visible world height at the player's plane, and the camera's downward angle
        static readonly string[] Items = { "新的旅程   NEW GAME", "继续旅程   CONTINUE", "退出游戏   QUIT" };

        enum Step { TitleMenu, Naming, Leaving }

        UIDocument doc; PanelSettings ps; VisualElement veil, namingBackdrop, logoBox, menuBox, nameModal, rule1;
        Label eTitle, eSub, eFoot, continueSub;
        TextField nameField;
        Image portraitImg;
        VisualElement modalSlate, backBtn, confirmBtn, backFrame, confirmFrame;
        float backHov, backAct, confirmHov, confirmAct;
        bool backDown, confirmDown;

        readonly VisualElement[] rows = new VisualElement[Items.Length], bars = new VisualElement[Items.Length], dots = new VisualElement[Items.Length];
        readonly Label[] labels = new Label[Items.Length];
        // §597 glow outline per menu row: hov = hover/selected amount, act = press / confirm flash.
        const float Pad = 40f;
        readonly VisualElement[] frames = new VisualElement[Items.Length];
        readonly float[] hov = new float[Items.Length], act = new float[Items.Length];
        readonly bool[] down = new bool[Items.Length];
        static readonly Color GlowWarm = new Color(1f, .86f, .5f), GlowCore = new Color(1f, .97f, .86f);
        static readonly Color SlateBg = new Color(0.032f, 0.038f, 0.056f, 0.94f);
        static readonly Color GoldLine = new Color(0.92f, 0.76f, 0.42f, 0.92f);
        static readonly Color GoldHair = new Color(0.84f, 0.66f, 0.32f, 0.45f);

        static void DrawGlowFrame(Painter2D p, Rect r, float h, float a)
        {
            if (h < .01f && a < .01f) return;
            float x0 = Pad + 6f, y0 = Pad + 6f, x1 = r.width - Pad - 6f, y1 = r.height - Pad - 6f, c = 16f;
            void Path() { p.BeginPath(); p.MoveTo(new Vector2(x0 + c, y0)); p.LineTo(new Vector2(x1, y0)); p.LineTo(new Vector2(x1, y1 - c)); p.LineTo(new Vector2(x1 - c, y1)); p.LineTo(new Vector2(x0, y1)); p.LineTo(new Vector2(x0, y0 + c)); p.ClosePath(); }
            p.lineJoin = LineJoin.Round;
            float k = h * (1f + .9f * a);                                    // glow strength: hover, then the press flash on top
            for (int i = 0; i < 9; i++)                                       // halo: 9 strokes, wide and faint to narrow and brighter (quadratic falloff)
            {
                float f = 1f - i / 9f; float w = 4f + 30f * f * (1f + .5f * a);
                p.lineWidth = w; var col = GlowWarm; col.a = Mathf.Clamp01(.11f * (1f - f) * (1f - f) * 4f * k * .55f + .03f * k); p.strokeColor = col; Path(); p.Stroke();
            }
            p.lineWidth = 3f + 2f * a; var core = GlowCore; core.a = Mathf.Clamp01(.55f * h + .45f * a); p.strokeColor = core; Path(); p.Stroke();      // bright core line
            p.lineWidth = 1f; var hair = GlowWarm; hair.a = .5f * h; p.strokeColor = hair;                                                                  // inner hairline
            p.BeginPath(); p.MoveTo(new Vector2(x0 + 9 + c, y0 + 9)); p.LineTo(new Vector2(x1 - 9, y0 + 9)); p.LineTo(new Vector2(x1 - 9, y1 - 9 - c)); p.LineTo(new Vector2(x1 - 9 - c, y1 - 9)); p.LineTo(new Vector2(x0 + 9, y1 - 9)); p.LineTo(new Vector2(x0 + 9, y0 + 9 + c)); p.ClosePath(); p.Stroke();
        }

        static void DrawButtonGlow(Painter2D p, Rect r, float h, float a, bool primary)
        {
            float pad = 16f, x0 = pad, y0 = pad, x1 = r.width - pad, y1 = r.height - pad, c = 11f;
            if (x1 <= x0 + 24f || y1 <= y0 + 24f) return;
            void Oct()
            {
                p.BeginPath();
                p.MoveTo(new Vector2(x0 + c, y0)); p.LineTo(new Vector2(x1 - c, y0));
                p.LineTo(new Vector2(x1, y0 + c)); p.LineTo(new Vector2(x1, y1 - c));
                p.LineTo(new Vector2(x1 - c, y1)); p.LineTo(new Vector2(x0 + c, y1));
                p.LineTo(new Vector2(x0, y1 - c)); p.LineTo(new Vector2(x0, y0 + c));
                p.ClosePath();
            }
            p.lineJoin = LineJoin.Miter;
            p.fillColor = primary
                ? Color.Lerp(new Color(0.24f, 0.17f, 0.05f, 0.92f), new Color(0.38f, 0.27f, 0.08f, 0.96f), h)
                : Color.Lerp(new Color(0.06f, 0.07f, 0.10f, 0.88f), new Color(0.11f, 0.12f, 0.17f, 0.94f), h);
            Oct(); p.Fill();

            if (h > .02f || a > .02f)
            {
                float k = Mathf.Clamp01(h * (1f + .7f * a));
                for (int i = 0; i < 5; i++)
                {
                    float f = 1f - i / 5f;
                    p.lineWidth = 3f + 14f * f;
                    var col = GlowWarm; col.a = (primary ? .12f : .08f) * (1f - f) * k;
                    p.strokeColor = col; Oct(); p.Stroke();
                }
            }
            p.lineWidth = Mathf.Lerp(1.2f, 2.2f, h) + a;
            p.strokeColor = Color.Lerp(primary ? GoldLine : new Color(0.75f, 0.65f, 0.44f, 0.55f), GlowCore, Mathf.Clamp01(h * 0.7f + a * 0.5f));
            Oct(); p.Stroke();
        }

        static void DrawOctopathSlate(Painter2D p, Rect r)
        {
            float m = 18f, x0 = m, y0 = m, x1 = r.width - m, y1 = r.height - m, c = 18f;
            if (x1 <= x0 + 60f || y1 <= y0 + 60f) return;

            void Oct(float inset, float ch)
            {
                float ax = x0 + inset, ay = y0 + inset, bx = x1 - inset, by = y1 - inset;
                p.BeginPath();
                p.MoveTo(new Vector2(ax + ch, ay)); p.LineTo(new Vector2(bx - ch, ay));
                p.LineTo(new Vector2(bx, ay + ch)); p.LineTo(new Vector2(bx, by - ch));
                p.LineTo(new Vector2(bx - ch, by)); p.LineTo(new Vector2(ax + ch, by));
                p.LineTo(new Vector2(ax, by - ch)); p.LineTo(new Vector2(ax, ay + ch));
                p.ClosePath();
            }

            void Dia(float cx, float cy, float rad, Color fill, Color stroke)
            {
                p.BeginPath();
                p.MoveTo(new Vector2(cx, cy - rad));
                p.LineTo(new Vector2(cx + rad, cy));
                p.LineTo(new Vector2(cx, cy + rad));
                p.LineTo(new Vector2(cx - rad, cy));
                p.ClosePath();
                if (fill.a > 0f) { p.fillColor = fill; p.Fill(); }
                if (stroke.a > 0f) { p.strokeColor = stroke; p.lineWidth = 1.2f; p.Stroke(); }
            }

            // 20-pass silky ambient drop shadow + subtle warm golden outer aura
            for (int i = 20; i >= 1; i--)
            {
                float t = i / 20f;
                float spread = t * 48f;
                float a = 0.032f * (1f - t) * (1f - t) + 0.006f * (1f - t);
                p.fillColor = new Color(0f, 0f, 0f, a);
                Oct(-spread, c + spread * 0.35f);
                p.Fill();
            }

            // Deep obsidian chronicle base
            p.fillColor = new Color(0.022f, 0.026f, 0.042f, 0.94f);
            Oct(0f, c);
            p.Fill();

            // Subtle upper celestial sheen
            p.fillColor = new Color(1f, 0.90f, 0.65f, 0.025f);
            p.BeginPath();
            p.MoveTo(new Vector2(x0 + c, y0)); p.LineTo(new Vector2(x1 - c, y0));
            p.LineTo(new Vector2(x1, y0 + c)); p.LineTo(new Vector2(x1, y0 + (y1 - y0) * 0.36f));
            p.LineTo(new Vector2(x0, y0 + (y1 - y0) * 0.22f)); p.LineTo(new Vector2(x0, y0 + c));
            p.ClosePath();
            p.Fill();

            // Outer antique gold frame + inner hairline frame
            p.lineJoin = LineJoin.Miter;
            p.lineWidth = 1.8f;
            p.strokeColor = new Color(GoldLine.r, GoldLine.g, GoldLine.b, 0.92f);
            Oct(0f, c);
            p.Stroke();

            p.lineWidth = 0.9f;
            p.strokeColor = new Color(GoldHair.r, GoldHair.g, GoldHair.b, 0.38f);
            Oct(10f, c - 4f);
            p.Stroke();

            // Corner diamond rivets
            float stud = 19f;
            Dia(x0 + stud, y0 + stud, 3.2f, GlowWarm, default);
            Dia(x1 - stud, y0 + stud, 3.2f, GlowWarm, default);
            Dia(x0 + stud, y1 - stud, 3.2f, GlowWarm, default);
            Dia(x1 - stud, y1 - stud, 3.2f, GlowWarm, default);

            // Top & bottom center chronicle crest finials
            float midX = (x0 + x1) * 0.5f;
            Dia(midX, y0, 7.5f, SlateBg, GoldLine);
            Dia(midX, y0, 3.2f, GlowCore, default);
            Dia(midX, y1, 6.5f, SlateBg, GoldLine);
            Dia(midX, y1, 2.6f, GlowCore, default);
        }

        static void DrawSlateDivider(Painter2D p, Rect r)
        {
            if (r.width < 60f || r.height < 6f) return;
            float y = r.height * 0.5f;
            float midX = r.width * 0.5f;
            p.strokeColor = new Color(GoldLine.r, GoldLine.g, GoldLine.b, 0.48f);
            p.lineWidth = 1.2f;
            p.BeginPath(); p.MoveTo(new Vector2(12f, y)); p.LineTo(new Vector2(midX - 24f, y)); p.Stroke();
            p.BeginPath(); p.MoveTo(new Vector2(midX + 24f, y)); p.LineTo(new Vector2(r.width - 12f, y)); p.Stroke();

            // Flanking small diamond pips
            void SmallDia(float cx, float rad, Color fill, Color stroke)
            {
                p.BeginPath();
                p.MoveTo(new Vector2(cx, y - rad)); p.LineTo(new Vector2(cx + rad, y));
                p.LineTo(new Vector2(cx, y + rad)); p.LineTo(new Vector2(cx - rad, y));
                p.ClosePath();
                if (fill.a > 0f) { p.fillColor = fill; p.Fill(); }
                if (stroke.a > 0f) { p.strokeColor = stroke; p.lineWidth = 1.2f; p.Stroke(); }
            }
            SmallDia(midX - 14f, 3.2f, GoldLine, default);
            SmallDia(midX + 14f, 3.2f, GoldLine, default);
            SmallDia(midX, 7.2f, SlateBg, GoldLine);
            SmallDia(midX, 3.0f, GlowCore, default);
        }

        EchoCamera ec; Camera cam; Transform tr, player; Quaternion homeRot; float homeFov;
        Volume vol; DepthOfField dof; Bloom bloom;
        Step step = Step.TitleMenu;
        int sel;
        bool hasSave;
        string savedPlayerName = "鲁迪";
        float t, leave = -1f, namingBlend, continueNoticePulse;
        bool ready, crossfadeJump;
        Vector3 leaveFrom; Quaternion leaveRotFrom;
        Texture2D texVig, texBar, texGlow, texPlate;

        public static void Boot()
        {
            if (FindFirstObjectByType<EchoTitle>()) return;
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "FxLab") return;
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-notitle") >= 0) return;
            new GameObject("EchoTitle").AddComponent<EchoTitle>();
        }

        void DetectSave()
        {
            hasSave = false;
            savedPlayerName = EchoStory.PlayerName;
            var st = EchoStory.State;
            if (st != null && (st.Flags.Count > 0 || st.HasPos || st.Team.Count > 0))
            {
                hasSave = true;
                savedPlayerName = string.IsNullOrWhiteSpace(st.PlayerName) ? "鲁迪" : st.PlayerName;
            }
            else
            {
                var probe = new GameState();
                var sv = new SaveService(probe);
                if (sv.Exists && sv.Load())
                {
                    hasSave = true;
                    savedPlayerName = string.IsNullOrWhiteSpace(probe.PlayerName) ? "鲁迪" : probe.PlayerName;
                }
            }
            sel = hasSave ? 1 : 0;
        }

        // ------------------------------------------------------------------ textures
        static Texture2D Make(int w, int h, System.Func<float, float, float> alpha, Color c)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) { var col = c; col.a = Mathf.Clamp01(alpha((x + 0.5f) / w, (y + 0.5f) / h)); px[y * w + x] = col; }
            t.SetPixels32(px); t.Apply(false, true); return t;
        }
        static float Sm(float a, float b, float x) { x = Mathf.Clamp01((x - a) / (b - a)); return x * x * (3f - 2f * x); }

        void BuildTextures()
        {
            texVig = Make(256, 144, (u, v) => { var d = new Vector2((u - .5f) * 1.25f, (v - .5f) * 1.0f); float r = d.magnitude * 2f; return Sm(.55f, 1.25f, r) * .62f + Sm(.55f, 0f, v) * .30f; }, new Color(.02f, .03f, .04f));
            texBar = Make(256, 8, (u, v) => Mathf.Pow(Mathf.Sin(u * Mathf.PI), 1.6f) * .38f, Color.white);
            texPlate = Make(256, 128, (u, v) => { float x = (u - .5f) * 2f, y = (v - .5f) * 2f; float r = Mathf.Sqrt(x * x * .6f + y * y); return (1f - Sm(.25f, 1f, r)) * .55f; }, new Color(.02f, .03f, .05f));
            texGlow = Make(256, 256, (u, v) => { float r = Vector2.Distance(new Vector2(u, v), new Vector2(.5f, .5f)) * 2f; return Mathf.Pow(1f - Mathf.Clamp01(r), 2.2f) * .28f; }, new Color(1f, .94f, .8f));
        }

        // ------------------------------------------------------------------ view
        static VisualElement Abs(VisualElement parent, float l = 0, float t = 0, float r = 0, float b = 0)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore }; e.style.position = Position.Absolute; e.style.left = l; e.style.top = t; e.style.right = r; e.style.bottom = b; parent.Add(e); return e;
        }
        Label Text(VisualElement parent, string s, Font f, float size, float spacing, float alpha, bool glow)
        {
            var l = new Label(s) { pickingMode = PickingMode.Ignore };
            l.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromFont(f)); l.style.fontSize = size; l.style.letterSpacing = spacing; l.style.color = new Color(1, 1, 1, alpha);
            l.style.unityTextAlign = TextAnchor.MiddleCenter; l.style.whiteSpace = WhiteSpace.NoWrap;
            l.style.marginLeft = l.style.marginRight = l.style.marginTop = l.style.marginBottom = 0;
            l.style.paddingLeft = spacing > 0 ? spacing : 0; l.style.paddingRight = l.style.paddingTop = l.style.paddingBottom = 0;
            l.style.unityFontStyleAndWeight = FontStyle.Normal;
            if (glow) l.style.textShadow = new TextShadow { offset = Vector2.zero, blurRadius = 22f, color = new Color(1f, .93f, .75f, .55f) };
            parent.Add(l); return l;
        }

        void BuildUi()
        {
            DetectSave();
            BuildTextures();
            ps = ScriptableObject.CreateInstance<PanelSettings>(); ps.name = "EchoTitlePanel";
            ps.themeStyleSheet = Resources.Load<ThemeStyleSheet>("EchoTheme");
            ps.scaleMode = PanelScaleMode.ScaleWithScreenSize; ps.referenceResolution = new Vector2Int(1920, 1080); ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight; ps.match = 1f; ps.sortingOrder = 500f;
            ps.clearColor = false;
            doc = gameObject.AddComponent<UIDocument>(); doc.panelSettings = ps;
            var root = doc.rootVisualElement; root.style.position = Position.Absolute; root.style.left = 0; root.style.top = 0; root.style.right = 0; root.style.bottom = 0; root.pickingMode = PickingMode.Ignore;

            var vig = Abs(root); vig.style.backgroundImage = texVig; vig.style.unityBackgroundScaleMode = ScaleMode.StretchToFill;
            var plate = Abs(root); plate.style.backgroundImage = texPlate; plate.style.unityBackgroundScaleMode = ScaleMode.StretchToFill; plate.style.top = new Length(-4f, LengthUnit.Percent); plate.style.bottom = new Length(50f, LengthUnit.Percent); plate.name = "plate";
            var glow = Abs(root, 0, 0, 0, 0); glow.style.backgroundImage = texGlow; glow.style.unityBackgroundScaleMode = ScaleMode.StretchToFill; glow.style.top = new Length(-30, LengthUnit.Percent); glow.style.bottom = new Length(40, LengthUnit.Percent); glow.name = "glow";

            var cinzel = Resources.Load<Font>("Fonts/Cinzel-Regular"); var cinzelB = Resources.Load<Font>("Fonts/Cinzel-Bold") ?? cinzel;
            var serif = EchoVec.Serif ?? cinzel;

            // Title Logo (pure Octopath atmospheric title presentation — no naming clutter on TitleMenu)
            logoBox = Abs(root, 0, 0, 0, 0); logoBox.style.top = new Length(10f, LengthUnit.Percent); logoBox.style.bottom = StyleKeyword.Auto; logoBox.style.alignItems = Align.Center;
            eTitle = Text(logoBox, "ECHO", cinzelB, 150f, 24f, 1f, true);
            rule1 = new VisualElement { pickingMode = PickingMode.Ignore }; rule1.style.height = 4; rule1.style.width = 0; rule1.style.backgroundColor = new Color(1, 1, 1, .95f); rule1.style.marginTop = -6; rule1.style.marginBottom = 12; logoBox.Add(rule1);
            eSub = Text(logoBox, "VALLEY", cinzelB, 64f, 42f, 1f, true);

            // Title Menu: NEW GAME / CONTINUE / QUIT
            menuBox = Abs(root); menuBox.style.top = new Length(56f, LengthUnit.Percent); menuBox.style.bottom = StyleKeyword.Auto; menuBox.style.alignItems = Align.Center; menuBox.pickingMode = PickingMode.Ignore;
            for (int i = 0; i < Items.Length; i++)
            {
                int k = i;
                var row = new VisualElement(); row.style.width = 640; row.style.height = 70; row.style.alignItems = Align.Center; row.style.justifyContent = Justify.Center; row.pickingMode = PickingMode.Position;
                var bar = Abs(row); bar.style.backgroundImage = texBar; bar.style.unityBackgroundScaleMode = ScaleMode.StretchToFill; bar.style.top = 10; bar.style.bottom = 10;
                var dot = Abs(row); dot.style.left = 74; dot.style.top = 29; dot.style.right = StyleKeyword.Auto; dot.style.bottom = StyleKeyword.Auto; dot.style.width = 12; dot.style.height = 12; dot.style.backgroundColor = Color.white; dot.style.rotate = new Rotate(45f);
                var lab = Text(row, Items[i], serif, 32f, 7f, 1f, false);
                var frame = Abs(row, -Pad, -Pad, -Pad, -Pad); frame.generateVisualContent += ctx => DrawGlowFrame(ctx.painter2D, frame.contentRect, hov[k], act[k]); frames[i] = frame;
                if (i == 1)
                {
                    continueSub = new Label(hasSave ? $"旅人 · {savedPlayerName}" : "暂无存档") { pickingMode = PickingMode.Ignore };
                    continueSub.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromFont(serif));
                    continueSub.style.fontSize = 15f; continueSub.style.letterSpacing = 2f;
                    continueSub.style.color = hasSave ? new Color(1f, 0.85f, 0.45f, 0.85f) : new Color(0.8f, 0.8f, 0.8f, 0.42f);
                    continueSub.style.position = Position.Absolute; continueSub.style.right = 44f; continueSub.style.top = 0f; continueSub.style.bottom = 0f;
                    continueSub.style.unityTextAlign = TextAnchor.MiddleRight;
                    row.Add(continueSub);
                }
                row.RegisterCallback<PointerEnterEvent>(_ =>
                {
                    if (ready && step == Step.TitleMenu && !(k == 1 && !hasSave) && sel != k)
                    {
                        sel = k;
                        EchoSfx.PlayUiHover();
                    }
                });
                row.RegisterCallback<PointerDownEvent>(evt =>
                {
                    if (ready && step == Step.TitleMenu && evt.button == 0) { if (!(k == 1 && !hasSave)) sel = k; down[k] = true; act[k] = 1f; }
                });
                row.RegisterCallback<PointerUpEvent>(_ => down[k] = false);
                row.RegisterCallback<PointerLeaveEvent>(_ => down[k] = false);
                row.RegisterCallback<ClickEvent>(evt =>
                {
                    if (ready && step == Step.TitleMenu && evt.button == 0) ConfirmMenu(k);
                });
                menuBox.Add(row); rows[i] = row; bars[i] = bar; dots[i] = dot; labels[i] = lab;
            }

            // Naming Backdrop & Octopath-style Naming Modal Slate (shown ONLY after clicking NEW GAME)
            namingBackdrop = Abs(root);
            namingBackdrop.style.backgroundColor = new Color(0.01f, 0.012f, 0.02f, 0.74f);
            namingBackdrop.style.display = DisplayStyle.None;
            namingBackdrop.style.opacity = 0f;
            namingBackdrop.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (step == Step.Naming && evt.button == 1) CloseNaming();
            });

            nameModal = Abs(root);
            nameModal.style.alignItems = Align.Center;
            nameModal.style.justifyContent = Justify.Center;
            nameModal.style.display = DisplayStyle.None;
            nameModal.style.opacity = 0f;
            nameModal.pickingMode = PickingMode.Ignore;

            modalSlate = new VisualElement { pickingMode = PickingMode.Position };
            modalSlate.style.width = 980;
            modalSlate.style.height = StyleKeyword.Auto;
            modalSlate.generateVisualContent += ctx => DrawOctopathSlate(ctx.painter2D, modalSlate.contentRect);
            modalSlate.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (step == Step.Naming && evt.button == 1) CloseNaming();
            });
            nameModal.Add(modalSlate);

            var slateBody = new VisualElement { pickingMode = PickingMode.Ignore };
            slateBody.style.paddingLeft = 84;
            slateBody.style.paddingRight = 84;
            slateBody.style.paddingTop = 54;
            slateBody.style.paddingBottom = 52;
            slateBody.style.alignItems = Align.Center;
            modalSlate.Add(slateBody);

            // Epic chronicle header
            var kicker = Text(slateBody, "CHRONICLE   I", cinzel, 13f, 8f, 0.78f, false);
            kicker.style.color = new Color(0.95f, 0.78f, 0.42f, 0.9f);
            kicker.style.marginBottom = 8;

            var modalTitle = Text(slateBody, "铭刻旅人之名", serif, 38f, 12f, 1f, true);
            modalTitle.style.color = new Color(0.99f, 0.96f, 0.89f, 1f);
            modalTitle.style.textShadow = new TextShadow { offset = Vector2.zero, blurRadius = 28f, color = new Color(1f, 0.88f, 0.56f, 0.52f) };
            modalTitle.style.marginBottom = 4;

            var headerRule = new VisualElement { pickingMode = PickingMode.Ignore };
            headerRule.style.width = 640;
            headerRule.style.height = 18;
            headerRule.style.alignSelf = Align.Center;
            headerRule.style.marginTop = 12;
            headerRule.style.marginBottom = 32;
            headerRule.generateVisualContent += ctx => DrawSlateDivider(ctx.painter2D, headerRule.contentRect);
            slateBody.Add(headerRule);

            // Centered protagonist portrait crest
            var portraitBox = new VisualElement { pickingMode = PickingMode.Ignore };
            portraitBox.style.width = 96; portraitBox.style.height = 96; portraitBox.style.flexShrink = 0;
            portraitBox.style.marginBottom = 28;
            portraitBox.style.backgroundColor = new Color(0.045f, 0.055f, 0.09f, 0.96f);
            portraitBox.style.borderTopWidth = portraitBox.style.borderBottomWidth = portraitBox.style.borderLeftWidth = portraitBox.style.borderRightWidth = 1.6f;
            portraitBox.style.borderTopColor = portraitBox.style.borderBottomColor = portraitBox.style.borderLeftColor = portraitBox.style.borderRightColor = GoldLine;
            portraitBox.style.borderTopLeftRadius = portraitBox.style.borderBottomRightRadius = 14f;
            portraitBox.style.paddingLeft = portraitBox.style.paddingRight = portraitBox.style.paddingTop = portraitBox.style.paddingBottom = 7;
            portraitImg = new Image { pickingMode = PickingMode.Ignore };
            portraitImg.style.flexGrow = 1;
            portraitBox.Add(portraitImg);
            slateBody.Add(portraitBox);

            // Name input field (vertically & horizontally centered)
            nameField = new TextField { value = EchoStory.PresetNames[0], maxLength = 10 };
            nameField.style.width = 500;
            nameField.style.height = 58;
            nameField.style.alignSelf = Align.Center;
            nameField.style.justifyContent = Justify.Center;
            nameField.style.marginLeft = nameField.style.marginRight = nameField.style.marginTop = 0;
            nameField.style.marginBottom = 38;
            nameField.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromFont(serif));
            nameField.style.fontSize = 28f;
            nameField.style.letterSpacing = 4f;
            var tfInput = nameField.Q("unity-text-input");
            if (tfInput != null)
            {
                tfInput.style.height = Length.Percent(100);
                tfInput.style.marginLeft = tfInput.style.marginRight = tfInput.style.marginTop = tfInput.style.marginBottom = 0;
                tfInput.style.paddingLeft = 4f; tfInput.style.paddingRight = tfInput.style.paddingTop = tfInput.style.paddingBottom = 0;
                tfInput.style.backgroundColor = new Color(0.045f, 0.052f, 0.082f, 0.96f);
                tfInput.style.color = new Color(0.99f, 0.96f, 0.88f, 1f);
                tfInput.style.unityTextAlign = TextAnchor.MiddleCenter;
                tfInput.style.borderTopWidth = tfInput.style.borderBottomWidth = tfInput.style.borderLeftWidth = tfInput.style.borderRightWidth = 1.6f;
                tfInput.style.borderTopColor = tfInput.style.borderBottomColor = tfInput.style.borderLeftColor = tfInput.style.borderRightColor = GoldLine;
                tfInput.style.borderTopLeftRadius = tfInput.style.borderBottomRightRadius = 10f;
            }
            nameField.RegisterCallback<PointerEnterEvent>(_ => { if (step == Step.Naming) EchoSfx.PlayUiHover(); });
            nameField.RegisterCallback<FocusInEvent>(_ => { if (step == Step.Naming) EchoSfx.PlayUiActive(0.32f, 1.15f); });
            slateBody.Add(nameField);

            // Clean epic bottom action buttons
            var actionRow = new VisualElement { pickingMode = PickingMode.Ignore };
            actionRow.style.flexDirection = FlexDirection.Row;
            actionRow.style.justifyContent = Justify.Center;
            actionRow.style.alignItems = Align.Center;
            actionRow.style.width = Length.Percent(100);
            slateBody.Add(actionRow);

            backBtn = BuildSlateButton(actionRow, "返回", serif, false, ref backFrame,
                () => { backHov = 1f; EchoSfx.PlayUiHover(); },
                () => { backDown = false; backHov = 0f; },
                () => { backDown = true; backAct = 1f; },
                () => { backDown = false; },
                CloseNaming,
                () => backHov, () => backAct);
            backBtn.style.marginRight = 36;

            confirmBtn = BuildSlateButton(actionRow, "踏上旅途", serif, true, ref confirmFrame,
                () => { confirmHov = 1f; EchoSfx.PlayUiHover(); },
                () => { confirmDown = false; confirmHov = 0f; },
                () => { confirmDown = true; confirmAct = 1f; },
                () => { confirmDown = false; },
                ConfirmNamingAndStart,
                () => confirmHov, () => confirmAct);

            eFoot = Text(root, "ECHO VALLEY   ·   PIXELPIPE", cinzel, 20f, 6f, .5f, false);
            eFoot.style.position = Position.Absolute; eFoot.style.left = 0; eFoot.style.right = 0; eFoot.style.bottom = 34;

            veil = Abs(root); veil.style.backgroundColor = Color.black; veil.pickingMode = PickingMode.Position;
        }

        VisualElement BuildSlateButton(VisualElement parent, string text, Font font, bool primary, ref VisualElement frameOut,
            System.Action onEnter, System.Action onLeave, System.Action onDown, System.Action onUp, System.Action onClick,
            System.Func<float> getHov, System.Func<float> getAct)
        {
            var btn = new VisualElement { pickingMode = PickingMode.Position };
            btn.style.width = primary ? 270 : 196;
            btn.style.height = 54;
            btn.style.flexShrink = 0;
            btn.style.alignItems = Align.Center;
            btn.style.justifyContent = Justify.Center;
            var frame = Abs(btn, -16f, -16f, -16f, -16f);
            frame.generateVisualContent += ctx => DrawButtonGlow(ctx.painter2D, frame.contentRect, getHov(), getAct(), primary);
            frameOut = frame;
            var lab = Text(btn, text, font, primary ? 22f : 19f, primary ? 6f : 4f, primary ? 1f : 0.88f, primary);
            lab.style.width = Length.Percent(100);
            lab.style.height = Length.Percent(100);
            lab.style.color = primary ? new Color(1f, 0.96f, 0.84f, 1f) : new Color(0.92f, 0.88f, 0.80f, 0.9f);
            btn.RegisterCallback<PointerEnterEvent>(_ => { if (step == Step.Naming) onEnter(); });
            btn.RegisterCallback<PointerLeaveEvent>(_ => onLeave());
            btn.RegisterCallback<PointerDownEvent>(evt => { if (step == Step.Naming && evt.button == 0) onDown(); });
            btn.RegisterCallback<PointerUpEvent>(_ => onUp());
            btn.RegisterCallback<ClickEvent>(evt => { if (step == Step.Naming && evt.button == 0) onClick(); });
            parent.Add(btn);
            return btn;
        }

        void TryBindPortrait()
        {
            if (portraitImg == null || portraitImg.image != null) return;
            Sprite sp = null;
            var hud = FindFirstObjectByType<EchoHud>();
            if (hud && hud.portrait) sp = hud.portrait;
            if (!sp && player)
            {
                var sr = player.GetComponentInChildren<SpriteRenderer>();
                if (sr) sp = sr.sprite;
            }
            if (!sp || !sp.texture) return;
            var tex = sp.texture;
            var trRect = sp.textureRect;
            float tw = tex.width, th = tex.height;
            float side = trRect.width * 0.92f, cx = trRect.x + trRect.width * 0.5f, top = trRect.y + trRect.height * 0.995f;
            portraitImg.image = tex;
            portraitImg.scaleMode = ScaleMode.StretchToFill;
            portraitImg.uv = new Rect((cx - side * 0.5f) / tw, (top - side) / th, side / tw, side / th);
        }

        // ------------------------------------------------------------------ flow
        static AudioSource music;
        /// <summary>The valley theme: starts on the title screen, loops for the whole session and sits lower under the game.</summary>
        IEnumerator Music()
        {
            if (!music)
            {
                var clip = Resources.Load<AudioClip>("Music/bgm_valley"); if (!clip) yield break;
                var g = new GameObject("EchoMusic"); DontDestroyOnLoad(g);
                music = g.AddComponent<AudioSource>(); music.clip = clip; music.loop = true; music.spatialBlend = 0f; music.volume = 0f; music.ignoreListenerPause = true; music.Play();
            }
            while (music)
            {
                float want = step == Step.Leaving || !this ? .35f : .9f; if (!this) { want = .35f; }
                music.volume = Mathf.MoveTowards(music.volume, want, Time.unscaledDeltaTime * (step == Step.Leaving ? .35f : .3f));
                if (!this) yield break;
                yield return null;
            }
        }

        void Awake() { EchoMotes.Boost = 1f; DontDestroyOnLoad(gameObject); BuildUi(); StartCoroutine(Music()); EchoPlayer.Locked = true; EchoHud.Visible = false; }

        IEnumerator Start()
        {
            while (true)
            {
                ec = FindFirstObjectByType<EchoCamera>(); var p = FindFirstObjectByType<EchoPlayer>();
                if (ec && p && ec.target && Time.timeSinceLevelLoad > 2.5f) { player = p.transform; break; }
                yield return null;
            }
            yield return null; yield return null;
            TryBindPortrait();
            cam = ec.GetComponent<Camera>(); tr = ec.transform; homeRot = tr.rotation; homeFov = cam.fieldOfView; ec.enabled = false;
            var go = new GameObject("TitleDof"); go.transform.SetParent(transform, false);
            vol = go.AddComponent<Volume>(); vol.isGlobal = true; vol.priority = 200f; vol.weight = 1f;
            var prof = ScriptableObject.CreateInstance<VolumeProfile>(); vol.sharedProfile = prof; dof = prof.Add<DepthOfField>(true);
            dof.mode.Override(DepthOfFieldMode.Bokeh); dof.focalLength.Override(210f); dof.aperture.Override(Aperture); dof.bladeCount.Override(7); dof.bladeCurvature.Override(.9f); dof.bladeRotation.Override(0f); dof.focusDistance.Override(10f);
            bloom = prof.Add<Bloom>(true); bloom.threshold.Override(.85f); bloom.intensity.Override(.9f); bloom.scatter.Override(.75f); bloom.highQualityFiltering.Override(true);
            t = 0f; ready = true;
        }

        void OpenNaming()
        {
            step = Step.Naming;
            if (namingBackdrop != null) namingBackdrop.style.display = DisplayStyle.Flex;
            if (nameModal != null) nameModal.style.display = DisplayStyle.Flex;
            TryBindPortrait();
            EchoSfx.PlayUiOpen();
        }

        void CloseNaming()
        {
            if (step != Step.Naming) return;
            nameField?.Blur();
            step = Step.TitleMenu;
            EchoSfx.PlayUiBack();
        }

        void ConfirmNamingAndStart()
        {
            if (step != Step.Naming) return;
            nameField?.Blur();
            string chosen = nameField != null ? nameField.value : "鲁迪";
            if (string.IsNullOrWhiteSpace(chosen)) chosen = "鲁迪";
            EchoLife.ResetForNewGame(chosen);
            EchoSfx.PlayUiActive(0.56f, 1.05f);
            StartLeaveTransition();
        }

        void ConfirmMenu(int index)
        {
            if (step != Step.TitleMenu) return;
            sel = index;
            if (sel == 0)
            {
                OpenNaming();
                return;
            }
            if (sel == 1)
            {
                if (!hasSave)
                {
                    EchoSfx.Play("error", 0.55f, 1f);
                    continueNoticePulse = 1f;
                    return;
                }
                EchoLife.LoadContinueGame();
                EchoSfx.PlayUiActive(0.56f, 1.05f);
                StartLeaveTransition();
                return;
            }
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        void StartLeaveTransition()
        {
            step = Step.Leaving;
            leave = 0f;
            leaveFrom = tr.position;
            leaveRotFrom = tr.rotation;
            var homePos = ec.target.position + ec.offset * ec.Cur;
            crossfadeJump = Vector3.Distance(leaveFrom, homePos) > 16f;
            Debug.Log($"[Title] entering valley: name={EchoStory.PlayerName} jumpFade={crossfadeJump}");
        }

        Vector3 TitlePose(float time, out Quaternion rot)
        {
            float push = 1f - .07f * (1f - Mathf.Exp(-time / 7f));
            float fov = cam.fieldOfView * Mathf.Deg2Rad;
            float dist = ViewHeight * push / (2f * Mathf.Tan(fov * .5f));
            float yaw = homeRot.eulerAngles.y + Mathf.Sin(time * .11f) * 7f - 3f;
            var fwd = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            var look = player.position + Vector3.up * (1.0f + ViewHeight * LookK) + Quaternion.Euler(0, yaw, 0) * Vector3.right * Mathf.Sin(time * .09f) * .5f;
            float pr = Pitch * Mathf.Deg2Rad;
            var pos = look - fwd * (Mathf.Cos(pr) * dist) + Vector3.up * (Mathf.Sin(pr) * dist);
            rot = Quaternion.LookRotation(look - pos, Vector3.up);
            if (dof != null) dof.focusDistance.value = Vector3.Dot(player.position + Vector3.up * .8f - pos, rot * Vector3.forward);
            return pos;
        }

        void Update()
        {
            if (!ready || veil == null || !tr || !ec || !player) return;
            t += Time.unscaledDeltaTime; EchoPlayer.Locked = true; EchoHud.Visible = false;
            float fade = Sm(0.2f, 2.6f, t), logoA = Sm(1.6f, 3.4f, t), menuA = Sm(3.0f, 3.9f, t), ruleW = Sm(1.8f, 3.6f, t);
            float outA = step == Step.Leaving ? 1f - Sm(0f, .55f, leave) : 1f;

            namingBlend = Mathf.MoveTowards(namingBlend, step == Step.Naming ? 1f : 0f, Time.unscaledDeltaTime * 5.2f);
            if (continueNoticePulse > 0f) continueNoticePulse = Mathf.MoveTowards(continueNoticePulse, 0f, Time.unscaledDeltaTime * 1.8f);

            // camera
            Quaternion rot; Vector3 pos = TitlePose(t, out rot);
            if (step == Step.Leaving)
            {
                leave += Time.unscaledDeltaTime;
                float k = Sm(0f, 1.6f, leave);
                var homePos = ec.target.position + ec.offset * ec.Cur;
                pos = Vector3.Lerp(leaveFrom, homePos, k); rot = Quaternion.Slerp(leaveRotFrom, homeRot, k);
                dof.aperture.value = Mathf.Lerp(Aperture, 32f, Sm(.2f, 1.3f, leave));
                float dip = crossfadeJump ? Mathf.Sin(Mathf.Clamp01(leave / 1.15f) * Mathf.PI) * 0.85f : 0f;
                veil.style.backgroundColor = new Color(0, 0, 0, dip);
                fade = 1f;
                if (leave >= 1.6f) { Finish(); return; }
            }
            tr.SetPositionAndRotation(pos, rot);

            // ui visibility & animation
            if (step != Step.Leaving) veil.style.backgroundColor = new Color(0, 0, 0, 1f - fade);
            veil.pickingMode = fade < .98f && step != Step.Leaving ? PickingMode.Position : PickingMode.Ignore;

            float titleVis = (1f - namingBlend) * outA;
            logoBox.style.opacity = logoA * outA * (1f - namingBlend * 0.78f);
            logoBox.style.translate = new Translate(0, (1f - logoA) * 14f - namingBlend * 22f, 0);
            float tw = eTitle.resolvedStyle.width; if (float.IsNaN(tw) || tw < 100f) tw = 760f;
            rule1.style.width = Mathf.Lerp(0f, tw - 30f, ruleW);

            menuBox.style.opacity = menuA * titleVis;
            menuBox.style.display = titleVis > 0.01f ? DisplayStyle.Flex : DisplayStyle.None;
            eFoot.style.opacity = .5f * logoA * outA;

            float modalA = namingBlend * outA;
            if (namingBackdrop != null)
            {
                namingBackdrop.style.opacity = modalA;
                namingBackdrop.style.display = modalA > 0.01f ? DisplayStyle.Flex : DisplayStyle.None;
                namingBackdrop.pickingMode = step == Step.Naming ? PickingMode.Position : PickingMode.Ignore;
            }
            if (nameModal != null)
            {
                nameModal.style.opacity = modalA;
                nameModal.style.display = modalA > 0.01f ? DisplayStyle.Flex : DisplayStyle.None;
                nameModal.style.translate = new Translate(0, (1f - namingBlend) * 16f, 0);
            }

            // input per phase
            if (step == Step.TitleMenu && menuA > .95f)
            {
                if (Input.GetKeyDown(KeyCode.W) || Input.GetKeyDown(KeyCode.UpArrow))
                {
                    sel = (sel + Items.Length - 1) % Items.Length;
                    if (sel == 1 && !hasSave) sel = (sel + Items.Length - 1) % Items.Length;
                    EchoSfx.PlayUiHover();
                }
                if (Input.GetKeyDown(KeyCode.S) || Input.GetKeyDown(KeyCode.DownArrow))
                {
                    sel = (sel + 1) % Items.Length;
                    if (sel == 1 && !hasSave) sel = (sel + 1) % Items.Length;
                    EchoSfx.PlayUiHover();
                }
                if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.E) || Input.GetKeyDown(KeyCode.KeypadEnter))
                {
                    act[sel] = 1f;
                    ConfirmMenu(sel);
                }
            }
            else if (step == Step.Naming && namingBlend > 0.7f)
            {
                bool typingName = nameField != null && doc != null && doc.rootVisualElement?.focusController?.focusedElement != null;
                if (Input.GetKeyDown(KeyCode.Escape))
                {
                    CloseNaming();
                }
                else if (typingName)
                {
                    if ((Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) && string.IsNullOrEmpty(Input.compositionString))
                        nameField.Blur();
                }
                else
                {
                    if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
                    {
                        confirmAct = 1f;
                        ConfirmNamingAndStart();
                    }
                }
            }

            // Animate TitleMenu rows
            for (int i = 0; i < Items.Length; i++)
            {
                bool disabled = i == 1 && !hasSave;
                bool on = i == sel && !disabled;
                float pulse = .82f + .18f * Mathf.Sin(Time.unscaledTime * 3f);
                labels[i].style.opacity = disabled ? 0.25f : (on ? 1f : .48f);
                bars[i].style.opacity = on ? pulse : 0f;
                dots[i].style.opacity = on ? pulse : 0f;
                if (i == 1 && continueSub != null)
                {
                    continueSub.style.color = hasSave
                        ? new Color(1f, 0.85f, 0.45f, on ? 0.95f : 0.6f)
                        : Color.Lerp(new Color(0.8f, 0.8f, 0.8f, 0.35f), new Color(1f, 0.45f, 0.38f, 0.95f), continueNoticePulse);
                }
                hov[i] = Mathf.MoveTowards(hov[i], on ? (.8f + .2f * Mathf.Sin(Time.unscaledTime * 2.4f)) : 0f, Time.unscaledDeltaTime * (on ? 7f : 4f));
                if (!down[i]) act[i] = Mathf.MoveTowards(act[i], 0f, Time.unscaledDeltaTime * 2.2f);
                frames[i].MarkDirtyRepaint();
            }

            // Animate Naming Slate buttons
            if (!backDown) backAct = Mathf.MoveTowards(backAct, 0f, Time.unscaledDeltaTime * 2.8f);
            if (!confirmDown) confirmAct = Mathf.MoveTowards(confirmAct, 0f, Time.unscaledDeltaTime * 2.8f);
            backFrame?.MarkDirtyRepaint();
            confirmFrame?.MarkDirtyRepaint();
        }

        void Finish()
        {
            ec.enabled = true; ec.Resume(ec.target.position + ec.offset * ec.Cur); tr.rotation = homeRot; cam.fieldOfView = homeFov;
            EchoPlayer.Locked = false; if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-nohud") < 0) EchoHud.Visible = true;
            if (music) music.volume = .35f;
            EchoMotes.Boost = 0f; Destroy(gameObject);
        }

        void OnDestroy()
        {
            if (vol && vol.sharedProfile) { Destroy(vol.sharedProfile); vol.sharedProfile = null; }
            if (ps) Destroy(ps);
            if (texVig) Destroy(texVig);
            if (texBar) Destroy(texBar);
            if (texGlow) Destroy(texGlow);
            if (texPlate) Destroy(texPlate);
        }
    }
}
