using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>Builds playable VFX prefabs from the imported Magic Spells frame folders (handbook §230). Every effect is
    /// sliced from real frame files (64x64 each), imported Point/Uncompressed, then packed into a prefab with EchoSpriteVfx
    /// under Assets/Resources/Vfx so the runtime can load it by name. Run headless:
    /// Unity -batchmode -quit -projectPath game -executeMethod EchoDemo.Editor.VfxImport.BuildAll</summary>
    public static class VfxImport
    {
        const string Root = "Assets/ThirdParty/Vfx/MagicSpells";
        const string PrefabDir = "Assets/Resources/Vfx";

        // id, folder, fps, worldScale, sortingOrder, loop
        static readonly (string id, string folder, float fps, float scale, int order, bool loop)[] Defs =
        {
            ("PhysicalImpact", "PhysicalImpact", 20f, 1.6f, 62, false),
            ("FireImpact", "FireImpact", 18f, 3.4f, 63, false),
            ("CriticalImpact", "CriticalImpact", 18f, 2.2f, 60, false),
            ("IceImpact", "IceImpact", 20f, 2.4f, 62, false),
            ("LightningImpact", "LightningImpact", 20f, 2.4f, 62, false),
            ("CastCharge", "CastCharge", 16f, 1.8f, 55, true),
            ("Heal", "Heal", 16f, 2.2f, 55, false),
        };

        [MenuItem("Echo/Assets/VFX/Build Prefabs")]
        public static void BuildAll()
        {
            if (!AssetDatabase.IsValidFolder(PrefabDir)) Directory.CreateDirectory(PrefabDir);
            AssetDatabase.Refresh();

            foreach (var d in Defs) Build(d.id, d.folder, d.fps, d.scale, d.order, d.loop);
            AssetDatabase.SaveAssets();
            Debug.Log("[VfxImport] done");
        }

        static void Build(string id, string folder, float fps, float scale, int order, bool loop)
        {
            string dir = $"{Root}/{folder}";
            var files = Directory.GetFiles(dir, "*.png").OrderBy(f => f, System.StringComparer.Ordinal).ToArray();
            if (files.Length == 0) { Debug.LogError($"[VfxImport] no frames in {dir}"); return; }

            var sprites = new List<Sprite>(files.Length);
            foreach (var f in files)
            {
                string assetPath = f.Replace('\\', '/');
                var ti = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                if (ti)
                {
                    ti.textureType = TextureImporterType.Sprite;
                    ti.spriteImportMode = SpriteImportMode.Single;
                    ti.filterMode = FilterMode.Point;
                    ti.textureCompression = TextureImporterCompression.Uncompressed;
                    ti.mipmapEnabled = false;
                    ti.spritePixelsPerUnit = 32f;
                    ti.SaveAndReimport();
                }
                var sp = AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
                if (!sp) { Debug.LogError($"[VfxImport] no sprite at {assetPath}"); return; }
                sprites.Add(sp);
            }

            var go = new GameObject(id);
            var vfx = go.AddComponent<EchoSpriteVfx>();
            vfx.frames = sprites.ToArray();
            vfx.fps = fps; vfx.loop = loop; vfx.worldSize = scale; vfx.sortingOrder = order;

            string prefabPath = $"{PrefabDir}/{id}.prefab";
            PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
            Object.DestroyImmediate(go);
            Debug.Log($"[VfxImport] {id}: {sprites.Count} frames {sprites[0].rect.size} fps={fps} scale={scale} order={order} -> {prefabPath}");
        }
    }
}
