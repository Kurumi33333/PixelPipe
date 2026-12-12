using UnityEngine;
using UnityEngine.UIElements;

namespace EchoDemo
{
    /// <summary>Experiment: render a UI Toolkit page to a transparent RenderTexture, show it on a camera-facing quad that lifts the bright strokes
    /// above 1.0 so the scene's Bloom lights them. Not wired into the game.</summary>
    public class EchoUiGlowTest : MonoBehaviour
    {
        public float boost = 3f, knee = 0.55f;
        RenderTexture rt; Material mat; GameObject quad, uiGo;

        void Start()
        {
            var cam = Camera.main;
            rt = new RenderTexture(1600, 900, 0, RenderTextureFormat.ARGB32) { name = "EchoUiGlowRT" }; rt.Create();
            var ps = ScriptableObject.CreateInstance<PanelSettings>();
            ps.targetTexture = rt; ps.clearColor = true; ps.colorClearValue = new Color(0, 0, 0, 0);
            ps.scaleMode = PanelScaleMode.ConstantPixelSize; ps.themeStyleSheet = Resources.Load<ThemeStyleSheet>("EchoTheme");
            uiGo = new GameObject("GlowUiDoc"); var doc = uiGo.AddComponent<UIDocument>(); doc.panelSettings = ps;
            var root = doc.rootVisualElement; root.style.flexGrow = 1; root.style.alignItems = Align.Center; root.style.justifyContent = Justify.Center;
            var gold = new Color(1f, .82f, .4f);
            var card = new VisualElement(); card.style.width = 520; card.style.height = 260; card.style.backgroundColor = new Color(.04f, .045f, .065f, .85f);
            foreach (var s in new[] { 0, 1, 2, 3 }) { }
            card.style.borderTopWidth = card.style.borderBottomWidth = card.style.borderLeftWidth = card.style.borderRightWidth = 3;
            card.style.borderTopColor = card.style.borderBottomColor = card.style.borderLeftColor = card.style.borderRightColor = gold;
            card.style.alignItems = Align.Center; card.style.justifyContent = Justify.Center;
            card.style.alignItems = Align.Center; card.style.justifyContent = Justify.SpaceEvenly;
            VisualElement Box(float w, float h, Color col) { var e = new VisualElement(); e.style.width = w; e.style.height = h; e.style.backgroundColor = col; return e; }
            var dia = Box(34, 34, new Color(1f, .93f, .7f)); dia.style.rotate = new Rotate(45);
            card.Add(dia);
            card.Add(Box(400, 16, gold));                               // bright gold bar: should glow
            card.Add(Box(400, 6, new Color(.45f, .36f, .18f)));         // dim bronze hairline: should stay quiet
            card.Add(Box(400, 16, new Color(.35f, .38f, .42f)));        // dull grey bar: no glow
            root.Add(card);

            mat = new Material(Shader.Find("Echo/UiGlow")); mat.SetTexture("_MainTex", rt);
            quad = GameObject.CreatePrimitive(PrimitiveType.Quad); Destroy(quad.GetComponent<Collider>());
            quad.name = "GlowUiQuad"; quad.GetComponent<MeshRenderer>().sharedMaterial = mat;
            quad.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            quad.transform.SetParent(cam.transform, false);
        }

        void LateUpdate()
        {
            var cam = Camera.main; if (!cam || !quad) return;
            float d = cam.nearClipPlane + 0.5f; float h = 2f * d * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad);
            if (cam.orthographic) { d = cam.nearClipPlane + 0.5f; h = cam.orthographicSize * 2f; }
            quad.transform.localPosition = new Vector3(0, 0, d); quad.transform.localRotation = Quaternion.identity;
            quad.transform.localScale = new Vector3(h * cam.aspect, h, 1f);
            mat.SetFloat("_Boost", boost); mat.SetFloat("_Knee", knee);
        }

        void OnDestroy() { if (quad) Destroy(quad); if (uiGo) Destroy(uiGo); if (rt) rt.Release(); }
    }
}
