using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace EchoDemo.Editor.WorldPcg
{
    /// <summary>Assembles a GridRoom Box-Garden scene (Room 01: Home Homestead & Suburban Road)
    /// obeying all 5 HD-2D composition rules: 0/90 orthogonality & south-facing doors, sandwich DoF framing,
    /// hard architectural edges, pool-of-light theatrical lighting, and vertical storytelling.</summary>
    public static partial class GridRoomBuilder
    {
        static void SetupCinemaLightingAndCamera(GridRoomPlan plan, Transform parent, Transform playerTarget, EchoDayNightProfile dayNight)
        {
            // Crisp sunlit woodland diorama lighting matching OT2 luminance curve & breathable forest shade (restrained grading):
            var sunGo = new GameObject("RoomSunLight");
            sunGo.transform.SetParent(parent, false);
            sunGo.transform.position = Vector3.zero;
            sunGo.transform.rotation = Quaternion.Euler(37f, 44f, 0f);
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            sun.shadowResolution = LightShadowResolution.VeryHigh;
            RenderSettings.sun = sun;

            ConfigureGpuLightmappingAndProbes(plan, parent);

            Vector2 cookieSize = new Vector2(62f, 50f);
            var cookieTex = BuildOrLoadCanopyCookie(sunGo.transform, cookieSize);
            if (cookieTex)
            {
                sun.cookie = cookieTex;
                var sud = sunGo.GetComponent<UniversalAdditionalLightData>() ?? sunGo.AddComponent<UniversalAdditionalLightData>();
                sud.lightCookieSize = cookieSize;
            }
            var cloudCookie = sunGo.AddComponent<EchoRoomCloudCookie>();
            cloudCookie.canopyMask = cookieTex;
            cloudCookie.canopyWeight = 0.88f;
            cloudCookie.cloudStrength = 0.74f;
            cloudCookie.cloudCoverage = 0.50f;
            cloudCookie.cloudTiling = 2.2f;
            cloudCookie.driftSpeed = 1.0f;
            cloudCookie.editModeTime = 11.5f;
            cloudCookie.cookieWorldSize = cookieSize;

            var bounceGo = new GameObject("RoomGoldenBounce");
            bounceGo.transform.SetParent(parent, false);
            var bounce = bounceGo.AddComponent<EchoBounce>();
            bounce.ApplyBounce();

            var forestSkyMat = EchoForestSkyEditor.GetOrCreateForestSkyMaterial();
            if (forestSkyMat)
            {
                RenderSettings.skybox = forestSkyMat;
                var skyDriverGo = new GameObject("ForestSkyDriver");
                skyDriverGo.transform.SetParent(parent, false);
                var skyDriver = skyDriverGo.AddComponent<EchoForestSkyDriver>();
                skyDriver.skyMaterial = forestSkyMat;
                skyDriver.syncFromEchoTimeOfDay = false;
                skyDriver.ApplyNow(force: true);
            }

            var volGo = new GameObject("RoomCinemaVolume");
            volGo.transform.SetParent(parent, false);
            var vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 30f;

            // Per-zone local URP Volumes kept lower than global cinema grade so twilight-gold look stays cohesive
            CreateRoomZoneVolume("ZoneVolume_OutdoorPlaza", EchoZoneKind.Outdoor, new Vector3(0f, 2f, 14f), new Vector3(36f, 10f, 20f), 4.0f, 10f, parent);
            CreateRoomZoneVolume("ZoneVolume_ForestEdge", EchoZoneKind.Forest, new Vector3(14f, 2f, 26f), new Vector3(22f, 10f, 18f), 4.5f, 12f, parent);

            // Wider diorama perspective framing cottage + well, central clearing + steps, upper-right oaks & forest horizon
            float cs = GridRoomPlan.CellSize;
            float halfX = plan.width * cs * 0.5f;
            float maxZ = plan.depth * cs;

            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            camGo.transform.SetParent(parent, false);
            camGo.transform.position = new Vector3(-1.0f, 11.8f, -16.6f);
            camGo.transform.rotation = Quaternion.Euler(21.5f, 0f, 0f);
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 23.0f;
            cam.nearClipPlane = 0.5f;
            cam.farClipPlane = 300f;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.transparencySortMode = TransparencySortMode.CustomAxis;
            cam.transparencySortAxis = Vector3.forward;
            var camData = camGo.AddComponent<UniversalAdditionalCameraData>();
            EchoDayNightEditor.ConfigureRoom(camData, vol, sun, dayNight);

            var echoCam = camGo.AddComponent<EchoCamera>();
            echoCam.target = playerTarget;
            echoCam.offset = new Vector3(0f, 11.8f, -28.0f);
            echoCam.follow = 7.0f;
            echoCam.useRoomBounds = true;
            echoCam.roomWorldBounds = new Vector4(-halfX, halfX, 0f, maxZ);
            echoCam.roomFloorY = 0f;
            echoCam.roomNorthLookMargin = 8.0f;
            echoCam.roomHorizontalSafety = 1.02f;
            echoCam.dofFocusBias = 3.8f;
            echoCam.SnapToTargetInEditor();
            Debug.Log("[GridRoom] " + FitForeground(plan, parent.parent, echoCam));
            BindLightingField(plan, cloudCookie);
            cloudCookie.ForceRender();

            // Top-down inspection camera
            var topGo = new GameObject("RoomOverviewCam");
            topGo.transform.SetParent(parent, false);
            topGo.transform.position = new Vector3(0f, 56f, 18f);
            topGo.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            var topCam = topGo.AddComponent<Camera>();
            topCam.fieldOfView = 50f;
            topCam.farClipPlane = 150f;
            topCam.enabled = false;
            var topData = topGo.AddComponent<UniversalAdditionalCameraData>();
            topData.renderPostProcessing = false;
            topData.requiresDepthOption = CameraOverrideOption.On;
            topData.requiresColorOption = CameraOverrideOption.On;
        }

        static Texture2D BuildOrLoadCanopyCookie(Transform sunTr, Vector2 cookieSize)
        {
            const int size = 512;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];

            Vector2 WorldToCookieUV(Vector3 worldPos)
            {
                Vector3 ls = sunTr.InverseTransformPoint(worldPos);
                float u = Mathf.Repeat(ls.x / cookieSize.x + 0.5f, 1f);
                float v = Mathf.Repeat(ls.y / cookieSize.y + 0.5f, 1f);
                return new Vector2(u, v);
            }

            float WrapBump(float u, float v, Vector2 c, float rx, float ry)
            {
                float du = Mathf.Abs(Mathf.DeltaAngle(u * 360f, c.x * 360f)) / 360f / rx;
                float dv = Mathf.Abs(Mathf.DeltaAngle(v * 360f, c.y * 360f)) / 360f / ry;
                return Mathf.Exp(-(du * du + dv * dv));
            }

            // Separate gaps in the canopy above the porch, path and uphill trail.
            // Anchor openings in light space so each shaft lands on the intended surface.
            Vector2 porch = WorldToCookieUV(new Vector3(-9.3f, 0.8f, 11.9f));
            Vector2 path = WorldToCookieUV(new Vector3(-2.1f, 0.0f, 10.9f));
            Vector2 bend = WorldToCookieUV(new Vector3(6.0f, 0.0f, 12.0f));
            Vector2 trail = WorldToCookieUV(new Vector3(-0.4f, 1.25f, 19.8f));
            Vector2 near = WorldToCookieUV(new Vector3(2.5f, 0.0f, 5.2f));

            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (x + 0.5f) / size;
                float v = (y + 0.5f) / size;
                float gap = Mathf.Max(WrapBump(u, v, porch, 0.046f, 0.042f),
                                      WrapBump(u, v, path, 0.055f, 0.035f));
                gap = Mathf.Max(gap, WrapBump(u, v, bend, 0.037f, 0.031f) * 0.81f);
                gap = Mathf.Max(gap, WrapBump(u, v, trail, 0.046f, 0.048f));
                gap = Mathf.Max(gap, WrapBump(u, v, near, 0.036f, 0.021f) * 0.58f);

                // Break up the penumbra at branch and leaf scales, keeping the centres clear.
                float sx = u * cookieSize.x, sy = v * cookieSize.y;
                float branches = Mathf.PerlinNoise(sx * 0.84f, sy * 0.84f) - 0.5f;
                float leaves = Mathf.PerlinNoise(sx * 2.9f, sy * 2.9f) - 0.5f;
                float edge = Mathf.SmoothStep(0f, 1f, gap * 5f);
                float light = gap + edge * (branches * 0.95f + leaves * 0.50f);
                float val = Mathf.SmoothStep(0.04f, 1f, Mathf.InverseLerp(0.14f, 0.78f, light));
                pixels[y * size + x] = new Color(val, val, val, val);
            }

            tex.SetPixels(pixels);
            tex.Apply();
            File.WriteAllBytes(Path.GetFullPath(CanopyCookiePath), tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(CanopyCookiePath, ImportAssetOptions.ForceUpdate);
            var ti = AssetImporter.GetAtPath(CanopyCookiePath) as TextureImporter;
            if (ti)
            {
                ti.textureType = TextureImporterType.Default;
                ti.sRGBTexture = false;
                ti.wrapMode = TextureWrapMode.Repeat;
                ti.filterMode = FilterMode.Bilinear;
                ti.mipmapEnabled = false;
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(CanopyCookiePath);
        }

        static void ConfigureGpuLightmappingAndProbes(GridRoomPlan plan, Transform parent)
        {
            if (!Lightmapping.TryGetLightingSettings(out var ls) || !ls)
            {
                ls = new LightingSettings { name = "Room01_GpuLighting" };
                Lightmapping.lightingSettings = ls;
            }
            ls.lightmapper = LightingSettings.Lightmapper.ProgressiveGPU;
            ls.bakedGI = true;
            ls.realtimeGI = false;
            ls.indirectScale = 1.25f;

            var probeGo = new GameObject("Room01_LightProbes");
            probeGo.transform.SetParent(parent, false);
            var lpg = probeGo.AddComponent<LightProbeGroup>();
            var probes = new List<Vector3>();
            float halfX = plan.width * GridRoomPlan.CellSize * 0.45f;
            float maxZ = plan.depth * GridRoomPlan.CellSize * 0.9f;
            for (float x = -halfX; x <= halfX; x += 6f)
            for (float z = 4f; z <= maxZ; z += 6f)
            {
                probes.Add(new Vector3(x, 0.9f, z));
                probes.Add(new Vector3(x, 3.8f, z));
            }
            lpg.probePositions = probes.ToArray();
        }

        static void CreateSunDustMotes(Transform parent)
        {
            var go = new GameObject("SunDustMotes");
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(2.5f, 1.2f, 15.0f);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(4.5f, 7.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.08f, 0.22f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.11f);
            main.startColor = new Color(1.0f, 0.90f, 0.45f, 0.72f);
            main.maxParticles = 110;
            main.prewarm = true;

            var emission = ps.emission;
            emission.rateOverTime = 18f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(18f, 2.8f, 14f);

            var psr = go.GetComponent<ParticleSystemRenderer>();
            var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh && psr)
            {
                var mat = new Material(sh) { name = "Room01_DustMoteMat" };
                mat.SetColor("_BaseColor", new Color(2.0f, 1.65f, 0.75f, 0.72f));
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 2f); // Additive
                psr.sharedMaterial = mat;
            }
        }

        static void CreateChimneySmoke(Vector3 pos, Transform parent)
        {
            var go = new GameObject("ChimneySmoke");
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(3.0f, 4.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.35f, 0.60f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.28f, 0.55f);
            main.startColor = new Color(0.88f, 0.90f, 0.94f, 0.28f);
            main.gravityModifier = -0.06f;
            main.maxParticles = 32;
            main.prewarm = true;

            var emission = ps.emission;
            emission.rateOverTime = 6f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 12f;
            shape.radius = 0.16f;
            shape.rotation = new Vector3(-90f, 25f, 0f);

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(0.25f);
            vel.z = new ParticleSystem.MinMaxCurve(0.18f);

            var psr = go.GetComponent<ParticleSystemRenderer>();
            var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh && psr)
            {
                var smokeTex = BuildOrLoadSoftSmokeTex();
                var mat = new Material(sh) { name = "Room01_ChimneySmokeMat" };
                if (smokeTex && mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", smokeTex);
                mat.SetColor("_BaseColor", new Color(0.84f, 0.87f, 0.92f, 0.34f));
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f); // Alpha blend
                mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.renderQueue = (int)RenderQueue.Transparent;
                EditorUtility.SetDirty(mat);
                psr.sharedMaterial = mat;
            }
            ps.Play();
            if (!Application.isPlaying)
                ps.Simulate(3.0f, true, true);
        }

        static Texture2D BuildOrLoadSoftSmokeTex()
        {
            const string path = "Assets/Valley/Pcg/Rooms/Room01_SmokeTex.png";
            const int N = 16;
            var t = new Texture2D(N, N, TextureFormat.RGBA32, false);
            var px = new Color[N * N];
            for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = (x + 0.5f) / (N * 0.5f) - 1f;
                float dy = (y + 0.5f) / (N * 0.5f) - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - Mathf.SmoothStep(0.25f, 0.95f, d));
                px[y * N + x] = new Color(1f, 1f, 1f, a);
            }
            t.SetPixels(px);
            t.Apply();
            File.WriteAllBytes(Path.GetFullPath(path), t.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti)
            {
                ti.alphaIsTransparency = true;
                ti.filterMode = FilterMode.Point;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static Bounds ComputeInstanceRendererBounds(GameObject inst, Vector3 fallbackCenter, Vector3 fallbackSize)
        {
            Physics.SyncTransforms();
            var renderers = inst.GetComponentsInChildren<Renderer>(true);
            bool hasBounds = false;
            Bounds wb = new Bounds(fallbackCenter, fallbackSize);
            foreach (var r in renderers)
            {
                if (!r || !r.enabled) continue;
                if (!hasBounds) { wb = r.bounds; hasBounds = true; }
                else wb.Encapsulate(r.bounds);
            }
            return wb;
        }


        static void CreateRoomZoneVolume(
            string name,
            EchoZoneKind kind,
            Vector3 center,
            Vector3 size,
            float blendDistance,
            float priority,
            Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = center;

            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = size;

            var vol = go.AddComponent<Volume>();
            vol.isGlobal = false;
            vol.sharedProfile = EchoZoneVolumeEditor.GetOrCreateProfile(kind);

            var zone = go.AddComponent<EchoZoneVolume>();
            zone.zoneKind = kind;
            zone.blendDistance = blendDistance;
            zone.priority = priority;
            zone.ApplySettings();
        }


        static void CreatePointLight(string name, Vector3 pos, Color color, float intensity, float range, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
        }

        /// <summary>Rebuilds Room 01, validates floating models &amp; project architecture, and captures 1920x1080 Main Camera frame.</summary>
    }
}
