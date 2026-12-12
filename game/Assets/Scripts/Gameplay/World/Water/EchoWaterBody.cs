using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EchoDemo.Water
{
    /// <summary>
    /// Self-contained, drop-in water surface component powered by Echo/River.
    /// Supports procedural spline river strips, rectangular lakes/ponds, or custom prebuilt meshes.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class EchoWaterBody : MonoBehaviour
    {
        public enum WaterShapeMode
        {
            RiverStrip = 0,
            LakeRect = 1,
            CustomMesh = 2
        }

        [Header("Appearance")]
        public EchoWaterTheme theme;
        [Tooltip("Optional shared material. When null, a material is created from Theme + Echo/River.")]
        public Material materialOverride;
        public bool receiveShadows = true;

        [Header("Shape")]
        public WaterShapeMode shapeMode = WaterShapeMode.RiverStrip;

        [Header("River Strip Settings")]
        public List<Vector3> controlPoints = new List<Vector3>
        {
            new Vector3(-6f, 0f, 0f),
            new Vector3(-2f, 0f, 1.2f),
            new Vector3(2f, 0f, -1.0f),
            new Vector3(6f, 0f, 0.4f)
        };
        [Min(0.2f)] public float width = 2.4f;
        [Range(2, 24)] public int columnsAcross = 10;
        [Range(1, 16)] public int subdivisionsPerSegment = 6;
        [Range(0.05f, 4f)] public float centerDepth = 0.85f;
        [Range(0.0f, 1f)] public float bankDepth = 0.04f;
        [Range(0.0f, 3f)] public float centerSpeed = 1.0f;
        [Range(0.0f, 1f)] public float bankSpeed = 0.14f;

        [Header("Lake Rect Settings")]
        public Vector2 lakeSize = new Vector2(12f, 12f);
        public Vector2Int lakeGrid = new Vector2Int(16, 16);
        public Vector2 lakeFlowDirection = new Vector2(1f, 0.25f);
        [Range(0f, 2f)] public float lakeFlowSpeed = 0.25f;
        [Range(0.05f, 4f)] public float lakeDepth = 0.9f;

        MeshFilter cachedFilter;
        MeshRenderer cachedRenderer;
        Mesh runtimeMesh;
        Material runtimeMaterial;

        void OnEnable()
        {
            CacheComponents();
            ApplyTheme();
            if (shapeMode != WaterShapeMode.CustomMesh)
                RebuildMesh();
        }

        void OnValidate()
        {
            CacheComponents();
            ApplyTheme();
            if (shapeMode != WaterShapeMode.CustomMesh)
                RebuildMesh();
        }

        void OnDestroy()
        {
            if (runtimeMesh != null)
            {
                if (Application.isPlaying) Destroy(runtimeMesh);
                else DestroyImmediate(runtimeMesh);
            }
            if (runtimeMaterial != null)
            {
                if (Application.isPlaying) Destroy(runtimeMaterial);
                else DestroyImmediate(runtimeMaterial);
            }
        }

        void CacheComponents()
        {
            if (!cachedFilter) cachedFilter = GetComponent<MeshFilter>();
            if (!cachedRenderer) cachedRenderer = GetComponent<MeshRenderer>();
        }

        [ContextMenu("Apply Water Theme")]
        public void ApplyTheme()
        {
            CacheComponents();
            if (cachedRenderer == null) return;

            cachedRenderer.shadowCastingMode = ShadowCastingMode.Off;
            cachedRenderer.receiveShadows = receiveShadows;

            if (theme != null)
                theme.EnsureGlobalRippleTexture();
            else if (Shader.GetGlobalTexture("_EchoRippleTex") == null)
            {
                var tex = Resources.Load<Texture2D>("EchoWater/ripple");
                if (tex != null) Shader.SetGlobalTexture("_EchoRippleTex", tex);
            }

            if (materialOverride != null)
            {
                if (theme != null) theme.ApplyTo(materialOverride);
                cachedRenderer.sharedMaterial = materialOverride;
                return;
            }

            if (runtimeMaterial == null)
            {
                if (theme != null)
                {
                    runtimeMaterial = theme.CreateMaterial($"{gameObject.name}_WaterMat");
                }
                else
                {
                    var sh = Shader.Find("Echo/River") ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                    runtimeMaterial = new Material(sh) { name = $"{gameObject.name}_WaterMat" };
                }
                runtimeMaterial.hideFlags = HideFlags.DontSave;
            }
            else if (theme != null)
            {
                theme.ApplyTo(runtimeMaterial);
            }

            cachedRenderer.sharedMaterial = runtimeMaterial;
        }

        [ContextMenu("Rebuild Water Mesh")]
        public void RebuildMesh()
        {
            CacheComponents();
            if (cachedFilter == null || shapeMode == WaterShapeMode.CustomMesh) return;

            if (runtimeMesh == null)
            {
                runtimeMesh = new Mesh { name = $"{gameObject.name}_WaterMesh" };
                runtimeMesh.hideFlags = HideFlags.DontSave;
            }
            else
            {
                runtimeMesh.Clear();
            }

            if (shapeMode == WaterShapeMode.RiverStrip)
                BuildRiverStrip(runtimeMesh);
            else
                BuildLakeRect(runtimeMesh);

            cachedFilter.sharedMesh = runtimeMesh;
        }

        void BuildRiverStrip(Mesh mesh)
        {
            if (controlPoints == null || controlPoints.Count < 2) return;

            var spine = SampleCatmullRom(controlPoints, Mathf.Max(1, subdivisionsPerSegment));
            int rows = spine.Count;
            int cols = Mathf.Max(2, columnsAcross) + 1;
            int vertCount = rows * cols;

            var verts = new Vector3[vertCount];
            var normals = new Vector3[vertCount];
            var tangents = new Vector4[vertCount];
            var uv0 = new Vector2[vertCount];
            var uv2 = new Vector2[vertCount];
            var tris = new List<int>((rows - 1) * (cols - 1) * 6);

            float halfW = Mathf.Max(0.1f, width * 0.5f);
            float along = 0f;

            for (int r = 0; r < rows; r++)
            {
                Vector3 prev = spine[Mathf.Max(0, r - 1)];
                Vector3 curr = spine[r];
                Vector3 next = spine[Mathf.Min(rows - 1, r + 1)];

                if (r > 0)
                    along += Vector3.Distance(spine[r - 1], curr);

                Vector3 fwd = next - prev;
                fwd.y = 0f;
                if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.forward;
                fwd.Normalize();

                Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
                Vector3 leftPos = curr - right * halfW;
                Vector3 rightPos = curr + right * halfW;

                for (int c = 0; c < cols; c++)
                {
                    int idx = r * cols + c;
                    float frac = c / (float)(cols - 1);
                    float edgeT = 1f - Mathf.Abs(frac * 2f - 1f); // 0 at banks, 1 at center
                    float smoothEdge = edgeT * edgeT * (3f - 2f * edgeT);

                    verts[idx] = Vector3.Lerp(leftPos, rightPos, frac);
                    normals[idx] = Vector3.up;
                    tangents[idx] = new Vector4(fwd.x, fwd.y, fwd.z, 1f);
                    uv0[idx] = new Vector2(along, (frac - 0.5f) * width);
                    uv2[idx] = new Vector2(
                        Mathf.Lerp(bankDepth, centerDepth, smoothEdge),
                        Mathf.Lerp(bankSpeed, centerSpeed, smoothEdge));
                }
            }

            for (int r = 0; r < rows - 1; r++)
            {
                for (int c = 0; c < cols - 1; c++)
                {
                    int i00 = r * cols + c;
                    int i10 = i00 + 1;
                    int i01 = i00 + cols;
                    int i11 = i01 + 1;

                    tris.Add(i00); tris.Add(i01); tris.Add(i10);
                    tris.Add(i10); tris.Add(i01); tris.Add(i11);
                }
            }

            mesh.vertices = verts;
            mesh.normals = normals;
            mesh.tangents = tangents;
            mesh.uv = uv0;
            mesh.uv3 = uv2; // TEXCOORD2 in Unity ShaderLab = mesh.uv3
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
        }

        void BuildLakeRect(Mesh mesh)
        {
            int nx = Mathf.Clamp(lakeGrid.x, 2, 128) + 1;
            int nz = Mathf.Clamp(lakeGrid.y, 2, 128) + 1;
            int vertCount = nx * nz;

            var verts = new Vector3[vertCount];
            var normals = new Vector3[vertCount];
            var tangents = new Vector4[vertCount];
            var uv0 = new Vector2[vertCount];
            var uv2 = new Vector2[vertCount];
            var tris = new List<int>((nx - 1) * (nz - 1) * 6);

            Vector2 dir = lakeFlowDirection.sqrMagnitude > 1e-5f ? lakeFlowDirection.normalized : Vector2.right;
            Vector4 flowTan = new Vector4(dir.x, 0f, dir.y, 1f);

            float sx = Mathf.Max(0.5f, lakeSize.x);
            float sz = Mathf.Max(0.5f, lakeSize.y);

            for (int iz = 0; iz < nz; iz++)
            {
                float tz = iz / (float)(nz - 1);
                float edgeZ = Mathf.Min(tz, 1f - tz) * 2f;
                for (int ix = 0; ix < nx; ix++)
                {
                    float tx = ix / (float)(nx - 1);
                    float edgeX = Mathf.Min(tx, 1f - tx) * 2f;
                    float edge = Mathf.Clamp01(Mathf.Min(edgeX, edgeZ));
                    float smooth = edge * edge * (3f - 2f * edge);

                    int idx = iz * nx + ix;
                    float px = (tx - 0.5f) * sx;
                    float pz = (tz - 0.5f) * sz;

                    verts[idx] = new Vector3(px, 0f, pz);
                    normals[idx] = Vector3.up;
                    tangents[idx] = flowTan;
                    uv0[idx] = new Vector2(px, pz);
                    uv2[idx] = new Vector2(Mathf.Lerp(0.05f, lakeDepth, smooth), Mathf.Lerp(0.04f, lakeFlowSpeed, smooth));
                }
            }

            for (int iz = 0; iz < nz - 1; iz++)
            {
                for (int ix = 0; ix < nx - 1; ix++)
                {
                    int i00 = iz * nx + ix;
                    int i10 = i00 + 1;
                    int i01 = i00 + nx;
                    int i11 = i01 + 1;

                    tris.Add(i00); tris.Add(i01); tris.Add(i10);
                    tris.Add(i10); tris.Add(i01); tris.Add(i11);
                }
            }

            mesh.vertices = verts;
            mesh.normals = normals;
            mesh.tangents = tangents;
            mesh.uv = uv0;
            mesh.uv3 = uv2;
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
        }

        static List<Vector3> SampleCatmullRom(List<Vector3> pts, int subdiv)
        {
            var result = new List<Vector3>((pts.Count - 1) * subdiv + 1);
            for (int i = 0; i < pts.Count - 1; i++)
            {
                Vector3 p0 = pts[Mathf.Max(0, i - 1)];
                Vector3 p1 = pts[i];
                Vector3 p2 = pts[i + 1];
                Vector3 p3 = pts[Mathf.Min(pts.Count - 1, i + 2)];

                int steps = i == pts.Count - 2 ? subdiv + 1 : subdiv;
                for (int s = 0; s < steps; s++)
                {
                    float t = s / (float)subdiv;
                    result.Add(CatmullRom(p0, p1, p2, p3, t));
                }
            }
            return result;
        }

        static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float t2 = t * t;
            float t3 = t2 * t;
            return 0.5f * (
                (2f * p1) +
                (-p0 + p2) * t +
                (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                (-p0 + 3f * p1 - 3f * p2 + p3) * t3
            );
        }
    }
}
