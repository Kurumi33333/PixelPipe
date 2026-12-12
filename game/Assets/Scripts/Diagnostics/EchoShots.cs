using System.Collections;
using System.IO;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Headless proof run: `Echo.exe -screen-width 1920 -screen-height 1080 -shots <dir>` puts the player at a few
    /// spots of the valley, saves a screenshot at each and quits. Without the flag the component does nothing.</summary>
    public partial class EchoShots : MonoBehaviour
    {
        /// <summary>Diagnostic outputs share the repository's local/ directory in the editor and the official Build layout.</summary>
        public static string OutputPath(string task, string file = null)
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, Application.isEditor ? "../.." : "../../.."));
            var directory = Path.Combine(root, "local", task);
            Directory.CreateDirectory(directory);
            return file == null ? directory : Path.Combine(directory, file);
        }

        static EchoTarget FindStump()
        {
            var t = FindFirstObjectByType<EchoTarget>();
            if (t) return t;
            var go = GameObject.Find("TrainingDummy");
            return go ? go.GetComponent<EchoTarget>() : null;
        }

        static void SetBloom(float intensity)
        {
            foreach (var v in FindObjectsByType<UnityEngine.Rendering.Volume>(FindObjectsSortMode.None))
            {
                if (v.profile && v.profile.TryGet<UnityEngine.Rendering.Universal.Bloom>(out var b))
                    b.intensity.value = intensity;
            }
        }

        IEnumerator Shot(EchoPlayer player, EchoCamera cam, string dir, string name, Vector3 spot, float settle = 1.2f)
        {
            spot.y = EchoTerrain.Height(spot.x, spot.z); player.transform.position = spot; cam.follow = 100;
            yield return new WaitForSeconds(settle); yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(dir, name + ".png"));
            yield return null;
        }

        IEnumerator Start()
        {
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args, "-shots");
            if (i < 0 || i + 1 >= args.Length) yield break;
            var dir = args[i + 1]; Directory.CreateDirectory(dir);
            if (System.Array.IndexOf(args, "-nolight") >= 0) EchoLightFlash.Enabled = false;
            if (System.Array.IndexOf(args, "-nobloom") >= 0) SetBloom(0f);
            EchoPlayer player = null; foreach (var pl in FindObjectsByType<EchoPlayer>(FindObjectsSortMode.None)) if (pl.enabled) player = pl;
            var cam = Camera.main.GetComponent<EchoCamera>();
            if (System.Array.IndexOf(args, "-shadowprobe") >= 0)
            {
                bool noAo = System.Array.IndexOf(args, "-probe-noao") >= 0;
                bool noShadow = System.Array.IndexOf(args, "-probe-noshadow") >= 0;
                if (noAo)
                {
                    var data = Camera.main.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                    var prop = typeof(UnityEngine.Rendering.Universal.ScriptableRenderer).GetProperty("rendererFeatures", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                    var features = prop?.GetValue(data.scriptableRenderer) as System.Collections.Generic.List<UnityEngine.Rendering.Universal.ScriptableRendererFeature>;
                    bool found = false;
                    if (features != null) foreach (var feature in features) if (feature && feature.name == "SSAO") { feature.SetActive(false); found = true; }
                    Debug.Log("[SHADOWPROBE] SSAO disabled=" + found);
                }
                if (noShadow) foreach (var light in FindObjectsByType<Light>(FindObjectsSortMode.None)) light.shadows = LightShadows.None;
                yield return Shot(player, cam, dir, noAo ? "shadow_noao" : noShadow ? "shadow_noshadow" : "shadow_baseline", new Vector3(-6, 0, 40), 3f);
                yield return new WaitForSeconds(1f); Application.Quit(); yield break;
            }
            if (System.Array.IndexOf(args, "-occtest") >= 0) { yield return OcclusionTest(dir, player, cam); yield break; }
            if (System.Array.IndexOf(args, "-legacy") >= 0) { if (cam) cam.offset = new Vector3(0, 11f, -14f); EchoLightFlash.Enabled = false; }
            if (System.Array.IndexOf(args, "-elemqa") >= 0) { yield return ElemQA(player, cam, dir); yield break; }
            if (System.Array.IndexOf(args, "-showcase") >= 0) { yield return Showcase(dir, player, cam); yield break; }
            if (System.Array.IndexOf(args, "-resonance") >= 0) { yield return ResonanceTake(dir, player, cam); yield break; }
            if (System.Array.IndexOf(args, "-capturetest") >= 0) { yield return CaptureTest(dir); yield break; }
            if (System.Array.IndexOf(args, "-pettest") >= 0) { yield return PetTest(dir); yield break; }
            if (System.Array.IndexOf(args, "-pettest2") >= 0) { yield return Pet2Save(dir); yield break; }
            if (System.Array.IndexOf(args, "-pettest2v") >= 0) { yield return Pet2Verify(dir); yield break; }
            if (System.Array.IndexOf(args, "-magictest") >= 0) { yield return MagicTest(dir); yield break; }
            if (System.Array.IndexOf(args, "-perfscene") >= 0) { yield return PerfScene(dir); yield break; }
            if (System.Array.IndexOf(args, "-pixtest") >= 0) { yield return PixTest(dir); yield break; }
            if (System.Array.IndexOf(args, "-fxperf") >= 0) { yield return FxPerf(dir); yield break; }
            if (System.Array.IndexOf(args, "-fxtest") >= 0) { yield return FxTest(dir); yield break; }
            if (System.Array.IndexOf(args, "-hd2d") >= 0) { yield return Hd2dTest(dir); yield break; }
            if (System.Array.IndexOf(args, "-dump") >= 0) { yield return DumpNear(dir); yield break; }
            if (System.Array.IndexOf(args, "-scenelife") >= 0) { yield return SceneLife(player, cam); yield break; }
            var spots = new (string, Vector3)[]
            {
                ("village", new Vector3(1, 0, -7)), ("village_west", new Vector3(-16, 0, 0)), ("village_north", new Vector3(-2, 0, 14)),
                ("farm", new Vector3(-38, 0, -36)), ("windmill", new Vector3(-44, 0, -18)), ("bridge", new Vector3(12, 0, -5)),
                ("meadow", new Vector3(44, 0, -14)), ("river_south", new Vector3(10, 0, -40)), ("north_road", new Vector3(-6, 0, 40)), ("tower", new Vector3(-10, 0, 77)), ("cliff", new Vector3(-30, 0, 50)),
                ("house_front", new Vector3(-2, 0, -38)), ("house_inside", new Vector3(-2, 0, -26)),
            };
            foreach (var (name, spot) in spots) yield return Shot(player, cam, dir, name, spot);
            if (System.Array.IndexOf(args, "-spotsonly") >= 0) { yield return new WaitForSeconds(0.5f); Application.Quit(); yield break; }   // look tuning: just the fixed spots
            var tod = FindFirstObjectByType<EchoTimeOfDay>();
            if (tod)
            {
                tod.Set(true, true);
                yield return Shot(player, cam, dir, "dusk_village", new Vector3(1, 0, -7));
                yield return Shot(player, cam, dir, "dusk_bridge", new Vector3(12, 0, -5));
                tod.Set(false, true);
            }
            // an inspect prompt and its dialogue at the fountain
            var f = EchoInteractable.Find("fountain");
            if (f)
            {
                yield return Shot(player, cam, dir, "prompt_0", f.transform.position + new Vector3(0.5f, 0, -3.2f), 0.9f);
                EchoHud.Interact(); yield return new WaitForSeconds(2.2f); yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(dir, "dialogue_0.png")); EchoHud.Close();
            }
            foreach (var (tabIx, tn) in new[] { (0, "bag"), (1, "map"), (2, "quests"), (3, "settings") })
            {
                EchoHud.OpenMenu(tabIx); yield return new WaitForSeconds(0.5f); yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"menu_{tn}.png"));
            }
            EchoHud.CloseMenu();
            // skill presentation: the slash a moment after the hit frame
            {
                yield return Shot(player, cam, dir, "skill_pre", new Vector3(1, 0, -7), 0.8f);
                var sk = player.GetComponent<EchoSkill>(); if (sk)
                {
                    player.Face(player.transform.position + Vector3.right); sk.Cast();
                    foreach (var (w, n) in new[] { (0.40f, "skill_hit"), (0.1f, "skill_hit2"), (0.1f, "skill_hit3") })
                    { yield return new WaitForSeconds(w); yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, n + ".png")); }
                    yield return new WaitForSeconds(0.8f);
                }
            }
            // the slash against a training stump
            {
                var tgs = FindObjectsByType<EchoTarget>(FindObjectsSortMode.None); var t0 = tgs.Length > 0 ? tgs[0].transform.position : new Vector3(41, 0, -3);
                yield return Shot(player, cam, dir, "target_pre", t0 + new Vector3(-1.8f, 0, 0), 0.8f);
                var sk = player.GetComponent<EchoSkill>(); if (sk) { player.Face(player.transform.position + Vector3.right); sk.Cast(); yield return new WaitForSeconds(0.5f); yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, "target_hit.png")); yield return new WaitForSeconds(0.8f); }
            }
            // water magic: charge + throw at a stump, at the farm soil, at the campfire
            {
                var mg = player.GetComponent<EchoMagic>();
                if (mg)
                {
                    var tg0 = FindObjectsByType<EchoTarget>(FindObjectsSortMode.None); var fr = FindObjectsByType<EchoFire>(FindObjectsSortMode.None);
                    var jobs = new System.Collections.Generic.List<(string name, Vector3 from, Vector3 at, float hold)>();
                    if (tg0.Length > 0) { var tp = tg0[0].transform.position; jobs.Add(("magic_stump", tp + new Vector3(-6, 0, 0), tp, 1.0f)); }
                    jobs.Add(("magic_farm", new Vector3(-45, 0, -40), new Vector3(-45, 0, -45), 0.9f));
                    if (fr.Length > 0) { var fp = fr[0].transform.position; jobs.Add(("magic_fire", fp + new Vector3(-6, 0, 0), fp, 1.0f)); }
                    foreach (var (nm, from, at, hold) in jobs)
                    {
                        yield return Shot(player, cam, dir, nm + "_pre", from, 0.8f);
                        var dd = at - player.transform.position; dd.y = 0; Vector3? ap = at; mg.aimOverride = () => ap; mg.CastFor(hold);
                        yield return new WaitForSeconds(hold * 0.85f); yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, nm + "_charge.png"));
                        yield return new WaitForSeconds(0.75f); yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, nm + "_hit.png"));
                        yield return new WaitForSeconds(0.6f); mg.aimOverride = null;
                    }
                }
            }
            // life: villagers on their morning rounds, a mist shade, the rabbit's resonance shock on a wet stump
            {
                yield return Shot(player, cam, dir, "life_plaza", new Vector3(0, 0, -6), 1.5f);
                foreach (var e in EchoEnemy.All) { var fp = e.transform.position; yield return Shot(player, cam, dir, "life_shade", fp + new Vector3(-3.5f, 0, 0), 0.7f); break; }
                var st = FindObjectsByType<EchoTarget>(FindObjectsSortMode.None); EchoTarget stump = null; foreach (var t in st) if (t.name.StartsWith("训练桩")) { stump = t; break; }
                var mg2 = player.GetComponent<EchoMagic>();
                if (stump && mg2 && EchoPet.Instance)
                {
                    var sp = stump.transform.position; yield return Shot(player, cam, dir, "life_resonance_pre", sp + new Vector3(-4.5f, 0, 0.5f), 1.0f);
                    mg2.aimOverride = () => stump.transform.position; mg2.CastFor(0.6f); yield return new WaitForSeconds(1.9f); mg2.aimOverride = null;
                    EchoPet.Instance.PounceAt(stump); yield return new WaitForSeconds(0.42f); yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, "life_resonance.png"));
                    yield return new WaitForSeconds(0.8f);
                }
            }
            // M2: the real pixel VFX on a training stump — fire hit, then wet + fire = steam (crit tier)
            {
                EchoStory.Fire("learn_fire"); EchoStory.Fire("learn_wind"); EchoStory.Fire("learn_heal");   // the shots run has no quest progress: unlock the elements for the capture
                EchoTarget stump2 = null;
                foreach (var t in FindObjectsByType<EchoTarget>(FindObjectsSortMode.None)) if (t.name.StartsWith("训练桩")) { stump2 = t; break; }
                var mg3 = player.GetComponent<EchoMagic>();
                if (stump2 && mg3)
                {
                    var sp = stump2.transform.position;
                    yield return Shot(player, cam, dir, "m2_fire_pre", sp + new Vector3(-4.2f, 0, 0.4f), 0.9f);
                    for (int w = 0; w < 20 && stump2.Hp <= 0; w++) yield return new WaitForSeconds(0.5f);   // the earlier test killed it; wait for the respawn
                    Debug.Log($"[M2] pre cast busy={player.Busy} form={EchoMagic.Form} unlocked3={EchoMagic.Unlocked(3)} hp={stump2.Hp}");
                    player.Busy = false; player.SlowMove = false;
                    mg3.aimOverride = () => stump2.transform.position; EchoMagic.Form = 3; mg3.CastFor(1.0f); yield return new WaitForSeconds(0.9f);
                    Debug.Log($"[M2] after CastFor busy={player.Busy} hp={stump2.Hp}");
                    for (int k = 0; k < 12; k++) { yield return new WaitForSeconds(0.05f); yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"m2fire_{k:00}.png")); }
                    Debug.Log($"[M2] after frames hp={stump2.Hp} burning={stump2.Burning}");
                    mg3.aimOverride = null; yield return new WaitForSeconds(2.5f);
                    // wet it, then fire again: steam is the tier-2 crit feedback
                    mg3.aimOverride = () => stump2.transform.position; EchoMagic.Form = 0; mg3.CastFor(0.7f);
                    yield return new WaitForSeconds(2.2f);
                    EchoMagic.Form = 3; mg3.CastFor(1.0f); yield return new WaitForSeconds(0.9f);
                    for (int k = 0; k < 12; k++) { yield return new WaitForSeconds(0.05f); yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"m2crit_{k:00}.png")); }
                    mg3.aimOverride = null; EchoMagic.Form = 0;
                }
            }
            // combat feel: the wind-up ring, a landed hit (stagger + HP bar), and a villager greeting
            {
                EchoEnemy foe = null; int bestHp = 0;
                foreach (var e in EchoEnemy.All) { var t = e.GetComponent<EchoTarget>(); if (t && t.Hp > bestHp) { bestHp = t.Hp; foe = e; } }   // the one that survives a hit
                if (foe)
                {
                    var fp = foe.transform.position;
                    yield return Shot(player, cam, dir, "combat_pre", fp + new Vector3(-2.6f, 0, 0), 2.8f);   // it closes in and starts the wind-up
                    yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, "combat_telegraph.png"));
                    var sk2 = player.GetComponent<EchoSkill>();
                    if (sk2)
                    {
                        player.Face(foe.transform.position); sk2.Cast();
                        for (int k = 0; k < 14; k++)   // 14 frames across ~0.56 s: the hit, the flash, the sparks and the recoil
                        {
                            yield return new WaitForSeconds(0.04f); yield return new WaitForEndOfFrame();
                            ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"feel_{k:00}.png"));
                        }
                        yield return new WaitForSeconds(0.6f); sk2.Cast(); yield return new WaitForSeconds(0.3f); yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, "combat_hit2.png"));
                    }
                }
                yield return Shot(player, cam, dir, "greet", new Vector3(3.5f, 0, -8.7f), 1.0f);   // stands next to 母亲
            }
            // vista: a low camera pitch from the farm road, so the cliffs, the far mountains and the sky are in frame
            {
                float pitch = 12f, dist = cam.offset.magnitude * 1.6f;
                cam.offset = new Vector3(0, dist * Mathf.Sin(pitch * Mathf.Deg2Rad), -dist * Mathf.Cos(pitch * Mathf.Deg2Rad));
                cam.transform.rotation = Quaternion.Euler(pitch, 0, 0);
                yield return Shot(player, cam, dir, "vista_0", new Vector3(-10, 0, -40), 1.0f);
            }
            yield return new WaitForSeconds(0.5f);
            Application.Quit();
        }
    }
}
