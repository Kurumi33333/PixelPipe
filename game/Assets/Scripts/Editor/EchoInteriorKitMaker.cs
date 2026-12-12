using System.IO;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>Keeps Resources/EchoInterior/Kit.prefab in step with Assets/Valley/Prefabs/室内. Runs on every domain reload
    /// (cheap: it only writes when the set of pieces changed), so the editor never needs a manual step.</summary>
    [InitializeOnLoad]
    public static class EchoInteriorKitMaker
    {
        const string Src = "Assets/Valley/Prefabs/室内", Dst = "Assets/Resources/EchoInterior/Kit.prefab";
        const string PropsSrc = "Assets/Valley/Prefabs/道具", PropsDst = "Assets/Resources/EchoInterior/Props.prefab";
        const string SitesSrc = "Assets/Valley/Prefabs/地标", SitesDst = "Assets/Resources/EchoInterior/Sites.prefab";
        static EchoInteriorKitMaker() { EditorApplication.delayCall += Make; }

        [MenuItem("Echo/Legacy/室内/刷新模块库")]
        public static void Make()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            Write(Src, Dst); Write(SitesSrc, SitesDst); Write(PropsSrc, PropsDst);
        }

        static void Write(string Src, string Dst)
        {
            if (!AssetDatabase.IsValidFolder(Src)) return;
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { Src });
            System.Array.Sort(guids, System.StringComparer.Ordinal);
            string sig = string.Join(";", guids);
            string sessionKey = "EchoInteriorKitMaker.Sig." + Dst;
            if (File.Exists(Path.GetFullPath(Dst)) && SessionState.GetString(sessionKey, string.Empty) == sig)
                return;

            var items = new System.Collections.Generic.List<(string key, GameObject pf)>();
            foreach (var g in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(g);
                var pf = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (pf) items.Add((Path.GetFileNameWithoutExtension(path), pf));
            }
            items.Sort((a, b) => string.CompareOrdinal(a.key, b.key));
            var old = AssetDatabase.LoadAssetAtPath<GameObject>(Dst);
            if (old)
            {
                var k = old.GetComponent<EchoInteriorKit>();
                if (k && k.pieces.Count == items.Count)
                {
                    bool same = true;
                    for (int i = 0; i < items.Count && same; i++) same = k.pieces[i].key == items[i].key && k.pieces[i].prefab == items[i].pf;
                    if (same)
                    {
                        SessionState.SetString(sessionKey, sig);
                        return;
                    }
                }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Dst));
            var root = new GameObject("Kit");
            var kit = root.AddComponent<EchoInteriorKit>();
            foreach (var (key, pf) in items) kit.pieces.Add(new EchoInteriorKit.Piece { key = key, prefab = pf });
            PrefabUtility.SaveAsPrefabAsset(root, Dst);
            Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();
            SessionState.SetString(sessionKey, sig);
            Debug.Log($"[Interior] kit written: {items.Count} pieces");
        }
    }
}
