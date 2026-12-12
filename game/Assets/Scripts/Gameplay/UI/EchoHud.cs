using System.Collections.Generic;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace EchoDemo
{
    /// <summary>Exploration HUD in the one warm "travel journal" skin of the project (docs/task-ui-unify.md): quest tracker in the
    /// right column, round minimap with a place cartouche and the clock top right, the player card top left, an "E" prompt over
    /// whatever can be talked to, a dialogue pane with typewriter text, area banner, item toasts and the key hints. Built with UI
    /// Toolkit: structure in Assets/UI2/Resources/EchoHud.uxml, layout, type and colour in Echo.uss (1600x900 reference canvas), the glass frames, bars and
    /// bronze icons drawn as vectors by EchoVec; this class holds the logic and pushes state into the elements. All text is the bundled serif (EchoFont).</summary>
    [DefaultExecutionOrder(50)]
    public partial class EchoHud : MonoBehaviour
    {
        public Transform player; public Camera main; public EchoTimeOfDay timeOfDay; public UIDocument doc; public Sprite portrait;
        public static bool Visible = true;
        static EchoHud I;
        public static Vector3? PlayerPos => I && I.player ? I.player.position : (Vector3?)null;

        // ------------------------------------------------------------------ state
        EchoInteractable near, talking; EchoStory.Entry entry; string[] lines; int li; float typed; bool typing;
        string zone, bannerText; float bannerT = -10f;
        readonly List<(string text, float t)> toasts = new();
        bool questFull, lastDusk; float clock = 9 * 60 + 20; string lastStep;
        Camera mini; RenderTexture miniRt;
        // Ortho half-size of the minimap camera in world units. It was 30 while the picture was a 168 px square; the compass disc is
        // 142 px, so it shrinks with it (30 * 142/168) and one world unit keeps the same number of minimap pixels it had before.
        const float MiniR = 25.36f;

        public float Clock { get => clock; set => clock = value; }
        public static bool InDialogue => I && I.talking;
        static int hudHoverCount;
        public static bool AnyUiBlockingWorldCast =>
            MenuOpen || InDialogue || EchoCapture.IsOpen || EchoShopkeeper.IsOpen || hudHoverCount > 0;
        static void TrackHover(VisualElement e)
        {
            if (e == null) return;
            e.RegisterCallback<PointerEnterEvent>(_ =>
            {
                hudHoverCount++;
                if (Visible && !EchoBattle.Active && !MenuOpen && !InDialogue) EchoSfx.PlayUiHover(0.20f);
            });
            e.RegisterCallback<PointerLeaveEvent>(_ => hudHoverCount = Mathf.Max(0, hudHoverCount - 1));
        }

        public static void Toast(string text) { if (I) I.toasts.Add((text, Time.time)); }
        public static void Banner(string text) { if (I) { I.bannerText = text; I.bannerT = Time.time; } }

        void Awake()
        {
            I = this;
            hudHoverCount = 0;
            // the shared vector panel (EchoVec) and the HUD page of Assets/UI2/Resources replace whatever the scene serialised
            if (!doc) doc = GetComponent<UIDocument>(); if (!doc) doc = gameObject.AddComponent<UIDocument>();
            doc.panelSettings = EchoVec.Panel(); doc.visualTreeAsset = Resources.Load<VisualTreeAsset>("EchoHud");
        }
        void OnDestroy()
        {
            if (I == this) I = null;
            hudHoverCount = 0;
            EchoPlayer.Locked = false;
            EchoStory.Fired -= OnFlag;
            if (mini) mini.targetTexture = null;
            if (mapCam) mapCam.targetTexture = null;
            if (miniRt) { if (RenderTexture.active == miniRt) RenderTexture.active = null; miniRt.Release(); Destroy(miniRt); miniRt = null; }
            if (mapRt) { if (RenderTexture.active == mapRt) RenderTexture.active = null; mapRt.Release(); Destroy(mapRt); mapRt = null; }
        }

        void Start()
        {
            if (!main) main = Camera.main;
            var a = System.Environment.GetCommandLineArgs(); if (System.Array.IndexOf(a, "-nohud") >= 0) Visible = false;
            BindView();
            if (EchoTerrain.Active) MakeMini();
            EchoStory.Fired += OnFlag;
            if (timeOfDay) { lastDusk = timeOfDay.Dusk; clock = lastDusk ? 18 * 60 + 40 : 9 * 60 + 20; }
        }

        void MakeMini()
        {
            var g = new GameObject("MiniMapCam"); g.transform.SetParent(transform, false);
            mini = g.AddComponent<Camera>(); mini.orthographic = true; mini.orthographicSize = MiniR; mini.cullingMask = (1 << 0) | (1 << 8) | (1 << EchoTerrain.WalkLayer);
            mini.clearFlags = CameraClearFlags.SolidColor; mini.backgroundColor = new Color(0.1f, 0.13f, 0.1f); mini.farClipPlane = 140; mini.nearClipPlane = 0.5f;
            mini.allowHDR = false; mini.allowMSAA = false; mini.depth = -10;
            miniRt = new RenderTexture(256, 256, 16) { filterMode = FilterMode.Bilinear };   mini.targetTexture = miniRt;
            g.transform.rotation = Quaternion.Euler(90, 0, 0);
            miniImg.style.backgroundImage = Background.FromRenderTexture(miniRt);
        }

        // ------------------------------------------------------------------ logic
        void OnFlag(string flag)
        {
            if (flag == "garden_watered") Banner("第一幕推进 · 院外花苗已浇灌");
            else if (flag == "first_capture") Banner("伙伴契约达成");
            else if (flag == "zone_castle") Banner("探索发现 · 祭坛的低语");
        }

        void Update()
        {
            EchoFrameStats.Tick();
            if (Input.GetKeyDown(KeyCode.F3)) EchoDisplay.SetShowFps(!EchoDisplay.ShowFps);
            if (!player) return;
            if (EchoBattle.Active) { hudHoverCount = 0; if (menuOpen) ToggleMenu(false); return; }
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
                if (typing) { typed += Time.deltaTime * 38f; if (typed >= EchoStory.Format(lines[li]).Length) { typed = EchoStory.Format(lines[li]).Length; typing = false; } }
                if (Input.GetKeyDown(KeyCode.E) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space) || Input.GetMouseButtonDown(0)) Advance();
                return;
            }
            near = EchoInteractable.Nearest(player.position);
            if (near && Visible && !EchoCapture.IsOpen && !EchoShopkeeper.IsOpen && Input.GetKeyDown(KeyCode.E)) Begin(near);
        }

        public static void Interact() { if (I && !I.talking) { I.near = EchoInteractable.Nearest(I.player.position); if (I.near) I.Begin(I.near); } }

        public static void Close() { if (I && I.talking) { var w = I.talking; I.talking = null; EchoPlayer.Locked = false; w.Hold(false, I.player.position); I.entry = null; } }

        void Begin(EchoInteractable who)
        {
            entry = EchoStory.Pick(who.id); if (entry == null) return;
            talking = who; lines = entry.lines; li = 0; typed = 0; typing = true; EchoPlayer.Locked = true;
            who.Hold(true, player.position);
            var pl = player.GetComponent<EchoPlayer>(); if (pl) { pl.Face(who.transform.position); pl.Gesture("interact_", 0.5f); }   // the exported interact clip opens a conversation
        }

        void Advance()
        {
            string formatted = EchoStory.Format(lines[li] ?? "");
            int bar = formatted.IndexOf('|');
            string body = bar > 0 ? formatted.Substring(bar + 1) : formatted;
            if (typing) { typed = body.Length; typing = false; return; }
            if (++li < lines.Length) { typed = 0; typing = true; EchoSfx.PlayUiHover(0.24f, 0.92f); return; }
            var who = talking; talking = null; EchoPlayer.Locked = false; who.Hold(false, player.position);
            EchoStory.Fire(entry.fire); entry = null;
            EchoSfx.PlayUiClose(0.32f);
        }

        bool Target(string t, out Vector3 pos)
        {
            pos = default; if (string.IsNullOrEmpty(t)) return false;
            if (EchoStory.TryGetAnchorTarget(t, out pos)) return true;
            if (t[0] == '@') { var p = t.Substring(1).Split(','); pos = new Vector3(float.Parse(p[0]), 0, float.Parse(p[1])); return true; }
            if (t == "herb") { float bd = float.MaxValue; foreach (var i in EchoInteractable.All) { if (!i.Pickup) continue; float d = (i.transform.position - player.position).sqrMagnitude; if (d < bd) { bd = d; pos = i.transform.position; } } return bd < float.MaxValue; }
            var it = EchoInteractable.Find(t); if (!it) return false; pos = it.transform.position; return true;
        }

        // ------------------------------------------------------------------ view
        /// <summary>EchoHud.Menu.cs (not part of this task) still asks for the old bag-cell class names; the skin calls the same two
        /// pieces `slot` (the frame) and `on` (picked). Add the skin class beside the old one, never instead of it.</summary>
        static readonly Dictionary<string, string> SkinClass = new() { { "item", "slot" }, { "sel", "on" } };   // the pixel skin: a bag cell is a `.slot`, the picked one `.on`

        static VisualElement E(string cls, VisualElement parent = null)
        {
            var e = new VisualElement();
            foreach (var c in cls.Split(' ')) if (c.Length > 0) { e.AddToClassList(c); if (SkinClass.TryGetValue(c, out var k)) e.AddToClassList(k); }
            EchoVec.Dress(e); parent?.Add(e); return e;
        }
        static Label L(string text, string cls, VisualElement parent = null)
        {
            var l = new Label(text) { enableRichText = false }; foreach (var c in cls.Split(' ')) if (c.Length > 0) l.AddToClassList(c); EchoVec.Dress(l); parent?.Add(l); return l;
        }

        VisualElement root, hud, miniEl, clockRow, questEl, questRows, miniImg, miniTarget, sunEl, bannerEl, toastsEl, cardEl, hintsEl, promptEl, dlgEl, dlgTab, dlgPortrait, dlgNext, zoneEl, hpBar;
        VisualElement bubbleWrap; EchoVec.Gfx bubbleGfx, bubbleNextGfx; Label bubbleWho, bubbleText; string bubbleGeomSig;
        Label cardNameEl, questTitle, questToggle, zoneLabel, clockEl, bannerLabel, hintE, dlgWho, dlgText;
        readonly List<VisualElement> toastEls = new(); string questSig;

        void BindView()
        {
            if (!doc) return;
            root = doc.rootVisualElement; hud = root.Q("hud");
            if (hud == null) { Debug.LogWarning("[UI] EchoHud page missing"); return; }
            EchoVec.FontOn(root); EchoVec.DressTree(root);
            questEl = hud.Q("quest"); questRows = hud.Q("quest-rows"); questTitle = hud.Q<Label>("quest-title"); questToggle = hud.Q<Label>("quest-toggle");
            miniEl = hud.Q("mini"); clockRow = hud.Q("clock-row"); miniImg = hud.Q("mini-img"); miniTarget = hud.Q("mini-target"); zoneEl = hud.Q("plate-zone"); zoneLabel = hud.Q<Label>("zone"); clockEl = hud.Q<Label>("clock"); sunEl = hud.Q("sun");
            bannerEl = hud.Q("banner"); bannerLabel = hud.Q<Label>("banner-text");
            toastsEl = hud.Q("toasts"); cardEl = hud.Q("card"); cardNameEl = hud.Q<Label>("card-name") ?? hud.Q<Label>(null, "card-name"); hintsEl = hud.Q("hints"); hintE = hud.Q<Label>("hint-e");
            promptEl = hud.Q("prompt");
            dlgEl = hud.Q("dlg"); dlgTab = hud.Q("dlg-tab"); dlgWho = hud.Q<Label>("dlg-who"); dlgPortrait = hud.Q("dlg-portrait"); dlgText = hud.Q<Label>("dlg-text"); dlgNext = hud.Q("dlg-next");
            BuildSpeechBubble();
            if (portrait) SetHead(hud.Q<Image>("card-head"), portrait);
            hpBar = hud.Q(null, "bar-hp"); hpFill = hud.Q("hp-fill"); hpText = hud.Q<Label>("hp-text"); mpFill = hud.Q("mp-fill"); mpText = hud.Q<Label>("mp-text"); BuildSpells(hud.Q("spells"));
            BindHudMouse();
            BindMenu(); Show(menuEl, false); Show(dlgEl, false); fpsEl = hud.Q("fps"); fpsMain = hud.Q<Label>("fps-main"); fpsSub = hud.Q<Label>("fps-sub"); fpsGraph = hud.Q("fps-graph"); fpsGraph.generateVisualContent += PaintFpsGraph;
        }

        void BindHudMouse()
        {
            if (cardEl != null) { TrackHover(cardEl); cardEl.RegisterCallback<ClickEvent>(_ => { if (!talking && !EchoBattle.Active) { EchoCapture.TogglePanel(); EchoSfx.PlayUiActive(0.42f); } }); }
            if (miniEl != null) { TrackHover(miniEl); miniEl.RegisterCallback<ClickEvent>(_ => { if (!talking && !EchoBattle.Active) { OpenMenu(1); EchoSfx.PlayUiActive(0.42f); } }); }
            if (questEl != null) { TrackHover(questEl); questEl.RegisterCallback<ClickEvent>(_ => { if (!talking && !EchoBattle.Active) { OpenMenu(2); EchoSfx.PlayUiActive(0.42f); } }); }
            var rowE = hud.Q("hint-row-e");
            if (rowE != null) { TrackHover(rowE); rowE.RegisterCallback<ClickEvent>(_ => { if (!talking && !menuOpen && !EchoBattle.Active) { EchoSfx.PlayUiActive(0.40f); Interact(); } }); }
            var rowTab = hud.Q("hint-row-tab");
            if (rowTab != null) { TrackHover(rowTab); rowTab.RegisterCallback<ClickEvent>(_ => { if (!talking && !EchoBattle.Active) { ToggleMenu(!menuOpen); } }); }
            var rowT = hud.Q("hint-row-t");
            if (rowT != null) { TrackHover(rowT); rowT.RegisterCallback<ClickEvent>(_ => { if (!talking && !EchoBattle.Active) { EchoCapture.TogglePanel(); EchoSfx.PlayUiActive(0.42f); } }); }
        }

        void BuildSpeechBubble()
        {
            bubbleWrap = new VisualElement { name = "dlg-bubble-wrap", pickingMode = PickingMode.Ignore };
            bubbleWrap.style.position = Position.Absolute;
            bubbleWrap.style.left = 0; bubbleWrap.style.top = 0; bubbleWrap.style.right = 0; bubbleWrap.style.bottom = 0;
            EchoVec.FontOn(bubbleWrap);
            if (dlgEl != null && dlgEl.parent == hud) hud.Insert(hud.IndexOf(dlgEl) + 1, bubbleWrap);
            else hud.Add(bubbleWrap);

            bubbleGfx = new EchoVec.Gfx();
            bubbleWrap.Add(bubbleGfx);

            bubbleWho = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
            bubbleWho.style.position = Position.Absolute;
            bubbleWho.style.fontSize = 18;
            bubbleWho.style.color = new Color(0.141f, 0.114f, 0.094f, 1f); // #241D18 dark charcoal ink
            bubbleWho.style.unityTextAlign = TextAnchor.MiddleLeft;
            bubbleWho.style.letterSpacing = 1.5f;
            bubbleWho.style.whiteSpace = WhiteSpace.NoWrap;
            bubbleWho.style.marginLeft = bubbleWho.style.marginRight = bubbleWho.style.marginTop = bubbleWho.style.marginBottom = 0;
            bubbleWho.style.paddingLeft = bubbleWho.style.paddingRight = bubbleWho.style.paddingTop = bubbleWho.style.paddingBottom = 0;
            bubbleWho.style.textShadow = new TextShadow { offset = Vector2.zero, blurRadius = 0f, color = Color.clear };
            bubbleWrap.Add(bubbleWho);

            bubbleText = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
            bubbleText.style.position = Position.Absolute;
            bubbleText.style.fontSize = 22;
            bubbleText.style.color = new Color(0.118f, 0.094f, 0.078f, 1f); // #1E1814 dark sepia-black ink
            bubbleText.style.unityTextAlign = TextAnchor.UpperLeft;
            bubbleText.style.letterSpacing = 0.8f;
            bubbleText.style.whiteSpace = WhiteSpace.Normal;
            bubbleText.style.marginLeft = bubbleText.style.marginRight = bubbleText.style.marginTop = bubbleText.style.marginBottom = 0;
            bubbleText.style.paddingLeft = bubbleText.style.paddingRight = bubbleText.style.paddingTop = bubbleText.style.paddingBottom = 0;
            bubbleText.style.textShadow = new TextShadow { offset = new Vector2(0f, 0.5f), blurRadius = 0f, color = new Color(1f, 0.98f, 0.94f, 0.35f) };
            bubbleWrap.Add(bubbleText);

            bubbleNextGfx = new EchoVec.Gfx();
            bubbleNextGfx.draw = (p, w, h) =>
            {
                float cx = w * 0.5f, cy = h * 0.5f;
                var ink = new Color(0.14f, 0.115f, 0.095f, 0.96f);
                var paper = new Color(0.875f, 0.843f, 0.776f, 1f);
                EchoVec.Poly(p, EchoVec.Dia(cx, cy, 6.6f), paper, ink, 1.6f);
                EchoVec.Poly(p, EchoVec.Dia(cx, cy, 2.9f), ink, default, 0f);
            };
            bubbleWrap.Add(bubbleNextGfx);
            Show(bubbleWrap, false);
        }

        VisualElement spellsEl, hpFill, mpFill; Label hpText, mpText;
        readonly VisualElement[] spellCells = new VisualElement[EchoMagic.FormNames.Length], spellBoxes = new VisualElement[EchoMagic.FormNames.Length];

        static readonly string[] SpellIcons = { "i-drop", "i-drop2", "i-mist", "i-fire", "i-wind", "i-heal" };

        void BuildSpells(VisualElement host)
        {
            spellsEl = host; if (host == null) return;
            for (int i = 0; i < EchoMagic.FormNames.Length; i++)
            {
                int formIdx = i;
                var cell = E("spell", host); var box = E("slot-dark cell ui-btn", cell);
                int key = System.Array.IndexOf(EchoCast.Slots, i);   // §507: one water spell; the old forms 1 and 2 have no slot
                if (key < 0) cell.style.display = DisplayStyle.None;
                else
                {
                    box.pickingMode = PickingMode.Position;
                    TrackHover(box);
                    box.RegisterCallback<ClickEvent>(_ =>
                    {
                        if (talking || menuOpen || EchoBattle.Active) return;
                        if (EchoMagic.Unlocked(formIdx)) { EchoMagic.Form = formIdx; EchoSfx.PlayUiActive(0.44f, 1.08f); }
                    });
                }
                E("icon " + SpellIcons[i], box); L((key + 1).ToString(), "cell-key", box);
                spellCells[i] = cell; spellBoxes[i] = box;
            }
        }

        void DrawSpells()
        {
            if (cardNameEl != null)
            {
                string pn = EchoStory.PlayerName;
                if (cardNameEl.text != pn) cardNameEl.text = pn;
            }
            for (int i = 0; i < spellCells.Length; i++)
            {
                bool un = EchoMagic.Unlocked(i), on = un && i == EchoMagic.Form;
                spellBoxes[i].EnableInClassList("on", on);   // skin .slot.on: 2 px gold rim
                spellCells[i].EnableInClassList("lock", !un);
            }
            var v = EchoVitals.Instance;
            if (v)
            {
                float k = v.Hp / (float)v.Max;
                hpFill.style.width = Length.Percent(100f * k);
                if (hpBar != null) hpBar.EnableInClassList("low", k <= 0.35f);   // the fill art swaps to the crimson frame, no tinting of the pixel art
                hpText.text = $"{v.Hp} / {v.Max}";
            }
            if (mpFill != null && player)
            {
                var fm = player.GetComponent<EchoFreeMagic>(); var ec = EchoCast.Instance;
                if (ec) { mpFill.style.width = Length.Percent(100f * ec.Mana / EchoCast.MaxMana); mpText.text = $"{Mathf.CeilToInt(ec.Mana)} / {(int)EchoCast.MaxMana}"; }
                else if (fm) { mpFill.style.width = Length.Percent(100f * fm.Mana / EchoFreeMagic.MaxMana); mpText.text = $"{Mathf.CeilToInt(fm.Mana)} / {(int)EchoFreeMagic.MaxMana}"; }
            }
        }

        /// <summary>Player and dialogue portraits crop the head from the approved character's sprite.</summary>
        static void SetHead(Image img, Sprite sp)
        {
            if (img == null || !sp || !sp.texture) return;
            var t = sp.texture; var tr = sp.textureRect; float tw = t.width, th = t.height;
            float side = tr.width * 0.92f, cx = tr.x + tr.width / 2f, top = tr.y + tr.height * 0.995f;
            img.image = t; img.scaleMode = ScaleMode.StretchToFill; img.uv = new Rect((cx - side / 2) / tw, (top - side) / th, side / tw, side / th);
        }

        static void Show(VisualElement e, bool on) { var d = on ? DisplayStyle.Flex : DisplayStyle.None; if (e.style.display != d) e.style.display = d; }

        void LateUpdate()
        {
            if (root == null) return;
            bool show = Visible && !EchoBattle.Active;
            Show(hud, show); if (!show) { hudHoverCount = 0; return; }
            bool hudOn = !menuOpen;
            if (!hudOn) hudHoverCount = 0;
            Show(miniEl, hudOn); Show(clockRow, hudOn); Show(bannerEl, hudOn); Show(toastsEl, hudOn); if (!hudOn) Show(questEl, false);
            Show(cardEl, hudOn && !talking); Show(spellsEl, hudOn && !talking); Show(hintsEl, hudOn && !talking);
            if (dlgEl != null) Show(dlgEl, false);
            if (bubbleWrap != null) Show(bubbleWrap, hudOn && talking);
            Show(promptEl, hudOn && !talking && near && main);
            DrawMenu();
            if (!hudOn) return;
            DrawQuest(); DrawMini(); DrawFps(); DrawBanner(); DrawToasts(); if (!talking) DrawSpells();
            if (talking) DrawDialogue(); else { hintE.text = near ? near.verb : "交谈 / 调查"; if (near && main) DrawPrompt(); }
        }

        void DrawQuest()
        {
            var cur = EchoStory.Current(); Show(questEl, cur.HasValue); if (!cur.HasValue) return;
            var (q, step, idx) = cur.Value;
            string sig = $"{q.title}|{questFull}|{idx}|{EchoStory.State.Flags.Count}|{EchoStory.Count(step.counter ?? "")}"; if (sig == questSig) return; questSig = sig;
            questTitle.text = q.title; questToggle.text = questFull ? "收起" : "查看详情"; questRows.Clear();
            for (int i = idx; i < idx + 1; i++)   // one sentence: the current step only
            {
                var sp = q.steps[i]; bool done = EchoStory.Has(sp.flag), now = i == idx;
                var row = E(done ? "q-row done" : "q-row", questRows);
                if (done) E("mark done", row); else if (now) E("mark gold", row); else E("mark todo", row);
                string t = sp.text; if (sp.counter != null && !done) t += $"（{Mathf.Min(EchoStory.Count(sp.counter), sp.need)}/{sp.need}）";
                L(t, "", row);
            }
        }

        VisualElement fpsEl, fpsGraph; Label fpsMain, fpsSub; float fpsT; readonly float[] fpsRecent = new float[60];
        static readonly Color FpsGood = new(0.37f, 0.6f, 0.23f), FpsWarn = new(0.95f, 0.71f, 0.23f), FpsBad = new(0.85f, 0.25f, 0.18f);

        /// <summary>Game-style fps monitor, top left under the player card (F3 or Settings, on by default): big fps number coloured by how
        /// close it is to the target, frame time and 1 % low, and a 60-frame frame-time graph (taller bar = slower frame).</summary>
        void DrawFps()
        {
            bool on = EchoDisplay.ShowFps; Show(fpsEl, on); if (!on || Time.unscaledTime < fpsT) return; fpsT = Time.unscaledTime + 0.1f;
            float fps = EchoFrameStats.Fps, hz = (float)Screen.currentResolution.refreshRateRatio.value;
            float target = EchoDisplay.Vsync || EchoDisplay.FpsCap == 0 ? hz : EchoDisplay.FpsCap;
            fpsMain.text = $"{fps:0} FPS"; fpsMain.style.color = fps >= target * 0.95f ? FpsGood : fps >= target * 0.8f ? FpsWarn : FpsBad;
            fpsSub.text = $"{1000f / Mathf.Max(1f, fps):0.0} ms  1%低 {EchoFrameStats.Low1:0}";
            fpsGraph.MarkDirtyRepaint();
        }

        void PaintFpsGraph(MeshGenerationContext ctx)
        {
            EchoFrameStats.Recent(fpsRecent); var r = fpsGraph.contentRect; if (r.width < 4) return;
            float full = 1f / 30f, bw = r.width / fpsRecent.Length, budget = 1f / Mathf.Max(1f, EchoDisplay.Vsync || EchoDisplay.FpsCap == 0 ? (float)Screen.currentResolution.refreshRateRatio.value : EchoDisplay.FpsCap);
            var p = ctx.painter2D; Color[] cols = { FpsGood, FpsWarn, FpsBad };
            for (int c = 0; c < 3; c++)
            {
                p.fillColor = cols[c]; p.BeginPath();
                for (int i = 0; i < fpsRecent.Length; i++)
                {
                    float d = fpsRecent[i]; if (d <= 0) continue;
                    int k = d <= budget * 1.15f ? 0 : d <= budget * 1.6f ? 1 : 2; if (k != c) continue;
                    float h = Mathf.Clamp01(d / full) * r.height, x = i * bw;
                    p.MoveTo(new Vector2(x, r.height)); p.LineTo(new Vector2(x, r.height - Mathf.Max(2f, h))); p.LineTo(new Vector2(x + bw - 1, r.height - Mathf.Max(2f, h))); p.LineTo(new Vector2(x + bw - 1, r.height)); p.ClosePath();
                }
                p.Fill();
            }
        }

        void DrawMini()
        {
            const float D = 172, CX = 100, CY = 100;   // the minimap picture and its centre inside the 200 px #mini frame (14 px ring)
            if (player)
            {
                var cur = EchoStory.Current(); bool has = false;
                if (cur.HasValue && Target(cur.Value.step.target, out var tp))
                {
                    has = true;
                    // the marker is 14x14: left = CX + d.x - 7 puts its centre on the target
                    var d = new Vector2(tp.x - player.position.x, tp.z - player.position.z) / MiniR * (D / 2); bool out_ = d.magnitude > D / 2 - 10;
                    if (out_) d = d.normalized * (D / 2 - 8);
                    miniTarget.style.left = CX + d.x - 7; miniTarget.style.top = CY - d.y - 7;
                    miniTarget.EnableInClassList("far", out_);   // off-map goals stay in the ring but read dimmer
                }
                Show(miniTarget, has);
            }
            int hh = (int)(clock / 60) % 24, mm = (int)clock % 60; bool dusk = timeOfDay && timeOfDay.Dusk;
            clockEl.text = $"{hh:00}:{mm:00}"; { bool night = hh < 6 || hh >= 19; sunEl.EnableInClassList("i-moon", night); sunEl.EnableInClassList("i-sun", !night); EchoVec.Icon(sunEl); }
        }

        void DrawBanner()
        {
            float t = Time.time - bannerT; bool on = bannerText != null && t <= 3.8f; Show(bannerEl, on); if (!on) return;
            float a = Mathf.Clamp01(Mathf.Min(t / 0.6f, (3.8f - t) / 0.8f));
            bannerLabel.text = bannerText; bannerEl.style.opacity = a;
        }

        void DrawToasts()
        {
            while (toastEls.Count > toasts.Count) { toastEls[0].RemoveFromHierarchy(); toastEls.RemoveAt(0); }
            while (toastEls.Count < toasts.Count) { var e = E("toast"); L(toasts[toastEls.Count].text, "", e); toastsEl.Add(e); toastEls.Add(e); }
            for (int i = 0; i < toasts.Count; i++)
            {
                float age = Time.time - toasts[i].t, a = Mathf.Clamp01(Mathf.Min(age / 0.25f, (3.6f - age) / 0.6f));
                toastEls[i].style.opacity = a; toastEls[i].style.translate = new Translate(-(1 - a) * 40, 0);
            }
        }

        void DrawPrompt()
        {
            var sp = main.WorldToScreenPoint(near.PromptPoint); Show(promptEl, sp.z >= 0); if (sp.z < 0) return;
            // panel coordinates (1600x900), a small sine bob on top; the bubble's tip sits here
            var p = EchoVec.ToCanvas(sp);
            promptEl.style.left = p.x; promptEl.style.top = p.y + Mathf.Sin(Time.time * 3f) * 4f;
        }

        static List<Vector2> ParchmentBalloonPoly(float bx, float by, float bw, float bh, float tailBaseX, float tipX, float tipY, float inset, float offX = 0f, float offY = 0f)
        {
            float x0 = bx + inset + offX, y0 = by + inset + offY;
            float x1 = bx + bw - inset + offX, y1 = by + bh - inset + offY;
            float hh = Mathf.Max(20f, y1 - y0);
            float ear = Mathf.Max(4f, 10f - inset * 0.4f);
            float tailHalf = Mathf.Max(3.5f, 11.5f - inset * 0.72f);
            float tbx = tailBaseX + offX;
            float tpx = tipX + offX, tpy = Mathf.Max(y1 + 6f, tipY - inset * 1.55f + offY);
            return new List<Vector2>(13)
            {
                new Vector2(x0 + 18f, y0),
                new Vector2(x1 - 22f, y0),
                new Vector2(x1, y0 + 15f),
                new Vector2(x1 + ear, y0 + hh * 0.54f),     // right angled octagonal ear
                new Vector2(x1, y1 - 14f),
                new Vector2(x1 - 18f, y1),
                new Vector2(tbx + tailHalf, y1),            // right shoulder of downward pointer tail
                new Vector2(tpx, tpy),                      // sharp pointer tail tip
                new Vector2(tbx - tailHalf, y1),            // left shoulder of downward pointer tail
                new Vector2(x0 + 20f, y1),
                new Vector2(x0, y1 - 13f),
                new Vector2(x0 - ear, y0 + hh * 0.46f),     // left angled octagonal ear
                new Vector2(x0, y0 + 13f)
            };
        }

        internal static void PaintParchmentBubble(Painter2D p, float bx, float by, float bw, float bh, float tailBaseX, float tipX, float tipY, bool hasHeader, float ruleW)
        {
            // Soft multi-pass drop shadow underneath (combined ~rgba(0,0,0,0.28))
            EchoVec.Poly(p, ParchmentBalloonPoly(bx, by, bw, bh, tailBaseX, tipX, tipY, -4.5f, 1.5f, 7.0f), new Color(0f, 0f, 0f, 0.08f), default, 0f);
            EchoVec.Poly(p, ParchmentBalloonPoly(bx, by, bw, bh, tailBaseX, tipX, tipY, -2.2f, 1.0f, 4.5f), new Color(0f, 0f, 0f, 0.10f), default, 0f);
            EchoVec.Poly(p, ParchmentBalloonPoly(bx, by, bw, bh, tailBaseX, tipX, tipY, -0.5f, 0.5f, 2.5f), new Color(0f, 0f, 0f, 0.12f), default, 0f);

            // Warm aged parchment base (#DFD7C6)
            var mainPoly = ParchmentBalloonPoly(bx, by, bw, bh, tailBaseX, tipX, tipY, 0f);
            EchoVec.Poly(p, mainPoly, new Color(0.875f, 0.843f, 0.776f, 0.98f), default, 0f);

            // Subtle warm sepia inner edge shading + ivory inner rim + fine aged inner border
            EchoVec.Poly(p, ParchmentBalloonPoly(bx, by, bw, bh, tailBaseX, tipX, tipY, 3.2f), default, new Color(0.78f, 0.735f, 0.65f, 0.35f), 5.6f);
            EchoVec.Poly(p, ParchmentBalloonPoly(bx, by, bw, bh, tailBaseX, tipX, tipY, 6.2f), default, new Color(0.68f, 0.625f, 0.535f, 0.22f), 0.9f);
            EchoVec.Poly(p, ParchmentBalloonPoly(bx, by, bw, bh, tailBaseX, tipX, tipY, 1.6f), default, new Color(0.955f, 0.935f, 0.885f, 0.55f), 1.0f);

            // Crisp 2.2px dark charcoal-ink continuous polygon outline (#241D18) around bubble AND tail
            EchoVec.Poly(p, mainPoly, default, new Color(0.14f, 0.115f, 0.095f, 0.96f), 2.2f);

            // Fine 1px sepia underline rule (#8A7E6B) beneath speaker name header
            if (hasHeader)
            {
                var sepia = new Color(0.541f, 0.494f, 0.420f, 0.85f);
                EchoVec.Rect_(p, bx + 22f, by + 35f, ruleW, 1.1f, sepia);
                EchoVec.Poly(p, EchoVec.Dia(bx + 22f + ruleW + 4.5f, by + 35.5f, 2.5f), sepia, default, 0f);
            }
        }

        void DrawDialogue()
        {
            if (bubbleWrap == null || !talking || lines == null || li < 0 || li >= lines.Length) return;
            if (!main) main = Camera.main;

            string raw = EchoStory.Format(lines[li] ?? "");
            int bar = raw.IndexOf('|');
            string who = bar > 0 ? raw.Substring(0, bar) : EchoStory.Format(talking.title);
            if (who == "主角") who = EchoStory.PlayerName;
            string body = bar > 0 ? raw.Substring(bar + 1) : raw;
            bool narr = bar < 0 && string.IsNullOrEmpty(talking.title);
            string shownBody = body.Substring(0, Mathf.Clamp(Mathf.FloorToInt(typed), 0, body.Length));

            if (dlgWho != null) dlgWho.text = who ?? "";
            if (dlgText != null) dlgText.text = shownBody;

            // Compute world anchor above speaker's head (Renderer bounds top + 0.35m, fallback transform + 2.15m)
            Vector3 basePos = talking.transform.position;
            float topY = basePos.y + 1.8f;
            bool foundRenderer = false;
            foreach (var r in talking.GetComponentsInChildren<Renderer>())
            {
                if (!r || !r.enabled) continue;
                if (!foundRenderer || r.bounds.max.y > topY) { topY = r.bounds.max.y; foundRenderer = true; }
            }
            Vector3 headWS = foundRenderer
                ? new Vector3(basePos.x, Mathf.Max(basePos.y + 1.35f, topY) + 0.35f, basePos.z)
                : basePos + Vector3.up * 2.15f;

            float canvasW = Screen.height > 0 ? Screen.width / (Screen.height / EchoVec.RefH) : EchoVec.RefW;
            float tx = canvasW * 0.5f, ty = 460f;
            if (main)
            {
                var sp = main.WorldToScreenPoint(headWS);
                if (sp.z > 0f)
                {
                    var cv = EchoVec.ToCanvas(sp);
                    tx = cv.x;
                    ty = cv.y;
                }
            }

            // Auto-adaptive OT2 bubble size + screen-safe clamping + sharp downward pointer tail
            float bw = Mathf.Clamp(120f + body.Length * 22f, 300f, 540f);
            float bh = body.Length > 42 ? 158f : (body.Length > 20 ? 132f : 106f);
            float bx = Mathf.Clamp(tx - bw * 0.5f, 48f, Mathf.Max(48f, canvasW - 48f - bw));
            float by = Mathf.Clamp(ty - 34f - bh, 36f, 740f - bh);
            float tailBaseX = Mathf.Clamp(tx, bx + 42f, bx + bw - 42f);
            float tipX = Mathf.Clamp(tx, tailBaseX - 54f, tailBaseX + 54f);
            float tipY = Mathf.Clamp(Mathf.Max(by + bh + 18f, ty), by + bh + 18f, 876f);

            bool hasHeader = !narr && !string.IsNullOrEmpty(who);
            float ruleW = hasHeader ? Mathf.Clamp(28f + who.Length * 19f, 84f, bw - 56f) : 0f;

            bubbleGfx.At(0f, 0f, canvasW, EchoVec.RefH);
            string gSig = $"{bx:F1}|{by:F1}|{bw:F0}|{bh:F0}|{tailBaseX:F1}|{tipX:F1}|{tipY:F1}|{hasHeader}|{ruleW:F0}";
            if (bubbleGeomSig != gSig)
            {
                bubbleGeomSig = gSig;
                float bx0 = bx, by0 = by, bw0 = bw, bh0 = bh, tbx0 = tailBaseX, tpx0 = tipX, tpy0 = tipY, rw0 = ruleW;
                bool hh0 = hasHeader;
                bubbleGfx.draw = (p, w, h) => PaintParchmentBubble(p, bx0, by0, bw0, bh0, tbx0, tpx0, tpy0, hh0, rw0);
                bubbleGfx.MarkDirtyRepaint();
            }

            Show(bubbleWho, hasHeader);
            if (hasHeader)
            {
                bubbleWho.text = who;
                bubbleWho.style.left = bx + 24f;
                bubbleWho.style.top = by + 10f;
                bubbleWho.style.width = bw - 48f;
                bubbleWho.style.height = 24f;
            }

            bubbleText.text = shownBody;
            bubbleText.style.unityTextAlign = hasHeader ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft;
            bubbleText.style.left = bx + 26f;
            bubbleText.style.top = hasHeader ? (by + 42f) : (by + 20f);
            bubbleText.style.width = bw - 52f;
            bubbleText.style.height = hasHeader ? (bh - 56f) : (bh - 40f);

            Show(bubbleNextGfx, !typing);
            if (!typing)
            {
                float bob = -Mathf.Abs(Mathf.Sin(Time.unscaledTime * 3.6f)) * 3.5f;
                bubbleNextGfx.At(bx + bw - 34f, by + bh - 26f + bob, 22f, 22f);
            }
        }
    }
}
