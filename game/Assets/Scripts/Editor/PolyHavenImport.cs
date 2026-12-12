using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    sealed class PolyHavenImport : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            var normalizedPath = assetPath.Replace('\\', '/');
            if (normalizedPath.IndexOf("/PolyHaven/", StringComparison.OrdinalIgnoreCase) < 0) return;

            var importer = (TextureImporter)assetImporter;
            var fileName = Path.GetFileNameWithoutExtension(normalizedPath);
            if (fileName.EndsWith("_nor", StringComparison.OrdinalIgnoreCase))
                importer.textureType = TextureImporterType.NormalMap;
            if (fileName.EndsWith("_rough", StringComparison.OrdinalIgnoreCase))
                importer.sRGBTexture = false;

            if (Path.GetExtension(normalizedPath).Equals(".hdr", StringComparison.OrdinalIgnoreCase))
            {
                importer.textureShape = TextureImporterShape.TextureCube;
                importer.generateCubemap = TextureImporterGenerateCubemap.Cylindrical;
            }
        }
    }
}
