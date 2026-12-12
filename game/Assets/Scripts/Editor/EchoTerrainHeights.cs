using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>Echo > Debug > Rebuild Terrain Heights: re-evaluates ValleyMap.H over the whole terrain and writes it into ValleyTerrain.asset,
    /// without regenerating the scene. Used to undo damage when something changed the shared height map in the editor (EchoRelief adds
    /// up to 16 m of ramp on every Play, so a few Plays left a 130 m wall north of the village).</summary>
    public static class EchoTerrainHeights
    {
        [MenuItem("Echo/Legacy/Debug/Rebuild Terrain Heights")]
        public static void Rebuild()
        {
            const BindingFlags F = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            var T = typeof(ValleyMap);
            object Get(string n) => T.GetField(n, F).GetValue(null);
            void Set(string n, object v) => T.GetField(n, F).SetValue(null, v);
            var smooth = T.GetMethod("Smooth", F); var dist = T.GetMethod("Dist", F); var field = T.GetMethod("Field", F);
            var river = smooth.Invoke(null, new object[] { Get("RiverPts"), 1.5f }); var trib = smooth.Invoke(null, new object[] { Get("TribPts"), 1.5f });
            Set("river", river); Set("trib", trib);
            float D(Vector2 p, object line) => (float)dist.Invoke(null, new[] { p, line });
            Set("mainD", field.Invoke(null, new object[] { (Func<Vector2, float>)(p => D(p, river)) }));
            Set("tribD", field.Invoke(null, new object[] { (Func<Vector2, float>)(p => D(p, trib)) }));
            Set("riverD", field.Invoke(null, new object[] { (Func<Vector2, float>)(p => Mathf.Min(D(p, river), D(p, trib))) }));
            var roads = (Vector2[][])Get("Roads"); var smoothed = new object[roads.Length];
            for (int i = 0; i < roads.Length; i++) smoothed[i] = smooth.Invoke(null, new object[] { roads[i], 2f });
            Set("roadD", field.Invoke(null, new object[] { (Func<Vector2, float>)(p => { float d = 1e9f; foreach (var s in smoothed) d = Mathf.Min(d, D(p, s)); return d; }) }));

            var td = AssetDatabase.LoadAssetAtPath<TerrainData>("Assets/Valley/ValleyTerrain.asset");
            if (!td) { Debug.LogError("[Heights] ValleyTerrain.asset not found"); return; }
            float half = ValleyMap.Half, y0 = (float)T.GetField("TerrainY", F | BindingFlags.FlattenHierarchy).GetValue(null), th = (float)T.GetField("TerrainH", F | BindingFlags.FlattenHierarchy).GetValue(null);
            int n = td.heightmapResolution; var hs = new float[n, n]; float worst = 0;
            for (int j = 0; j < n; j++) for (int i = 0; i < n; i++)
            {
                float x = -half + i * (half * 2) / (n - 1), z = -half + j * (half * 2) / (n - 1);
                hs[j, i] = Mathf.Clamp01((ValleyMap.H(x, z) - y0) / th);
            }
            var old = td.GetHeights(0, 0, n, n);
            for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) worst = Mathf.Max(worst, Mathf.Abs(old[j, i] - hs[j, i]) * th);
            td.SetHeights(0, 0, hs);
            EditorUtility.SetDirty(td); AssetDatabase.SaveAssetIfDirty(td);
            Debug.Log($"[Heights] terrain heights rebuilt from ValleyMap.H (largest change {worst:F1} m)");
        }
    }
}
