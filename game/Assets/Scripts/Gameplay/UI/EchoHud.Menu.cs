using UnityEngine;
using UnityEngine.UIElements;

namespace EchoDemo
{
    /// <summary>The pause menu: Tab / I opens a travel-journal page with four tabs (bag, map, quests, settings). A/D or the arrow keys switch
    /// tabs, W/S pick an item, Esc / Tab closes. The map is the same top-down render as the minimap, drawn big with area names.
    /// Structure is the `menu` subtree of Hud.uxml; the lists and map pins are rebuilt here whenever their inputs change.</summary>
    public partial class EchoHud
    {
        static readonly string[] Tabs = { "背包", "地图", "任务", "设置" };
        bool menuOpen; int tab, sel; Camera mapCam; RenderTexture mapRt;
        const float MapSize = 160f, MapW = 752f, MapH = 416f; static readonly Vector2 MapCenter = new(-10, 25);   // covers the village, southern approaches and the real observatory arrival point
        static readonly (string name, float x, float z)[] Places =
        {
            ("雾灯村", 0, 0), ("风车农田", -68.25f, -53.4f), ("河畔草甸", 80.5f, -21), ("南部溪谷", 38.5f, -115.5f), ("鸣苔林地", -108.5f, 52.5f), ("旧观测塔", -21, 150.5f), ("东部高地", 126, 52.5f),
        };

        public static bool MenuOpen => I && I.menuOpen;

        void ToggleMenu(bool on)
        {
            if (menuOpen == on) return;
            if (on) EchoCapture.ClosePanel();
            menuOpen = on; EchoPlayer.Locked = on || EchoBattle.Active; sel = 0; menuSig = null;
            if (on) RenderMap();
            EchoSfx.Play(on ? "ui_open" : "ui_close", 0.45f);
        }

        void RenderMap()
        {
            if (!EchoTerrain.Active) return;
            if (!mapCam)
            {
                var g = new GameObject("MapCam"); g.transform.SetParent(transform, false);
                mapCam = g.AddComponent<Camera>(); mapCam.orthographic = true; mapCam.orthographicSize = MapSize; mapCam.cullingMask = (1 << 0) | (1 << 8) | (1 << EchoTerrain.WalkLayer);
                mapCam.clearFlags = CameraClearFlags.SolidColor; mapCam.backgroundColor = new Color(0.16f, 0.2f, 0.14f); mapCam.farClipPlane = 400; mapCam.nearClipPlane = 0.5f;
                mapCam.allowHDR = false; mapCam.allowMSAA = false; mapCam.enabled = false;
                mapRt = new RenderTexture(752, 416, 16) { filterMode = FilterMode.Bilinear }; mapCam.targetTexture = mapRt;
                g.transform.rotation = Quaternion.Euler(90, 0, 0); g.transform.position = new Vector3(MapCenter.x, 180, MapCenter.y);
                mapImg.style.backgroundImage = Background.FromRenderTexture(mapRt);
            }
            mapCam.Render();
        }

        /// <summary>Returns true while the menu is open (the HUD skips the rest of its input).</summary>
        bool MenuUpdate()
        {
            if (EchoBattle.Active) { if (menuOpen) ToggleMenu(false); return false; }
            if (!talking && (Input.GetKeyDown(KeyCode.Tab) || Input.GetKeyDown(KeyCode.I) || (menuOpen && (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1))))) ToggleMenu(!menuOpen);
            if (!menuOpen) return false;
            if (Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.RightArrow)) { tab = (tab + 1) % Tabs.Length; sel = 0; menuSig = null; EchoSfx.PlayUiActive(0.40f, 1.06f); }
            if (Input.GetKeyDown(KeyCode.A) || Input.GetKeyDown(KeyCode.LeftArrow)) { tab = (tab + Tabs.Length - 1) % Tabs.Length; sel = 0; menuSig = null; EchoSfx.PlayUiActive(0.40f, 0.96f); }
            for (int i = 0; i < Tabs.Length; i++) if (Input.GetKeyDown(KeyCode.Alpha1 + i)) { tab = i; sel = 0; menuSig = null; EchoSfx.PlayUiActive(0.42f, 1.02f); }
            int n = tab == 3 ? SetNames.Length : EchoStory.Inventory().Count;
            if (tab == 0 && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.E) || Input.GetKeyDown(KeyCode.Space)))
            {
                var items = EchoStory.Inventory();
                if (sel >= 0 && sel < items.Count && items[sel].usable) UseBagItem(items[sel]);
            }
            if (tab == 3 && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.E) || Input.GetKeyDown(KeyCode.Space))) { CycleSetting(Mathf.Clamp(sel, 0, n - 1)); menuSig = null; EchoSfx.PlayUiActive(0.45f); }
            if (Input.GetKeyDown(KeyCode.S) || Input.GetKeyDown(KeyCode.DownArrow)) { int next = Mathf.Min(sel + 1, Mathf.Max(0, n - 1)); if (next != sel) { sel = next; menuSig = null; EchoSfx.PlayUiHover(); } }
            if (Input.GetKeyDown(KeyCode.W) || Input.GetKeyDown(KeyCode.UpArrow)) { int prev = Mathf.Max(sel - 1, 0); if (prev != sel) { sel = prev; menuSig = null; EchoSfx.PlayUiHover(); } }
            return true;
        }

        // test hooks for the capture run
        public static void OpenMenu(int tabIndex) { if (I) { I.tab = tabIndex; I.sel = 0; I.menuSig = null; if (!I.menuOpen) I.ToggleMenu(true); } }
        public static void CloseMenu() { if (I && I.menuOpen) I.ToggleMenu(false); }

        // ------------------------------------------------------------------ view
        VisualElement menuEl, bagEl, mapEl, questsEl, settingsEl, bagList, mapImg, mePin, menuCloseEl, bagUseBtn;
        VisualElement bagIcon; Label bagName, bagKind, bagDesc, mapZone, mapNote, bagUseLab;
        readonly VisualElement[] tabEls = new VisualElement[4]; string menuSig;
        Vector2? customMapPin;

        void BindMenu()
        {
            menuEl = hud.Q("menu"); bagEl = hud.Q("bag"); mapEl = hud.Q("map"); questsEl = hud.Q("quests"); settingsEl = hud.Q("settings"); bagList = hud.Q("bag-list"); mapImg = hud.Q("map-img");
            bagIcon = hud.Q("bag-icon"); bagName = hud.Q<Label>("bag-name"); bagKind = hud.Q<Label>("bag-kind"); bagDesc = hud.Q<Label>("bag-desc"); mapZone = hud.Q<Label>("map-zone");
            mapNote = hud.Q<Label>("map-note"); menuCloseEl = hud.Q("menu-close"); bagUseBtn = hud.Q("bag-use-btn"); bagUseLab = hud.Q<Label>("bag-use-lab");
            for (int i = 0; i < tabEls.Length; i++)
            {
                int ti = i;
                tabEls[i] = hud.Q("tab-" + i);
                if (tabEls[i] != null)
                {
                    tabEls[i].pickingMode = PickingMode.Position;
                    tabEls[i].RegisterCallback<PointerEnterEvent>(_ => { if (tab != ti) EchoSfx.PlayUiHover(); });
                    tabEls[i].RegisterCallback<ClickEvent>(_ => { tab = ti; sel = 0; menuSig = null; EchoSfx.PlayUiActive(0.45f, 1.05f); });
                }
            }
            if (menuCloseEl != null)
            {
                menuCloseEl.pickingMode = PickingMode.Position;
                menuCloseEl.RegisterCallback<PointerEnterEvent>(_ => EchoSfx.PlayUiHover());
                menuCloseEl.RegisterCallback<ClickEvent>(_ => ToggleMenu(false));
            }
            if (bagUseBtn != null)
            {
                bagUseBtn.pickingMode = PickingMode.Position;
                bagUseBtn.RegisterCallback<PointerEnterEvent>(_ => EchoSfx.PlayUiHover());
                bagUseBtn.RegisterCallback<ClickEvent>(_ =>
                {
                    var items = EchoStory.Inventory();
                    if (sel >= 0 && sel < items.Count && items[sel].usable) UseBagItem(items[sel]);
                });
            }
            if (mapImg != null)
            {
                mapImg.pickingMode = PickingMode.Position;
                mapImg.RegisterCallback<ClickEvent>(evt =>
                {
                    if (evt.target != mapImg) return;
                    customMapPin = evt.localPosition;
                    if (mapNote != null) mapNote.text = "已设置自定义探索标记（点击其他地标可查看区域说明）";
                    EchoSfx.Play("chip", 0.45f, 1.25f);
                    menuSig = null;
                });
            }
        }

        void DrawMenu()
        {
            Show(menuEl, menuOpen); if (!menuOpen) return;
            for (int i = 0; i < tabEls.Length; i++) tabEls[i].EnableInClassList("on", i == tab);
            Show(bagEl, tab == 0); Show(mapEl, tab == 1); Show(questsEl, tab == 2); Show(settingsEl, tab == 3);
            string sig = $"{tab}|{sel}|{EchoStory.State.Flags.Count}|{EchoStory.Count("herb")}|{EchoStory.Count("garden_water")}|{Items.Count("trap")}|{Items.Count("potion")}|{Items.Count("bread")}|{Items.Count("water")}|{Items.Count("leaf")}|{zone}|{EchoDisplay.Sig}|{customMapPin}";
            if (sig != menuSig) { menuSig = sig; if (tab == 0) BuildBag(); else if (tab == 1) BuildMap(); else if (tab == 2) BuildQuests(); else BuildSettings(); }
            if (tab == 3) DrawStats();
            if (tab == 1 && mePin != null && player)
            {
                var p = MapPoint(player.position.x, player.position.z); mePin.style.left = p.x; mePin.style.top = p.y;
                mePin.style.opacity = Mathf.Sin(Time.unscaledTime * 6) > -0.3f ? 1f : 0.4f;
            }
        }

        // ------------------------------------------------------------------ settings (handbook 291)
        static readonly string[] SetNames = { "帧率上限", "垂直同步", "渲染比例", "阴影距离", "抗锯齿", "显示帧率" };
        static readonly string[] SetNotes =
        {
            "越低越省电；默认 60。垂直同步开着时由显示器决定，这一项不生效",
            "跟着显示器刷新率走，画面不撕裂；想用 24 / 30 / 90 这类上限请关掉",
            "内部渲染分辨率，显卡吃紧时调低能明显提速，画面会变软",
            "影子画多远：远 → 近 → 关，越近越省",
            "边缘平滑：关 / 2x / 4x，越高越吃显卡",
            "屏幕左上角显示帧率监视（F3 也能开关）",
        };
        Label[] statVals; Label verdictEl; float statT;

        string SetValue(int r)
        {
            switch (r)
            {
                case 0: return EchoDisplay.FpsName(EchoDisplay.FpsCap) + (EchoDisplay.FpsCap == 60 ? "（默认）" : "");
                case 1: return EchoDisplay.Vsync ? "开" : "关";
                case 2: return Mathf.RoundToInt(EchoDisplay.ScaleChoices[EchoDisplay.ScaleIndex] * 100) + "%";
                case 3: return EchoDisplay.ShadowNames[EchoDisplay.ShadowIndex];
                case 4: return EchoDisplay.MsaaIndex == 0 ? "关" : EchoDisplay.MsaaChoices[EchoDisplay.MsaaIndex] + "x";
                default: return EchoDisplay.ShowFps ? "开" : "关";
            }
        }

        void CycleSetting(int r)
        {
            switch (r)
            {
                case 0: { int i = System.Array.IndexOf(EchoDisplay.FpsChoices, EchoDisplay.FpsCap); EchoDisplay.SetFpsCap(EchoDisplay.FpsChoices[(i + 1) % EchoDisplay.FpsChoices.Length]); break; }
                case 1: EchoDisplay.SetVsync(!EchoDisplay.Vsync); break;
                case 2: EchoDisplay.SetScale((EchoDisplay.ScaleIndex + 1) % EchoDisplay.ScaleChoices.Length); break;
                case 3: EchoDisplay.SetShadow((EchoDisplay.ShadowIndex + 1) % EchoDisplay.ShadowNames.Length); break;
                case 4: EchoDisplay.SetMsaa((EchoDisplay.MsaaIndex + 1) % EchoDisplay.MsaaChoices.Length); break;
                default: EchoDisplay.SetShowFps(!EchoDisplay.ShowFps); break;
            }
        }

        /// <summary>Settings page: options on the left (W/S pick, Enter / E / Space or a click cycles the value, saved at once), a live
        /// performance monitor on the right so a cap can be checked against what the game really delivers.</summary>
        void BuildSettings()
        {
            settingsEl.Clear(); sel = Mathf.Clamp(sel, 0, SetNames.Length - 1);
            var list = E("set-list", settingsEl);
            L("画面与性能", "set-title", list); L(SetNotes[sel], "set-note", list);
            for (int i = 0; i < SetNames.Length; i++)
            {
                int k = i; var row = E("set-row ui-btn", list); if (i == sel) row.AddToClassList("pick");
                row.pickingMode = PickingMode.Position;
                L(SetNames[i], "set-label", row); L("‹  " + SetValue(i) + "  ›", "set-state", row);
                row.RegisterCallback<PointerEnterEvent>(_ => { if (sel != k) { sel = k; menuSig = null; EchoSfx.PlayUiHover(); } });
                row.RegisterCallback<ClickEvent>(_ => { sel = k; CycleSetting(k); menuSig = null; EchoSfx.PlayUiActive(0.45f); });
            }
            var st = E("set-stats", settingsEl);
            L("性能监视", "set-title", st);
            string[] names = { "当前帧率", "平均帧率", "1% 低帧", "0.1% 低帧", "最长一帧", "CPU 帧耗时", "GPU 帧耗时" };
            statVals = new Label[names.Length];
            for (int i = 0; i < names.Length; i++) { var row = E("stat-row", st); L(names[i], "stat-name", row); statVals[i] = L("-", "stat-val", row); }
            E("rule", st);
            verdictEl = L("", "set-verdict", st);
            L("最近 600 帧的滚动统计，改设置后重新统计", "set-note", st);
            statT = 0; DrawStats();
        }

        void DrawStats()
        {
            if (statVals == null || Time.unscaledTime < statT) return; statT = Time.unscaledTime + 0.2f;
            statVals[0].text = $"{EchoFrameStats.Fps:0}";
            statVals[1].text = $"{EchoFrameStats.Avg:0.0}   ({1000f / Mathf.Max(1f, EchoFrameStats.Avg):0.0} ms)";
            statVals[2].text = $"{EchoFrameStats.Low1:0.0}";
            statVals[3].text = $"{EchoFrameStats.Low01:0.0}";
            statVals[4].text = $"{EchoFrameStats.WorstMs:0.0} ms";
            statVals[5].text = EchoFrameStats.CpuMs >= 0 ? $"{EchoFrameStats.CpuMs:0.0} ms" : "-";
            statVals[6].text = EchoFrameStats.GpuMs >= 0 ? $"{EchoFrameStats.GpuMs:0.0} ms" : "-";
            float hz = (float)Screen.currentResolution.refreshRateRatio.value; int cap = EchoDisplay.FpsCap;
            string v;
            if (EchoDisplay.Vsync) v = $"垂直同步已开：跟随显示器（{hz:0} Hz），帧率上限不生效";
            else if (cap == 0) v = "不限帧率：能跑多快跑多快，会吃满显卡";
            else if (EchoFrameStats.Avg > cap * 1.08f) v = $"上限没有生效：实测 {EchoFrameStats.Avg:0} 帧，高于 {cap}（被启动参数或编辑器的垂直同步接管了）";
            else if (EchoFrameStats.Avg >= cap * 0.97f) v = $"已锁定在 {cap} 帧（实测 {EchoFrameStats.Avg:0.0}）" + (cap > hz + 1 ? $"；显示器只有 {hz:0} Hz，多出的帧看不到" : "");
            else v = $"没到 {cap} 帧：这台机器的画面跑不满，瓶颈不在上限";
            verdictEl.text = v;
        }

        void UseBagItem(EchoStory.Item it)
        {
            if (!it.usable || string.IsNullOrEmpty(it.id)) return;
            bool ok = Items.TryUse(it.id);
            EchoSfx.Play(ok ? "heal" : "error", 0.55f);
            Toast(ok ? $"使用了 {it.name}" : $"{it.name} 当前无需使用（生命已满）");
            if (ok) { EchoShop.Persist(); menuSig = null; }
        }

        void BuildBag()
        {
            var items = EchoStory.Inventory();
            if (items.Count == 0) { bagList.Clear(); Show(bagUseBtn, false); return; }
            sel = Mathf.Clamp(sel, 0, items.Count - 1); bagList.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                int idx = i;
                var it = items[i]; var cell = E(i == sel ? "item slot on ui-btn" : "item slot ui-btn", bagList);
                cell.pickingMode = PickingMode.Position;
                var ic = E("icon", cell); ic.pickingMode = PickingMode.Ignore; SetItemIcon(ic, it);
                // stack size: the bare number in the cell's bottom right, only for a stack of two or more
                var cnt = L(it.count >= 2 ? it.count.ToString() : "", "icount", cell); cnt.pickingMode = PickingMode.Ignore;
                cell.RegisterCallback<PointerEnterEvent>(_ => { if (sel != idx) { sel = idx; menuSig = null; EchoSfx.PlayUiHover(); } });
                cell.RegisterCallback<ClickEvent>(evt =>
                {
                    if (sel != idx) { sel = idx; menuSig = null; EchoSfx.PlayUiActive(0.42f); }
                    else if (evt.clickCount >= 2 && it.usable) UseBagItem(it);
                });
            }
            for (int i = items.Count; i < 36; i++) E("item slot", bagList);   // fixed 6 x 6 grid: empty cells stay visible
            var d = items[sel]; SetItemIcon(bagIcon, d); bagIcon.AddToClassList("icon-2x"); bagName.text = d.name; bagKind.text = d.kind; bagDesc.text = d.desc;
            if (bagUseBtn != null)
            {
                Show(bagUseBtn, d.usable && d.count > 0);
                if (bagUseLab != null) bagUseLab.text = $"使用 {d.name}";
            }
        }

        static readonly System.Collections.Generic.Dictionary<string, string> ItemArt = new()
        {
            ["回响草"] = "i-herb",
            ["玛娅的麦香面包"] = "i-bread",
            ["干粮"] = "i-bread",
            ["雾灯泉水袋"] = "i-drop2",
            ["水袋"] = "i-drop2",
            ["父亲的练习短剑"] = "i-sword",
            ["旅人的短剑"] = "i-sword",
            ["苔绿旅行斗篷"] = "i-chest",
            ["旅人的披风"] = "i-chest",
            ["治疗药水"] = "i-potion",
            ["共鸣捕捉符"] = "i-gem",
        };
        static readonly string[] ItemIcons = { "i-herb", "i-bread", "i-drop2", "i-sword", "i-chest", "i-gem", "i-potion" };

        /// <summary>Pixel icon from the CC0 sprite atlas (Assets/UI2/Icons); an item without its own art shows a gem.</summary>
        static void SetItemIcon(VisualElement ic, EchoStory.Item it)
        {
            foreach (var c in ItemIcons) ic.RemoveFromClassList(c);
            ic.AddToClassList(ItemArt.TryGetValue(it.name, out var a) ? a : "i-gem"); ic.AddToClassList("raw"); EchoVec.Icon(ic);
        }

        Vector2 MapPoint(float x, float z)
        {
            float hw = MapSize * (MapW / MapH);
            return new Vector2(((x - MapCenter.x) / (2 * hw) + 0.5f) * MapW, MapH - ((z - MapCenter.y) / (2 * MapSize) + 0.5f) * MapH);
        }

        void BuildMap()
        {
            mapImg.Clear(); mapZone.text = zone ?? "—"; mePin = null;
            foreach (var (name, x, z) in Places)
            {
                var p = MapPoint(x, z); if (p.x < 0 || p.y < 0 || p.x > MapW || p.y > MapH) continue;
                var l = L(name, "pin-name ui-btn", mapImg); l.style.left = p.x; l.style.top = p.y; l.pickingMode = PickingMode.Position;
                string lname = name; Vector2 lp = new Vector2(x, z);
                l.RegisterCallback<PointerEnterEvent>(_ => EchoSfx.PlayUiHover());
                l.RegisterCallback<ClickEvent>(_ =>
                {
                    if (mapNote != null)
                    {
                        float dist = player ? Vector2.Distance(new Vector2(player.position.x, player.position.z), lp) : 0f;
                        mapNote.text = $"地标：{lname}（距你约 {dist:0} 米）";
                    }
                    EchoSfx.PlayUiActive(0.42f);
                });
            }
            if (EchoStory.TryGetAnchorTarget("npc_mother", out var homePos))
            {
                var hp = MapPoint(homePos.x, homePos.z);
                if (hp.x >= 0 && hp.y >= 0 && hp.x <= MapW && hp.y <= MapH)
                {
                    var hl = L("自家小院", "pin-name ui-btn", mapImg); hl.style.left = hp.x; hl.style.top = hp.y; hl.pickingMode = PickingMode.Position;
                    hl.RegisterCallback<PointerEnterEvent>(_ => EchoSfx.PlayUiHover());
                    hl.RegisterCallback<ClickEvent>(_ => { if (mapNote != null) mapNote.text = "地标：自家小院（梅莉娅与雷纳德的住所）"; EchoSfx.PlayUiActive(0.42f); });
                }
            }
            if (!player) return;
            foreach (var i in EchoInteractable.All)
            {
                if (!i.Pickup) continue;
                var p = MapPoint(i.transform.position.x, i.transform.position.z); var e = E("pin-herb", mapImg); e.style.left = p.x; e.style.top = p.y; e.pickingMode = PickingMode.Ignore;
            }
            var cur = EchoStory.Current();
            if (cur.HasValue && Target(cur.Value.step.target, out var tp))
            {
                var p = MapPoint(tp.x, tp.z); var g = E("pin-goal", mapImg); g.style.left = p.x; g.style.top = p.y; g.pickingMode = PickingMode.Position;
                string stepText = cur.Value.step.text;
                g.RegisterCallback<PointerEnterEvent>(_ => EchoSfx.PlayUiHover());
                g.RegisterCallback<ClickEvent>(_ => { if (mapNote != null) mapNote.text = "当前目标：" + stepText; EchoSfx.PlayUiActive(0.44f, 1.08f); });
            }
            if (customMapPin.HasValue)
            {
                var cp = E("pin-custom", mapImg); cp.style.left = customMapPin.Value.x; cp.style.top = customMapPin.Value.y; cp.pickingMode = PickingMode.Ignore;
            }
            mePin = E("pin-me", mapImg); mePin.pickingMode = PickingMode.Ignore;
        }

        void BuildQuests()
        {
            questsEl.Clear();
            foreach (var q in EchoStory.Quests)
            {
                if (q.startsAfter != null && !EchoStory.Has(q.startsAfter)) continue;
                bool all = true; foreach (var s in q.steps) all &= EchoStory.Has(s.flag);
                var head = E(all ? "q-title done ui-btn" : "q-title ui-btn", questsEl); head.pickingMode = PickingMode.Position;
                E("mark gold", head).pickingMode = PickingMode.Ignore; L(q.title + (all ? "（已完成）" : ""), "", head).pickingMode = PickingMode.Ignore;
                var cur = EchoStory.Current(); bool curQ = cur.HasValue && cur.Value.quest == q;
                for (int i = 0; i < q.steps.Length; i++)
                {
                    var s = q.steps[i]; bool done = EchoStory.Has(s.flag), now = curQ && cur.Value.index == i;
                    var row = E(done ? "qj-row done" : "qj-row", questsEl); row.pickingMode = PickingMode.Ignore;
                    if (done) E("mark done", row); else if (now) E("mark gold", row); else E("mark todo", row);
                    string t = s.text; if (s.counter != null && !done) t += $"（{Mathf.Min(EchoStory.Count(s.counter), s.need)}/{s.need}）";
                    L(t, "", row);
                }
                E("q-gap", questsEl);
            }
        }
    }
}
