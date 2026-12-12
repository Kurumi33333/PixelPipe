using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Hit/effect frame-time probe (`-fxperf`): casts each magic form and fires each hit-feedback tier through the real code paths
    /// at a stump, and logs every frame over 8 ms with the scenario and the time since that scenario started.</summary>
    public partial class EchoShots
    {
        IEnumerator FxPerf(string dir)
        {
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0; Application.targetFrameRate = -1;
            yield return new WaitForSeconds(2f);
            var player = FindFirstObjectByType<EchoPlayer>();
            var magic = player ? player.GetComponent<EchoMagic>() : null;
            if (!player || !magic) { Debug.Log("[FXPERF] FAIL no player/magic"); Application.Quit(); yield break; }
            foreach (var e in FindObjectsByType<EchoEnemy>(FindObjectsSortMode.None)) e.enabled = false;
            foreach (var pet in FindObjectsByType<EchoPet>(FindObjectsSortMode.None)) pet.enabled = false;

            Vector3 origin = new Vector3(50f, 0f, -20f);
            var stump = FindStump(); bool real = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-fxreal") >= 0;
            if (stump && real) origin = stump.transform.position + new Vector3(-6f, 0f, 0f);   // `-fxreal`: the training stump's real surroundings (lanterns, houses, NPCs) instead of an empty field
            player.transform.position = origin;
            var cam = Camera.main ? Camera.main.GetComponent<EchoCamera>() : null; if (cam) cam.follow = 100f;
            yield return new WaitForSeconds(1.0f);
            Vector3 tpos = origin + new Vector3(6f, 0f, 0f);
            magic.aimOverride = () => tpos + Vector3.up * 1.0f;

            var spikes = new List<string>(); string label = "idle"; float t0 = Time.realtimeSinceStartup; int frames = 0; float worst = 0;
            bool run = true; int lastGc = System.GC.CollectionCount(0);
            IEnumerator Watch()
            {
                while (run)
                {
                    float dt = Time.unscaledDeltaTime; frames++;
                    if (dt > worst) worst = dt;
                    int gcNow = System.GC.CollectionCount(0); if (gcNow != lastGc) { Debug.Log(string.Format(CultureInfo.InvariantCulture, "[FXPERF] GC #{0} on a {1:F1} ms frame ({2} +{3:F2}s)", gcNow, dt * 1000f, label, Time.realtimeSinceStartup - t0)); lastGc = gcNow; }
                    if (dt > 0.05f) Debug.Log(string.Format(CultureInfo.InvariantCulture, "[FXPERF] STALL {0} +{6:F2}s {1:F0}ms gc0={2} gc1={3} gc2={4} mem={5}MB", label, dt * 1000f, System.GC.CollectionCount(0), System.GC.CollectionCount(1), System.GC.CollectionCount(2), System.GC.GetTotalMemory(false) >> 20, Time.realtimeSinceStartup - t0));
                    if (dt > 0.008f) spikes.Add(string.Format(CultureInfo.InvariantCulture, "{0} +{1:F2}s {2:F1}ms", label, Time.realtimeSinceStartup - t0, dt * 1000f));
                    yield return null;
                }
            }
            StartCoroutine(Watch());

            IEnumerator Scenario(string name, System.Action act, float secs)
            {
                label = name; t0 = Time.realtimeSinceStartup; worst = 0; frames = 0; int n0 = spikes.Count;
                act?.Invoke();
                yield return new WaitForSecondsRealtime(secs);
                Debug.Log(string.Format(CultureInfo.InvariantCulture, "[FXPERF] {0}: frames={1} worst={2:F1}ms spikes>8ms={3}", name, frames, worst * 1000f, spikes.Count - n0));
            }

            EchoTarget Spawn() { var go = EchoWildSpecies.SpawnStoneback(tpos); var t = go ? go.GetComponent<EchoTarget>() : null; if (t) t.SetHp(9999); return t; }

            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-fxidle") >= 0)
            { yield return Scenario("idle40", null, 40f); run = false; Debug.Log("[FXPERF] done"); Application.Quit(); yield break; }   // nothing but the empty field: are the stalls there too?
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-fxpet") >= 0)
            {   // pet pounces on a wet stump that the pounce kills (and on one it does not): the resonance cue must only run for the second
                foreach (var pet in FindObjectsByType<EchoPet>(FindObjectsSortMode.None)) pet.enabled = true;
                var pp = EchoPet.Instance; if (!pp) { Debug.Log("[FXPET] FAIL no pet"); Application.Quit(); yield break; }
                for (int round = 0; round < 2; round++)
                {
                    var st = Spawn(); yield return new WaitForSecondsRealtime(0.5f);
                    st.SetHp(round == 0 ? 3 : 100); st.Hit(1, Vector3.right, true); pp.transform.position = tpos + new Vector3(-3f, 0, 0); pp.Refresh();
                    yield return null; pp.PounceAt(st);
                    for (int i = 0; i < 12; i++) { yield return new WaitForSecondsRealtime(0.25f); int cues = 0; foreach (var go in FindObjectsByType<Transform>(FindObjectsSortMode.None)) if (go.name == "Echo Resonance Cue" || go.name == "Resonance Halo") cues++; Debug.Log($"[FXPET] round={round} t={(i + 1) * 0.25f:F2} hp={st.Hp} cueObjects={cues}"); }
                }
                Application.Quit(); yield break;
            }
            yield return Scenario("idle", null, 1.5f);
            var tg = Spawn(); yield return new WaitForSecondsRealtime(0.6f);

            // direct hit-feedback tiers (cold first, then warm)
            yield return Scenario("hit1_cold", () => tg.Hit(5, Vector3.right), 0.8f);
            yield return Scenario("hit1_warm", () => tg.Hit(5, Vector3.right), 0.8f);
            yield return Scenario("hit2_crit", () => tg.Hit(5, Vector3.right, false, 2), 0.8f);
            yield return Scenario("fire_hit_cold", () => tg.Fire(10, Vector3.right), 1.2f);
            yield return Scenario("fire_hit_warm", () => tg.Fire(10, Vector3.right), 5f);   // includes the 4 s burn
            yield return Scenario("water_hit", () => tg.Hit(5, Vector3.right, true), 1.0f);

            // real casts: forms 0 water, 3 fire, 4 wind
            int castNo = 0;
            foreach (int form in new[] { 0, 3, 3, 4, 1, 2 })
            {
                EchoMagic.Form = form;
                yield return Scenario($"cast_form{form}#{castNo++}", () => magic.CastFor(form == 3 ? 1.3f : 0.4f), 3.2f);
                if (tg == null || tg.Hp <= 0) tg = Spawn();
            }
            run = false;
            foreach (var s in spikes) Debug.Log("[FXPERF] spike " + s);
            Debug.Log("[FXPERF] done");
            Application.Quit();
        }
    }
}
