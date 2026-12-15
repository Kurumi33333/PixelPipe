using UnityEngine;
using UnityEngine.UIElements;

namespace EchoDemo
{
    /// <summary>Noita-style sword enchantment rune loadout panel (toggled by R).</summary>
    public sealed class EchoRunePanel : MonoBehaviour
    {
        static EchoRunePanel instance;
        static bool bootstrapped;

        public static bool IsOpen => instance && instance.open;
        public static void TogglePanel() { if (instance) { instance.open = !instance.open; instance.Present(true); } }
        public static void ClosePanel() { if (instance && instance.open) { instance.open = false; instance.Present(true); } }

        public static void Bootstrap()
        {
            if (bootstrapped) return;
            bootstrapped = true;
            var go = new GameObject("EchoRunePanel");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<EchoRunePanel>();
        }

        bool open;
        VisualElement view, panel, rows, closeBtn;
        Label weaponLab, emptyLab, synergyLab;
        string sig;

        void Update()
        {
            if (!instance) instance = this;
            if (EchoBattle.Active) { if (open) ClosePanel(); return; }
            if (!EchoHud.InDialogue && !EchoHud.MenuOpen && Input.GetKeyDown(KeyCode.R))
            {
                open = !open;
                Present(true);
            }
            if (!open) return;
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1))
            {
                ClosePanel();
                return;
            }
            var owned = EchoRunes.Owned();
            for (int i = 0; i < owned.Count && i < 3; i++)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1 + i))
                {
                    if (!EchoRunes.ToggleEquip(owned[i].id))
                    {
                        EchoSfx.Play("error", 0.5f);
                        EchoHud.Toast($"最多同时装配 {EchoRunes.MaxSlots} 颗词条石");
                    }
                    sig = null;
                    Draw();
                }
            }
            Draw();
        }

        void Present(bool playSfx)
        {
            if (open) { EchoHud.CloseMenu(); EchoCapture.ClosePanel(); }
            if (view == null)
            {
                view = EchoUi.Mount(this, "EchoUi/Magic");
                if (view == null) return;
                panel = view.Q("rune-panel");
                rows = view.Q("rune-rows");
                weaponLab = view.Q<Label>("rune-weapon");
                emptyLab = view.Q<Label>("rune-empty");
                synergyLab = view.Q<Label>("rune-synergy");
                closeBtn = view.Q("rune-close");
                if (panel != null) panel.pickingMode = PickingMode.Position;
                if (closeBtn != null)
                {
                    closeBtn.pickingMode = PickingMode.Position;
                    closeBtn.RegisterCallback<PointerEnterEvent>(_ => EchoSfx.PlayUiHover());
                    closeBtn.RegisterCallback<ClickEvent>(_ => ClosePanel());
                }
            }
            EchoUi.Show(panel, open);
            EchoPlayer.Locked = open || EchoHud.MenuOpen || EchoHud.InDialogue || EchoBattle.Active;
            if (open) { sig = null; Draw(); }
            if (playSfx) EchoSfx.Play(open ? "ui_open" : "ui_close", 0.45f);
        }

        void Draw()
        {
            if (view == null || rows == null) return;
            var owned = EchoRunes.Owned();
            var eq = EchoRunes.Equipped();
            bool hasSword = EchoStory.Has("talk_father");
            string s = $"{hasSword}|{eq.Count}|{owned.Count}";
            foreach (var r in eq) s += "|" + r.id;
            if (s == sig) return;
            sig = s;

            if (weaponLab != null)
                weaponLab.text = $"当前武器：{(hasSword ? "雷纳德的双手剑" : "木制练习剑")}（已装 {eq.Count}/{EchoRunes.MaxSlots} 词条槽）";
            EchoUi.Show(emptyLab, owned.Count == 0);
            if (synergyLab != null) synergyLab.text = EchoRunes.SynergySummary();

            rows.Clear();
            for (int i = 0; i < owned.Count; i++)
            {
                var r = owned[i];
                bool on = EchoRunes.IsEquipped(r.id);
                var row = EchoUi.Box(rows, "party-row ui-btn");
                row.pickingMode = PickingMode.Position;
                row.EnableInClassList("on", on);
                EchoUi.Text(row, (i + 1).ToString(), "key key-s");
                EchoUi.Text(row, $"{r.name} · {r.desc}", "party-name");
                EchoUi.Text(row, on ? "已装配" : "点击装配", "party-tag");
                row.RegisterCallback<PointerEnterEvent>(_ => EchoSfx.PlayUiHover());
                row.RegisterCallback<ClickEvent>(_ =>
                {
                    if (!EchoRunes.ToggleEquip(r.id))
                    {
                        EchoSfx.Play("error", 0.5f);
                        EchoHud.Toast($"最多同时装配 {EchoRunes.MaxSlots} 颗词条石");
                    }
                    sig = null;
                    Draw();
                });
            }
        }
    }
}
