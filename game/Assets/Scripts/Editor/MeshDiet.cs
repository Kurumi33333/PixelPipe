using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Mesh diet (handbook §562): writes a mesh asset's submeshes to an OBJ (one object per submesh), Blender decimates them
    /// (local/keep/diet/diet.py), and the result is written back into the SAME mesh asset, so the scene and its references stay untouched.
    /// Only positions, normals and uv0 are kept (all the meshes in question have nothing else).</summary>
    public static class MeshDiet
    {
        static readonly CultureInfo C = CultureInfo.InvariantCulture;

        public static string Export(string assetPath, string objPath)
        {
            var m = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath); if (!m) return "no mesh at " + assetPath;
            var v = m.vertices; var n = m.normals; var uv = m.uv; bool hn = n.Length == v.Length, hu = uv.Length == v.Length;
            var sb = new StringBuilder(v.Length * 40);
            for (int i = 0; i < v.Length; i++) sb.Append("v ").Append(v[i].x.ToString("R", C)).Append(' ').Append(v[i].y.ToString("R", C)).Append(' ').Append(v[i].z.ToString("R", C)).Append('\n');
            if (hu) for (int i = 0; i < uv.Length; i++) sb.Append("vt ").Append(uv[i].x.ToString("R", C)).Append(' ').Append(uv[i].y.ToString("R", C)).Append('\n');
            if (hn) for (int i = 0; i < n.Length; i++) sb.Append("vn ").Append(n[i].x.ToString("R", C)).Append(' ').Append(n[i].y.ToString("R", C)).Append(' ').Append(n[i].z.ToString("R", C)).Append('\n');
            for (int s = 0; s < m.subMeshCount; s++)
            {
                sb.Append("o s").Append(s).Append('\n');
                var t = m.GetTriangles(s);
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    sb.Append('f');
                    for (int k = 0; k < 3; k++) { int a = t[i + k] + 1; sb.Append(' ').Append(a); if (hu || hn) { sb.Append('/'); if (hu) sb.Append(a); if (hn) sb.Append('/').Append(a); } }
                    sb.Append('\n');
                }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(objPath)); File.WriteAllText(objPath, sb.ToString());
            return "exported " + m.name + " verts=" + v.Length + " subs=" + m.subMeshCount;
        }

        public static string Import(string assetPath, string objPath)
        {
            var old = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath); if (!old) return "no mesh at " + assetPath;
            var pos = new List<Vector3>(); var tex = new List<Vector2>(); var nor = new List<Vector3>();
            var subs = new SortedDictionary<int, List<int>>(); var map = new Dictionary<long, int>();
            var vp = new List<Vector3>(); var vu = new List<Vector2>(); var vn = new List<Vector3>();
            List<int> cur = null; int before = 0;
            foreach (var line in File.ReadLines(objPath))
            {
                if (line.Length < 2) continue;
                if (line[0] == 'v' && line[1] == ' ') { var p = line.Split(' '); pos.Add(new Vector3(F(p[1]), F(p[2]), F(p[3]))); }
                else if (line[0] == 'v' && line[1] == 't') { var p = line.Split(' '); tex.Add(new Vector2(F(p[1]), F(p[2]))); }
                else if (line[0] == 'v' && line[1] == 'n') { var p = line.Split(' '); nor.Add(new Vector3(F(p[1]), F(p[2]), F(p[3]))); }
                else if (line[0] == 'o')
                {
                    var nm = line.Substring(2).Trim(); int i = 0; while (i < nm.Length && !char.IsDigit(nm[i])) i++; int j = i; while (j < nm.Length && char.IsDigit(nm[j])) j++;
                    int id = int.Parse(nm.Substring(i, j - i)); if (!subs.TryGetValue(id, out cur)) subs[id] = cur = new List<int>();
                }
                else if (line[0] == 'f' && cur != null)
                {
                    var p = line.Split(' '); var idx = new List<int>();
                    for (int k = 1; k < p.Length; k++)
                    {
                        if (p[k].Length == 0) continue; var q = p[k].Split('/');
                        int a = int.Parse(q[0]) - 1, b = q.Length > 1 && q[1].Length > 0 ? int.Parse(q[1]) - 1 : -1, c = q.Length > 2 && q[2].Length > 0 ? int.Parse(q[2]) - 1 : -1;
                        long key = ((long)a * 4000003L + (b + 1)) * 4000003L + (c + 1); int vi;
                        if (!map.TryGetValue(key, out vi)) { vi = vp.Count; map[key] = vi; vp.Add(pos[a]); vu.Add(b >= 0 ? tex[b] : Vector2.zero); vn.Add(c >= 0 ? nor[c] : Vector3.up); }
                        idx.Add(vi);
                    }
                    for (int k = 1; k + 1 < idx.Count; k++) { cur.Add(idx[0]); cur.Add(idx[k]); cur.Add(idx[k + 1]); }
                }
            }
            for (int s = 0; s < old.subMeshCount; s++) before += (int)(old.GetIndexCount(s) / 3);
            var nm2 = new Mesh { name = old.name };
            if (vp.Count > 65535) nm2.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            nm2.SetVertices(vp); nm2.SetNormals(vn); nm2.SetUVs(0, vu);
            nm2.subMeshCount = old.subMeshCount; int after = 0;
            for (int s = 0; s < old.subMeshCount; s++) { List<int> l; subs.TryGetValue(s, out l); var arr = l != null ? l.ToArray() : new int[0]; nm2.SetTriangles(arr, s, false); after += arr.Length / 3; }
            nm2.RecalculateBounds(); nm2.RecalculateTangents();
            EditorUtility.CopySerialized(nm2, old); EditorUtility.SetDirty(old); AssetDatabase.SaveAssetIfDirty(old);
            return old.name + ": " + before + " -> " + after + " tris, verts " + vp.Count;
        }

        static float F(string s) { return float.Parse(s, C); }
    }
}
