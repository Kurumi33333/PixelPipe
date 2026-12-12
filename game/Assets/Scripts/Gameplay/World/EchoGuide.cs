using System.Collections;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Leading lines: street lamps clone along the north road, alternating sides at even spacing. Perspective makes them shrink toward
    /// the far end, so they pull the eye up the road. The road centre is read from the terrain's dirt layer. `-noguide` disables it.</summary>
    public static class EchoGuide
    {
        public static void Boot()
        {
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked() || GameObject.Find("GuideLamps") || GameObject.Find("Guide")) return;
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-noguide") >= 0) return;
            new GameObject("Guide").AddComponent<Runner>();
        }

#if UNITY_EDITOR
        public static int BakeInEditor(Transform worldGenRoot)
        {
            return BuildGuideLampsImmediate(worldGenRoot);
        }
#endif

        static int BuildGuideLampsImmediate(Transform mountParent)
        {
            var t = Object.FindFirstObjectByType<Terrain>();
            GameObject src = null;
            foreach (var tr in Object.FindObjectsByType<Transform>(FindObjectsSortMode.None))
                if (tr.name == "01_雾灯柱" && tr.parent && tr.parent.name == "01_雾灯村") { src = tr.gameObject; break; }
            if (!t || !src) return 0;

            var td = t.terrainData;
            int di = -1, n = td.alphamapResolution;
            var L = td.terrainLayers;
            for (int i = 0; i < L.Length; i++) if (L[i] && L[i].name.ToLowerInvariant().Contains("dirt")) di = i;
            if (di < 0) return 0;

            var root = new GameObject("GuideLamps").transform;
            if (mountParent) root.SetParent(mountParent, false);
            Vector3 o = t.transform.position, s = td.size;
            int k = 0;
            for (float z = 25f; z <= 62f; z += 6.5f)
            {
                int zi = Mathf.Clamp(Mathf.RoundToInt((z - o.z) / s.z * (n - 1)), 0, n - 1);
                int x0 = Mathf.RoundToInt((-14f - o.x) / s.x * (n - 1)), x1 = Mathf.RoundToInt((10f - o.x) / s.x * (n - 1));
                var a = td.GetAlphamaps(x0, zi, x1 - x0, 1);
                float sw = 0, sx = 0;
                for (int xi = 0; xi < x1 - x0; xi++) { float w = a[0, xi, di]; w *= w; sw += w; sx += w * xi; }
                if (sw < 0.5f) continue;
                float cx = o.x + (x0 + sx / sw) / (n - 1) * s.x, side = (k++ % 2 == 0) ? -1 : 1, px = cx + side * 3.0f;
                var c = Object.Instantiate(src, root);
                c.name = "GuideLamp";
                c.transform.position = new Vector3(px, t.SampleHeight(new Vector3(px, 0, z)) + o.y, z);
                c.transform.rotation = Quaternion.Euler(0, side < 0 ? 90 : -90, 0);
            }
            return k;
        }

        class Runner : MonoBehaviour
        {
            IEnumerator Start()
            {
                yield return new WaitForSeconds(1.5f);   // after relief + painted dirt
                int k = BuildGuideLampsImmediate(null);
                Debug.Log("[GUIDE] lamps " + k);
                Destroy(gameObject);
            }
        }
    }
}
