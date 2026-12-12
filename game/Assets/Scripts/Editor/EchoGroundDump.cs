using System.Text;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>Debug aid: while the game is playing in the editor, Echo > Debug > Dump Ground writes what the ground is made of to the console
    /// (terrains, their layers, and every renderer that uses a ground shader), so a wrong-looking floor can be diagnosed without a player build.</summary>
    public static class EchoGroundDump
    {
        [MenuItem("Echo/Legacy/Debug/Dump Ground")]
        public static void Dump()
        {
            var sb = new StringBuilder("[GroundDump]\n");
            sb.AppendLine("EchoTerrain.Active=" + EchoTerrain.Active);
            foreach (var t in Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None))
            {
                var d = t.terrainData;
                sb.AppendLine($"Terrain '{t.name}' active={t.gameObject.activeInHierarchy} enabled={t.enabled} data={(d ? d.name : "NULL")} material={(t.materialTemplate ? t.materialTemplate.name + " / " + t.materialTemplate.shader.name : "NULL")}");
                if (d) foreach (var l in d.terrainLayers) sb.AppendLine($"   layer '{(l ? l.name : "NULL")}' diffuse={(l && l.diffuseTexture ? l.diffuseTexture.name : "NULL")}");
            }
            foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                foreach (var m in r.sharedMaterials)
                {
                    if (!m || !m.shader) continue;
                    string sn = m.shader.name;
                    if (!sn.Contains("Ground") && !sn.Contains("Terrain")) continue;
                    sb.Append($"Renderer '{r.name}' bounds={r.bounds.size} mat='{m.name}' shader={sn} textures:");
                    foreach (var pn in m.GetTexturePropertyNames()) { var tx = m.GetTexture(pn); sb.Append($" {pn}={(tx ? tx.name : "NULL")}"); }
                    sb.AppendLine();
                }
            }
            var path = EchoShots.OutputPath("ground-dump", "ground_dump.txt");
            System.IO.File.WriteAllText(path, sb.ToString());
            Debug.Log("[GroundDump] written to " + path);
        }
    }
}
