using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace EchoDemo.Editor
{
    /// <summary>Builds the HD-2D playable slice: URP + post FX, perspective camera, upright sprite billboards on a textured
    /// ground, backdrop, shadows, ambient particles. Run headless:
    /// Unity -batchmode -projectPath game/EchoDemo -executeMethod EchoDemo.Editor.EchoBuilder.BuildAll -quit</summary>
    public static class EchoBuilder
    {
        const string Root = "Assets/Echo", ScenePath = "Assets/Echo/Echo.unity";

        // name, x, z, height in world units (width follows the aspect ratio)
        static readonly (string n, double x, double z, double h)[] Props =
        {
            ("academy", 0, 20, 15), ("castle_tower", -17, 19, 13), ("castle_gate", 17, 19, 10),
            ("watchtower", -26, 13, 9), ("windmill", 24, 14, 9),
            ("house_large", -13, 10, 5.2), ("tavern", -4.5, 12, 5.6), ("farmhouse", 7, 11, 4.8), ("house_small", 15, 9.5, 4.2),
            ("house_small", -21, 7, 4.2), ("house_large", 29, 8, 5.2),
            ("fountain", 0, 1.5, 4), ("lamp", -5.5, -2.5, 3.6), ("lamp", 5.5, -2.5, 3.6), ("lamp", -5.5, 5.5, 3.6), ("lamp", 5.5, 5.5, 3.6),
            ("banner", -8, 1, 4.2), ("banner", 8, 1, 4.2), ("statue", 9.5, 6.5, 4.2), ("well", -10, 4, 2.8),
            ("crates", 10.5, -5.2, 1.7), ("cart", 13, -5.6, 2.2), ("haystack", 17, -4, 1.3), ("crates", -14, -5, 1.6),
            ("fence", -22, -5.4, 1.5), ("fence", -19.5, -5.4, 1.5), ("fence", -17, -5.4, 1.5), ("fence", 20, -5.4, 1.5), ("fence", 22.5, -5.4, 1.5),
            ("ruin_gate", 24, -8, 5.4), ("ruin_corridor", 28, -13, 5.8), ("echo_altar", 21, -14, 5), ("ruined_tower", 30, -6, 5.8),
            ("pillars", 26, -2, 4.2), ("crystal", 23, -11, 2.4), ("crystal", 27.5, -9, 2.8), ("brazier", 22.2, -6.2, 3), ("moss_block", 18.5, -9, 2.4),
            ("stairs", 25, -16, 2.2),
        };

        static readonly string[] TreeNames = { "tree_a", "tree_b" };

        [MenuItem("Echo/Build All")]
        public static void BuildAll()
        {
            Directory.CreateDirectory(Root);
            ImportSprites();
            var rp = MakePipeline();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            BuildWorld(rp);
            EditorSceneManager.SaveScene(scene, ScenePath);
            var scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            EditorBuildSettings.scenes = scenes;
            Debug.Log("[Echo] scene built " + ScenePath);
        }

        // ---------------------------------------------------------------- assets
        static void ImportSprites()
        {
            AssetDatabase.Refresh();
            foreach (var path in Directory.GetFiles($"{Root}/Props", "*.png"))
            {
                var p = path.Replace('\\', '/');
                var ti = (TextureImporter)AssetImporter.GetAtPath(p);
                if (ti == null) continue;
                var tile = Path.GetFileName(p).StartsWith("tile_");
                ti.textureType = TextureImporterType.Sprite; ti.spriteImportMode = SpriteImportMode.Single;
                ti.spritePixelsPerUnit = 100; ti.alphaIsTransparency = true; ti.mipmapEnabled = false;
                ti.filterMode = FilterMode.Bilinear; ti.textureCompression = TextureImporterCompression.Uncompressed;
                var s = new TextureImporterSettings(); ti.ReadTextureSettings(s);
                s.spriteAlignment = (int)SpriteAlignment.BottomCenter; s.spriteMeshType = SpriteMeshType.FullRect;
                ti.SetTextureSettings(s);
                ti.SaveAndReimport();
            }
            foreach (var p in new[] { $"{Root}/ground.png", $"{Root}/backdrop.png" })
            {
                var ti = (TextureImporter)AssetImporter.GetAtPath(p);
                if (ti == null) continue;
                ti.textureType = TextureImporterType.Default; ti.mipmapEnabled = false; ti.wrapMode = TextureWrapMode.Clamp;
                ti.filterMode = p.EndsWith("ground.png") ? FilterMode.Point : FilterMode.Bilinear;
                ti.textureCompression = TextureImporterCompression.Uncompressed; ti.maxTextureSize = 4096;
                ti.SaveAndReimport();
            }
        }

        static UniversalRenderPipelineAsset MakePipeline()
        {
            var rd = AssetDatabase.LoadAssetAtPath<UniversalRendererData>($"{Root}/EchoRenderer.asset");
            if (!rd) { rd = ScriptableObject.CreateInstance<UniversalRendererData>(); AssetDatabase.CreateAsset(rd, $"{Root}/EchoRenderer.asset"); }
            var rp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>($"{Root}/EchoURP.asset");
            if (!rp) { rp = UniversalRenderPipelineAsset.Create(rd); AssetDatabase.CreateAsset(rp, $"{Root}/EchoURP.asset"); }
            var so = new SerializedObject(rp);
            void Set(string n, int v) { var p = so.FindProperty(n); if (p != null) p.intValue = v; }
            Set("m_MSAA", 4); Set("m_SupportsHDR", 1); Set("m_ColorGradingMode", 1);
            so.ApplyModifiedProperties();
            GraphicsSettings.defaultRenderPipeline = rp;
            for (var i = 0; i < QualitySettings.names.Length; i++) { QualitySettings.SetQualityLevel(i); QualitySettings.renderPipeline = rp; }
            AssetDatabase.SaveAssets();
            return rp;
        }

        static Material Mat(string shader, Texture tex = null, Color? col = null, bool transparent = false)
        {
            var m = new Material(Shader.Find(shader));
            if (tex) { m.SetTexture("_BaseMap", tex); m.mainTexture = tex; }
            if (col.HasValue) { m.SetColor("_BaseColor", col.Value); m.color = col.Value; }
            if (transparent) { m.SetFloat("_Surface", 1); m.SetFloat("_Blend", 0); m.renderQueue = 3000; m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.SetOverrideTag("RenderType", "Transparent"); m.SetInt("_ZWrite", 0); m.SetInt("_SrcBlend", 5); m.SetInt("_DstBlend", 10); }
            return m;
        }

        // ---------------------------------------------------------------- world
        static void BuildWorld(UniversalRenderPipelineAsset rp)
        {
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(1f, 0.95f, 0.88f);
            RenderSettings.fog = true; RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.72f, 0.82f, 0.92f); RenderSettings.fogStartDistance = 38; RenderSettings.fogEndDistance = 150;

            var sun = new GameObject("Sun").AddComponent<Light>(); sun.type = LightType.Directional; sun.intensity = 1.1f;
            sun.color = new Color(1f, 0.93f, 0.8f); sun.transform.rotation = Quaternion.Euler(50, -30, 0);

            // ground
            var gtex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Root}/ground.png");
            var ground = GameObject.CreatePrimitive(PrimitiveType.Quad); ground.name = "Ground";
            Object.DestroyImmediate(ground.GetComponent<Collider>());
            ground.transform.rotation = Quaternion.Euler(90, 0, 0);
            ground.transform.localScale = new Vector3(gtex.width / 32f, gtex.height / 32f, 1);
            ground.GetComponent<MeshRenderer>().sharedMaterial = SaveMat(Mat("Universal Render Pipeline/Unlit", gtex), "Ground");
            // far field so the horizon is not an abrupt edge
            var far = GameObject.CreatePrimitive(PrimitiveType.Quad); far.name = "FarField";
            Object.DestroyImmediate(far.GetComponent<Collider>());
            far.transform.rotation = Quaternion.Euler(90, 0, 0); far.transform.position = new Vector3(0, -0.02f, 60);
            far.transform.localScale = new Vector3(400, 120, 1);
            far.GetComponent<MeshRenderer>().sharedMaterial = SaveMat(Mat("Universal Render Pipeline/Unlit", null, new Color(0.34f, 0.5f, 0.24f)), "FarField");

            // backdrop
            var bd = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Root}/backdrop.png");
            var back = GameObject.CreatePrimitive(PrimitiveType.Quad); back.name = "Backdrop";
            Object.DestroyImmediate(back.GetComponent<Collider>());
            float bw = 240, bh = bw * bd.height / bd.width;
            back.transform.position = new Vector3(0, bh / 2 - 6, 92); back.transform.localScale = new Vector3(bw, bh, 1);
            back.GetComponent<MeshRenderer>().sharedMaterial = SaveMat(Mat("Universal Render Pipeline/Unlit", bd), "Backdrop");

            var spriteMat = new Material(Shader.Find("Echo/SpriteCutout"));
            AssetDatabase.CreateAsset(spriteMat, $"{Root}/SpriteMat.mat");
            var shadowSprite = MakeShadowSprite();
            ShadowMat = new Material(Shader.Find("Sprites/Default")); AssetDatabase.CreateAsset(ShadowMat, $"{Root}/ShadowMat.mat");

            var propsRoot = new GameObject("Props").transform;
            foreach (var (n, x, z, h) in Props) AddProp(propsRoot, n, (float)x, (float)z, (float)h, spriteMat, shadowSprite);
            // trees and bushes: ring around the village, a few in the foreground
            var rng = new System.Random(11);
            for (int i = 0; i < 70; i++)
            {
                float x = (float)(rng.NextDouble() * 62 - 31), z = (float)(rng.NextDouble() * 40 - 20);
                bool nearPlaza = Mathf.Abs(x) < 12 && z > -8 && z < 8, onRoad = z > -9 && z < -5.5f || (x > -9.5f && x < -6 && z < -2);
                if (nearPlaza || onRoad || z < -9 || (z < 0 && Mathf.Abs(x) < 15) || (z > 7 && z < 17 && Mathf.Abs(x) < 26 && rng.NextDouble() < 0.8)) continue;
                AddProp(propsRoot, TreeNames[rng.Next(2)], x, z, 3.6f + (float)rng.NextDouble() * 1.6f, spriteMat, shadowSprite);
            }
            for (int i = 0; i < 38; i++)
            {
                float x = (float)(rng.NextDouble() * 60 - 30), z = (float)(rng.NextDouble() * 40 - 20);
                if (Mathf.Abs(x) < 9 && z > -4 && z < 7 || z > -9 && z < -5.5f) continue;
                AddProp(propsRoot, "scatter_" + (1 + rng.Next(3)), x, z, 1.1f + (float)rng.NextDouble() * 0.5f, spriteMat, null);
            }

            // characters
            var chars = new GameObject("Characters").transform;
            Transform player = null;
            foreach (var (id, x, z, isPlayer) in new[] { ("human_adventurer", 0f, -4f, true), ("human_mage", -3f, -1f, false), ("human_knight", 3.2f, -1.5f, false), ("beastfolk_cat", -7f, -7.5f, false), ("beastfolk_fox", 7.5f, -7f, false) })
            {
                var g = AddCharacter(chars, id, x, z, isPlayer, spriteMat, shadowSprite);
                if (g && isPlayer) player = g.transform;
            }
            AddParticles();
            new GameObject("Shots").AddComponent<EchoShots>();
            AddCamera(player);
            AddVolume();
        }

        static Material ShadowMat;
        static Material SaveMat(Material m, string name) { AssetDatabase.CreateAsset(m, $"{Root}/{name}.mat"); return m; }

        static Sprite MakeShadowSprite()
        {
            const int n = 64; var t = new Texture2D(n, n, TextureFormat.RGBA32, false);
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            {
                float d = Mathf.Sqrt(Mathf.Pow((x - n / 2f) / (n / 2f), 2) + Mathf.Pow((y - n / 2f) / (n / 2f), 2));
                t.SetPixel(x, y, new Color(0.08f, 0.1f, 0.2f, Mathf.Clamp01(1 - d) * 0.55f));
            }
            t.Apply(); File.WriteAllBytes($"{Root}/shadow.png", t.EncodeToPNG()); AssetDatabase.ImportAsset($"{Root}/shadow.png");
            var ti = (TextureImporter)AssetImporter.GetAtPath($"{Root}/shadow.png");
            ti.textureType = TextureImporterType.Sprite; ti.spritePixelsPerUnit = 64; ti.alphaIsTransparency = true; ti.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Sprite>($"{Root}/shadow.png");
        }

        static GameObject AddProp(Transform parent, string name, float x, float z, float height, Material mat, Sprite shadow)
        {
            var sp = AssetDatabase.LoadAssetAtPath<Sprite>($"{Root}/Props/{name}.png");
            if (!sp) { Debug.LogWarning("missing prop " + name); return null; }
            var g = new GameObject(name); g.transform.SetParent(parent);
            g.transform.position = new Vector3(x, 0, z);
            float s = height / (sp.rect.height / sp.pixelsPerUnit);
            g.transform.localScale = new Vector3(s, s, 1);
            var r = g.AddComponent<SpriteRenderer>(); r.sprite = sp; r.sharedMaterial = mat;
            g.AddComponent<EchoBillboard>();
            if (name.StartsWith("tree") || name.StartsWith("scatter")) g.AddComponent<EchoSway>();
            if (shadow) AddShadow(g.transform, sp.rect.width / sp.pixelsPerUnit * s * 0.75f, name.StartsWith("tree") ? 0.5f : 0.35f, shadow);
            return g;
        }

        static void AddShadow(Transform parent, float width, float aspect, Sprite shadow, bool follow = false)
        {
            var s = new GameObject("shadow"); s.transform.SetParent(follow ? parent : parent.parent);
            s.transform.position = parent.position + new Vector3(0.15f, 0.02f, -0.05f);
            s.transform.rotation = Quaternion.Euler(90, 0, 0);
            s.transform.localScale = new Vector3(width, width * aspect, 1);
            var r = s.AddComponent<SpriteRenderer>(); r.sprite = shadow; r.sortingOrder = -50; r.sharedMaterial = ShadowMat;
        }

        static GameObject AddCharacter(Transform parent, string id, float x, float z, bool isPlayer, Material mat, Sprite shadow)
        {
            var dir = $"{Root}/Characters/{id}";
            var ctrl = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>($"{dir}/{id}.controller");
            if (!ctrl) { Debug.LogWarning("no exported character " + id); return null; }
            var g = new GameObject(id); g.transform.SetParent(parent); g.transform.position = new Vector3(x, 0, z);
            var holder = new GameObject("sprite"); holder.transform.SetParent(g.transform, false);
            holder.transform.localScale = Vector3.one * (CharHeight / 2.4f);
            var r = holder.AddComponent<SpriteRenderer>(); r.sharedMaterial = mat;
            var idle = Directory.GetFiles(dir, "idle_s.png").FirstOrDefault() ?? Directory.GetFiles(dir, "walk_s.png").FirstOrDefault();
            if (idle != null) r.sprite = AssetDatabase.LoadAllAssetsAtPath(idle.Replace('\\', '/')).OfType<Sprite>().OrderBy(s => s.name).First();
            holder.AddComponent<EchoBillboard>();
            var anim = holder.AddComponent<Animator>(); anim.runtimeAnimatorController = ctrl;
            var pl = g.AddComponent<EchoPlayer>(); pl.enabled = isPlayer;
            AddShadow(g.transform, 1.5f, 0.45f, shadow, true);
            return g;
        }
        const float CharHeight = 2.5f;

        static void AddParticles()
        {
            var g = new GameObject("Motes"); g.transform.position = new Vector3(0, 3, 0);
            var ps = g.AddComponent<ParticleSystem>();
            var main = ps.main; main.startLifetime = 9; main.startSpeed = 0.15f; main.startSize = 0.09f; main.maxParticles = 220;
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.92f, 0.6f, 0.9f), new Color(0.7f, 0.9f, 1f, 0.9f)); main.simulationSpace = ParticleSystemSimulationSpace.World;
            var em = ps.emission; em.rateOverTime = 24;
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(50, 6, 32);
            var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f); vel.y = new ParticleSystem.MinMaxCurve(0.05f, 0.35f); vel.z = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f);
            var col = ps.colorOverLifetime; col.enabled = true;
            var gr = new Gradient(); gr.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.2f), new GradientAlphaKey(1, 0.8f), new GradientAlphaKey(0, 1) });
            col.color = gr;
            var pr = g.GetComponent<ParticleSystemRenderer>(); pr.sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
            pr.sharedMaterial.SetFloat("_Surface", 1); pr.sharedMaterial.SetFloat("_Blend", 1); pr.sharedMaterial.renderQueue = 3000;
            AssetDatabase.CreateAsset(pr.sharedMaterial, $"{Root}/MoteMat.mat");
            pr.billboard();
        }

        static void billboard(this ParticleSystemRenderer r) { r.renderMode = ParticleSystemRenderMode.Billboard; }

        public static float Pitch = 21f, Fov = 40f, Dist = 22f;
        static void AddCamera(Transform player)
        {
            var go = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = go.AddComponent<Camera>(); cam.fieldOfView = Fov; cam.nearClipPlane = 0.5f; cam.farClipPlane = 400; cam.allowHDR = true; cam.allowMSAA = true;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.55f, 0.72f, 0.92f);
            cam.transparencySortMode = TransparencySortMode.CustomAxis; cam.transparencySortAxis = new Vector3(0, 0, 1);
            var ud = go.AddComponent<UniversalAdditionalCameraData>(); ud.renderPostProcessing = true; ud.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            go.AddComponent<AudioListener>();
            var off = new Vector3(0, Dist * Mathf.Sin(Pitch * Mathf.Deg2Rad), -Dist * Mathf.Cos(Pitch * Mathf.Deg2Rad));
            go.transform.rotation = Quaternion.Euler(Pitch, 0, 0);
            var ec = go.AddComponent<EchoCamera>(); ec.target = player; ec.offset = off;
            go.transform.position = (player ? player.position : Vector3.zero) + off;
        }

        static void AddVolume()
        {
            var go = new GameObject("PostFX"); var vol = go.AddComponent<Volume>(); vol.isGlobal = true;
            var prof = ScriptableObject.CreateInstance<VolumeProfile>(); AssetDatabase.CreateAsset(prof, $"{Root}/PostFX.asset");
            var bloom = prof.Add<Bloom>(true); bloom.threshold.Override(0.85f); bloom.intensity.Override(0.9f); bloom.scatter.Override(0.7f);
            var vig = prof.Add<Vignette>(true); vig.intensity.Override(0.32f); vig.smoothness.Override(0.5f);
            var dof = prof.Add<DepthOfField>(true); dof.mode.Override(DepthOfFieldMode.Gaussian);
            dof.gaussianStart.Override(24); dof.gaussianEnd.Override(52); dof.gaussianMaxRadius.Override(3.2f); dof.highQualitySampling.Override(true);
            var ca = prof.Add<ColorAdjustments>(true); ca.postExposure.Override(0.25f); ca.contrast.Override(14); ca.saturation.Override(16);
            ca.colorFilter.Override(new Color(1f, 0.97f, 0.92f));
            var tm = prof.Add<Tonemapping>(true); tm.mode.Override(TonemappingMode.Neutral);
            var wb = prof.Add<WhiteBalance>(true); wb.temperature.Override(8);
            var sh = prof.Add<ShadowsMidtonesHighlights>(true);
            sh.shadows.Override(new Vector4(0.9f, 0.95f, 1.1f, -0.1f)); sh.highlights.Override(new Vector4(1.1f, 1.04f, 0.92f, 0.1f));
            vol.sharedProfile = prof;
            foreach (var c in prof.components) AssetDatabase.AddObjectToAsset(c, prof);
            EditorUtility.SetDirty(prof); AssetDatabase.SaveAssets();
        }

        public static void BuildPlayer()
        {
            var args = System.Environment.GetCommandLineArgs();
            var i = System.Array.IndexOf(args, "-out");
            var exe = i >= 0 ? args[i + 1] : "Build/Echo.exe";
            var rep = BuildPipeline.BuildPlayer(new[] { ScenePath }, exe, BuildTarget.StandaloneWindows64, BuildOptions.None);
            Debug.Log("[Echo] player build " + rep.summary.result);
        }

        // ---------------------------------------------------------------- screenshots
        public static void Capture()
        {
            EditorSceneManager.OpenScene(ScenePath);
            var cam = Camera.main;
            var args = System.Environment.GetCommandLineArgs();
            string Arg(string k, string d) { var i = System.Array.IndexOf(args, k); return i >= 0 && i + 1 < args.Length ? args[i + 1] : d; }
            var outDir = Arg("-out", "shots"); Directory.CreateDirectory(outDir);
            int w = int.Parse(Arg("-w", "1920")), h = int.Parse(Arg("-h", "1080"));
            var shots = new[] { ("plaza", new Vector3(0, 0, -3)), ("ruins", new Vector3(24, 0, -8)), ("village", new Vector3(-8, 0, 6)) };
            foreach (var (name, pos) in shots)
            {
                var p = FindPlayer(); if (p && name == "plaza") pos.Set(p.position.x, 0, p.position.z);
                var off = new Vector3(0, Dist * Mathf.Sin(Pitch * Mathf.Deg2Rad), -Dist * Mathf.Cos(Pitch * Mathf.Deg2Rad));
                cam.transform.position = pos + off;
                var rt = new RenderTexture(w, h, 24, RenderTextureFormat.DefaultHDR); cam.targetTexture = rt;
                for (int i = 0; i < 2; i++) cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
                File.WriteAllBytes(Path.Combine(outDir, name + ".png"), tex.EncodeToPNG());
                cam.targetTexture = null; RenderTexture.active = null; Object.DestroyImmediate(rt);
            }
            var stack = VolumeManager.instance.stack;
            Debug.Log($"[Echo] vignette={stack.GetComponent<Vignette>().intensity.value} dof={stack.GetComponent<DepthOfField>().mode.value} pp={cam.GetUniversalAdditionalCameraData().renderPostProcessing} rp={GraphicsSettings.currentRenderPipeline}");
            Debug.Log("[Echo] captured to " + outDir);
        }

        static Transform FindPlayer() { var g = GameObject.Find("human_adventurer"); return g ? g.transform : null; }
    }
}
