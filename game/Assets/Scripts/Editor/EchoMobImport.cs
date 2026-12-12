using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>Atlas sprites under Resources/Mobs and Resources/GrassCards are pixel art: point filter, no mipmaps, no
    /// compression, never rescaled to a power of two (a rescaled strip cuts its sprites in half, handbook §500).</summary>
    class EchoMobImport : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith("Assets/Resources/Mobs/") && !assetPath.StartsWith("Assets/Resources/GrassCards/")) return;
            var ti = (TextureImporter)assetImporter;
            bool isNormal = assetPath.StartsWith("Assets/Resources/GrassCards/") && assetPath.EndsWith("_n.png", System.StringComparison.OrdinalIgnoreCase);
            ti.textureType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            ti.sRGBTexture = !isNormal;
            ti.mipmapEnabled = false; ti.wrapMode = TextureWrapMode.Clamp; ti.filterMode = FilterMode.Point;
            ti.textureCompression = TextureImporterCompression.Uncompressed; ti.npotScale = TextureImporterNPOTScale.None; ti.alphaIsTransparency = !isNormal;
        }
    }
}
