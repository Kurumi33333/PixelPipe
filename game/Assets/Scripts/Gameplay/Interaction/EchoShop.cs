using UnityEngine;
using UnityEngine.UIElements;

namespace EchoDemo
{
    /// <summary>Persistent apothecary herb exchange: 2 leaves for 2 resonance traps, or 1 leaf for 1 potion.</summary>
    public static class EchoShop
    {
        /// <summary>Option 0: 2 herbs/leaves for 2 resonance traps. Option 1: 1 herb/leaf for 1 potion.</summary>
        public static bool Trade(int option)
        {
            int cost;
            string reward;
            int amount = 1;
            switch (option)
            {
                case 0: cost = 2; reward = "trap"; amount = 2; break;
                case 1: cost = 1; reward = "potion"; amount = 1; break;
                default: return false;
            }

            if (EchoStory.State == null || Items.Count("leaf") < cost) return false;
            for (int i = 0; i < cost; i++) Items.TryConsume("leaf");
            Items.Add(reward, amount);
            EchoStory.Fire("talk_apothecary");
            Persist();
            return true;
        }

        public static void Persist()
        {
            if (EchoStory.State != null) new SaveService(EchoStory.State).Save();
        }
    }

    /// <summary>Apothecary Irena at the village market stall. Supports both keyboard (E, 1/2, Esc) and direct mouse clicks on rows / close.</summary>
    public class EchoShopkeeper : MonoBehaviour
    {
        static EchoShopkeeper instance;
        public static bool IsOpen => instance && instance.open;

        EchoPlayer player;
        bool open;
        string message = "药师伊蕾娜：把采集到的回响草交给我，可以调配『共鸣捕捉符』与『治疗药水』哦。";
        VisualElement view, shop;
        VisualElement row0, row1, closeBtn;
        Label leaves, traps, potions, msg;

        public static void Boot()
        {
            if (instance || !EchoTerrain.Active) return;
            var pos = new Vector3(9.6f, 0f, -9.6f);
            pos.y = EchoTerrain.Height(pos.x, pos.z);
            var go = new GameObject("药师伊蕾娜");
            go.transform.position = pos;
            var body = EchoLife.Body(null, go.transform);
            var sr = body.GetComponentInChildren<SpriteRenderer>();
            if (sr) sr.color = new Color(0.76f, 0.96f, 0.86f);
            var playerRef = FindFirstObjectByType<EchoPlayer>();
            var sh = playerRef ? playerRef.transform.Find("shadow") : null;
            if (sh) { var s = Instantiate(sh.gameObject, go.transform); s.name = "shadow"; }
            var it = go.AddComponent<EchoInteractable>();
            it.id = "shop_irena"; it.title = "药师伊蕾娜"; it.verb = "兑换补给"; it.radius = 2.4f; it.promptHeight = 2.5f;
            EchoStory.SetAnchorTarget("shop_irena", pos);
            instance = go.AddComponent<EchoShopkeeper>();
        }

        void Update()
        {
            if (!player) player = FindFirstObjectByType<EchoPlayer>();
            if (!player) return;
            bool near = Vector3.Distance(player.transform.position, transform.position) <= 2.6f;
            if (open && !near) { SetOpen(false); return; }
            if (open && (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1))) { SetOpen(false); return; }
            if (Input.GetKeyDown(KeyCode.E) && !EchoHud.InDialogue && !EchoHud.MenuOpen)
            {
                if (open) SetOpen(false);
                else if (near)
                {
                    EchoHud.Close();
                    var plComp = player.GetComponent<EchoPlayer>();
                    if (plComp) plComp.Face(transform.position);
                    message = "药师伊蕾娜：点击条目或按 1 / 2 即可兑换补给。";
                    SetOpen(true);
                }
                return;
            }
            if (!open) return;
            if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1)) Trade(0);
            else if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2)) Trade(1);
        }

        void Trade(int option)
        {
            bool success = EchoShop.Trade(option);
            message = success
                ? (option == 0 ? "兑换成功！获得 共鸣捕捉符 x2。" : "兑换成功！获得 治疗药水 x1。")
                : (option == 0 ? "回响草不足：需要 2 株。" : "回响草不足：需要 1 株。");
            EchoSfx.Play(success ? "pickup" : "error", 0.55f);
            if (success)
            {
                EchoHud.Toast(option == 0 ? "获得 共鸣捕捉符 x2" : "获得 治疗药水 x1");
                Debug.Log($"[SHOP] option={option + 1} leaf={Items.Count("leaf")} trap={Items.Count("trap")} potion={Items.Count("potion")}");
            }
            Refresh();
        }

        void SetOpen(bool value)
        {
            if (open == value) return;
            open = value;
            EchoPlayer.Locked = value;
            if (open) Build();
            EchoUi.Show(shop, open);
            if (open) Refresh();
            EchoSfx.Play(open ? "ui_open" : "ui_close", 0.45f);
        }

        void Build()
        {
            if (view != null) return;
            view = EchoUi.Mount(this, "EchoUi/Shop");
            if (view == null) return;
            shop = view.Q("shop");
            leaves = view.Q<Label>("leaf"); traps = view.Q<Label>("trap"); potions = view.Q<Label>("potion"); msg = view.Q<Label>("msg");
            if (shop != null) shop.pickingMode = PickingMode.Position;
            row0 = view.Q("shop-row-0"); row1 = view.Q("shop-row-1"); closeBtn = view.Q("shop-close");
            BindRow(row0, 0);
            BindRow(row1, 1);
            if (closeBtn != null)
            {
                closeBtn.pickingMode = PickingMode.Position;
                closeBtn.RegisterCallback<PointerEnterEvent>(_ => EchoSfx.PlayUiHover());
                closeBtn.RegisterCallback<ClickEvent>(_ => SetOpen(false));
            }
        }

        void BindRow(VisualElement r, int opt)
        {
            if (r == null) return;
            r.pickingMode = PickingMode.Position;
            r.RegisterCallback<PointerEnterEvent>(_ => { r.AddToClassList("on"); EchoSfx.PlayUiHover(); });
            r.RegisterCallback<PointerLeaveEvent>(_ => r.RemoveFromClassList("on"));
            r.RegisterCallback<ClickEvent>(_ => Trade(opt));
        }

        void Refresh()
        {
            if (leaves == null || msg == null) return;
            leaves.text = "回响草 " + Items.Count("leaf");
            traps.text = "捕捉符 " + Items.Count("trap");
            potions.text = "药水 " + Items.Count("potion");
            msg.text = message;
        }
    }
}
