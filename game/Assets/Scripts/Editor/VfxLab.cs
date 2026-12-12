using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>Isolated compatibility check for the downloaded VFX packs (handbook §229): force point filtering on the test
    /// textures, then render them side by side in a throwaway scene and log what Unity actually imported. Run headless:
    /// Unity -batchmode -quit -projectPath game -executeMethod EchoDemo.Editor.VfxLab.Run</summary>
    public static class VfxLab
    {
        static readonly string[] Pngs =
        {
            "Assets/ThirdParty/VfxTest/magic_cast_sheet.png",
            "Assets/ThirdParty/VfxTest/pixel_sunburn_sheet.png",
            "Assets/ThirdParty/VfxTest/pixel_phantom_sheet.png",
        };
        static readonly string[] Oggs =
        {
            "Assets/ThirdParty/VfxTest/kenney_impact_bell.ogg",
            "Assets/ThirdParty/VfxTest/kenney_impact_wood.ogg",
        };

        [MenuItem("Echo/Legacy/Debug/VFX Lab")]
        public static void Run()
        {
            foreach (var p in Pngs)
            {
                var ti = AssetImporter.GetAtPath(p) as TextureImporter;
                if (!ti) { Debug.LogWarning("[VfxLab] no importer for " + p); continue; }
                ti.textureType = TextureImporterType.Sprite;
                ti.spriteImportMode = SpriteImportMode.Single;
                ti.filterMode = FilterMode.Point;
                ti.textureCompression = TextureImporterCompression.Uncompressed;
                ti.mipmapEnabled = false;
                ti.SaveAndReimport();
                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(p);
                Debug.Log($"[VfxLab] {p} -> sprite={(sprite ? sprite.rect.size.ToString() : "null")} filter={ti.filterMode} comp={ti.textureCompression}");
            }
            foreach (var p in Oggs)
            {
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(p);
                Debug.Log($"[VfxLab] {p} -> clip={(clip ? clip.length.ToString("F2") + "s" : "null")}");
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var cam = new GameObject("cam").AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.09f, 0.1f, 0.13f);
            cam.orthographic = true; cam.orthographicSize = 3.2f; cam.transform.position = new Vector3(0, 0, -10);

            for (int i = 0; i < Pngs.Length; i++)
            {
                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(Pngs[i]);
                if (!sprite) continue;
                var go = new GameObject("vfx_" + i);
                var sr = go.AddComponent<SpriteRenderer>(); sr.sprite = sprite;
                float h = sprite.rect.height / sprite.pixelsPerUnit;
                go.transform.localScale = Vector3.one * Mathf.Min(2.2f / Mathf.Max(0.01f, h), 4f);
                go.transform.position = new Vector3((i - 1) * 3.4f, 0, 0);
                Debug.Log($"[VfxLab] placed {Pngs[i]} h={h:F2} scale={go.transform.localScale.x:F2}");
            }

            var rt = new RenderTexture(1200, 600, 24); cam.targetTexture = rt; cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(1200, 600, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1200, 600), 0, 0); tex.Apply();
            RenderTexture.active = null;
            File.WriteAllBytes(EchoShots.OutputPath("vfx-lab", "vfx_lab.png"), tex.EncodeToPNG());
            Debug.Log("[VfxLab] wrote " + EchoShots.OutputPath("vfx-lab", "vfx_lab.png"));
        }
    }
}
