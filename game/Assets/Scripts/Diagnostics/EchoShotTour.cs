using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Art-direction review aid. F9 in Play mode walks the player to a fixed set of viewpoints (plaza, each landmark,
    /// echo sites, the home, the bridge) and saves a clean screenshot (HUD hidden) of each into local/shots_map/, so the map can
    /// be judged on real frames. It uses the current time of day: press T first to get a dusk pass.</summary>
    public class EchoShotTour : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot() { new GameObject("EchoShotTour").AddComponent<EchoShotTour>(); }

        bool running; string cmdDir;

        void Start()
        {   // Echo.exe -maptour <absolute dir>: shoot the tour and quit (batch review without the editor)
            var a = System.Environment.GetCommandLineArgs(); int i = System.Array.IndexOf(a, "-maptour");
            if (i >= 0 && i + 1 < a.Length) { cmdDir = a[i + 1]; StartCoroutine(Boot2()); }
        }
        IEnumerator Boot2() { yield return new WaitForSecondsRealtime(8f); yield return Tour("a"); Application.Quit(); }

        void Update()
        {
            if (running || EchoInterior.Inside) return;
            if (Input.GetKeyDown(KeyCode.F9)) StartCoroutine(Tour("a"));
        }

        struct Spot { public string name; public Vector2 xz; }

        IEnumerator Tour(string tag)
        {
            running = true;
            var player = FindFirstObjectByType<EchoPlayer>(); if (!player) { running = false; yield break; }
            string dir = cmdDir ?? EchoShots.OutputPath("shots_map");
            Directory.CreateDirectory(dir);
            var spots = new List<Spot>
            {
                new Spot { name = "01_plaza",     xz = new Vector2(0, -6) },
                new Spot { name = "02_chapel",    xz = new Vector2(0, 14) },
                new Spot { name = "03_inn_side",  xz = new Vector2(10, 8) },
                new Spot { name = "04_bakery",    xz = new Vector2(-12, -2) },
                new Spot { name = "05_road_west", xz = new Vector2(-45, -5) },
                new Spot { name = "06_windmill",  xz = new Vector2(-36, -24) },
                new Spot { name = "07_meadow",    xz = new Vector2(40, 0) },
                new Spot { name = "08_north",     xz = new Vector2(-5, 50) },
                new Spot { name = "09_forest_e",  xz = new Vector2(105, 20) },
                new Spot { name = "10_forest_w",  xz = new Vector2(-110, 35) },
            };
            var home = GameObject.Find("House_Home"); if (home) spots.Add(new Spot { name = "11_home", xz = new Vector2(home.transform.position.x + 0f, home.transform.position.z - 9f) });
            foreach (var t in FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (t.name.StartsWith("EchoSite_")) spots.Add(new Spot { name = "12_" + t.name.Replace("EchoSite_", ""), xz = new Vector2(t.position.x, t.position.z - 7f) });

            var hud = GameObject.Find("Hud"); bool hudWas = hud && hud.activeSelf; if (hud) hud.SetActive(false);
            var lockWas = EchoPlayer.Locked; EchoPlayer.Locked = true;
            var back = player.transform.position; var cam = Camera.main; var occ = EchoOcclusion.Instance;
            foreach (var s in spots)
            {
                var p = new Vector3(s.xz.x, 0, s.xz.y); p.y = EchoTerrain.Height(p.x, p.z);
                player.transform.position = p; Physics.SyncTransforms();
                yield return new WaitForSecondsRealtime(2.2f);   // the follow camera glides in
                string f = Path.Combine(dir, $"{tag}_{s.name}.png");
                ScreenCapture.CaptureScreenshot(f);
                yield return new WaitForSecondsRealtime(0.4f);
            }
            player.transform.position = back; EchoPlayer.Locked = lockWas; if (hud) hud.SetActive(hudWas);
            Debug.Log($"[ShotTour] {spots.Count} shots -> {dir}");
            running = false;
        }
    }
}
