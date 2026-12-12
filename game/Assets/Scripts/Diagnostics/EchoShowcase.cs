using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Deterministic combat showcase (handbook §243): fixed seed, frozen enemy AI, fixed timeline, fixed camera.
    /// Same script is used for the -legacy (before) and new (after) capture so the only variable is the presentation layer.</summary>
    public partial class EchoShots
    {
        IEnumerator Showcase(string dir, EchoPlayer player, EchoCamera cam)
        {
            Application.runInBackground = true; QualitySettings.vSyncCount = 0; Application.targetFrameRate = 60;
            Time.captureFramerate = 60;
            Random.InitState(20261101);
            EchoStory.Fire("learn_fire"); EchoStory.Fire("learn_wind"); EchoStory.Fire("learn_heal");
            var stump = FindStump();
            if (!stump || !player) { Debug.Log("[SHOW] missing target"); Application.Quit(); yield break; }

            // deterministic stage: stop wandering enemies so before/after share the same combat state
            foreach (var e in FindObjectsByType<EchoEnemy>(FindObjectsSortMode.None)) e.enabled = false;
            foreach (var n in FindObjectsByType<EchoNpc>(FindObjectsSortMode.None)) n.enabled = false;

            bool legacy = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-legacy") >= 0;
            if (cam) { cam.offset = legacy ? new Vector3(0f, 11f, -14f) : new Vector3(0f, 6.0f, -9.0f); cam.follow = legacy ? 5f : 7f; }
            var sp = stump.transform.position;
            yield return Shot(player, cam, dir, "cam_wide", sp + new Vector3(-4.2f, 0, 0.6f), 1.2f);
            EchoAmbience.SetEnabled(true, true, true, false);
            Vector3 home = player.transform.position;
            int frame = 0;

            // 0-3 s environment
            for (int i = 0; i < 180; i++) { yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"f_{frame++:0000}.png")); }

            // 3-6.6 s: three normal swings with anticipation -> contact -> recovery
            EchoCamera.Stage(sp, 0.45f, 3.4f);
            for (int swing = 0; swing < 3; swing++)
            {
                Vector3 dir2 = (sp - home); dir2.y = 0f; var d = dir2.normalized;
                // anticipation: small lunge toward target for 10 frames
                for (int i = 0; i < 10; i++)
                {
                    player.transform.position = Vector3.Lerp(home, home + d * 0.22f, i / 9f);
                    yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"f_{frame++:0000}.png"));
                }
                EchoFeel.Hit(sp + Vector3.up * 1.0f, swing == 2 ? 2 : 1, d, stump.transform);
                for (int i = 0; i < 8; i++) { yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"f_{frame++:0000}.png")); }
                for (int i = 0; i < 22; i++)
                {
                    player.transform.position = Vector3.Lerp(home + d * 0.22f, home, i / 21f);
                    yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"f_{frame++:0000}.png"));
                }
            }
            player.transform.position = home;

            // 6.6-9.6 fire
            EchoCamera.Stage(sp, 0.5f, 2.8f);
            EchoFeel.Fire(sp + Vector3.up * 1.1f, (sp - home).normalized, stump.transform);
            for (int i = 0; i < 180; i++) { yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"f_{frame++:0000}.png")); }

            // 9.6-12.1 lightning
            EchoCamera.Stage(sp, 0.55f, 2.2f);
            EchoFeel.Bolt(sp + Vector3.up * 1.1f, (sp - home).normalized, stump.transform);
            for (int i = 0; i < 150; i++) { yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"f_{frame++:0000}.png")); }

            // 12.1-14.6 ice
            EchoCamera.Stage(sp, 0.5f, 2.4f);
            EchoFeel.Ice(sp + Vector3.up * 1.1f, (sp - home).normalized, stump.transform);
            for (int i = 0; i < 150; i++) { yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"f_{frame++:0000}.png")); }

            // 14.6-20 s two-pet resonance, both pets staged in frame next to the player
            var pets = new List<EchoPet>();
            foreach (var p in FindObjectsByType<EchoPet>(FindObjectsSortMode.None)) pets.Add(p);
            if (pets.Count >= 2)
            {
                pets[0].transform.position = home + new Vector3(-1.6f, 0f, 0.6f);
                pets[1].transform.position = home + new Vector3(-1.3f, 0f, -0.9f);
            }
            EchoCamera.Stage(sp, 0.62f, 5.2f);
            EchoResonanceCue.Play(stump, (sp - home).normalized, pets);
            for (int i = 0; i < 330; i++) { yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"f_{frame++:0000}.png")); }

            Time.captureFramerate = 0;
            Debug.Log($"[SHOW] done frames={frame} pets={pets.Count}");
            Application.Quit();
        }
    }
}
