using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo
{
    /// <summary>Gives the river somewhere to go (handbook §465). The ribbon built in the editor is two edges and nothing else, so the shader could not
    /// know which way the water runs or how fast. This rebuilds it with several columns across and stores, per vertex, the flow direction (tangent),
    /// the depth of the bed and a speed worked out from that depth: the same water squeezing through a shallow or narrow stretch runs faster,
    /// and it slows to almost nothing against the banks. Uses true world-space positions (after EchoTerraceScene's 1.75x valley expansion) so UVs
    /// are 100% isotropic world metres across both River and Creek. `-noriverflow` keeps the old ribbon.</summary>
    public class EchoRiverFlow : MonoBehaviour
    {
        const int Columns = 14;
        const float MeanSpeed = 0.85f, MinSpeed = 0.08f, MaxSpeed = 2.4f;

        public static void Boot()
        {
            Shader.SetGlobalTexture("_EchoRippleTex", Resources.Load<Texture2D>("EchoWater/ripple"));
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked()) return;
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-noriverflow") >= 0) return;
            new GameObject("EchoRiverFlow").AddComponent<EchoRiverFlow>();
        }

        public static void RebuildAllSceneRivers()
        {
            Shader.SetGlobalTexture("_EchoRippleTex", Resources.Load<Texture2D>("EchoWater/ripple"));
            foreach (var mf in FindObjectsByType<MeshFilter>(FindObjectsSortMode.None))
            {
                var r = mf.GetComponent<MeshRenderer>();
                if (!r || !r.sharedMaterial || !r.sharedMaterial.shader || r.sharedMaterial.shader.name != "Echo/River") continue;
                if (r.sharedMaterial.HasProperty("_WaterMode") && r.sharedMaterial.GetFloat("_WaterMode") > 0.5f) continue;
                var mesh = mf.sharedMesh;
                if (mesh && mesh.isReadable && mesh.vertexCount >= 4 && !mesh.name.Contains("(flow)"))
                    mf.sharedMesh = Rebuild(mesh, mf.transform);
            }
        }

        IEnumerator Start()
        {
            yield return new WaitForSeconds(1f);   // after EchoTerraceScene (1.75x scale) and EchoRelief have settled the terrain
            RebuildAllSceneRivers();
            Destroy(gameObject);
        }

        static Mesh Rebuild(Mesh src, Transform tr)
        {
            var edge = src.vertices;
            int rows = edge.Length / 2, cols = Columns + 1, count = rows * cols;
            var depth = new float[count];
            var pos = new Vector3[count];
            var uv = new Vector2[count];
            var uv2 = new Vector2[count];
            var tangent = new Vector4[count];
            var normal = new Vector3[count];
            var flowAt = new float[rows];

            var worldCenter = new Vector3[rows];
            var worldCross = new Vector3[rows];
            var worldWidths = new float[rows];
            var worldAlongs = new float[rows];
            float cumulativeWorldAlong = 0f;

            for (int k = 0; k < rows; k++)
            {
                Vector3 a = edge[k * 2], b = edge[k * 2 + 1];
                Vector3 wa = tr.TransformPoint(a), wb = tr.TransformPoint(b);
                worldCenter[k] = (wa + wb) * 0.5f;
                worldCross[k] = wb - wa;
                worldWidths[k] = Vector3.Distance(wa, wb);
                if (k > 0)
                {
                    Vector3 step = worldCenter[k] - worldCenter[k - 1];
                    step.y = 0f;
                    cumulativeWorldAlong += step.magnitude;
                }
                worldAlongs[k] = cumulativeWorldAlong;
            }

            for (int k = 0; k < rows; k++)
            {
                Vector3 a = edge[k * 2], b = edge[k * 2 + 1];
                float worldWidth = worldWidths[k];
                float worldAlong = worldAlongs[k];
                float sum = 0f;
                for (int j = 0; j < cols; j++)
                {
                    int i = k * cols + j;
                    float frac = j / (float)Columns;
                    pos[i] = Vector3.Lerp(a, b, frac);
                    Vector3 w = tr.TransformPoint(pos[i]);
                    depth[i] = EchoTerrain.WaterY - EchoTerrain.Ground(w.x, w.z);
                    // Manning: discharge per unit width grows with depth^(5/3), integrated across true world width in metres
                    sum += Mathf.Pow(Mathf.Max(depth[i], 0f), 5f / 3f) * worldWidth / Columns;
                    uv[i] = new Vector2(worldWidth * frac, worldAlong);
                    normal[i] = Vector3.up;
                }
                flowAt[k] = sum;
            }

            // Discharge has to be the same at every section; the mean conveyance sets its size. Smoothed along the stream, so speed never steps.
            float mean = 0f;
            for (int k = 0; k < rows; k++) mean += flowAt[k] / rows;
            var smooth = new float[rows];
            for (int k = 0; k < rows; k++)
            {
                float s = 0f; int n = 0;
                for (int q = Mathf.Max(0, k - 5); q <= Mathf.Min(rows - 1, k + 5); q++) { s += Mathf.Max(flowAt[q], mean * 0.1f); n++; }
                smooth[k] = s / n;
            }

            for (int k = 0; k < rows; k++)
            {
                Vector3 wPrev = worldCenter[Mathf.Max(0, k - 2)];
                Vector3 wNext = worldCenter[Mathf.Min(rows - 1, k + 2)];
                Vector3 worldDir = wNext - wPrev;
                worldDir.y = 0f;
                if (worldDir.sqrMagnitude > 1e-8f) worldDir.Normalize();
                else worldDir = Vector3.back;

                Vector3 wCross = worldCross[k];
                wCross.y = 0f;
                float side = Vector3.Dot(Vector3.Cross(Vector3.up, worldDir), wCross) >= 0f ? 1f : -1f;

                // Convert worldDir to normalized object-space vector so TransformObjectToWorldDir(a.tan.xyz) in Echo/River
                // recovers exact worldDir under any uniform or non-uniform transform scale/rotation.
                Vector3 localDir = tr.InverseTransformVector(worldDir);
                localDir.y = 0f;
                if (localDir.sqrMagnitude > 1e-8f) localDir.Normalize();
                else localDir = worldDir;

                for (int j = 0; j < cols; j++)
                {
                    int i = k * cols + j;
                    float d = Mathf.Max(depth[i], 0f);
                    float speed = Mathf.Clamp(MeanSpeed * mean / smooth[k] * Mathf.Pow(d, 2f / 3f), MinSpeed, MaxSpeed);
                    uv2[i] = new Vector2(speed, depth[i]);
                    tangent[i] = new Vector4(localDir.x, 0f, localDir.z, side);
                }
            }

            var tris = new int[(rows - 1) * Columns * 6];
            int t = 0;
            for (int k = 0; k < rows - 1; k++)
                for (int j = 0; j < Columns; j++)
                {
                    int i = k * cols + j;
                    tris[t++] = i; tris[t++] = i + cols; tris[t++] = i + 1;
                    tris[t++] = i + 1; tris[t++] = i + cols; tris[t++] = i + cols + 1;
                }

            var mesh = new Mesh { name = src.name + " (flow)", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(new List<Vector3>(pos));
            mesh.SetUVs(0, new List<Vector2>(uv));
            mesh.SetUVs(1, new List<Vector2>(uv2));
            mesh.SetNormals(new List<Vector3>(normal));
            mesh.SetTangents(new List<Vector4>(tangent));
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
