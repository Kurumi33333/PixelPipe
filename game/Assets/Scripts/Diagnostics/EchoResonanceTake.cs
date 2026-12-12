using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Resonance capture (handbook §244): fixed seed, frozen AI, two pets staged at symmetric anchors around the
    /// target, one full resonance take. `-res-hold` replays the old simplified version for the before clip.</summary>
    public partial class EchoShots
    {
        IEnumerator ResonanceTake(string dir, EchoPlayer player, EchoCamera cam)
        {
            bool legacy = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-legacy") >= 0;
            Application.runInBackground = true; QualitySettings.vSyncCount = 0; Application.targetFrameRate = 60;
            Time.captureFramerate = 60;
            Random.InitState(20261101);
            EchoStory.Fire("learn_fire"); EchoStory.Fire("learn_wind"); EchoStory.Fire("learn_heal");
            var stump = FindStump();
            if (!stump || !player) { Debug.Log("[RES] missing target"); Application.Quit(); yield break; }
            foreach (var e in FindObjectsByType<EchoEnemy>(FindObjectsSortMode.None)) e.enabled = false;
            foreach (var n in FindObjectsByType<EchoNpc>(FindObjectsSortMode.None)) n.enabled = false;

            var sp = stump.transform.position;
            var home = sp + new Vector3(-3.6f, 0f, 0.6f);
            player.transform.position = home;
            var camScript = cam;
            cam.offset = new Vector3(0f, 6.0f, -9.0f); cam.follow = 7f;

            var pets = new List<EchoPet>();
            foreach (var p in FindObjectsByType<EchoPet>(FindObjectsSortMode.None)) pets.Add(p);
            while (pets.Count < 2 && pets.Count > 0) { var clone = Instantiate(pets[0].gameObject); pets.Add(clone.GetComponent<EchoPet>()); UnityEngine.Debug.Log("[RES] cloned a pet for the linkage capture"); }
            if (pets.Count >= 2)
            {
                pets[0].transform.position = sp + new Vector3(-1.9f, 0f, 1.2f);
                pets[1].transform.position = sp + new Vector3(-1.9f, 0f, -1.2f);
            }
            Debug.Log($"[RES] pets={pets.Count} legacy={legacy}");

            // frame the whole tableau once, so both pets and the target are in shot
            EchoCamera.FrameAll(new[] { pets.Count > 0 ? pets[0].transform.position : sp, pets.Count > 1 ? pets[1].transform.position : sp, sp }, 0.75f, 8.5f);

            // 1 s of lead-in
            for (int i = 0; i < 60; i++) { yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"r_{i:0000}.png")); }
            EchoResonanceCue.Play(stump, (sp - home).normalized, pets, legacy);
            int total = 60 + 390;
            for (int i = 60; i < total; i++) { yield return new WaitForEndOfFrame(); ScreenCapture.CaptureScreenshot(Path.Combine(dir, $"r_{i:0000}.png")); }
            Time.captureFramerate = 0;
            Debug.Log($"[RES] done frames={total}");
            Application.Quit();
        }
    }
}
