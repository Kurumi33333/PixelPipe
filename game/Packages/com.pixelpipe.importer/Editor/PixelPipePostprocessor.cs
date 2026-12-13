using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.U2D.Sprites;
using UnityEngine;

namespace PixelPipe.Editor
{
    /// <summary>
    /// Any texture with a sibling &lt;clip&gt;.pixelpipe.json is imported as a pixel-art sprite
    /// sheet: point filtering, no compression or mipmaps, PPU and pivot from the manifest,
    /// one sprite per frame rect. After import an AnimationClip (&lt;clip&gt;.anim) is (re)built
    /// and added to &lt;character&gt;.controller.
    /// </summary>
    public class PixelPipePostprocessor : AssetPostprocessor
    {
        const string NormalSuffix = "_n.png";

        void OnPreprocessTexture()
        {
            // A <clip>_n.png that the colour sheet's manifest declares is a data texture, not a sheet.
            if (TryPreprocessNormalMap()) return;

            var m = PixelPipeManifest.TryLoadFor(assetPath);
            if (m == null) return;
            // Re-import the texture whenever its manifest changes (not only when the PNG does).
            context.DependsOnSourceAsset(PixelPipeManifest.ManifestPathFor(assetPath));

            var ti = (TextureImporter)assetImporter;
            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Multiple;
            ti.spritePixelsPerUnit = (m.ppu > 0 ? m.ppu : 32) / (m.scale > 0 ? m.scale : 1f);   // a larger scale = fewer pixels per unit = a bigger sprite
            ti.filterMode = FilterMode.Point;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.mipmapEnabled = false;
            ti.alphaIsTransparency = true;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.wrapMode = TextureWrapMode.Clamp;

            var factory = new SpriteDataProviderFactories();
            factory.Init();
            var provider = factory.GetSpriteEditorDataProviderFromObject(ti);
            provider.InitSpriteEditorDataProvider();

            var pivot = m.pivot != null && m.pivot.Length == 2 ? new Vector2(m.pivot[0], m.pivot[1]) : new Vector2(0.5f, 0f);
            if (m.offset != null && m.offset.Length == 2 && m.cell != null && m.cell.Length == 2)   // dx right, dy up: the pivot moves the other way
                pivot -= new Vector2(m.offset[0] / (float)m.cell[0], m.offset[1] / (float)m.cell[1]);
            var rects = m.frames.Select(f => new SpriteRect
            {
                name = f.name,
                rect = new Rect(f.rect[0], f.rect[1], f.rect[2], f.rect[3]),
                alignment = SpriteAlignment.Custom,
                pivot = pivot,
                spriteID = StableId(assetPath, f.name),
            }).ToArray();
            provider.SetSpriteRects(rects);

            // Stable name -> fileID pairs keep sprite references alive across re-exports.
            var names = provider.GetDataProvider<ISpriteNameFileIdDataProvider>();
            names?.SetNameFileIdPairs(rects.Select(r => new SpriteNameFileIdPair(r.name, r.spriteID)).ToList());
            provider.Apply();

            // The normal map travels as the "_NormalMap" secondary texture of every sprite.
            var dir = System.IO.Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            var normalPath = string.IsNullOrEmpty(m.normal) ? null : $"{dir}/{m.normal}";
            if (normalPath != null && normalPath != assetPath)
                context.DependsOnArtifact(normalPath); // The PNG may exist before its Texture2D is imported.
            if (normalPath != null && normalPath != assetPath && System.IO.File.Exists(normalPath))
            {
                ti.secondarySpriteTextures = new[]
                {
                    new SecondarySpriteTexture { name = "_NormalMap", texture = AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath) },
                };
            }
            else
            {
                ti.secondarySpriteTextures = new SecondarySpriteTexture[0];
            }
        }

        /// <summary>Imports &lt;clip&gt;_n.png as uncompressed point-sampled data when its sheet's manifest names it.</summary>
        bool TryPreprocessNormalMap()
        {
            if (!assetPath.EndsWith(NormalSuffix)) return false;
            var sheetPath = assetPath[..^NormalSuffix.Length] + ".png";
            var sheetManifest = PixelPipeManifest.TryLoadFor(sheetPath);
            if (sheetManifest == null || sheetManifest.normal != System.IO.Path.GetFileName(assetPath)) return false;

            var ti = (TextureImporter)assetImporter;
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = false;
            ti.filterMode = FilterMode.Point;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.mipmapEnabled = false;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.alphaIsTransparency = false;
            context.DependsOnSourceAsset(PixelPipeManifest.ManifestPathFor(sheetPath));
            return true;
        }

        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            foreach (var path in imported)
            {
                if (!path.EndsWith(".png")) continue;
                var m = PixelPipeManifest.TryLoadFor(path);
                if (m != null) BuildClip(path, m);
            }
        }

        public static AnimationClip BuildClip(string texturePath, PixelPipeManifest m)
        {
            var sprites = AssetDatabase.LoadAllAssetsAtPath(texturePath).OfType<Sprite>().ToDictionary(s => s.name);
            if (m.frames.Any(f => !sprites.ContainsKey(f.name)))
                return null; // sprites not generated yet (first pass); the next import builds the clip

            var dir = System.IO.Path.GetDirectoryName(texturePath)?.Replace('\\', '/');
            var clipPath = $"{dir}/{m.clip}.anim";
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
            var isNew = clip == null;
            if (isNew) clip = new AnimationClip();

            // Sample often enough to honour every frame duration exactly (ms -> 1 kHz grid is
            // overkill; use the GCD of the durations).
            var gcd = m.frames.Select(f => f.duration_ms).Aggregate(Gcd);
            clip.frameRate = 1000f / gcd;

            var keys = new List<ObjectReferenceKeyframe>();
            var t = 0f;
            foreach (var f in m.frames)
            {
                keys.Add(new ObjectReferenceKeyframe { time = t, value = sprites[f.name] });
                t += f.duration_ms / 1000f;
            }
            // Unity ends a sprite clip one sample (1/frameRate) after its last key. If the last
            // frame lasts longer than one sample, add a hold key so it shows for its full duration
            // and the clip length equals the summed durations.
            var sample = 1f / clip.frameRate;
            if (m.frames[^1].duration_ms > gcd)
                keys.Add(new ObjectReferenceKeyframe { time = t - sample, value = sprites[m.frames[^1].name] });

            var binding = EditorCurveBinding.PPtrCurve("", typeof(SpriteRenderer), "m_Sprite");
            AnimationUtility.SetObjectReferenceCurve(clip, binding, keys.ToArray());
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = m.loop;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            if (isNew) AssetDatabase.CreateAsset(clip, clipPath);
            else EditorUtility.SetDirty(clip);

            AddToController($"{dir}/{m.character}.controller", clip);
            AssetDatabase.SaveAssets();
            return clip;
        }

        static void AddToController(string path, AnimationClip clip)
        {
            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(path)
                       ?? AnimatorController.CreateAnimatorControllerAtPath(path);
            var sm = ctrl.layers[0].stateMachine;
            if (sm.states.Any(s => s.state.motion == clip)) return;
            var state = sm.AddState(clip.name);
            state.motion = clip;
            if (sm.defaultState == null) sm.defaultState = state;
        }

        static int Gcd(int a, int b) => b == 0 ? a : Gcd(b, a % b);

        static GUID StableId(string path, string name)
        {
            using var md5 = MD5.Create();
            var hash = md5.ComputeHash(Encoding.UTF8.GetBytes(path + "#" + name));
            return new GUID(string.Concat(hash.Select(b => b.ToString("x2"))));
        }
    }
}
