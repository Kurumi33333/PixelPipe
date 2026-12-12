using System.Collections;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace EchoDemo
{
    /// <summary>Style unification of the scenery (§447): disables pre-postprocess Painterly &amp; TiltShift passes (so HDR glints reach
    /// Bloom uncrushed and <see cref="EchoDof"/> is sole DoF authority), tunes crisp small-radius SSAO, restores authored house/foliage
    /// textures over blotchy 16px reductions, and preserves subtle sunlit mineral sheen on rocks and stone.</summary>
    public class EchoStyleUnify : MonoBehaviour
    {
        static EchoStyleUnify instance;

        public static void Boot()
        {
            if (instance) return;
            var go = new GameObject("EchoStyleUnify");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<EchoStyleUnify>();
        }

        void Awake()
        {
            if (instance && instance != this) { Destroy(gameObject); return; }
            instance = this;
            DisableFullScreenBlurs();
            EnableSsao();
        }

        IEnumerator Start()
        {
            yield return null;
            DisableFullScreenBlurs();
            EnableSsao();
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked()) yield break;
            yield return new WaitForSeconds(0.8f);    // right after EchoPixelTextures (0.5s) swaps materials
            Apply();
            yield return new WaitForSeconds(3.2f);    // 4.0s mark for scene builders
            Apply();
            yield return new WaitForSeconds(16f);     // 20.0s mark for late woodland / site materials
            Apply();
        }

        void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        /// <summary>Disables both Painterly and TiltShift FullScreenPassRendererFeatures across active URP renderers, and zeroes
        /// _Radius on any Echo/TiltShift material as backup so the 24-tap box blur never crushes HDR highlights before Bloom.</summary>
        public static void DisableFullScreenBlurs()
        {
            DisableRendererFeatures(GraphicsSettings.currentRenderPipeline);
            if (QualitySettings.renderPipeline && QualitySettings.renderPipeline != GraphicsSettings.currentRenderPipeline)
                DisableRendererFeatures(QualitySettings.renderPipeline);

            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (!m || !m.shader) continue;
                if (m.shader.name == "Echo/TiltShift")
                {
                    m.SetFloat("_Radius", 0f);
                    m.SetFloat("_Depth", 0f);
                }
            }
        }

        static void DisablePainterly() => DisableFullScreenBlurs();

        static void DisableRendererFeatures(RenderPipelineAsset rp)
        {
            if (!rp) return;
            var fi = rp.GetType().GetField("m_RendererDataList", BindingFlags.NonPublic | BindingFlags.Instance);
            var list = fi != null ? fi.GetValue(rp) as ScriptableRendererData[] : null;
            if (list == null) return;
            foreach (var rd in list)
            {
                if (!rd) continue;
                foreach (var f in rd.rendererFeatures)
                {
                    var fs = f as FullScreenPassRendererFeature;
                    if (fs == null) continue;
                    string matShader = fs.passMaterial && fs.passMaterial.shader ? fs.passMaterial.shader.name : string.Empty;
                    if (f.name == "Painterly" || f.name == "TiltShift" || matShader == "Echo/TiltShift")
                        f.SetActive(false);
                }
            }
        }

        /// <summary>Grounded OT2 contact SSAO for wall feet, steps, terrace crevices and tree roots.</summary>
        public static void EnableSsao()
        {
            ConfigureSsaoOnPipeline(GraphicsSettings.currentRenderPipeline);
            if (QualitySettings.renderPipeline && QualitySettings.renderPipeline != GraphicsSettings.currentRenderPipeline)
                ConfigureSsaoOnPipeline(QualitySettings.renderPipeline);
        }

        static void ConfigureSsaoOnPipeline(RenderPipelineAsset rp)
        {
            if (!rp) return;
            var fi = rp.GetType().GetField("m_RendererDataList", BindingFlags.NonPublic | BindingFlags.Instance);
            var list = fi != null ? fi.GetValue(rp) as ScriptableRendererData[] : null;
            if (list == null) return;
            const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            foreach (var rd in list)
            {
                if (!rd) continue;
                foreach (var f in rd.rendererFeatures)
                {
                    var ao = f as ScreenSpaceAmbientOcclusion;
                    if (ao == null) continue;
                    var sf = ao.GetType().GetField("m_Settings", BindingFlags.NonPublic | BindingFlags.Instance);
                    var st = sf != null ? sf.GetValue(ao) : null;
                    if (st != null)
                    {
                        var sty = st.GetType();
                        sty.GetField("Radius", any)?.SetValue(st, 0.38f);
                        sty.GetField("Intensity", any)?.SetValue(st, 1.45f);
                        sty.GetField("DirectLightingStrength", any)?.SetValue(st, 0.30f);
                        sty.GetField("Falloff", any)?.SetValue(st, 85f);
                        sf.SetValue(ao, st);
                    }
                    ao.SetActive(true);
                }
            }
        }

        public static void Apply()
        {
            DisableFullScreenBlurs();
            EnableSsao();

            // Keep procedural grime/facade/masonry overlays off on Echo/Haze so walls and characters stay clean.
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                if (m && m.shader && m.shader.name == "Echo/Haze")
                {
                    m.SetFloat("_BaseAO", 0f);
                    m.SetFloat("_Grime", 0f);
                    m.SetFloat("_Facade", 0f);
                    m.SetFloat("_Masonry", 0f);
                }

            // Restore authored house/prop/foliage textures over coarse _pix reductions so plaster and leaf clusters stay crisp.
            var orig = new System.Collections.Generic.Dictionary<string, Texture>();
            foreach (var t in Resources.FindObjectsOfTypeAll<Texture2D>())
                if (t && !t.name.EndsWith("_pix") && !orig.ContainsKey(t.name))
                    orig[t.name] = t;

            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (!m || !m.shader || m.shader.name.StartsWith("Hidden/")) continue;
                foreach (var pn in new[] { "_BaseMap", "_MainTex" })
                {
                    if (!m.HasProperty(pn)) continue;
                    var t = m.GetTexture(pn);
                    if (!t || !t.name.EndsWith("_pix")) continue;
                    if (orig.TryGetValue(t.name.Substring(0, t.name.Length - 4), out Texture o))
                        m.SetTexture(pn, o);
                }
            }

            Texture leaf = null, fir = null;
            var foliage = new System.Collections.Generic.List<Material>();
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (!m || !m.shader || m.shader.name != "Echo/Foliage") continue;
                foliage.Add(m);
                var t = m.GetTexture("_MainTex");
                if (!t) continue;
                if (t.name == "leaf_cluster") leaf = t;
                else if (t.name == "fir_spray") fir = t;
            }
            foreach (var m in foliage)
            {
                var t = m.GetTexture("_MainTex");
                if (!t) continue;
                if (leaf && t.name.StartsWith("leaf_cluster_pix")) m.SetTexture("_MainTex", leaf);
                else if (fir && t.name.StartsWith("fir_spray_pix")) m.SetTexture("_MainTex", fir);
                m.SetFloat("_PixelLevels", 64f);
            }

            // Rocks & stone: matte painted relief so rocks never look wet or glossy next to matte ground tiles.
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (!m || !m.shader || m.shader.name != "Universal Render Pipeline/Lit" || !m.mainTexture) continue;
                var tn = m.mainTexture.name;
                if (!tn.Contains("rock") && !tn.Contains("stone")) continue;
                EchoGroundTiles.Smooth(m.mainTexture);
                if (m.HasProperty("_BumpMap")) EchoGroundTiles.Smooth(m.GetTexture("_BumpMap"));
                if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", 1.10f);
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0f);
                if (m.HasProperty("_SpecularHighlights")) m.SetFloat("_SpecularHighlights", 0f);
                if (m.HasProperty("_EnvironmentReflections")) m.SetFloat("_EnvironmentReflections", 0f);
                m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            }
        }
    }
}
