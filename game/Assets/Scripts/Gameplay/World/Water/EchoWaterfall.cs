using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EchoDemo.Water
{
    /// <summary>
    /// Reusable scrolling waterfall curtain component using Echo/River (_WaterMode = 1).
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class EchoWaterfall : MonoBehaviour
    {
        [Header("Appearance")]
        public EchoWaterTheme theme;
        public Color tintColor = new Color(0.55f, 0.78f, 0.86f, 1f);
        public Color crestColor = new Color(0.92f, 0.97f, 1f, 1f);
        [Range(0.2f, 6f)] public float scrollSpeed = 1.8f;
        [Range(0.1f, 1f)] public float curtainAlpha = 0.82f;

        [Header("Geometry")]
        [Min(0.2f)] public float width = 2.0f;
        [Min(0.5f)] public float height = 4.0f;
        [Range(0f, 1.5f)] public float forwardArc = 0.45f;
        [Range(2, 16)] public int verticalSegments = 8;

        MeshFilter cachedFilter;
        MeshRenderer cachedRenderer;
        Mesh runtimeMesh;
        Material runtimeMaterial;

        void OnEnable()
        {
            Rebuild();
        }

        void OnValidate()
        {
            Rebuild();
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

        [ContextMenu("Rebuild Waterfall")]
        public void Rebuild()
        {
            if (!cachedFilter) cachedFilter = GetComponent<MeshFilter>();
            if (!cachedRenderer) cachedRenderer = GetComponent<MeshRenderer>();
            if (!cachedFilter || !cachedRenderer) return;

            if (theme != null) theme.EnsureGlobalRippleTexture();
            else if (Shader.GetGlobalTexture("_EchoRippleTex") == null)
            {
                var tex = Resources.Load<Texture2D>("EchoWater/ripple");
                if (tex != null) Shader.SetGlobalTexture("_EchoRippleTex", tex);
            }

            if (runtimeMaterial == null)
            {
                var sh = Shader.Find("Echo/River") ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                runtimeMaterial = new Material(sh) { name = $"{gameObject.name}_WaterfallMat", hideFlags = HideFlags.DontSave };
            }

            if (theme != null) theme.ApplyTo(runtimeMaterial);
            if (runtimeMaterial.HasProperty("_WaterMode")) runtimeMaterial.SetFloat("_WaterMode", 1f);
            if (runtimeMaterial.HasProperty("_TintColor")) runtimeMaterial.SetColor("_TintColor", tintColor);
            if (runtimeMaterial.HasProperty("_CrestColor")) runtimeMaterial.SetColor("_CrestColor", crestColor);
            if (runtimeMaterial.HasProperty("_ScrollSpeed")) runtimeMaterial.SetFloat("_ScrollSpeed", scrollSpeed);
            if (runtimeMaterial.HasProperty("_CurtainAlpha")) runtimeMaterial.SetFloat("_CurtainAlpha", curtainAlpha);

            cachedRenderer.shadowCastingMode = ShadowCastingMode.Off;
            cachedRenderer.receiveShadows = false;
            cachedRenderer.sharedMaterial = runtimeMaterial;

            if (runtimeMesh == null)
            {
                runtimeMesh = new Mesh { name = $"{gameObject.name}_WaterfallMesh", hideFlags = HideFlags.DontSave };
            }
            else
            {
                runtimeMesh.Clear();
            }

            int rows = Mathf.Max(2, verticalSegments) + 1;
            int cols = 5;
            var verts = new Vector3[rows * cols];
            var uv = new Vector2[rows * cols];
            var tris = new List<int>((rows - 1) * (cols - 1) * 6);

            for (int r = 0; r < rows; r++)
            {
                float v = r / (float)(rows - 1); // 0 top, 1 bottom
                float y = -v * height;
                float z = Mathf.Sin(v * Mathf.PI * 0.5f) * forwardArc;
                for (int c = 0; c < cols; c++)
                {
                    float u = c / (float)(cols - 1);
                    float x = (u - 0.5f) * width;
                    int idx = r * cols + c;
                    verts[idx] = new Vector3(x, y, z);
                    uv[idx] = new Vector2(u, v);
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
                    tris.Add(i00); tris.Add(i10); tris.Add(i01);
                    tris.Add(i10); tris.Add(i11); tris.Add(i01);
                }
            }

            runtimeMesh.vertices = verts;
            runtimeMesh.uv = uv;
            runtimeMesh.SetTriangles(tris, 0);
            runtimeMesh.RecalculateNormals();
            runtimeMesh.RecalculateBounds();
            cachedFilter.sharedMesh = runtimeMesh;
        }
    }
}
