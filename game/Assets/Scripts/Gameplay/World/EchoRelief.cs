using System.Collections;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Runtime relief: the valley floor is dead flat out to ~26 m, so the camera sees no depth. This raises the terrain
    /// smoothly beyond the village (north ramp, plus west/east flanks), then lifts every scene object by the same delta so nothing sinks.
    /// Gameplay area (z &lt; 26, |x| &lt; 40) is untouched. `-norelief` disables it; `-reliefk 0.5` scales the height.</summary>
    public static class EchoRelief
    {
        public static bool DisabledBySculpt = true;
        static float K = 1f;

        /// <summary>Raise in metres at world (x, z).</summary>
        public static float Delta(float x, float z)
        {
            if (DisabledBySculpt) return EchoTerraceScene.OuterDeltaH(x, z);
            float north = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(14f, 52f, z)) * 16f;      // the ground climbs away from the camera
            float westE = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(34f, 70f, Mathf.Abs(x)));   // side flanks close the frame
            float flank = westE * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(-6f, 30f, z)) * 10f;
            return (north + flank) * K;
        }

        public static void Boot()
        {
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked()) return;
            if (DisabledBySculpt && System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-noblen") < 0) return;
            var a = System.Environment.GetCommandLineArgs();
            if (System.Array.IndexOf(a, "-norelief") >= 0) return;
            int i = System.Array.IndexOf(a, "-reliefk"); if (i >= 0 && i + 1 < a.Length) float.TryParse(a[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out K);
            new GameObject("Relief").AddComponent<Runner>();
        }

        class Runner : MonoBehaviour
        {
            IEnumerator Start()
            {
                yield return null; yield return null;
                var t = FindFirstObjectByType<Terrain>(); if (!t) { Destroy(gameObject); yield break; }
                var td = t.terrainData;
                // in the editor the terrain data is the shared ValleyTerrain.asset: raising it in place adds another ramp on every Play (a few
                // Plays made a 130 m wall), so work on a copy that disappears with the Play session
                if (Application.isEditor) { td = Instantiate(td); t.terrainData = td; }
                int n = td.heightmapResolution; var h = td.GetHeights(0, 0, n, n);
                Vector3 o = t.transform.position, s = td.size;
                for (int zi = 0; zi < n; zi++)
                    for (int xi = 0; xi < n; xi++)
                    {
                        float x = o.x + xi * s.x / (n - 1), z = o.z + zi * s.z / (n - 1);
                        h[zi, xi] += Delta(x, z) / s.y;
                    }
                td.SetHeights(0, 0, h);
                var tc = t.GetComponent<TerrainCollider>(); if (tc) tc.terrainData = td;
                var valley = t.transform.parent;
                if (valley)
                    foreach (Transform g in valley)
                    {
                        if (g == t.transform || g.name == "River") continue;
                        if (g.childCount == 0) { Lift(g); continue; }
                        foreach (Transform c in g) Lift(c);
                    }
                var a = System.Environment.GetCommandLineArgs(); int oi = System.Array.IndexOf(a, "-overview");   // debug: -overview x,y,z,pitch,yaw out.png
                if (oi >= 0 && oi + 2 < a.Length)
                {
                    var v = a[oi + 1].Split(','); var f = new float[5];
                    for (int q = 0; q < 5; q++) float.TryParse(v[q], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f[q]);
                    yield return new WaitForSeconds(1.5f);
                    var cam = Camera.main; var ec = cam.GetComponent<EchoCamera>(); if (ec) ec.enabled = false;
                    cam.transform.SetPositionAndRotation(new Vector3(f[0], f[1], f[2]), Quaternion.Euler(f[3], f[4], 0));
                    cam.farClipPlane = 600; yield return new WaitForSeconds(1.5f); yield return new WaitForEndOfFrame();
                    ScreenCapture.CaptureScreenshot(a[oi + 2]); yield return new WaitForSeconds(1f); Application.Quit();
                }
                Destroy(gameObject);
            }

            static void Lift(Transform c)
            {
                var p = c.position; float d = Delta(p.x, p.z);
                if (d > 0.001f) c.position = p + Vector3.up * d;
            }
        }
    }
}
