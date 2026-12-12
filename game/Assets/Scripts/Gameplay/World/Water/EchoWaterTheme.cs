using UnityEngine;

namespace EchoDemo.Water
{
    /// <summary>
    /// Reusable visual preset for Echo/River water surfaces, waterfalls, and plunge pools.
    /// </summary>
    [CreateAssetMenu(fileName = "EchoWaterTheme", menuName = "Echo/Water/Water Theme")]
    public class EchoWaterTheme : ScriptableObject
    {
        public enum WaterMode
        {
            RiverOrLake = 0,
            WaterfallCurtain = 1,
            PlungeFoam = 2
        }

        [Header("Mode & Textures")]
        public WaterMode mode = WaterMode.RiverOrLake;
        public Texture2D rippleTexture;

        [Header("Depth & Absorption")]
        public Color shallow = new Color(0.72f, 0.80f, 0.68f, 1f);
        public Color deep = new Color(0.02f, 0.065f, 0.055f, 1f);
        public Color absorb = new Color(1.6f, 0.75f, 0.8f, 1f);
        [Range(0.05f, 4f)] public float depthRange = 0.85f;
        [Range(0f, 1f)] public float murk = 0.25f;

        [Header("Reflection & Shading")]
        public Color sky = new Color(0.22f, 0.30f, 0.36f, 1f);
        public Color skyLow = new Color(0.28f, 0.34f, 0.32f, 1f);
        public Color bankShade = new Color(0.07f, 0.11f, 0.06f, 1f);

        [Header("Flow, Ripples & Glints")]
        [Range(0f, 3f)] public float flow = 1.0f;
        [Range(0f, 1f)] public float ripple = 0.10f;
        [Range(0f, 3f)] public float refract = 1.0f;
        [Range(0f, 3f)] public float glintBoost = 1.25f;

        [Header("Shore Foam")]
        public Color foam = new Color(0.88f, 0.94f, 0.92f, 1f);
        [Range(0f, 1f)] public float foamWidth = 0.16f;

        [Header("Waterfall / Plunge Extras")]
        public Color tintColor = new Color(0.55f, 0.78f, 0.86f, 1f);
        public Color crestColor = new Color(0.92f, 0.97f, 1f, 1f);
        [Range(0f, 6f)] public float scrollSpeed = 1.8f;
        [Range(0f, 1f)] public float curtainAlpha = 0.82f;

        static readonly int GlobalRippleTexId = Shader.PropertyToID("_EchoRippleTex");
        static Texture2D cachedDefaultRipple;

        public void EnsureGlobalRippleTexture()
        {
            if (rippleTexture != null)
            {
                Shader.SetGlobalTexture(GlobalRippleTexId, rippleTexture);
                return;
            }
            if (Shader.GetGlobalTexture(GlobalRippleTexId) != null) return;
            if (cachedDefaultRipple == null)
                cachedDefaultRipple = Resources.Load<Texture2D>("EchoWater/ripple");
            if (cachedDefaultRipple != null)
                Shader.SetGlobalTexture(GlobalRippleTexId, cachedDefaultRipple);
        }

        public Material CreateMaterial(string materialName = null)
        {
            var shader = Shader.Find("Echo/River");
            if (shader == null)
                shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = new Material(shader)
            {
                name = string.IsNullOrEmpty(materialName) ? $"{name}_Mat" : materialName
            };
            ApplyTo(mat);
            return mat;
        }

        public void ApplyTo(Material mat)
        {
            if (mat == null) return;
            EnsureGlobalRippleTexture();

            if (mat.HasProperty("_WaterMode")) mat.SetFloat("_WaterMode", (float)mode);
            if (mat.HasProperty("_Shallow")) mat.SetColor("_Shallow", shallow);
            if (mat.HasProperty("_Deep")) mat.SetColor("_Deep", deep);
            if (mat.HasProperty("_Absorb")) mat.SetColor("_Absorb", absorb);
            if (mat.HasProperty("_DepthRange")) mat.SetFloat("_DepthRange", depthRange);
            if (mat.HasProperty("_Murk")) mat.SetFloat("_Murk", murk);

            if (mat.HasProperty("_Sky")) mat.SetColor("_Sky", sky);
            if (mat.HasProperty("_SkyLow")) mat.SetColor("_SkyLow", skyLow);
            if (mat.HasProperty("_BankShade")) mat.SetColor("_BankShade", bankShade);

            if (mat.HasProperty("_Flow")) mat.SetFloat("_Flow", flow);
            if (mat.HasProperty("_Ripple")) mat.SetFloat("_Ripple", ripple);
            if (mat.HasProperty("_Refract")) mat.SetFloat("_Refract", refract);
            if (mat.HasProperty("_GlintBoost")) mat.SetFloat("_GlintBoost", glintBoost);

            if (mat.HasProperty("_Foam")) mat.SetColor("_Foam", foam);
            if (mat.HasProperty("_FoamWidth")) mat.SetFloat("_FoamWidth", foamWidth);

            if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", tintColor);
            if (mat.HasProperty("_CrestColor")) mat.SetColor("_CrestColor", crestColor);
            if (mat.HasProperty("_ScrollSpeed")) mat.SetFloat("_ScrollSpeed", scrollSpeed);
            if (mat.HasProperty("_CurtainAlpha")) mat.SetFloat("_CurtainAlpha", curtainAlpha);
        }
    }
}
