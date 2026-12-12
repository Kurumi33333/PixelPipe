using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace EchoDemo
{
    /// <summary>Ambient floating speech above a character's head rendered in screen-space UI Toolkit
    /// using the same crisp parchment-balloon style as <see cref="EchoHud"/>, immune to 3D Depth of Field blur.</summary>
    public static class EchoSay
    {
        public static void Show(Transform parent, string text, Color col, float height = 2.6f, float life = 2.8f)
        {
            if (!parent || string.IsNullOrEmpty(text)) return;
            string formatted = EchoStory.Format(text).Trim();
            if (string.IsNullOrEmpty(formatted)) return;

            SplitSpeakerAndBody(parent, formatted, out string who, out string body);
            if (string.IsNullOrEmpty(body)) return;

            EchoSayHost.Ensure().Enqueue(parent, who, body, height, Mathf.Max(0.8f, life));
        }

        static void SplitSpeakerAndBody(Transform parent, string raw, out string who, out string body)
        {
            who = null;
            body = raw;

            int bar = raw.IndexOf('|');
            if (bar > 0)
            {
                who = raw.Substring(0, bar).Trim();
                body = raw.Substring(bar + 1).Trim();
            }
            else
            {
                int colon = raw.IndexOf('：');
                if (colon > 0 && colon <= 8)
                {
                    who = raw.Substring(0, colon).Trim();
                    body = raw.Substring(colon + 1).Trim();
                }
            }

            if (string.IsNullOrEmpty(who) && parent)
            {
                var talk = parent.GetComponent<EchoInteractable>();
                if (talk && !string.IsNullOrWhiteSpace(talk.title))
                    who = EchoStory.Format(talk.title).Trim();
            }

            if (who == "主角") who = EchoStory.PlayerName;
        }
    }

    sealed class EchoSayHost : MonoBehaviour
    {
        static EchoSayHost instance;

        sealed class Entry
        {
            public Transform target;
            public string who;
            public string body;
            public float fallbackHeight;
            public float startTime;
            public float life;
            public string geomSig;
            public VisualElement wrap;
            public EchoVec.Gfx gfx;
            public Label whoLabel;
            public Label bodyLabel;
        }

        readonly List<Entry> entries = new List<Entry>();
        UIDocument doc;
        VisualElement root;
        Camera mainCam;

        public static EchoSayHost Ensure()
        {
            if (instance) return instance;
            var go = new GameObject("EchoSayUI");
            instance = go.AddComponent<EchoSayHost>();
            instance.InitDocument();
            return instance;
        }

        void InitDocument()
        {
            doc = gameObject.AddComponent<UIDocument>();
            doc.panelSettings = EchoVec.Panel();
            doc.sortingOrder = 15;

            root = doc.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            root.style.position = Position.Absolute;
            root.style.left = 0; root.style.top = 0; root.style.right = 0; root.style.bottom = 0;
            EchoVec.FontOn(root);
        }

        void OnDestroy()
        {
            if (instance == this) instance = null;
            entries.Clear();
        }

        public void Enqueue(Transform target, string who, string body, float height, float life)
        {
            if (root == null) InitDocument();

            for (int i = entries.Count - 1; i >= 0; i--)
            {
                if (entries[i].target == target) RemoveAt(i);
            }

            var wrap = new VisualElement { pickingMode = PickingMode.Ignore };
            wrap.style.position = Position.Absolute;
            wrap.style.left = 0; wrap.style.top = 0; wrap.style.right = 0; wrap.style.bottom = 0;
            EchoVec.FontOn(wrap);

            var gfx = new EchoVec.Gfx();
            wrap.Add(gfx);

            var whoLabel = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
            whoLabel.style.position = Position.Absolute;
            whoLabel.style.fontSize = 18;
            whoLabel.style.color = new Color(0.141f, 0.114f, 0.094f, 1f);
            whoLabel.style.unityTextAlign = TextAnchor.MiddleLeft;
            whoLabel.style.letterSpacing = 1.5f;
            whoLabel.style.whiteSpace = WhiteSpace.NoWrap;
            whoLabel.style.marginLeft = whoLabel.style.marginRight = whoLabel.style.marginTop = whoLabel.style.marginBottom = 0;
            whoLabel.style.paddingLeft = whoLabel.style.paddingRight = whoLabel.style.paddingTop = whoLabel.style.paddingBottom = 0;
            whoLabel.style.textShadow = new TextShadow { offset = Vector2.zero, blurRadius = 0f, color = Color.clear };
            wrap.Add(whoLabel);

            var bodyLabel = new Label { enableRichText = false, pickingMode = PickingMode.Ignore };
            bodyLabel.style.position = Position.Absolute;
            bodyLabel.style.fontSize = 22;
            bodyLabel.style.color = new Color(0.118f, 0.094f, 0.078f, 1f);
            bodyLabel.style.unityTextAlign = TextAnchor.UpperLeft;
            bodyLabel.style.letterSpacing = 0.8f;
            bodyLabel.style.whiteSpace = WhiteSpace.Normal;
            bodyLabel.style.marginLeft = bodyLabel.style.marginRight = bodyLabel.style.marginTop = bodyLabel.style.marginBottom = 0;
            bodyLabel.style.paddingLeft = bodyLabel.style.paddingRight = bodyLabel.style.paddingTop = bodyLabel.style.paddingBottom = 0;
            bodyLabel.style.textShadow = new TextShadow { offset = new Vector2(0f, 0.5f), blurRadius = 0f, color = new Color(1f, 0.98f, 0.94f, 0.35f) };
            wrap.Add(bodyLabel);

            root.Add(wrap);
            entries.Add(new Entry
            {
                target = target,
                who = who,
                body = body,
                fallbackHeight = height,
                startTime = Time.time,
                life = life,
                wrap = wrap,
                gfx = gfx,
                whoLabel = whoLabel,
                bodyLabel = bodyLabel
            });
        }

        void RemoveAt(int index)
        {
            var e = entries[index];
            e.wrap?.RemoveFromHierarchy();
            entries.RemoveAt(index);
        }

        void LateUpdate()
        {
            if (root == null || entries.Count == 0) return;

            bool supressAll = !EchoHud.Visible || EchoHud.InDialogue || EchoHud.MenuOpen || EchoBattle.Active;
            root.style.display = supressAll ? DisplayStyle.None : DisplayStyle.Flex;

            if (!mainCam) mainCam = Camera.main;
            float canvasW = Screen.height > 0 ? Screen.width / (Screen.height / EchoVec.RefH) : EchoVec.RefW;
            float now = Time.time;

            for (int i = entries.Count - 1; i >= 0; i--)
            {
                var e = entries[i];
                float age = now - e.startTime;
                if (!e.target || age >= e.life)
                {
                    RemoveAt(i);
                    continue;
                }
                if (supressAll) continue;

                if (!mainCam)
                {
                    e.wrap.style.display = DisplayStyle.None;
                    continue;
                }

                Vector3 headWS = ResolveHeadWorldPos(e.target, e.fallbackHeight);
                Vector3 sp = mainCam.WorldToScreenPoint(headWS);
                if (sp.z <= 0f)
                {
                    e.wrap.style.display = DisplayStyle.None;
                    continue;
                }

                e.wrap.style.display = DisplayStyle.Flex;
                float fadeIn = Mathf.Clamp01(age / 0.14f);
                float fadeOut = 1f - Mathf.Clamp01((age / e.life - 0.80f) / 0.20f);
                e.wrap.style.opacity = Mathf.Min(fadeIn, fadeOut);

                Vector2 cv = EchoVec.ToCanvas(sp);
                float tx = cv.x;
                float ty = cv.y;

                bool hasHeader = !string.IsNullOrEmpty(e.who);
                float bw = Mathf.Clamp(120f + e.body.Length * 22f, 260f, 480f);
                float bh = e.body.Length > 36 ? 142f : (e.body.Length > 17 ? 118f : (hasHeader ? 98f : 78f));
                float bx = Mathf.Clamp(tx - bw * 0.5f, 36f, Mathf.Max(36f, canvasW - 36f - bw));
                float by = Mathf.Clamp(ty - 30f - bh, 28f, 740f - bh);
                float tailBaseX = Mathf.Clamp(tx, bx + 42f, bx + bw - 42f);
                float tipX = Mathf.Clamp(tx, tailBaseX - 54f, tailBaseX + 54f);
                float tipY = Mathf.Clamp(Mathf.Max(by + bh + 18f, ty), by + bh + 18f, 876f);
                float ruleW = hasHeader ? Mathf.Clamp(28f + e.who.Length * 19f, 84f, bw - 56f) : 0f;

                e.gfx.At(0f, 0f, canvasW, EchoVec.RefH);
                string sig = $"{bx:F1}|{by:F1}|{bw:F0}|{bh:F0}|{tailBaseX:F1}|{tipX:F1}|{tipY:F1}|{hasHeader}|{ruleW:F0}";
                if (e.geomSig != sig)
                {
                    e.geomSig = sig;
                    float bx0 = bx, by0 = by, bw0 = bw, bh0 = bh, tbx0 = tailBaseX, tpx0 = tipX, tpy0 = tipY, rw0 = ruleW;
                    bool hh0 = hasHeader;
                    e.gfx.draw = (p, w, h) => EchoHud.PaintParchmentBubble(p, bx0, by0, bw0, bh0, tbx0, tpx0, tpy0, hh0, rw0);
                    e.gfx.MarkDirtyRepaint();
                }

                e.whoLabel.style.display = hasHeader ? DisplayStyle.Flex : DisplayStyle.None;
                if (hasHeader)
                {
                    e.whoLabel.text = e.who;
                    e.whoLabel.style.left = bx + 24f;
                    e.whoLabel.style.top = by + 10f;
                    e.whoLabel.style.width = bw - 48f;
                    e.whoLabel.style.height = 24f;
                }

                e.bodyLabel.text = e.body;
                e.bodyLabel.style.unityTextAlign = hasHeader ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft;
                e.bodyLabel.style.left = bx + 26f;
                e.bodyLabel.style.top = hasHeader ? (by + 42f) : (by + 16f);
                e.bodyLabel.style.width = bw - 52f;
                e.bodyLabel.style.height = hasHeader ? (bh - 54f) : (bh - 32f);
            }
        }

        static Vector3 ResolveHeadWorldPos(Transform target, float fallbackHeight)
        {
            Vector3 basePos = target.position;
            float topY = basePos.y + 1.8f;
            bool foundRenderer = false;
            foreach (var r in target.GetComponentsInChildren<Renderer>())
            {
                if (!r || !r.enabled) continue;
                if (!foundRenderer || r.bounds.max.y > topY) { topY = r.bounds.max.y; foundRenderer = true; }
            }
            return foundRenderer
                ? new Vector3(basePos.x, Mathf.Max(basePos.y + 1.35f, topY) + 0.35f, basePos.z)
                : basePos + Vector3.up * Mathf.Max(1.8f, fallbackHeight * 0.72f);
        }
    }
}
