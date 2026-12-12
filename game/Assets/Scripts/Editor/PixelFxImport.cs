using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>PixelFX sheets must stay crisp: Point filter, no compression, no mipmaps, no power-of-two resize.</summary>
    public sealed class PixelFxImport : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            if (!assetPath.Contains("/Resources/Pixelfx/")) return;
            var ti = (TextureImporter)assetImporter;
            ti.textureType = TextureImporterType.Default;
            // the light layer is read as colour only: bleeding its colour into the transparent pixels (alphaIsTransparency) draws a hard-edged halo
            // around a creature on bright ground (handbook §548). Only the critter lights for now; the older effects keep their look.
            ti.alphaIsTransparency = !(assetPath.EndsWith("-light.png") && assetPath.Contains("/critter-"));
            ti.filterMode = FilterMode.Point;
            ti.mipmapEnabled = false;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.textureCompression = TextureImporterCompression.CompressedHQ;
            ti.maxTextureSize = 4096;
            ti.isReadable = false;
        }
    }
}
