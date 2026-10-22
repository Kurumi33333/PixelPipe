using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace PixelPipe.Editor
{
    /// <summary>
    /// Batch-mode validation: for every *.pixelpipe.json under Assets, check the texture
    /// import settings, sliced sprites and the generated AnimationClip, and write a report.
    /// Usage: Unity -batchmode -projectPath P -executeMethod PixelPipe.Editor.PixelPipeReport.RunBatch
    ///        -pixelpipeReport report.txt -quit
    /// </summary>
    public static class PixelPipeReport
    {
        public static void RunBatch()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var args = Environment.GetCommandLineArgs();
            var i = Array.IndexOf(args, "-pixelpipeReport");
            var outPath = i >= 0 && i + 1 < args.Length ? args[i + 1] : "pixelpipe_report.txt";

            var sb = new StringBuilder();
            var failures = 0;
            foreach (var manifestPath in Directory.GetFiles("Assets", "*" + PixelPipeManifest.Suffix, SearchOption.AllDirectories))
            {
                var mp = manifestPath.Replace('\\', '/');
                var dir = Path.GetDirectoryName(mp)?.Replace('\\', '/');
                var m = JsonUtility.FromJson<PixelPipeManifest>(File.ReadAllText(mp));
                var tex = $"{dir}/{m.texture}";
                sb.AppendLine($"== {tex}");
                // Validate what a fresh import produces, not a stale cached artifact.
                AssetDatabase.ImportAsset(tex, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);

                void Check(string what, bool ok, string detail)
                {
                    if (!ok) failures++;
                    sb.AppendLine($"  [{(ok ? "PASS" : "FAIL")}] {what}: {detail}");
                }

                var ti = AssetImporter.GetAtPath(tex) as TextureImporter;
                Check("importer", ti != null, ti == null ? "missing" : "TextureImporter");
                if (ti == null) continue;
                Check("sprite mode", ti.textureType == TextureImporterType.Sprite && ti.spriteImportMode == SpriteImportMode.Multiple,
                    $"{ti.textureType}/{ti.spriteImportMode}");
                Check("filter", ti.filterMode == FilterMode.Point, ti.filterMode.ToString());
                Check("compression", ti.textureCompression == TextureImporterCompression.Uncompressed, ti.textureCompression.ToString());
                Check("mipmaps", !ti.mipmapEnabled, ti.mipmapEnabled.ToString());
                Check("ppu", Mathf.Approximately(ti.spritePixelsPerUnit, m.ppu), ti.spritePixelsPerUnit.ToString());

                var sprites = AssetDatabase.LoadAllAssetsAtPath(tex).OfType<Sprite>().OrderBy(s => s.name).ToArray();
                Check("sprite count", sprites.Length == m.frames.Length, $"{sprites.Length}/{m.frames.Length}");
                foreach (var f in m.frames)
                {
                    var s = sprites.FirstOrDefault(x => x.name == f.name);
                    var expected = new Rect(f.rect[0], f.rect[1], f.rect[2], f.rect[3]);
                    var pivotPx = s == null ? Vector2.zero : s.pivot;
                    var expectPivot = new Vector2(m.pivot[0] * f.rect[2], m.pivot[1] * f.rect[3]);
                    Check($"sprite {f.name}", s != null && s.rect == expected && (pivotPx - expectPivot).sqrMagnitude < 0.01f,
                        s == null ? "missing" : $"rect={s.rect} pivot(px)={pivotPx}");
                }

                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{dir}/{m.clip}.anim");
                Check("clip", clip != null, clip == null ? "missing" : clip.name);
                if (clip == null) continue;
                var binding = AnimationUtility.GetObjectReferenceCurveBindings(clip).FirstOrDefault();
                var keys = AnimationUtility.GetObjectReferenceCurve(clip, binding) ?? Array.Empty<ObjectReferenceKeyframe>();
                var expectLen = m.frames.Sum(f => f.duration_ms) / 1000f;
                Check("clip keys", keys.Length >= m.frames.Length && keys.Take(m.frames.Length).Select(k => k.value ? k.value.name : "").SequenceEqual(m.frames.Select(f => f.name)),
                    string.Join(" ", keys.Select(k => $"{k.time:0.000}:{(k.value ? k.value.name : "null")}")));
                Check("clip length", Mathf.Abs(clip.length - expectLen) < 0.001f, $"{clip.length:0.000}s (expected {expectLen:0.000}s)");
                Check("clip loop", AnimationUtility.GetAnimationClipSettings(clip).loopTime == m.loop,
                    AnimationUtility.GetAnimationClipSettings(clip).loopTime.ToString());
                var ctrl = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>($"{dir}/{m.character}.controller");
                Check("controller", ctrl != null && ctrl.animationClips.Contains(clip),
                    ctrl == null ? "missing" : string.Join(",", ctrl.animationClips.Select(c => c.name)));
            }
            sb.AppendLine(failures == 0 ? "RESULT: ALL PASS" : $"RESULT: {failures} FAIL");
            File.WriteAllText(outPath, sb.ToString());
            Debug.Log(sb.ToString());
            EditorApplication.Exit(failures == 0 ? 0 : 1);
        }
    }
}
