using System;
using System.IO;
using UnityEngine;

namespace PixelPipe.Editor
{
    /// <summary>Mirror of the exporter's &lt;clip&gt;.pixelpipe.json (see spikes/04-unity/export_unity.py).</summary>
    [Serializable]
    public class PixelPipeManifest
    {
        public int pixelpipe_version;
        public string character;
        public string clip;
        public string texture;
        public int[] cell;
        public int ppu;
        public float[] pivot;
        public bool loop;
        public string source;
        public Frame[] frames;

        [Serializable]
        public class Frame
        {
            public string name;
            public int[] rect; // x, y, w, h with a bottom-left origin
            public int duration_ms;
        }

        public const string Suffix = ".pixelpipe.json";

        public static string ManifestPathFor(string texturePath) =>
            Path.Combine(Path.GetDirectoryName(texturePath) ?? "", Path.GetFileNameWithoutExtension(texturePath) + Suffix)
                .Replace('\\', '/');

        public static PixelPipeManifest TryLoadFor(string texturePath)
        {
            var path = ManifestPathFor(texturePath);
            if (!File.Exists(path)) return null;
            var m = JsonUtility.FromJson<PixelPipeManifest>(File.ReadAllText(path));
            return m != null && m.frames != null && m.frames.Length > 0 ? m : null;
        }
    }
}
