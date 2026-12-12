using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace EchoDemo
{
    /// <summary>Look-development override, only active with `-look "key=value,key=r:g:b,..."` on the command line: lets the light, haze,
    /// grade, tilt-shift and camera numbers be tried per run without rebuilding the scene (final values are then baked into
    /// EchoBuilder). Keys: amb, sun, fogd, fogc, hazed, hazec, hazes, exp, con, sat, bloomt, bloomi, blooms, vig, liftw, gammaw, gainw,
    /// tsband, tssoft, tsradius, tsbias, pitch, fov, dist, pooli, poolr, poola, poolc, shc, shb, cf, wb, tsdepth, tsdstart.</summary>
    public class EchoLookTune : MonoBehaviour
    {
        public static void Boot()
        {
            var a = System.Environment.GetCommandLineArgs(); int i = System.Array.IndexOf(a, "-look");
            if (i < 0 || i + 1 >= a.Length) return;
            if (FindFirstObjectByType<EchoLookTune>()) return;
            new GameObject("LookTune").AddComponent<EchoLookTune>().spec = a[i + 1];
        }

        public string spec, hide; readonly Dictionary<string, float[]> kv = new();

        IEnumerator Start()
        {
            foreach (var part in spec.Split(','))
            {
                var p = part.Split('='); if (p.Length != 2) continue;
                if (p[0].Trim() == "hide") { hide = p[1].Trim(); continue; }   // hide=<text>: switch off every renderer whose name, shader or material name contains it (bisecting glare)
                var nums = p[1].Split(':'); var v = new float[nums.Length];
                for (int k = 0; k < nums.Length; k++) float.TryParse(nums[k], NumberStyles.Float, CultureInfo.InvariantCulture, out v[k]);
                kv[p[0].Trim()] = v;
            }
            if (Has("ptex", out var pv)) EchoPixelTextures.TexelsPerUnit = pv;   // pixel-texture knobs must be set before its 0.5 s Apply
            if (Has("plev", out pv)) EchoPixelTextures.Levels = (int)pv;
            if (Has("pmax", out pv)) EchoPixelTextures.MaxSize = (int)pv;
            if (Has("pshr", out pv)) EchoPixelTextures.Shrink = pv;
            yield return null; yield return null; yield return null;   // after EchoGrade and EchoTimeOfDay and the camera have run Awake/Start
            Apply();
        }

        bool Has(string k, out float v) { v = 0; if (kv.TryGetValue(k, out var a) && a.Length > 0) { v = a[0]; return true; } return false; }
        bool HasC(string k, out Color c) { c = default; if (kv.TryGetValue(k, out var a) && a.Length >= 3) { c = new Color(a[0], a[1], a[2]); return true; } return false; }

        /// <summary>`probe=x:y` (pixels of a 1600x900 shot): after the player is at the bridge spot, lists every renderer whose screen bounds contain that pixel.</summary>
        IEnumerator Probe(Camera cam, float px, float py)
        {
            var player = EchoWorldState.ResolveHero(); int logged = 0;
            while (logged < 2)
            {
                yield return new WaitForSeconds(0.25f);
                if (!player || (player.position - new Vector3(12, 0, -5)).sqrMagnitude > 9f) continue;   // only at the bridge spot
                logged++;
                var p = new Vector2(px / 1600f * cam.pixelWidth, py / 900f * cam.pixelHeight); p.y = cam.pixelHeight - p.y;
                foreach (var hit in Physics.RaycastAll(cam.ScreenPointToRay(new Vector3(p.x, p.y, 0)), 400f))
                    Debug.Log($"[PROBE] ray hit '{hit.collider.name}' ({hit.collider.GetType().Name}) at {hit.point} dist {hit.distance:F1} normal {hit.normal}");
                foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                {
                    if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                    var b = r.bounds; float minx = 1e9f, miny = 1e9f, maxx = -1e9f, maxy = -1e9f; bool front = false;
                    for (int i = 0; i < 8; i++)
                    {
                        var c = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                        var s = cam.WorldToScreenPoint(c); if (s.z <= 0) continue; front = true;
                        minx = Mathf.Min(minx, s.x); maxx = Mathf.Max(maxx, s.x); miny = Mathf.Min(miny, s.y); maxy = Mathf.Max(maxy, s.y);
                    }
                    if (!front || p.x < minx || p.x > maxx || p.y < miny || p.y > maxy) continue;
                    if ((maxx - minx) > cam.pixelWidth * 0.7f) continue;
                    var m = r.sharedMaterial;
                    Debug.Log($"[PROBE] {r.GetType().Name} '{r.name}' parent='{(r.transform.parent ? r.transform.parent.name : "")}' shader='{(m && m.shader ? m.shader.name : "?")}' size={(maxx - minx):F0}x{(maxy - miny):F0}");
                }
                Debug.Log("[PROBE] ---");
            }
        }

        /// <summary>The renderer's SSAO feature is built inactive (§110 perf); this turns it on at runtime and sets its private settings.</summary>
        static void Ssao(float intensity, float radius)
        {
            foreach (var rd in Resources.FindObjectsOfTypeAll<UniversalRendererData>())
                foreach (var feat in rd.rendererFeatures)
                {
                    if (!(feat is ScreenSpaceAmbientOcclusion)) continue;
                    feat.SetActive(intensity > 0f);
                    var sf = typeof(ScreenSpaceAmbientOcclusion).GetField("m_Settings", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    var st = sf?.GetValue(feat); if (st == null) continue;
                    void Set(string n, float v) { var fi = st.GetType().GetField(n, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance); if (fi != null) fi.SetValue(st, v); }
                    if (intensity > 0f) Set("Intensity", intensity);
                    if (radius > 0f) Set("Radius", radius);
                    Debug.Log($"[LOOK] ssao {(intensity > 0f ? "on" : "off")} i={intensity} r={radius}");
                }
        }

        void Apply()
        {
            if (Has("amb", out var f)) RenderSettings.ambientIntensity = f;
            if (Has("sun", out f) && RenderSettings.sun) RenderSettings.sun.intensity = f;
            if (RenderSettings.sun && (Has("sunx", out var sx) | Has("suny", out var sy)))   // sun elevation / azimuth in degrees (§417)
            {
                var e = RenderSettings.sun.transform.eulerAngles; Has("sunx", out sx); Has("suny", out sy);
                RenderSettings.sun.transform.rotation = Quaternion.Euler(sx > 0f ? sx : e.x, sy != 0f ? sy : e.y, 0f);
            }
            if (RenderSettings.sun && HasC("sunc", out var sc)) RenderSettings.sun.color = sc;
            if (Has("msaa", out f) && UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset up) up.msaaSampleCount = (int)f;
            if (Has("fogd", out f)) RenderSettings.fogDensity = f;
            if (Has("ssao", out f)) Ssao(f, Has("ssaor", out var sr) ? sr : -1f);   // screen-space AO on/off and intensity (0 = off), radius
            if (HasC("fogc", out var c)) RenderSettings.fogColor = c;
            DynamicGI.UpdateEnvironment();
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (m.name == "EchoHaze")
                {
                    if (Has("hazed", out f)) m.SetFloat("_Density", f);
                    if (Has("hazes", out f)) m.SetFloat("_Scatter", f);
                    if (Has("dapple", out f)) m.SetFloat("_Dapple", f);   // canopy dapple strength / size (world units)
                    if (Has("dapples", out f)) m.SetFloat("_DappleScale", f);
                    if (Has("edge", out f)) m.SetFloat("_EdgeLight", f);   // convex edge light / base occlusion (§408 P4)
                    if (Has("baseao", out f)) m.SetFloat("_BaseAO", f);
                    if (Has("masonry", out f)) m.SetFloat("_Masonry", f); if (Has("grime", out f)) m.SetFloat("_Grime", f); if (Has("farmix", out f)) m.SetFloat("_FarMix", f); if (Has("facade", out f)) m.SetFloat("_Facade", f); if (Has("ridge", out f)) m.SetFloat("_Ridge", f); if (HasC("farc", out c)) m.SetColor("_FarColor", c);
                    if (HasC("hazec", out c)) m.SetColor("_HazeColor", c);
                }
                else if (m.name == "TiltShift")
                {
                    if (Has("tsband", out f)) m.SetFloat("_Band", f);
                    if (Has("tssoft", out f)) m.SetFloat("_Soft", f);
                    if (Has("tsradius", out f)) m.SetFloat("_Radius", f);
                    if (Has("tsbias", out f)) m.SetFloat("_Bias", f);
                    if (Has("tstop", out f)) m.SetFloat("_Top", f);   // blur above the focus line (§415)
                    if (Has("tsdepth", out f)) m.SetFloat("_Depth", f); if (Has("tsdstart", out f)) m.SetFloat("_DepthStart", f);
                }
            }
            if (!string.IsNullOrEmpty(hide))
            {
                int n = 0; var key = hide.ToLowerInvariant();
                foreach (var hr in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                {
                    var hm = hr.sharedMaterial; string t = (hr.name + "|" + (hm ? hm.name + "|" + (hm.shader ? hm.shader.name : "") : "") + "|" + hr.GetType().Name).ToLowerInvariant();
                    if (t.Contains(key)) { hr.enabled = false; n++; }
                }
                Debug.Log($"[LookTune] hide '{hide}' -> {n} renderers");
            }
            if (Has("noaddl", out f) && f > 0f)   // switch off every light except the sun
            {
                int n = 0; foreach (var al in FindObjectsByType<Light>(FindObjectsSortMode.None)) if (al != RenderSettings.sun) { al.enabled = false; n++; }
                Debug.Log($"[LookTune] noaddl -> {n} lights off");
            }
            if (Has("noterrain", out f) && f > 0f) foreach (var tr in FindObjectsByType<Terrain>(FindObjectsSortMode.None)) tr.drawHeightmap = false;
            if (Has("tmat", out f))   // tmat=1 flat grey unlit terrain, 2 grey URP/Lit terrain (is the glare from the terrain shading or its geometry/depth?)
                foreach (var tr in FindObjectsByType<Terrain>(FindObjectsSortMode.None))
                {
                    var nm = new Material(Shader.Find(f < 1.5f ? "Universal Render Pipeline/Unlit" : "Universal Render Pipeline/Lit")); nm.color = new Color(0.3f, 0.3f, 0.3f); nm.SetColor("_BaseColor", nm.color);
                    tr.materialTemplate = nm; Debug.Log("[LookTune] terrain material replaced");
                }
            if (Has("tlayer", out f))   // tlayer=1 drops normal+mask maps of every terrain layer, 2 also zeroes smoothness/metallic, 3 only layer index (tlayeri) gets cleared
                foreach (var tr in FindObjectsByType<Terrain>(FindObjectsSortMode.None))
                {
                    var ls = tr.terrainData.terrainLayers; Has("tlayeri", out var li);
                    for (int k = 0; k < ls.Length; k++)
                    {
                        if (f > 2.5f && k != (int)li) continue;
                        Debug.Log($"[LookTune] layer {k} {ls[k].name} normal={(ls[k].normalMapTexture ? ls[k].normalMapTexture.name : "-")} mask={(ls[k].maskMapTexture ? ls[k].maskMapTexture.name : "-")} smooth={ls[k].smoothness} metal={ls[k].metallic} nscale={ls[k].normalScale}");
                        ls[k].normalMapTexture = null; ls[k].maskMapTexture = null;
                        if (f > 1.5f) { ls[k].smoothness = 0; ls[k].metallic = 0; }
                    }
                    tr.terrainData.terrainLayers = ls;
                }
            if (Has("tdark", out f))   // tdark=<bitmask of terrain layer indices>: paint those layers black (which layer carries the glare?)
                foreach (var tr in FindObjectsByType<Terrain>(FindObjectsSortMode.None))
                {
                    var ls = tr.terrainData.terrainLayers;
                    for (int k = 0; k < ls.Length; k++) if ((((int)f) >> k & 1) != 0) ls[k].diffuseTexture = Texture2D.blackTexture;
                    tr.terrainData.terrainLayers = ls;
                }
            if (Has("tsm", out f))   // terrain template smoothness/metallic of the 4 splat slots (and a fresh copy so the terrain re-reads it)
                foreach (var tr in FindObjectsByType<Terrain>(FindObjectsSortMode.None))
                {
                    var tm = new Material(tr.materialTemplate);
                    for (int k = 0; k < 4; k++) { tm.SetFloat("_Smoothness" + k, f); tm.SetFloat("_Metallic" + k, 0f); }
                    tm.SetFloat("_SpecularHighlights", 0f); tm.EnableKeyword("_SPECULARHIGHLIGHTS_OFF"); tm.SetFloat("_EnvironmentReflections", 0f); tm.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
                    tr.materialTemplate = tm;
                }
            if (Has("tspec", out f))   // terrain material: tspec=0 kills specular highlights + reflections, tspec=2 also drops normal maps
                foreach (var tr in FindObjectsByType<Terrain>(FindObjectsSortMode.None))
                {
                    var tm = tr.materialTemplate; if (!tm) continue;
                    if (f < 1f) { tm.SetFloat("_SpecularHighlights", 0f); tm.EnableKeyword("_SPECULARHIGHLIGHTS_OFF"); tm.SetFloat("_EnvironmentReflections", 0f); tm.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF"); }
                    if (f > 1.5f) tm.DisableKeyword("_NORMALMAP");
                    Debug.Log($"[LookTune] terrain material {tm.name} shader {tm.shader.name}");
                }
            if (Has("smooth", out f))   // KitLit smoothness override (and specular highlights off when 0), to find glossy glare
                foreach (var kr in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                    foreach (var km in kr.materials)
                        if (km && km.shader && km.shader.name == "Echo/KitLit") { km.SetFloat("_Smoothness", f); if (f <= 0f) { km.SetFloat("_SpecularHighlights", 0f); km.DisableKeyword("_SPECULARHIGHLIGHTS_OFF"); km.EnableKeyword("_SPECULARHIGHLIGHTS_OFF"); } }
            if (Has("ptile", out f) && f > 0f)   // hand-painted ground tiles (Resources/painted): ptile=1 cobble+dirt, 2 cobble only, 3 dirt only
            {
                var pc = Resources.Load<Texture2D>("painted/cobble_p"); var pd = Resources.Load<Texture2D>("painted/dirt_p");
                foreach (var gm in Resources.FindObjectsOfTypeAll<Material>())
                {
                    if (!gm.shader || gm.shader.name != "Echo/PixelGround") continue;
                    if (pc && f != 3f) gm.SetTexture("_L3", pc);
                    if (pd && f != 2f) gm.SetTexture("_L2", pd);
                }
                Debug.Log($"[LookTune] ptile cobble={(pc ? "ok" : "missing")} dirt={(pd ? "ok" : "missing")}");
            }
            foreach (var vol in FindObjectsByType<Volume>(FindObjectsSortMode.None))
            {
                var prof = vol.sharedProfile; if (!prof || vol.priority != 0) continue;   // the day profile
                if (prof.TryGet(out ColorAdjustments ca)) { if (Has("exp", out f)) ca.postExposure.Override(f); if (Has("con", out f)) ca.contrast.Override(f); if (Has("sat", out f)) ca.saturation.Override(f); if (HasC("cf", out c)) ca.colorFilter.Override(c); }
                if (prof.TryGet(out WhiteBalance wbv) && Has("wb", out f)) wbv.temperature.Override(f);
                if (prof.TryGet(out Bloom b)) { if (Has("bloomt", out f)) b.threshold.Override(f); if (Has("bloomi", out f)) b.intensity.Override(f); if (Has("blooms", out f)) b.scatter.Override(f); }
                if (prof.TryGet(out SplitToning sp)) { if (HasC("shc", out c)) sp.shadows.Override(c); if (HasC("shh", out c)) sp.highlights.Override(c); if (Has("shb", out f)) sp.balance.Override(f); }
                if (prof.TryGet(out Vignette vg) && Has("vig", out f)) vg.intensity.Override(f);
                if (Has("liftw", out var lw) | Has("gammaw", out var gw) | Has("gainw", out var nw))
                {
                    if (!prof.TryGet(out LiftGammaGain lgg)) lgg = prof.Add<LiftGammaGain>(true);
                    Has("liftw", out lw); Has("gammaw", out gw); Has("gainw", out nw);
                    lgg.lift.Override(new Vector4(1, 1, 1, lw)); lgg.gamma.Override(new Vector4(1, 1, 1, gw)); lgg.gain.Override(new Vector4(1, 1, 1, nw));
                }
            }
            if (Has("poolx", out f)) foreach (var pool in FindObjectsByType<EchoLightPool>(FindObjectsSortMode.None)) { var pl0 = pool.GetComponent<Light>(); if (pl0) pl0.intensity *= f; }   // scale the baked pool (0 = off)
            if (Has("pooli", out f))   // warm light pool that follows the player: OT2 always stands its hero in a lit patch
            {
                var pl = EchoWorldState.ResolveHero(); var go = new GameObject("LookPool"); var l = go.AddComponent<Light>();
                l.type = LightType.Spot; l.intensity = f; l.range = Has("poolr", out var r) ? r : 30f; l.spotAngle = Has("poola", out var an) ? an : 70f; l.innerSpotAngle = l.spotAngle * 0.5f;
                l.color = HasC("poolc", out c) ? c : new Color(1f, 0.72f, 0.42f); l.shadows = LightShadows.None;
                go.AddComponent<EchoLightPool>().target = pl; go.transform.rotation = Quaternion.Euler(90, 0, 0);
            }
            var cam = Camera.main; var ec = cam ? cam.GetComponent<EchoCamera>() : null;
            if (kv.TryGetValue("probe", out var pr) && pr.Length >= 2 && cam) StartCoroutine(Probe(cam, pr[0], pr[1]));
            if (cam && HasC("bg", out c)) { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = c; Debug.Log($"[LookTune] bg set; was flags/skybox {RenderSettings.skybox}"); }
            if (cam && Has("fov", out f)) cam.fieldOfView = f;
            if (ec && (kv.ContainsKey("pitch") || kv.ContainsKey("dist")))
            {
                float pitch = kv.ContainsKey("pitch") ? kv["pitch"][0] : 28f, dist = kv.ContainsKey("dist") ? kv["dist"][0] : ec.offset.magnitude;
                ec.offset = new Vector3(0, dist * Mathf.Sin(pitch * Mathf.Deg2Rad), -dist * Mathf.Cos(pitch * Mathf.Deg2Rad));
                cam.transform.rotation = Quaternion.Euler(pitch, 0, 0);
            }
        }
    
    }
}
