using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace PixelPipe.Editor
{
    /// <summary>
    /// Batch-mode playback check: samples every PixelPipe clip on a SpriteRenderer at each
    /// frame start, renders it with an orthographic camera (1 texel = 1 screen pixel, x4)
    /// and writes a horizontal strip PNG per clip. Needs graphics (no -nographics).
    /// Usage: Unity -batchmode -projectPath P -executeMethod PixelPipe.Editor.PixelPipePreview.RunBatch
    ///        -pixelpipePreviewDir out/ -quit
    /// </summary>
    public static class PixelPipePreview
    {
        const int Zoom = 4;

        public static void RunBatch()
        {
            var args = Environment.GetCommandLineArgs();
            var i = Array.IndexOf(args, "-pixelpipePreviewDir");
            var outDir = i >= 0 && i + 1 < args.Length ? args[i + 1] : "pixelpipe_preview";
            Directory.CreateDirectory(outDir);

            foreach (var manifestPath in Directory.GetFiles("Assets", "*" + PixelPipeManifest.Suffix, SearchOption.AllDirectories))
            {
                var dir = Path.GetDirectoryName(manifestPath)?.Replace('\\', '/');
                var m = JsonUtility.FromJson<PixelPipeManifest>(File.ReadAllText(manifestPath));
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{dir}/{m.clip}.anim");
                if (clip == null) { Debug.LogError($"no clip for {manifestPath}"); continue; }
                File.WriteAllBytes(Path.Combine(outDir, $"{m.character}_{m.clip}.png"), RenderStrip(m, clip).EncodeToPNG());
            }
            EditorApplication.Exit(0);
        }

        static Texture2D RenderStrip(PixelPipeManifest m, AnimationClip clip)
        {
            int cw = m.cell[0], ch = m.cell[1], w = cw * Zoom, h = ch * Zoom;
            // Same setup as in a game: SpriteRenderer + Animator driven by the generated controller.
            var go = new GameObject("pp_preview", typeof(SpriteRenderer), typeof(Animator));
            var dirPath = Path.GetDirectoryName(AssetDatabase.GetAssetPath(clip))?.Replace('\\', '/');
            go.GetComponent<Animator>().runtimeAnimatorController =
                AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>($"{dirPath}/{m.character}.controller");
            var camGo = new GameObject("pp_cam", typeof(Camera));
            var cam = camGo.GetComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = ch / (float)m.ppu / 2f; // world height == cell height
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color32(58, 64, 72, 255);
            // pivot is bottom-centre at the origin -> centre the camera on the cell
            camGo.transform.position = new Vector3(0, ch / (float)m.ppu / 2f, -10);
            var rt = new RenderTexture(w, h, 24);
            cam.targetTexture = rt;

            var strip = new Texture2D(w * m.frames.Length, h, TextureFormat.RGBA32, false);
            var t = 0f;
            AnimationMode.StartAnimationMode();
            for (var f = 0; f < m.frames.Length; f++)
            {
                // Editor-side sampling (what the Animation window uses); AnimationClip.SampleAnimation
                // does not apply sprite (PPtr) curves on a bare GameObject in batch mode.
                AnimationMode.BeginSampling();
                AnimationMode.SampleAnimationClip(go, clip, t + 0.001f);
                AnimationMode.EndSampling();
                var sr = go.GetComponent<SpriteRenderer>();
                if (sr.sharedMaterial == null)
                    sr.sharedMaterial = AssetDatabase.GetBuiltinExtraResource<Material>("Sprites-Default.mat");
                Debug.Log($"[pp-preview] {m.character}/{m.clip} frame {f} t={t:0.000} sprite={(sr.sprite ? sr.sprite.name : "null")}");
                cam.Render();
                RenderTexture.active = rt;
                var shot = new Texture2D(w, h, TextureFormat.RGBA32, false);
                shot.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                shot.Apply();
                strip.SetPixels(f * w, 0, w, h, shot.GetPixels());
                t += m.frames[f].duration_ms / 1000f;
            }
            AnimationMode.StopAnimationMode();
            strip.Apply();
            RenderTexture.active = null;
            UnityEngine.Object.DestroyImmediate(go);
            UnityEngine.Object.DestroyImmediate(camGo);
            return strip;
        }
    }
}
