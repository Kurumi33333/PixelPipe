using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>Standardizes texture import settings by directory so ground normal/diffuse tiles, material tiles,
    /// baked EchoTiles Texture2DArray, and crisp pixel-art mobs/icons stay deterministic without touching Assets/Echo/Characters.</summary>
    public sealed class EchoAssetPostprocessor : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            if (string.IsNullOrEmpty(assetPath)) return;
            string path = assetPath.Replace('\\', '/');

            // Never touch character sprites owned by PixelPipePostprocessor
            if (path.StartsWith("Assets/Echo/Characters/", StringComparison.OrdinalIgnoreCase))
                return;

            var ti = assetImporter as TextureImporter;
            if (!ti) return;

            string fileName = Path.GetFileNameWithoutExtension(path);

            // 1. Baked EchoTiles 8x1 Linear Texture2DArray strip
            if (string.Equals(path, "Assets/Valley/Baked/EchoTiles_Array.png", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(path, "Assets/Valley/Pcg/BakedPrefabs/Data/Room_EchoTiles_Array.png", StringComparison.OrdinalIgnoreCase))
            {
                ti.textureType = TextureImporterType.Default;
                ti.textureShape = TextureImporterShape.Texture2DArray;
                ti.sRGBTexture = false;
                ti.alphaSource = TextureImporterAlphaSource.FromInput;
                ti.alphaIsTransparency = false;
                ti.mipmapEnabled = true;
                ti.streamingMipmaps = false;
                ti.filterMode = FilterMode.Trilinear;
                ti.anisoLevel = 8;
                ti.wrapMode = TextureWrapMode.Repeat;
                ti.maxTextureSize = 8192;
                ti.npotScale = TextureImporterNPOTScale.None;
                ti.textureCompression = TextureImporterCompression.CompressedHQ;

                var so = new SerializedObject(ti);
                var cols = so.FindProperty("m_FlipbookColumns");
                var rows = so.FindProperty("m_FlipbookRows");
                if (cols != null) cols.intValue = 8;
                if (rows != null) rows.intValue = 1;
                so.ApplyModifiedPropertiesWithoutUndo();
                return;
            }

            // 2. Ground tiles: Trilinear + Aniso 8 (matching UE4 OT2 ground sampling) + Uncompressed crisp diffuse
            if (path.StartsWith("Assets/Resources/EchoGround/", StringComparison.OrdinalIgnoreCase))
            {
                bool isNormal = fileName.EndsWith("_n", StringComparison.OrdinalIgnoreCase);
                ti.textureType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                ti.mipmapEnabled = true;
                ti.filterMode = FilterMode.Trilinear;
                ti.anisoLevel = 8;
                ti.wrapMode = TextureWrapMode.Repeat;
                ti.textureCompression = isNormal ? TextureImporterCompression.Compressed : TextureImporterCompression.Uncompressed;
                ti.isReadable = false;
                return;
            }

            // 3. Material tiles & foliage cards
            if (path.StartsWith("Assets/Resources/EchoMaterials/", StringComparison.OrdinalIgnoreCase))
            {
                if (fileName.StartsWith("tile_", StringComparison.OrdinalIgnoreCase))
                {
                    bool isNormal = fileName.EndsWith("_n", StringComparison.OrdinalIgnoreCase);
                    ti.textureType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                    if (!isNormal) ti.sRGBTexture = false;
                    ti.mipmapEnabled = true;
                    ti.filterMode = FilterMode.Trilinear;
                    ti.anisoLevel = 8;
                    ti.wrapMode = TextureWrapMode.Repeat;
                }
                else
                {
                    // Cutout foliage/flower cards keep Point filter + Clamp + Mip coverage preservation
                    ti.mipmapEnabled = true;
                    ti.mipMapsPreserveCoverage = true;
                    ti.wrapMode = TextureWrapMode.Clamp;
                }
                return;
            }

            // 4. OT2 ground decals: Clamp + soft bilinear filtering + Uncompressed alpha transparency
            if (path.StartsWith("Assets/Resources/EchoDecals/", StringComparison.OrdinalIgnoreCase))
            {
                ti.textureType = TextureImporterType.Default;
                ti.alphaIsTransparency = true;
                ti.mipmapEnabled = true;
                ti.filterMode = FilterMode.Bilinear;
                ti.anisoLevel = 4;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.textureCompression = TextureImporterCompression.Uncompressed;
                ti.isReadable = false;
                return;
            }

            // 5. Pixel-art Mobs & UI Icons: crisp Point filtering, no mipmaps, uncompressed
            if (path.StartsWith("Assets/Resources/Mobs/", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("Assets/Resources/Icons/", StringComparison.OrdinalIgnoreCase))
            {
                ti.mipmapEnabled = false;
                ti.filterMode = FilterMode.Point;
                ti.textureCompression = TextureImporterCompression.Uncompressed;
                ti.npotScale = TextureImporterNPOTScale.None;
            }
        }
    }
}
