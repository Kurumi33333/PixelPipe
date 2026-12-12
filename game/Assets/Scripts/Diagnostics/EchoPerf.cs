using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace EchoDemo
{
    /// <summary>Frame-time probe: `Echo.exe -perf` stands the player at a few spots and, at each, measures the average frame time with
    /// one feature switched off at a time (post, depth of field, MSAA, SMAA, shadows, grass, trees, rocks), logs `[Perf]` lines and quits.
    /// Without the flag the component does nothing.</summary>
    public class EchoPerf : MonoBehaviour
    {
        IEnumerator Measure(float seconds = 2.5f)
        {
            yield return null; yield return null; int gc0 = System.GC.CollectionCount(0); float t = 0; int n = 0; float worst = 0; var end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end) { yield return null; float d = Time.unscaledDeltaTime; t += d; n++; worst = Mathf.Max(worst, d); }
            last = (t / Mathf.Max(1, n) * 1000f, worst * 1000f); gcs = System.GC.CollectionCount(0) - gc0;
        }
        (float avg, float worst) last; int gcs;

        IEnumerator Start()
        {
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-perf") < 0) yield break;
            QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
            EchoPlayer player = null; foreach (var pl in FindObjectsByType<EchoPlayer>(FindObjectsSortMode.None)) if (pl.enabled) player = pl;
            var cam = Camera.main.GetComponent<EchoCamera>(); var ud = Camera.main.GetComponent<UniversalAdditionalCameraData>();
            var urp = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            var sun = FindFirstObjectByType<Light>(); foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None)) if (l.type == LightType.Directional) sun = l;
            var grass = GameObject.Find("Grass");
            var trees = new List<Renderer>(); var rocks = new List<Renderer>();
            foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                var mf = r.GetComponent<MeshFilter>(); if (!mf || !mf.sharedMesh) continue; var nm = mf.sharedMesh.name;
                if (nm.StartsWith("tree_") || nm.StartsWith("bush_")) trees.Add(r); else if (nm.StartsWith("rock_") || nm.StartsWith("stone_")) rocks.Add(r);
            }
            var dofs = new List<DepthOfField>(); foreach (var v in FindObjectsByType<Volume>(FindObjectsSortMode.None)) if (v.profile.TryGet<DepthOfField>(out var d)) dofs.Add(d);
            var sb = new StringBuilder($"[Perf] {Screen.width}x{Screen.height} trees={trees.Count} rocks={rocks.Count} msaa={urp.msaaSampleCount}\n");
            var spots = new[] { ("village", new Vector3(1, 0, -7)), ("forest", new Vector3(-80, 0, 20)), ("north_road", new Vector3(-6, 0, 40)), ("meadow", new Vector3(44, 0, -14)) };
            var tests = new (string, System.Action, System.Action)[]
            {
                ("base", () => { }, () => { }),
                ("no post", () => ud.renderPostProcessing = false, () => ud.renderPostProcessing = true),
                ("no DoF", () => dofs.ForEach(d => d.active = false), () => dofs.ForEach(d => d.active = true)),
                ("no MSAA", () => urp.msaaSampleCount = 1, () => urp.msaaSampleCount = 4),
                ("no shadows", () => sun.shadows = LightShadows.None, () => sun.shadows = LightShadows.Soft),
                ("no grass", () => { if (grass) grass.SetActive(false); }, () => { if (grass) grass.SetActive(true); }),
                ("no trees", () => trees.ForEach(r => r.enabled = false), () => trees.ForEach(r => r.enabled = true)),
                ("no HUD", () => { foreach (var h in FindObjectsByType<EchoHud>(FindObjectsSortMode.None)) h.enabled = false; }, () => { foreach (var h in FindObjectsByType<EchoHud>(FindObjectsSortMode.None)) h.enabled = true; }),
                ("no rocks", () => rocks.ForEach(r => r.enabled = false), () => rocks.ForEach(r => r.enabled = true)),
            };
            foreach (var (sname, spot0) in spots)
            {
                var spot = spot0; spot.y = EchoTerrain.Height(spot.x, spot.z); player.transform.position = spot; cam.follow = 100; yield return new WaitForSeconds(1.5f);
                sb.Append($"-- {sname}\n");
                foreach (var (tname, on, off) in tests)
                {
                    on(); yield return Measure(); off();
                    sb.Append($"   {tname,-11} {last.avg,6:F2} ms  ({1000f / last.avg,5:F0} fps)  worst {last.worst,6:F1}\n");
                }
            }
            Debug.Log(sb.ToString()); Application.Quit();
        }
    }
}
