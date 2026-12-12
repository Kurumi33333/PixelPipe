using System.IO;
using UnityEditor;
using UnityEngine;

namespace EchoDemo.Editor
{
    /// <summary>Generates crisp procedural HD-2D textures and 3D VFX meshes under Assets/Echo/Vfx/.</summary>
    internal static class EchoVfxTextureAndMeshGen
    {
        public const string TexDir = "Assets/Echo/Vfx/Textures";
        public const string MeshDir = "Assets/Echo/Vfx/Meshes";

        public static void EnsureAll(
            out Texture2D softSpark,
            out Texture2D runeCircle,
            out Texture2D slashNoise,
            out Texture2D shockRipple,
            out Mesh slashArcMesh,
            out Mesh lightPillarMesh,
            out Mesh octaCrystalMesh,
            out Mesh shockRingMesh)
        {
            EnsureDir(TexDir);
            EnsureDir(MeshDir);

            softSpark = WriteTexture($"{TexDir}/T_EchoSoftSpark.png", BuildSoftSpark(256), false);
            runeCircle = WriteTexture($"{TexDir}/T_EchoRuneCircle.png", BuildRuneCircle(512), false);
            slashNoise = WriteTexture($"{TexDir}/T_EchoSlashNoise.png", BuildSlashNoise(512), true);
            shockRipple = WriteNormalTexture($"{TexDir}/T_EchoShockRipple.png", BuildShockRipple(256));

            slashArcMesh = SaveMesh($"{MeshDir}/M_EchoSlashArc.asset", BuildSlashArcMesh());
            lightPillarMesh = SaveMesh($"{MeshDir}/M_EchoLightPillar.asset", BuildLightPillarMesh());
            octaCrystalMesh = SaveMesh($"{MeshDir}/M_EchoOctaCrystal.asset", BuildOctaCrystalMesh());
            shockRingMesh = SaveMesh($"{MeshDir}/M_EchoShockRing.asset", BuildShockRingMesh());
        }

        public static void EnsureExtendedMeshes(
            out Mesh energySphereMesh,
            out Mesh iceSpikeMesh,
            out Mesh vortexConeMesh,
            out Mesh windBladeArcMesh,
            out Mesh healRingMesh)
        {
            EnsureDir(MeshDir);
            energySphereMesh = SaveMesh($"{MeshDir}/M_EchoEnergySphere.asset", BuildEnergySphereMesh());
            iceSpikeMesh = SaveMesh($"{MeshDir}/M_EchoIceSpike.asset", BuildIceSpikeClusterMesh());
            vortexConeMesh = SaveMesh($"{MeshDir}/M_EchoVortexCone.asset", BuildVortexConeMesh());
            windBladeArcMesh = SaveMesh($"{MeshDir}/M_EchoWindBladeArc.asset", BuildWindBladeArcMesh());
            healRingMesh = SaveMesh($"{MeshDir}/M_EchoHealRing.asset", BuildHealRingMesh());
        }

        public static Texture2D EnsureCloudVolumeTexture()
        {
            EnsureDir(TexDir);
            return WriteTexture($"{TexDir}/T_EchoCloudVolume.png", BuildCloudVolume(256), false);
        }

        public static void EnsureOverhaulTextures(out Texture2D vfxNoise, out Texture2D impactStar, out Texture2D rippleRing)
        {
            EnsureDir(TexDir);
            vfxNoise = WriteTexture($"{TexDir}/T_EchoVfxNoise.png", BuildVfxNoise(256), repeat: true);
            impactStar = WriteTexture($"{TexDir}/T_EchoImpactStar.png", BuildImpactStar(256), repeat: false);
            rippleRing = WriteTexture($"{TexDir}/T_EchoRippleRing.png", BuildRippleRing(256), repeat: false);
        }

        public static void EnsureElementChargeTextures(out Texture2D waterDrop, out Texture2D windLeaf)
        {
            EnsureDir(TexDir);
            waterDrop = WriteTexture($"{TexDir}/T_EchoWaterDrop.png", BuildWaterDrop(256), repeat: false);
            windLeaf = WriteTexture($"{TexDir}/T_EchoWindLeaf.png", BuildWindLeaf(128), repeat: false);
        }

        static Texture2D BuildWaterDrop(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            float c = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - c) / c;
                    float dy = (y - c) / c;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    if (r >= 0.92f)
                    {
                        tex.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    // Crisp anti-aliased sphere mask with dark refractive outer rim -> turquoise body
                    float mask = 1f - Mathf.SmoothStep(0.84f, 0.91f, r);
                    float edgeBand = Mathf.SmoothStep(0.88f, 0.66f, r);
                    float body = Mathf.Lerp(0.32f, 0.62f, edgeBand);

                    // Top-left glossy specular dot + crisp tiny secondary catchlight
                    float sx = dx + 0.30f;
                    float sy = dy - 0.30f;
                    float spec1 = Mathf.Exp(-(sx * sx + sy * sy) * 32f) * 0.55f;
                    float sx2 = dx + 0.14f;
                    float sy2 = dy - 0.46f;
                    float spec2 = Mathf.Exp(-(sx2 * sx2 + sy2 * sy2) * 85f) * 0.40f;

                    // Bottom-right internal caustic glow crescent
                    float caustRing = Mathf.Exp(-Mathf.Pow((r - 0.58f) / 0.12f, 2f));
                    float dirWeight = Mathf.Clamp01((dx * 0.707f - dy * 0.707f) * 1.15f);
                    float caustic = caustRing * dirWeight * 0.42f;

                    float v = Mathf.Clamp01((body + spec1 + spec2 + caustic) * mask);
                    tex.SetPixel(x, y, new Color(v, v, v, v));
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D BuildWindLeaf(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            float c = (size - 1) * 0.5f;
            float cosA = Mathf.Cos(35f * Mathf.Deg2Rad);
            float sinA = Mathf.Sin(35f * Mathf.Deg2Rad);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - c) / c;
                    float dy = (y - c) / c;
                    float u = dx * cosA + dy * sinA;
                    float vRaw = -dx * sinA + dy * cosA;
                    float v = vRaw - 0.08f * Mathf.Sin(u * Mathf.PI);

                    float absU = Mathf.Abs(u);
                    if (absU >= 0.88f)
                    {
                        tex.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    float halfW = 0.34f * Mathf.Pow(Mathf.Clamp01(1f - (absU / 0.86f) * (absU / 0.86f)), 0.85f);
                    float normW = halfW > 0.005f ? Mathf.Abs(v) / halfW : 10f;
                    if (normW >= 1.1f)
                    {
                        tex.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    float edgeMask = 1f - Mathf.SmoothStep(0.82f, 1.05f, normW);
                    float body = Mathf.Lerp(0.45f, 0.72f, 1f - normW);
                    float vein = Mathf.Exp(-Mathf.Abs(v) * 28f) * Mathf.Clamp01(1f - absU) * 0.32f;
                    float val = Mathf.Clamp01((body + vein) * edgeMask);
                    tex.SetPixel(x, y, new Color(val, val, val, val));
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D BuildVfxNoise(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    float fbm = TileNoise(u * 4f, v * 4f, 4f, 4f) * 0.52f
                              + TileNoise(u * 8f + 1.9f, v * 8f + 4.3f, 8f, 8f) * 0.28f
                              + TileNoise(u * 16f + 7.1f, v * 16f + 2.7f, 16f, 16f) * 0.14f
                              + TileNoise(u * 32f + 3.7f, v * 32f + 9.1f, 32f, 32f) * 0.06f;
                    float voronoi = TileVoronoiRidge(u, v, 6);
                    float streak = TileNoise(u * 3f + 0.7f, v * 16f, 3f, 16f) * 0.65f
                                 + TileNoise(u * 6f + 2.3f, v * 32f + 5.1f, 6f, 32f) * 0.35f;
                    float dx = (u - 0.5f) * 2f;
                    float dy = (v - 0.5f) * 2f;
                    float mask = 1f - Mathf.SmoothStep(0.32f, 0.96f, Mathf.Sqrt(dx * dx + dy * dy));
                    tex.SetPixel(x, y, new Color(
                        Mathf.Clamp01(fbm),
                        Mathf.Clamp01(voronoi),
                        Mathf.Clamp01(Mathf.SmoothStep(0.15f, 0.88f, streak)),
                        Mathf.Clamp01(mask)));
                }
            }
            tex.Apply();
            return tex;
        }

        static float TileVoronoiRidge(float u, float v, int cells)
        {
            float sx = u * cells;
            float sy = v * cells;
            int ix = Mathf.FloorToInt(sx);
            int iy = Mathf.FloorToInt(sy);
            float d1 = 8f, d2 = 8f;
            for (int oy = -1; oy <= 1; oy++)
            {
                for (int ox = -1; ox <= 1; ox++)
                {
                    int cx = (((ix + ox) % cells) + cells) % cells;
                    int cy = (((iy + oy) % cells) + cells) % cells;
                    float rx = Hash(cx * 17 + 3, cy * 31 + 11) * 0.72f + 0.14f;
                    float ry = Hash(cx * 29 + 7, cy * 43 + 19) * 0.72f + 0.14f;
                    float px = (ix + ox) + rx - sx;
                    float py = (iy + oy) + ry - sy;
                    float d = Mathf.Sqrt(px * px + py * py);
                    if (d < d1) { d2 = d1; d1 = d; }
                    else if (d < d2) { d2 = d; }
                }
            }
            float edge = Mathf.Clamp01(1f - (d2 - d1) * 2.2f);
            float dome = Mathf.Clamp01(1f - d1 * 1.15f);
            return Mathf.Clamp01(Mathf.Lerp(dome, 1f - edge * 0.55f, 0.45f));
        }

        static Texture2D BuildImpactStar(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            float c = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - c) / c;
                    float dy = (y - c) / c;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float edgeKill = 1f - Mathf.SmoothStep(0.84f, 0.99f, r);

                    // Razor cardinal 4-point rays
                    float rayH = Mathf.Exp(-Mathf.Abs(dy) * 22f) * Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(dx)), 1.35f);
                    float rayV = Mathf.Exp(-Mathf.Abs(dx) * 22f) * Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(dy)), 1.35f);

                    // Diagonal thinner secondary rays
                    float d1 = (dx + dy) * 0.7071f;
                    float d2 = (dx - dy) * 0.7071f;
                    float diagA = Mathf.Exp(-Mathf.Abs(d1) * 28f) * Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(d2) * 1.25f), 1.4f);
                    float diagB = Mathf.Exp(-Mathf.Abs(d2) * 28f) * Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(d1) * 1.25f), 1.4f);

                    // Tight hot center core + sharp hollow halo ring
                    float core = Mathf.Exp(-r * r * 36f);
                    float halo = Mathf.Exp(-Mathf.Pow((r - 0.36f) / 0.10f, 2f)) * 0.42f;

                    float v = Mathf.Clamp01((core * 1.15f + (rayH + rayV) * 0.95f + (diagA + diagB) * 0.68f + halo) * edgeKill);
                    tex.SetPixel(x, y, new Color(v, v, v, v));
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D BuildRippleRing(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            float c = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - c) / c;
                    float dy = (y - c) / c;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float ang = Mathf.Atan2(dy, dx);
                    float angBreak = Mathf.Sin(ang * 7f) * 0.022f + Mathf.Cos(ang * 13f + 0.8f) * 0.014f;
                    float rWarp = r + angBreak;

                    // Crisp outer crest with trailing inner wake + subtle secondary inner ripple
                    float dOuter = rWarp - 0.76f;
                    float outerCrest = dOuter > 0f
                        ? Mathf.Exp(-Mathf.Pow(dOuter / 0.055f, 2f))
                        : Mathf.Exp(-Mathf.Pow(dOuter / 0.14f, 2f));
                    float innerEcho = Mathf.Exp(-Mathf.Pow((rWarp - 0.48f) / 0.065f, 2f)) * 0.55f;
                    float edgeKill = 1f - Mathf.SmoothStep(0.88f, 0.98f, r);
                    float v = Mathf.Clamp01((outerCrest + innerEcho) * edgeKill);
                    tex.SetPixel(x, y, new Color(v, v, v, v));
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D BuildCloudVolume(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            float c = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - c) / c;
                    float dy = (y - c) / c;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    // FBM billowing silhouette so fire/water clouds read thick and organic, never like a thin transparent dot
                    float n1 = Mathf.PerlinNoise(x / 46f + 11.3f, y / 46f + 5.7f);
                    float n2 = Mathf.PerlinNoise(x / 21f + 31.1f, y / 21f + 19.4f);
                    float fbm = n1 * 0.65f + n2 * 0.35f;
                    float warpedR = r + (fbm - 0.5f) * 0.28f;
                    float alpha = 1f - Mathf.SmoothStep(0.52f, 0.96f, warpedR);
                    float shade = Mathf.Lerp(0.76f, 1.0f, fbm);
                    tex.SetPixel(x, y, new Color(shade, shade, shade, Mathf.Clamp01(alpha * 1.15f)));
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D BuildSoftSpark(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            float c = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - c) / c;
                    float dy = (y - c) / c;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float glow = Mathf.Pow(Mathf.Clamp01(1f - r), 2.4f);
                    float crossX = Mathf.Exp(-Mathf.Abs(dx) * 18f) * Mathf.Clamp01(1f - Mathf.Abs(dy));
                    float crossY = Mathf.Exp(-Mathf.Abs(dy) * 18f) * Mathf.Clamp01(1f - Mathf.Abs(dx));
                    float v = Mathf.Clamp01(glow * 0.9f + (crossX + crossY) * 0.75f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, v));
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D BuildRuneCircle(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            float c = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - c) / c;
                    float dy = (y - c) / c;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float ang = Mathf.Atan2(dy, dx);
                    if (ang < 0f) ang += Mathf.PI * 2f;

                    float ringOuter = RingBand(r, 0.90f, 0.018f);
                    float ringMid = RingBand(r, 0.78f, 0.012f);
                    float ringInner = RingBand(r, 0.50f, 0.014f);
                    float ringCore = RingBand(r, 0.24f, 0.012f);

                    float tickMask = Mathf.SmoothStep(0.65f, 0.95f, Mathf.Cos(ang * 24f));
                    float ticks = RingBand(r, 0.84f, 0.042f) * tickMask;

                    float glyphMask = Mathf.SmoothStep(0.2f, 0.7f, Mathf.Sin(ang * 16f) * Mathf.Cos(ang * 8f + 0.4f));
                    float runes = RingBand(r, 0.64f, 0.055f) * glyphMask;

                    float sq1 = StarPolygonEdge(dx, dy, 0.76f, 0f, 4, 0.016f);
                    float sq2 = StarPolygonEdge(dx, dy, 0.76f, Mathf.PI * 0.25f, 4, 0.016f);
                    float centerStar = StarPolygonEdge(dx, dy, 0.48f, 0f, 8, 0.012f) * (r < 0.52f ? 1f : 0f);

                    float ambientHalo = RingBand(r, 0.84f, 0.14f) * 0.14f;
                    float v = Mathf.Clamp01(ringOuter + ringMid + ringInner + ringCore + ticks * 0.85f + runes * 0.9f + sq1 + sq2 + centerStar * 0.7f + ambientHalo);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, v));
                }
            }
            tex.Apply();
            return tex;
        }

        static float RingBand(float r, float radius, float halfWidth)
            => Mathf.Clamp01(1f - Mathf.Abs(r - radius) / Mathf.Max(0.001f, halfWidth));

        static float StarPolygonEdge(float x, float y, float radius, float rot, int sides, float halfWidth)
        {
            float sector = Mathf.PI * 2f / sides;
            float a = Mathf.Atan2(y, x) - rot;
            a = ((a % sector) + sector) % sector - sector * 0.5f;
            float dist = Mathf.Sqrt(x * x + y * y) * Mathf.Cos(a);
            float polyDist = radius * Mathf.Cos(sector * 0.5f);
            return Mathf.Clamp01(1f - Mathf.Abs(dist - polyDist) / halfWidth);
        }

        static Texture2D BuildSlashNoise(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    float streak = TileNoise(u * 3f, v * 12f, 3f, 12f) * 0.65f
                                 + TileNoise(u * 6f + 1.7f, v * 24f, 6f, 24f) * 0.35f;
                    float fbm = TileNoise(u * 4f, v * 4f, 4f, 4f) * 0.6f
                              + TileNoise(u * 8f + 3.1f, v * 8f + 2.3f, 8f, 8f) * 0.4f;
                    streak = Mathf.SmoothStep(0.18f, 0.88f, streak);
                    tex.SetPixel(x, y, new Color(streak, fbm, (streak + fbm) * 0.5f, 1f));
                }
            }
            tex.Apply();
            return tex;
        }

        // Seamless periodic bilinear interpolation over wrapped tile coordinates.
        static float TileNoise(float x, float y, float periodX, float periodY)
        {
            int px = Mathf.Max(1, Mathf.RoundToInt(periodX));
            int py = Mathf.Max(1, Mathf.RoundToInt(periodY));
            int ix0 = Mathf.FloorToInt(x);
            int iy0 = Mathf.FloorToInt(y);
            float fx = x - ix0;
            float fy = y - iy0;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);

            int x0 = ((ix0 % px) + px) % px;
            int y0 = ((iy0 % py) + py) % py;
            int x1 = (x0 + 1) % px;
            int y1 = (y0 + 1) % py;

            float a = Hash(x0, y0);
            float b = Hash(x1, y0);
            float c = Hash(x0, y1);
            float d = Hash(x1, y1);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        static float Hash(int x, int y)
        {
            int h = x * 374761393 + y * 668265263;
            h = (h ^ (h >> 13)) * 1274126177;
            return ((h ^ (h >> 16)) & 0x7fffffff) / (float)0x7fffffff;
        }

        static Texture2D BuildShockRipple(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            float c = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - c) / c;
                    float dy = (y - c) / c;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float wave = Mathf.Exp(-Mathf.Pow((r - 0.62f) / 0.18f, 2f)) * Mathf.Sin((r - 0.62f) * 18f);
                    Vector2 dir = r > 0.001f ? new Vector2(dx / r, dy / r) : Vector2.zero;
                    float nx = Mathf.Clamp(dir.x * wave * 0.85f, -0.95f, 0.95f);
                    float ny = Mathf.Clamp(dir.y * wave * 0.85f, -0.95f, 0.95f);
                    float nz = Mathf.Sqrt(Mathf.Max(0.01f, 1f - nx * nx - ny * ny));
                    tex.SetPixel(x, y, new Color(nx * 0.5f + 0.5f, ny * 0.5f + 0.5f, nz * 0.5f + 0.5f, 1f));
                }
            }
            tex.Apply();
            return tex;
        }

        static Mesh BuildSlashArcMesh()
        {
            const int segs = 40;
            const float arcDegrees = 235f;
            const float startDeg = -117.5f;
            const float outerR = 2.05f;

            var verts = new Vector3[(segs + 1) * 2];
            var uvs = new Vector2[(segs + 1) * 2];
            var colors = new Color[(segs + 1) * 2];
            var tris = new int[segs * 6];

            for (int i = 0; i <= segs; i++)
            {
                float t = i / (float)segs;
                float ang = (startDeg + arcDegrees * t) * Mathf.Deg2Rad;
                float taper = Mathf.Sin(t * Mathf.PI);
                float innerR = Mathf.Lerp(outerR - 0.14f, 0.72f, Mathf.Pow(taper, 0.65f));
                float yLift = (t - 0.5f) * 0.28f;

                Vector3 radial = new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang));
                verts[i * 2] = radial * innerR + Vector3.up * (yLift * 0.4f);
                verts[i * 2 + 1] = radial * outerR + Vector3.up * yLift;

                uvs[i * 2] = new Vector2(t, 0f);
                uvs[i * 2 + 1] = new Vector2(t, 1f);

                float alpha = Mathf.Pow(taper, 0.55f);
                colors[i * 2] = new Color(1f, 1f, 1f, alpha * 0.65f);
                colors[i * 2 + 1] = new Color(1f, 1f, 1f, alpha);
            }

            for (int i = 0; i < segs; i++)
            {
                int b = i * 2;
                int o = i * 6;
                tris[o + 0] = b; tris[o + 1] = b + 2; tris[o + 2] = b + 1;
                tris[o + 3] = b + 1; tris[o + 4] = b + 2; tris[o + 5] = b + 3;
            }

            var mesh = new Mesh { name = "M_EchoSlashArc", vertices = verts, uv = uvs, colors = colors, triangles = tris };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh BuildLightPillarMesh()
        {
            const int sides = 32;
            const int rings = 4;
            const float height = 4.2f;
            float[] heights = { 0f, 0.08f, 0.55f, 1f };
            float[] alphas = { 0f, 1f, 0.72f, 0f };
            float[] radii = { 0.68f, 0.72f, 0.84f, 1.02f };

            var verts = new Vector3[(sides + 1) * rings];
            var uvs = new Vector2[(sides + 1) * rings];
            var colors = new Color[(sides + 1) * rings];
            var tris = new int[sides * (rings - 1) * 6];

            for (int r = 0; r < rings; r++)
            {
                for (int s = 0; s <= sides; s++)
                {
                    float u = s / (float)sides;
                    float ang = u * Mathf.PI * 2f;
                    int idx = r * (sides + 1) + s;
                    verts[idx] = new Vector3(Mathf.Cos(ang) * radii[r], heights[r] * height, Mathf.Sin(ang) * radii[r]);
                    uvs[idx] = new Vector2(u * 2f, heights[r]);
                    colors[idx] = new Color(1f, 1f, 1f, alphas[r]);
                }
            }

            int ti = 0;
            for (int r = 0; r < rings - 1; r++)
            {
                for (int s = 0; s < sides; s++)
                {
                    int a = r * (sides + 1) + s;
                    int b = a + sides + 1;
                    tris[ti++] = a; tris[ti++] = b; tris[ti++] = a + 1;
                    tris[ti++] = a + 1; tris[ti++] = b; tris[ti++] = b + 1;
                }
            }

            var mesh = new Mesh { name = "M_EchoLightPillar", vertices = verts, uv = uvs, colors = colors, triangles = tris };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh BuildOctaCrystalMesh()
        {
            Vector3 top = new Vector3(0f, 0.34f, 0f);
            Vector3 bot = new Vector3(0f, -0.34f, 0f);
            Vector3[] ring =
            {
                new Vector3(0.16f, 0f, 0f),
                new Vector3(0f, 0f, 0.16f),
                new Vector3(-0.16f, 0f, 0f),
                new Vector3(0f, 0f, -0.16f),
            };

            var verts = new Vector3[24];
            var uvs = new Vector2[24];
            var tris = new int[24];
            int v = 0;
            for (int i = 0; i < 4; i++)
            {
                Vector3 a = ring[i];
                Vector3 b = ring[(i + 1) % 4];
                verts[v] = top; verts[v + 1] = b; verts[v + 2] = a;
                uvs[v] = new Vector2(0.5f, 1f); uvs[v + 1] = new Vector2(1f, 0.5f); uvs[v + 2] = new Vector2(0f, 0.5f);
                tris[v] = v; tris[v + 1] = v + 1; tris[v + 2] = v + 2;
                v += 3;

                verts[v] = bot; verts[v + 1] = a; verts[v + 2] = b;
                uvs[v] = new Vector2(0.5f, 0f); uvs[v + 1] = new Vector2(0f, 0.5f); uvs[v + 2] = new Vector2(1f, 0.5f);
                tris[v] = v; tris[v + 1] = v + 1; tris[v + 2] = v + 2;
                v += 3;
            }

            var mesh = new Mesh { name = "M_EchoOctaCrystal", vertices = verts, uv = uvs, triangles = tris };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh BuildShockRingMesh()
        {
            const int segs = 40;
            float[] radii = { 0.35f, 0.72f, 1.05f };
            float[] alphas = { 0f, 1f, 0f };
            var verts = new Vector3[(segs + 1) * 3];
            var uvs = new Vector2[(segs + 1) * 3];
            var colors = new Color[(segs + 1) * 3];
            var tris = new int[segs * 12];

            for (int r = 0; r < 3; r++)
            {
                for (int s = 0; s <= segs; s++)
                {
                    float u = s / (float)segs;
                    float ang = u * Mathf.PI * 2f;
                    int idx = r * (segs + 1) + s;
                    verts[idx] = new Vector3(Mathf.Cos(ang) * radii[r], 0f, Mathf.Sin(ang) * radii[r]);
                    uvs[idx] = new Vector2(0.5f + Mathf.Cos(ang) * (0.2f + 0.3f * r), 0.5f + Mathf.Sin(ang) * (0.2f + 0.3f * r));
                    colors[idx] = new Color(1f, 1f, 1f, alphas[r]);
                }
            }

            int ti = 0;
            for (int r = 0; r < 2; r++)
            {
                for (int s = 0; s < segs; s++)
                {
                    int a = r * (segs + 1) + s;
                    int b = a + segs + 1;
                    tris[ti++] = a; tris[ti++] = b; tris[ti++] = a + 1;
                    tris[ti++] = a + 1; tris[ti++] = b; tris[ti++] = b + 1;
                }
            }

            var mesh = new Mesh { name = "M_EchoShockRing", vertices = verts, uv = uvs, colors = colors, triangles = tris };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh BuildEnergySphereMesh()
        {
            const int rings = 16;
            const int segs = 24;
            const float radius = 0.44f;
            var verts = new Vector3[(rings + 1) * (segs + 1)];
            var uvs = new Vector2[verts.Length];
            var colors = new Color[verts.Length];
            var tris = new int[rings * segs * 6];

            for (int r = 0; r <= rings; r++)
            {
                float v = r / (float)rings;
                float phi = v * Mathf.PI;
                for (int s = 0; s <= segs; s++)
                {
                    float u = s / (float)segs;
                    float theta = u * Mathf.PI * 2f;
                    int idx = r * (segs + 1) + s;
                    verts[idx] = new Vector3(
                        Mathf.Sin(phi) * Mathf.Cos(theta) * radius,
                        Mathf.Cos(phi) * radius,
                        Mathf.Sin(phi) * Mathf.Sin(theta) * radius);
                    uvs[idx] = new Vector2(u * 2f, v);
                    colors[idx] = Color.white;
                }
            }

            int ti = 0;
            for (int r = 0; r < rings; r++)
            {
                for (int s = 0; s < segs; s++)
                {
                    int a = r * (segs + 1) + s;
                    int b = a + segs + 1;
                    tris[ti++] = a; tris[ti++] = a + 1; tris[ti++] = b;
                    tris[ti++] = a + 1; tris[ti++] = b + 1; tris[ti++] = b;
                }
            }

            var mesh = new Mesh { name = "M_EchoEnergySphere", vertices = verts, uv = uvs, colors = colors, triangles = tris };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh BuildIceSpikeClusterMesh()
        {
            // 5 faceted hexagonal crystal spires erupting upward in an asymmetric HD-2D cluster.
            var specs = new (Vector3 offset, Vector3 tiltDeg, float radius, float height)[]
            {
                (Vector3.zero, new Vector3(4f, 0f, -3f), 0.34f, 2.35f),
                (new Vector3(0.45f, -0.1f, 0.25f), new Vector3(22f, 35f, -18f), 0.24f, 1.55f),
                (new Vector3(-0.48f, -0.1f, 0.18f), new Vector3(18f, -45f, 24f), 0.22f, 1.45f),
                (new Vector3(0.15f, -0.12f, -0.46f), new Vector3(-24f, 15f, -12f), 0.21f, 1.35f),
                (new Vector3(-0.22f, -0.12f, -0.42f), new Vector3(-20f, -25f, 22f), 0.19f, 1.2f),
            };

            const int sides = 6;
            var verts = new Vector3[specs.Length * sides * 3];
            var uvs = new Vector2[verts.Length];
            var colors = new Color[verts.Length];
            var tris = new int[verts.Length];
            int vi = 0;

            foreach (var sp in specs)
            {
                Quaternion q = Quaternion.Euler(sp.tiltDeg);
                Vector3 tip = sp.offset + q * new Vector3(0f, sp.height, 0f);
                for (int s = 0; s < sides; s++)
                {
                    float a0 = (s / (float)sides) * Mathf.PI * 2f;
                    float a1 = ((s + 1) / (float)sides) * Mathf.PI * 2f;
                    Vector3 p0 = sp.offset + q * new Vector3(Mathf.Cos(a0) * sp.radius, 0f, Mathf.Sin(a0) * sp.radius);
                    Vector3 p1 = sp.offset + q * new Vector3(Mathf.Cos(a1) * sp.radius, 0f, Mathf.Sin(a1) * sp.radius);

                    verts[vi] = tip; uvs[vi] = new Vector2(0.5f, 1f); colors[vi] = new Color(1f, 1f, 1f, 1f); tris[vi] = vi; vi++;
                    verts[vi] = p1;  uvs[vi] = new Vector2(1f, 0f);  colors[vi] = new Color(1f, 1f, 1f, 0.45f); tris[vi] = vi; vi++;
                    verts[vi] = p0;  uvs[vi] = new Vector2(0f, 0f);  colors[vi] = new Color(1f, 1f, 1f, 0.45f); tris[vi] = vi; vi++;
                }
            }

            var mesh = new Mesh { name = "M_EchoIceSpike", vertices = verts, uv = uvs, colors = colors, triangles = tris };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh BuildVortexConeMesh()
        {
            const int sides = 32;
            const int rings = 6;
            const float height = 3.2f;
            float[] radii = { 0.34f, 0.44f, 0.62f, 0.88f, 1.18f, 1.48f };
            float[] alphas = { 0f, 0.95f, 1f, 0.88f, 0.55f, 0f };

            var verts = new Vector3[(sides + 1) * rings];
            var uvs = new Vector2[verts.Length];
            var colors = new Color[verts.Length];
            var tris = new int[sides * (rings - 1) * 6];

            for (int r = 0; r < rings; r++)
            {
                float v = r / (float)(rings - 1);
                float twist = v * 0.75f;
                for (int s = 0; s <= sides; s++)
                {
                    float u = s / (float)sides;
                    float ang = (u + twist) * Mathf.PI * 2f;
                    int idx = r * (sides + 1) + s;
                    verts[idx] = new Vector3(Mathf.Cos(ang) * radii[r], v * height, Mathf.Sin(ang) * radii[r]);
                    uvs[idx] = new Vector2(u * 2f + twist, v);
                    colors[idx] = new Color(1f, 1f, 1f, alphas[r]);
                }
            }

            int ti = 0;
            for (int r = 0; r < rings - 1; r++)
            {
                for (int s = 0; s < sides; s++)
                {
                    int a = r * (sides + 1) + s;
                    int b = a + sides + 1;
                    tris[ti++] = a; tris[ti++] = b; tris[ti++] = a + 1;
                    tris[ti++] = a + 1; tris[ti++] = b; tris[ti++] = b + 1;
                }
            }

            var mesh = new Mesh { name = "M_EchoVortexCone", vertices = verts, uv = uvs, colors = colors, triangles = tris };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh BuildWindBladeArcMesh()
        {
            const int segs = 36;
            const float arcDeg = 270f;
            const float outerR = 0.95f;
            var verts = new Vector3[(segs + 1) * 2];
            var uvs = new Vector2[verts.Length];
            var colors = new Color[verts.Length];
            var tris = new int[segs * 6];

            for (int i = 0; i <= segs; i++)
            {
                float t = i / (float)segs;
                float ang = t * arcDeg * Mathf.Deg2Rad;
                float taper = Mathf.Sin(t * Mathf.PI);
                float innerR = Mathf.Lerp(outerR - 0.06f, 0.56f, taper);
                float yOffset = (t - 0.5f) * 0.42f;
                Vector3 radial = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                verts[i * 2] = radial * innerR + Vector3.up * (yOffset * 0.5f);
                verts[i * 2 + 1] = radial * outerR + Vector3.up * yOffset;
                uvs[i * 2] = new Vector2(t, 0f);
                uvs[i * 2 + 1] = new Vector2(t, 1f);
                float a = Mathf.Pow(taper, 0.5f);
                colors[i * 2] = new Color(1f, 1f, 1f, a * 0.55f);
                colors[i * 2 + 1] = new Color(1f, 1f, 1f, a);
            }

            for (int i = 0; i < segs; i++)
            {
                int b = i * 2;
                int o = i * 6;
                tris[o + 0] = b; tris[o + 1] = b + 2; tris[o + 2] = b + 1;
                tris[o + 3] = b + 1; tris[o + 4] = b + 2; tris[o + 5] = b + 3;
            }

            var mesh = new Mesh { name = "M_EchoWindBladeArc", vertices = verts, uv = uvs, colors = colors, triangles = tris };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh BuildHealRingMesh()
        {
            const int sides = 32;
            const int rings = 4;
            const float height = 2.5f;
            float[] radii = { 0.85f, 0.72f, 0.92f, 1.18f };
            float[] alphas = { 0f, 1f, 0.65f, 0f };
            float[] ys = { 0f, 0.25f, 0.65f, 1f };

            var verts = new Vector3[(sides + 1) * rings];
            var uvs = new Vector2[verts.Length];
            var colors = new Color[verts.Length];
            var tris = new int[sides * (rings - 1) * 6];

            for (int r = 0; r < rings; r++)
            {
                for (int s = 0; s <= sides; s++)
                {
                    float u = s / (float)sides;
                    float ang = u * Mathf.PI * 2f;
                    int idx = r * (sides + 1) + s;
                    verts[idx] = new Vector3(Mathf.Cos(ang) * radii[r], ys[r] * height, Mathf.Sin(ang) * radii[r]);
                    uvs[idx] = new Vector2(u * 2f, ys[r]);
                    colors[idx] = new Color(1f, 1f, 1f, alphas[r]);
                }
            }

            int ti = 0;
            for (int r = 0; r < rings - 1; r++)
            {
                for (int s = 0; s < sides; s++)
                {
                    int a = r * (sides + 1) + s;
                    int b = a + sides + 1;
                    tris[ti++] = a; tris[ti++] = b; tris[ti++] = a + 1;
                    tris[ti++] = a + 1; tris[ti++] = b; tris[ti++] = b + 1;
                }
            }

            var mesh = new Mesh { name = "M_EchoHealRing", vertices = verts, uv = uvs, colors = colors, triangles = tris };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static Texture2D WriteTexture(string assetPath, Texture2D memTex, bool repeat)
        {
            File.WriteAllBytes(Path.GetFullPath(assetPath), memTex.EncodeToPNG());
            Object.DestroyImmediate(memTex);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (imp != null)
            {
                imp.textureType = TextureImporterType.Default;
                imp.sRGBTexture = false;
                imp.alphaIsTransparency = true;
                imp.wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
                imp.filterMode = FilterMode.Bilinear;
                imp.mipmapEnabled = true;
                imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        static Texture2D WriteNormalTexture(string assetPath, Texture2D memTex)
        {
            File.WriteAllBytes(Path.GetFullPath(assetPath), memTex.EncodeToPNG());
            Object.DestroyImmediate(memTex);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (imp != null)
            {
                imp.textureType = TextureImporterType.NormalMap;
                imp.wrapMode = TextureWrapMode.Clamp;
                imp.filterMode = FilterMode.Bilinear;
                imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        static Mesh SaveMesh(string assetPath, Mesh mesh)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            if (existing)
            {
                existing.Clear();
                EditorUtility.CopySerialized(mesh, existing);
                Object.DestroyImmediate(mesh);
                EditorUtility.SetDirty(existing);
                return existing;
            }
            AssetDatabase.CreateAsset(mesh, assetPath);
            return mesh;
        }

        public static void EnsureDir(string assetDir)
        {
            string full = Path.GetFullPath(assetDir);
            if (!Directory.Exists(full)) Directory.CreateDirectory(full);
        }
    }
}
