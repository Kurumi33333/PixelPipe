using UnityEngine;
using UnityEngine.UIElements;

namespace EchoDemo
{
    /// <summary>The one door from the gameplay overlays that used to be IMGUI (merchant exchange, party, mana / water bars) to
    /// UI Toolkit. Each overlay owns a page under Assets/UI2/Resources/EchoUi (Shop.uxml, Party.uxml, Magic.uxml); a page imports
    /// Echo.uss, so it only ever uses the shared skin vocabulary. The page is mounted into a UIDocument on the shared vector panel
    /// (EchoVec), so it lands on the same 1600x900 canvas as the HUD and no overlay needs a scene reference. Nothing here can be clicked:
    /// all three panels are driven by keys, as before.</summary>
    public static class EchoUi
    {
        /// <summary>The HUD document renders at sorting order 0; the overlays live above it, so the merchant page covers the HUD.</summary>
        public const int SortingOrder = 20;

        /// <summary>The one vector panel every page and the HUD render into (EchoVec).</summary>
        public static PanelSettings Panel() => EchoVec.Panel();

        /// <summary>Instantiate the page at Assets/UI/Resources/<paramref name="page"/>.uxml into a UIDocument parented to
        /// <paramref name="owner"/>, and return the page root. Null when the page asset is missing (the overlay then stays silent
        /// instead of spamming errors every frame).</summary>
        public static VisualElement Mount(Component owner, string page)
        {
            var tree = Resources.Load<VisualTreeAsset>(page);
            if (!tree)
            {
                Debug.LogWarning($"[UI] missing page Assets/Resources/{page}.uxml");
                return null;
            }

            // added inactive: UIDocument then builds its tree once, on activation, with the panel and the asset already set
            var go = new GameObject("UI " + page);
            go.SetActive(false);
            go.transform.SetParent(owner.transform, false);
            var doc = go.AddComponent<UIDocument>();
            doc.panelSettings = Panel();
            doc.sortingOrder = SortingOrder;
            doc.visualTreeAsset = tree;
            go.SetActive(true);

            var root = doc.rootVisualElement;
            if (root == null) { Debug.LogWarning($"[UI] page {page} built no tree"); return null; }
            root.pickingMode = PickingMode.Ignore;
            EchoVec.FontOn(root); EchoVec.DressTree(root); return root;
        }

        /// <summary>A child element carrying the given (space separated) skin / layout classes.</summary>
        public static VisualElement Box(VisualElement parent, string classes)
        {
            var e = new VisualElement();
            Classes(e, classes); EchoVec.Dress(e);
            parent?.Add(e);
            return e;
        }

        /// <summary>A label carrying the given classes; rich text off, all text here is plain.</summary>
        public static Label Text(VisualElement parent, string text, string classes)
        {
            var l = new Label(text) { enableRichText = false };
            Classes(l, classes); EchoVec.Dress(l);
            parent?.Add(l);
            return l;
        }

        static void Classes(VisualElement e, string classes)
        {
            if (string.IsNullOrEmpty(classes)) return;
            foreach (var c in classes.Split(' ')) if (c.Length > 0) e.AddToClassList(c);
        }

        /// <summary>Show or hide an overlay; a null element is a page that failed to load, which must not throw.</summary>
        public static void Show(VisualElement e, bool on)
        {
            if (e == null) return;
            var display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (e.style.display != display) e.style.display = display;
        }

        /// <summary>Bar fill as a fraction of its trough, the same idiom as the HUD health bar.</summary>
        public static void Fill(VisualElement fill, float ratio)
        {
            if (fill != null) fill.style.width = Length.Percent(100f * Mathf.Clamp01(ratio));
        }
    }
}
