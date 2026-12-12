using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace EchoDemo
{
    /// <summary>§435 + Direction 3: HD-2D crystal water, pixel-stepped foam rings, 2-tier falling veils, ballistic spouts,
    /// and sunlit HDR pixel-diamond water droplets for the Central Plaza Fountain (06_公共魔法水泉).
    /// Anchors dynamically to 06_公共魔法水泉 after EchoTerraceScene snaps the plaza. `-nofountainwater` or `-nolook2` switches it off.</summary>
    public sealed class EchoFountainWater : MonoBehaviour
    {
        // Ballistic spouts: (startRadius, startY, landRadius, landY, count, width, kick)
        static readonly float[][] JetsUpperSpec =
        {
            new[] { 0.06f, 4.20f, 0.39f, 3.60f, 7f, 0.048f, 0.78f },
        };
        static readonly float[][] JetsMidSpec =
        {
            new[] { 0.96f, 2.56f, 1.50f, 1.32f, 8f, 0.044f, 0.55f },
        };

        const float BasinY = 1.30f, BasinR = 2.03f;

        [SerializeField] bool isBaked;
        readonly List<ParticleSystem> systems = new List<ParticleSystem>();
        readonly List<float> baseAlphas = new List<float>();
        Texture2D auxTex, dropTex;
        float nextSync;

        public static void Boot()
        {
            if (SceneManager.GetActiveScene().name == "FxLab") return;
            var a = System.Environment.GetCommandLineArgs();
            if (System.Array.IndexOf(a, "-nofountainwater") >= 0 || System.Array.IndexOf(a, "-nolook2") >= 0) return;
            if (EchoValleySceneManifest.IsAnyLoadedValleyBaked() || FindFirstObjectByType<EchoFountainWater>()) return;
            new GameObject("EchoFountainBuilder").AddComponent<Builder>();
        }

#if UNITY_EDITOR
        public static void BakeInEditor(Transform worldGenRoot)
        {
            Transform fountainTr = FindFountain();
            if (!fountainTr && !EchoTerrain.Active) return;
            var fw = BuildFountain(fountainTr, worldGenRoot, baked: true);
            if (fw) fw.isBaked = true;
        }
#endif

        sealed class Builder : MonoBehaviour
        {
            IEnumerator Start()
            {
                yield return new WaitForSeconds(0.25f);
                if (SceneManager.GetActiveScene().name == "FxLab") { Destroy(gameObject); yield break; }

                Transform fountainTr = FindFountain();
                if (!fountainTr && !EchoTerrain.Active) { Destroy(gameObject); yield break; }

                BuildFountain(fountainTr, null, baked: false);
                Destroy(gameObject);
            }
        }

        void OnEnable()
        {
            if (systems.Count == 0)
            {
                BindChildDroplet("DropletsBasin", 0.88f);
                BindChildDroplet("DropletsMid", 0.84f);
                BindChildDroplet("DropletsCrown", 0.82f);
            }
        }

        void BindChildDroplet(string childName, float alpha)
        {
            var t = transform.Find(childName);
            if (!t) return;
            var ps = t.GetComponent<ParticleSystem>();
            if (ps) RegisterDroplets(ps, alpha);
        }

        public void RegisterResources(Texture2D aux, Texture2D drop)
        {
            auxTex = aux;
            dropTex = drop;
        }

        public void RegisterDroplets(ParticleSystem ps, float baseAlpha)
        {
            if (!ps || systems.Contains(ps)) return;
            systems.Add(ps);
            baseAlphas.Add(baseAlpha);
        }

        void Update()
        {
            if (!Application.isPlaying) return;
            if (Time.time < nextSync || systems.Count == 0) return;
            nextSync = Time.time + 0.3f;

            Light sun = RenderSettings.sun;
            float sunFactor = 1f;
            Color tint = new Color(0.92f, 0.98f, 1.0f, 1f);
            if (sun)
            {
                sunFactor = Mathf.Clamp01(sun.intensity / 2.2f);
                Color sc = sun.color;
                tint = Color.Lerp(new Color(0.62f, 0.76f, 0.88f, 1f),
                                  new Color(Mathf.Lerp(0.88f, sc.r, 0.35f), Mathf.Lerp(0.96f, sc.g, 0.30f), Mathf.Lerp(1.0f, sc.b, 0.25f), 1f),
                                  sunFactor);
            }

            float bright = Mathf.Lerp(0.32f, 1.0f, sunFactor);
            for (int i = 0; i < systems.Count; i++)
            {
                var ps = systems[i];
                if (!ps) continue;
                var main = ps.main;
                main.startColor = new Color(tint.r * bright, tint.g * bright, tint.b * bright, baseAlphas[i] * Mathf.Lerp(0.55f, 1.0f, sunFactor));
            }
        }

        void OnDestroy()
        {
            if (isBaked) return;
            if (auxTex) EchoWorldState.SafeDestroy(auxTex);
            if (dropTex) EchoWorldState.SafeDestroy(dropTex);
        }

        static Transform FindFountain()
        {
            foreach (var tr in Object.FindObjectsByType<Transform>(FindObjectsSortMode.None))
            {
                if (tr && tr.name.StartsWith("06_公共魔法水泉"))
                    return tr;
            }
            return null;
        }

        static EchoFountainWater BuildFountain(Transform fountainTr, Transform mountParent, bool baked)
        {
            Shader riverSh = Shader.Find("Echo/River");
            Shader fallbackJetSh = Resources.Load<Shader>("Fluid/EchoWaterJet");
            if (!riverSh && !fallbackJetSh) return null;

            var root = new GameObject("FountainWater");
            if (mountParent) root.transform.SetParent(mountParent, false);
            Vector3 anchor = fountainTr ? fountainTr.position : new Vector3(0f, EchoTerrain.Height(0f, 0f) - 0.04f, 0f);
            root.transform.position = anchor;
            root.layer = 8;

            var marker = root.AddComponent<EchoFountainWater>();
            marker.isBaked = baked;
            Texture2D auxTex = MakePixelWaterTex();
            Texture2D dropTex = MakePixelDropletTex();
            if (!baked) marker.RegisterResources(auxTex, dropTex);

            Color turqBody  = new Color(0.16f, 0.62f, 0.74f, 1f);
            Color turqLight = new Color(0.34f, 0.78f, 0.88f, 1f);
            Color foamWhite = new Color(0.96f, 0.99f, 1.00f, 1f);

            // 1. Crystal water discs inside upper bowl, middle bowl, and main lower basin (with pixel-stepped concentric foam rings)
            MakeLayer(root.transform, "BowlUpper", DiscMesh("FountainBowlUpper", 0.48f, 3.57f, 40, 1f),
                riverSh, fallbackJetSh, 2, 3014, auxTex, turqBody, foamWhite, 0.80f, 1.2f, 0.95f);
            MakeLayer(root.transform, "BowlMid", DiscMesh("FountainBowlMid", 1.02f, 2.55f, 52, 1f),
                riverSh, fallbackJetSh, 2, 3015, auxTex, turqBody, foamWhite, 0.82f, 1.2f, 1.05f);
            MakeLayer(root.transform, "Basin", DiscMesh("FountainBasin", BasinR, BasinY, 72, 1f),
                riverSh, fallbackJetSh, 2, 3016, auxTex, new Color(0.12f, 0.52f, 0.64f, 1f), foamWhite, 0.84f, 1.2f, 1.15f);

            // 2. Two-tier falling pixel-art water veils off the upper & middle carved stone lips
            MakeLayer(root.transform, "VeilTop", VeilMesh("FountainVeilTop", 0.54f, 3.59f, 2.57f, 0.75f, 44),
                riverSh, fallbackJetSh, 1, 3022, auxTex, turqLight, foamWhite, 0.74f, 2.45f, 1.15f);
            MakeLayer(root.transform, "Veil", VeilMesh("FountainVeilMain", 1.10f, 2.54f, 1.32f, 1.31f, 72),
                riverSh, fallbackJetSh, 1, 3024, auxTex, turqLight, foamWhite, 0.76f, 2.65f, 1.20f);

            // 3. Finial crown & middle-bowl ballistic water jets catching HDR sun glints
            MakeLayer(root.transform, "Jets", JetsMesh("FountainJetsUpper", JetsUpperSpec),
                riverSh, fallbackJetSh, 1, 3028, auxTex, new Color(0.46f, 0.84f, 0.94f, 1f), foamWhite, 0.82f, 2.3f, 1.25f);
            MakeLayer(root.transform, "JetsMid", JetsMesh("FountainJetsMid", JetsMidSpec),
                riverSh, fallbackJetSh, 1, 3028, auxTex, new Color(0.42f, 0.82f, 0.92f, 1f), foamWhite, 0.78f, 2.5f, 1.20f);

            // 4. Sunlit HDR pixel-diamond water droplets at finial, middle bowl rim, and main basin splash ring
            marker.RegisterDroplets(MakeHdrDroplets(root.transform, "DropletsBasin", anchor + new Vector3(0f, BasinY + 0.03f, 0f),
                dropTex, 86f, 1.18f, 0.48f, 1.32f, 0.88f), 0.88f);
            marker.RegisterDroplets(MakeHdrDroplets(root.transform, "DropletsMid", anchor + new Vector3(0f, 2.58f, 0f),
                dropTex, 38f, 0.85f, 0.38f, 0.75f, 0.84f), 0.84f);
            marker.RegisterDroplets(MakeHdrDroplets(root.transform, "DropletsCrown", anchor + new Vector3(0f, 4.18f, 0f),
                dropTex, 18f, 0.72f, 0.34f, 0.12f, 0.82f), 0.82f);
            return marker;
        }

        static void MakeLayer(Transform parent, string name, Mesh mesh, Shader riverSh, Shader fallbackSh,
            int waterMode, int queue, Texture2D auxTex, Color tint, Color crest, float alpha, float scrollSpeed, float glintBoost)
        {
            var go = new GameObject(name);
            go.layer = 8;
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;

            Material mat;
            if (riverSh)
            {
                mat = new Material(riverSh) { name = "Fountain_" + name, renderQueue = queue };
                mat.SetFloat("_WaterMode", waterMode);
                mat.SetTexture("_AuxTex", auxTex);
                mat.SetColor("_TintColor", tint);
                mat.SetColor("_CrestColor", crest);
                mat.SetFloat("_CurtainAlpha", alpha);
                mat.SetFloat("_ScrollSpeed", scrollSpeed);
                mat.SetFloat("_GlintBoost", glintBoost);
            }
            else
            {
                mat = new Material(fallbackSh) { name = "Fountain_" + name, renderQueue = queue };
                mat.SetFloat("_Mode", waterMode == 2 ? 1f : 2f);
                mat.SetFloat("_Alpha", alpha * 0.7f);
                mat.SetColor("_Tint", tint);
            }

            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = true;
        }

        static ParticleSystem MakeHdrDroplets(Transform parent, string name, Vector3 worldPos, Texture2D dropTex,
            float rate, float speed, float life, float circleRadius, float alpha)
        {
            Shader pixSh = Resources.Load<Shader>("Shaders/EchoPixelSprite");
            if (!pixSh) pixSh = Shader.Find("Sprites/Default");
            if (!pixSh) return null;

            var go = new GameObject(name);
            go.layer = 8;
            go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(worldPos, Quaternion.identity);

            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var m = ps.main;
            m.loop = true;
            m.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.62f, life);
            m.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.52f, speed);
            m.startSize = new ParticleSystem.MinMaxCurve(0.038f, 0.082f);
            m.startColor = new Color(0.92f, 0.98f, 1.0f, alpha);
            m.gravityModifier = 0.58f;
            m.simulationSpace = ParticleSystemSimulationSpace.World;
            m.maxParticles = Mathf.CeilToInt(rate * life * 1.4f);
            m.playOnAwake = true;

            var em = ps.emission;
            em.rateOverTime = rate;

            var sh = ps.shape;
            sh.enabled = true;
            sh.shapeType = ParticleSystemShapeType.Circle;
            sh.radius = circleRadius;
            sh.radiusThickness = 0.12f;
            sh.rotation = new Vector3(-90f, 0f, 0f);

            var sz = ps.sizeOverLifetime;
            sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.75f), new Keyframe(0.35f, 1.0f), new Keyframe(1f, 0.35f)));

            var cl = ps.colorOverLifetime;
            cl.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.82f, 0.96f, 1.0f), 1f) },
                new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0.85f, 0.55f), new GradientAlphaKey(0f, 1f) });
            cl.color = grad;

            var mat = new Material(pixSh) { name = "FountainHdrDroplet", renderQueue = 3036 };
            mat.SetTexture("_MainTex", dropTex);
            if (mat.HasProperty("_ZT")) mat.SetFloat("_ZT", (float)CompareFunction.LessEqual);
            if (mat.HasProperty("_Emit")) mat.SetFloat("_Emit", 2.30f);     // Lifts bright droplet core to ~1.95 HDR -> jewel Bloom sparkle!
            if (mat.HasProperty("_Knee")) mat.SetFloat("_Knee", 0.48f);
            if (mat.HasProperty("_Sat")) mat.SetFloat("_Sat", 0.65f);
            if (mat.HasProperty("_Tint")) mat.SetColor("_Tint", new Color(0.70f, 0.94f, 1.0f, 0.42f));
            if (mat.HasProperty("_Lit")) mat.SetFloat("_Lit", 0f);

            var pr = go.GetComponent<ParticleSystemRenderer>();
            pr.sharedMaterial = mat;
            pr.shadowCastingMode = ShadowCastingMode.Off;
            pr.receiveShadows = false;
            pr.renderMode = ParticleSystemRenderMode.Billboard;

            ps.Play();
            return ps;
        }

        // ---- procedural point-filtered pixel textures ----
        static Texture2D MakePixelWaterTex()
        {
            const int S = 64;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false)
            {
                name = "FountainPixelWater",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat
            };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    // Tileable vertical pixel strands + cellular foam bubbles + sparkle seed channel
                    float colHash = Hash(x, 17);
                    float colHash2 = Hash((x + 1) % S, 17);
                    float strand = Mathf.Max(colHash, colHash2 * 0.65f);
                    float segPhase = Mathf.Sin((y / (float)S * Mathf.PI * 2f) * (2f + Mathf.Floor(colHash * 3f)) + colHash * 6.28f);
                    float r = Mathf.Clamp01(strand * (0.62f + 0.38f * segPhase));

                    int bx = (x / 2) % (S / 2), by = (y / 3) % (S / 3);
                    float bead = Hash(bx * 31 + by * 7, 53);
                    float g = bead > 0.52f ? Mathf.Clamp01((bead - 0.45f) * 1.8f) : 0.12f;

                    float cell = 0.5f + 0.5f * Mathf.Sin(x / (float)S * Mathf.PI * 4f + Hash(x / 4, y / 4) * 3.1f) *
                                               Mathf.Cos(y / (float)S * Mathf.PI * 4f);
                    float sparkle = Hash(x * 13 + y * 29, 97);

                    px[y * S + x] = new Color32(
                        (byte)Mathf.RoundToInt(r * 255f),
                        (byte)Mathf.RoundToInt(g * 255f),
                        (byte)Mathf.RoundToInt(Mathf.Clamp01(cell) * 255f),
                        (byte)Mathf.RoundToInt(sparkle * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        static Texture2D MakePixelDropletTex()
        {
            const int S = 8;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false)
            {
                name = "FountainPixelDroplet",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float dx = Mathf.Abs(x - 3.5f), dy = Mathf.Abs(y - 3.5f);
                    float manhattan = dx + dy;
                    if (manhattan > 3.6f) { px[y * S + x] = new Color32(0, 0, 0, 0); continue; }
                    bool core = manhattan <= 1.2f;
                    bool mid = manhattan <= 2.4f;
                    Color c = core ? new Color(1.0f, 1.0f, 1.0f, 1.0f)
                            : mid  ? new Color(0.76f, 0.95f, 1.0f, 0.92f)
                                   : new Color(0.45f, 0.82f, 0.94f, 0.55f);
                    px[y * S + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        static float Hash(int a, int b)
        {
            unchecked
            {
                int n = a * 374761393 + b * 668265263;
                n = (n ^ (n >> 13)) * 1274126177;
                return ((n ^ (n >> 16)) & 0x7fffffff) / (float)0x7fffffff;
            }
        }

        // ---- meshes ----
        static Mesh JetsMesh(string meshName, float[][] specs)
        {
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var uv = new List<Vector2>();
            var uv2 = new List<Vector2>();
            var tan = new List<Vector4>();
            var tri = new List<int>();

            foreach (var j in specs)
            {
                int count = (int)j[4];
                for (int c = 0; c < count; c++)
                {
                    float ang = (c + (j[0] > 0.5f ? 0.5f : 0f)) / count * Mathf.PI * 2f;
                    var radial = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                    Arc(v, n, uv, uv2, tan, tri, radial, j[0], j[1], j[2], j[3], j[5], j[6], c);
                }
            }

            var m = new Mesh { name = meshName };
            m.SetVertices(v);
            m.SetNormals(n);
            m.SetUVs(0, uv);
            m.SetUVs(1, uv2);
            m.SetTangents(tan);
            m.SetTriangles(tri, 0);
            m.RecalculateBounds();
            return m;
        }

        static void Arc(List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<Vector2> uv2, List<Vector4> tan,
            List<int> tri, Vector3 radial, float r0, float y0, float r1, float y1, float width, float kick, int seed)
        {
            const int S = 18;
            float g = 2f * (kick + (y0 - y1));
            var pts = new Vector3[S + 1];
            var arcLen = new float[S + 1];
            for (int i = 0; i <= S; i++)
            {
                float t = i / (float)S;
                pts[i] = radial * Mathf.Lerp(r0, r1, t) + Vector3.up * (y0 + kick * t - 0.5f * g * t * t);
                arcLen[i] = i == 0 ? 0f : arcLen[i - 1] + Vector3.Distance(pts[i - 1], pts[i]);
            }

            var tangent = Vector3.Cross(Vector3.up, radial).normalized;
            for (int o = 0; o < 2; o++)
            {
                int b = v.Count;
                for (int i = 0; i <= S; i++)
                {
                    var d = ((i < S ? pts[i + 1] : pts[i]) - (i > 0 ? pts[i - 1] : pts[i])).normalized;
                    var w1 = Vector3.Cross(d, Vector3.Cross(tangent, d)).normalized;
                    var w = o == 0 ? tangent : w1;
                    var nm = (o == 0 ? w1 : tangent).normalized;
                    if (nm.y < 0f) nm = -nm;
                    float t = i / (float)S;
                    float half = width * 0.5f * (0.78f + 0.55f * t);

                    v.Add(pts[i] - w * half); n.Add(nm); uv.Add(new Vector2(seed, arcLen[i])); uv2.Add(new Vector2(2f, t)); tan.Add(new Vector4(0f, 0f, 1f, 1f));
                    v.Add(pts[i] + w * half); n.Add(nm); uv.Add(new Vector2(seed + 0.999f, arcLen[i])); uv2.Add(new Vector2(2f, t)); tan.Add(new Vector4(1f, 0f, 1f, 1f));
                }
                for (int i = 0; i < S; i++)
                {
                    int a = b + i * 2;
                    tri.Add(a); tri.Add(a + 2); tri.Add(a + 1);
                    tri.Add(a + 1); tri.Add(a + 2); tri.Add(a + 3);
                }
            }
        }

        static Mesh VeilMesh(string meshName, float rTop, float yTop, float yBottom, float rBottom, int seg)
        {
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var uv = new List<Vector2>();
            var uv2 = new List<Vector2>();
            var tan = new List<Vector4>();
            var tri = new List<int>();

            const int Rows = 10;
            float meanCirc = Mathf.PI * (rTop + rBottom);
            for (int i = 0; i <= seg; i++)
            {
                float uFrac = i / (float)seg;
                float a = uFrac * Mathf.PI * 2f;
                var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Vector3 prev = Vector3.zero;
                float cumLen = 0f;
                for (int k = 0; k <= Rows; k++)
                {
                    float t = k / (float)Rows;
                    // Parabolic gravity profile: shoots smoothly over the stone bowl lip, then steepens downward
                    float y = Mathf.Lerp(yTop, yBottom, 0.16f * t + 0.84f * t * t);
                    float rad = Mathf.Lerp(rTop, rBottom, t);
                    Vector3 p = d * rad + Vector3.up * y;
                    if (k > 0) cumLen += Vector3.Distance(prev, p);
                    prev = p;

                    Vector3 nrm = (d + Vector3.up * (0.45f * (1f - t))).normalized;
                    v.Add(p);
                    n.Add(nrm);
                    uv.Add(new Vector2(uFrac * meanCirc, cumLen));
                    uv2.Add(new Vector2(3f, t));  // 3 = seamless 360-degree fountain veil
                    tan.Add(new Vector4(0.5f, 0f, 1f, 1f));
                }
            }
            for (int i = 0; i < seg; i++)
            {
                for (int k = 0; k < Rows; k++)
                {
                    int a = i * (Rows + 1) + k, b = a + Rows + 1;
                    tri.Add(a); tri.Add(a + 1); tri.Add(b);
                    tri.Add(b); tri.Add(a + 1); tri.Add(b + 1);
                }
            }

            var m = new Mesh { name = meshName };
            m.SetVertices(v);
            m.SetNormals(n);
            m.SetUVs(0, uv);
            m.SetUVs(1, uv2);
            m.SetTangents(tan);
            m.SetTriangles(tri, 0);
            m.RecalculateBounds();
            return m;
        }

        static Mesh DiscMesh(string meshName, float r, float y, int seg, float basinFlag)
        {
            var v = new List<Vector3> { new Vector3(0f, y, 0f) };
            var n = new List<Vector3> { Vector3.up };
            var uv = new List<Vector2> { new Vector2(0.5f, 0.5f) };
            var uv2 = new List<Vector2> { new Vector2(basinFlag, 0f) };
            var tan = new List<Vector4> { new Vector4(0.5f, 0f, 1f, 1f) };
            var tri = new List<int>();

            for (int i = 0; i <= seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2f;
                var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                v.Add(d * r + Vector3.up * y);
                n.Add(Vector3.up);
                uv.Add(new Vector2(0.5f + d.x * 0.5f, 0.5f + d.z * 0.5f));
                uv2.Add(new Vector2(basinFlag, 1f));
                tan.Add(new Vector4(0.5f, 0f, 1f, 1f));
                if (i < seg)
                {
                    tri.Add(0);
                    tri.Add(i + 2);
                    tri.Add(i + 1);
                }
            }

            var m = new Mesh { name = meshName };
            m.SetVertices(v);
            m.SetNormals(n);
            m.SetUVs(0, uv);
            m.SetUVs(1, uv2);
            m.SetTangents(tan);
            m.SetTriangles(tri, 0);
            m.RecalculateBounds();
            return m;
        }
    }
}
