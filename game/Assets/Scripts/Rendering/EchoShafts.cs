using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace EchoDemo
{
    /// <summary>Daytime geometry light shafts (task 3 / module S5): a small pool of soft additive golden sunbeam ribbons that lie
    /// along the sun direction — filtering through tree crowns and past high eaves — and fade gently onto the ground.
    /// Tuned with high cell resolution and soft edge feathering so shafts read as gossamer golden sunlight with zero hard edges.</summary>
    public sealed class EchoShafts : MonoBehaviour
    {
        const string ShaderName = "Echo/LightShaft";

        // ---- timing / pool
        const float ScanDelaySeconds = 1.5f;    // let the scene finish building before walking it
        const float ReviewInterval = 0.5f;      // how often the pool is re-picked around the camera
        const int MaxPoolSize = 32;             // hard cap on pooled beams, whatever MaxShafts says
        const float FadeNear = 12f;             // inside this distance (down to nearCamFade) a beam is at full strength

        // ---- beam shape
        const float SkyLift = 1.6f;             // beam starts above the crown / eave so it reads as filtering from the sky
        const float MinBeamSlope = 0.3f;        // a beam never lies flatter than this
        const float MinBeamLength = 1.5f;
        const float DuskFadeLow = 0.28f;        // sun elevation at which the shafts fade out at dusk
        const float DuskFadeSpan = 0.15f;
        const float PeakWidthHours = 2.4f;      // half-width of the morning / afternoon peaks
        const float DayEdgeHours = 1.1f;        // sunrise / sunset ramp

        // ---- what qualifies as an anchor
        const float MinAnchorHeight = 3.8f;     // tall canopies and high gables only
        const float MinBuildingWidth = 1.8f;
        const float MaxBuildingWidth = 16f;     // cliffs, terraces and the whole terrain are not beams
        const int MaxAnchors = 512;

        static readonly int IntensityId = Shader.PropertyToID("_Intensity");
        static readonly int ColorId = Shader.PropertyToID("_Color");
        static readonly int ModeId = Shader.PropertyToID("_Mode");
        static readonly int CellsId = Shader.PropertyToID("_Cells");
        static readonly int SoftId = Shader.PropertyToID("_Soft");

        enum AnchorKind { Canopy, Eave }

        sealed class Anchor
        {
            public int sceneHandle;
            public Transform source;
            public Vector3 top;
            public float minY;
            public float widthScale;
            public float strength;
            public AnchorKind kind;
        }

        sealed class Slot
        {
            public Transform body;
            public Material material;
            public Anchor anchor;
        }

        static EchoShafts instance;

        readonly List<Anchor> anchors = new List<Anchor>();
        readonly List<Slot> slots = new List<Slot>();
        readonly HashSet<int> scannedSceneHandles = new HashSet<int>();
        readonly int[] picked = new int[MaxPoolSize];
        readonly float[] pickedDistance = new float[MaxPoolSize];

        Shader shader;
        Material shaftTemplate;
        Mesh ribbons;
        Light sun;
        Camera viewCamera;
        bool skipped;
        float nextReviewAt;

        Vector3 lastUp = new Vector3(0.541f, 0.588f, 0.601f);
        Vector3 beamUp = Vector3.up;
        float beamElevation = 0.588f;

        public static void Install()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (!string.Equals(args[i], "-noshafts", StringComparison.OrdinalIgnoreCase)) continue;
                Debug.Log("[EchoShafts] disabled by -noshafts");
                return;
            }

            if (instance || FindFirstObjectByType<EchoShafts>()) return;
            new GameObject("EchoShafts Runtime").AddComponent<EchoShafts>();
        }

        void Awake()
        {
            if (instance && instance != this)
            {
                Destroy(gameObject);
                return;
            }

            instance = this;
            DontDestroyOnLoad(gameObject);
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
        }

        IEnumerator Start()
        {
            shaftTemplate = Resources.Load<Material>("EchoLightShaft");
            shader = shaftTemplate ? shaftTemplate.shader : Shader.Find(ShaderName);
            if (!shader)
            {
                Debug.Log("[EchoShafts] shader " + ShaderName + " is not available, skipped.");
                Skip();
                yield break;
            }

            for (float w = 0f; w < 90f; w += 0.5f) { UpdateSun(); if (sun) break; yield return new WaitForSecondsRealtime(0.5f); }
            UpdateSun();
            if (!sun)
            {
                Debug.Log("[EchoShafts] no directional sun in this scene, skipped.");
                Skip();
                yield break;
            }

            ribbons = BuildRibbonMesh();
            if (!ribbons)
            {
                Skip();
                yield break;
            }

            yield return new WaitForSecondsRealtime(ScanDelaySeconds);
            for (int i = 0; i < SceneManager.sceneCount; i++) ScanScene(SceneManager.GetSceneAt(i));
            Reevaluate();
        }

        void OnDestroy()
        {
            for (int i = 0; i < slots.Count; i++) if (slots[i] != null && slots[i].material) Destroy(slots[i].material);
            slots.Clear();
            if (instance != this) return;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            if (ribbons) Destroy(ribbons);
            instance = null;
        }

        void Skip() { skipped = true; enabled = false; }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode) { if (!skipped && enabled) StartCoroutine(ScanAfterDelay(scene)); }

        IEnumerator ScanAfterDelay(Scene scene)
        {
            yield return new WaitForSecondsRealtime(ScanDelaySeconds);
            ScanScene(scene);
            Reevaluate();
        }

        void OnSceneUnloaded(Scene scene)
        {
            scannedSceneHandles.Remove(scene.handle);
            for (int i = anchors.Count - 1; i >= 0; i--)
                if (anchors[i].sceneHandle == scene.handle) anchors.RemoveAt(i);
            for (int i = 0; i < slots.Count; i++) slots[i].anchor = null;
        }

        void LateUpdate()
        {
            if (skipped || !ribbons) return;
            UpdateSun();
            if (Time.unscaledTime >= nextReviewAt)
            {
                nextReviewAt = Time.unscaledTime + ReviewInterval;
                Reevaluate();
            }
            Apply();
        }

        void UpdateSun()
        {
            if (!sun) sun = FindSun();
            if (sun && sun.type == LightType.Directional && sun.isActiveAndEnabled)
            {
                Vector3 up = -sun.transform.forward;
                if (up.sqrMagnitude > 1e-6f)
                {
                    up.Normalize();
                    lastUp = up;
                    beamElevation = up.y;
                }
            }

            beamUp = lastUp;
            beamUp.y = Mathf.Max(MinBeamSlope, beamUp.y);
            beamUp.Normalize();
        }

        static Light FindSun()
        {
            Light sun = RenderSettings.sun;
            if (sun && sun.type == LightType.Directional && sun.isActiveAndEnabled) return sun;
            Light[] lights = FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            for (int i = 0; i < lights.Length; i++)
                if (lights[i] && lights[i].type == LightType.Directional && lights[i].isActiveAndEnabled) return lights[i];
            return null;
        }

        static float DuskFactor(float elevation) => Mathf.Clamp01((elevation - DuskFadeLow) / DuskFadeSpan);

        static float DayStrength(float hour)
        {
            float start = EchoLightLookSettings.ShaftDayStartHour, end = EchoLightLookSettings.ShaftDayEndHour;
            if (end <= start || hour <= start || hour >= end) return 0f;

            float rise = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((hour - start) / DayEdgeHours));
            float set = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((end - hour) / DayEdgeHours));
            float morning = Mathf.Exp(-Square((hour - EchoLightLookSettings.ShaftMorningPeakHour) / PeakWidthHours));
            float afternoon = Mathf.Exp(-Square((hour - EchoLightLookSettings.ShaftAfternoonPeakHour) / PeakWidthHours));
            float peak = Mathf.Clamp01(morning + afternoon);
            return Mathf.Min(rise, set) * Mathf.Lerp(Mathf.Clamp01(EchoLightLookSettings.ShaftNoonFloor), 1f, peak);
        }

        static float Square(float value) => value * value;

        void ScanScene(Scene scene)
        {
            if (skipped || anchors.Count >= MaxAnchors) return;
            if (!scene.IsValid() || !scene.isLoaded || scannedSceneHandles.Contains(scene.handle)) return;
            scannedSceneHandles.Add(scene.handle);

            MeshRenderer[] renderers = FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            int canopies = 0, eaves = 0;
            for (int i = 0; i < renderers.Length && anchors.Count < MaxAnchors; i++)
            {
                MeshRenderer renderer = renderers[i];
                if (!renderer || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                if (renderer.gameObject.scene.handle != scene.handle) continue;

                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                Mesh mesh = filter ? filter.sharedMesh : null;
                if (!mesh || Ignored(mesh.name)) continue;

                Bounds bounds = renderer.bounds;
                if (bounds.size.y < MinAnchorHeight) continue;

                if (IsTree(renderer, mesh))
                {
                    float widthScale = Mathf.Clamp(Mathf.Max(bounds.extents.x, bounds.extents.z) * 0.38f, 0.8f, 1.65f);
                    AddAnchor(renderer, TopPoint(bounds, 0.85f), bounds.min.y, widthScale, 1f, AnchorKind.Canopy);
                    canopies++;
                    continue;
                }

                // Only taller buildings/gables cast subtle eave sun-shafts; daytime cottage wall windows are skipped so beams never look artificial.
                if (bounds.size.y < 4.4f) continue;
                float wide = Mathf.Max(bounds.size.x, bounds.size.z);
                float thin = Mathf.Min(bounds.size.x, bounds.size.z);
                if (wide > MaxBuildingWidth || thin < MinBuildingWidth) continue;

                float strength = Strength(renderer) * 0.85f;
                AddAnchor(renderer, TopPoint(bounds, 0.15f), bounds.min.y, 0.8f, strength, AnchorKind.Eave);
                eaves++;
            }

            Debug.Log($"[EchoShafts] scanned '{scene.name}': canopies={canopies}, eaves={eaves}, anchors={anchors.Count}.");
        }

        static bool Ignored(string meshName)
        {
            return Contains(meshName, "rock") || Contains(meshName, "stone") || Contains(meshName, "cliff") ||
                   Contains(meshName, "bush") || Contains(meshName, "grass") || Contains(meshName, "flower") ||
                   Contains(meshName, "wheat") || Contains(meshName, "herb") || Contains(meshName, "river") ||
                   Contains(meshName, "water") || Contains(meshName, "walkway") || Contains(meshName, "rail") ||
                   Contains(meshName, "shadow") || Contains(meshName, "terrain") || Contains(meshName, "sky") ||
                   Contains(meshName, "plinth") || Contains(meshName, "moss");
        }

        static bool IsTree(MeshRenderer renderer, Mesh mesh)
        {
            string meshName = mesh ? mesh.name : string.Empty;
            if (Contains(meshName, "bark") || Contains(meshName, "trunk")) return false;
            if (meshName.StartsWith("tree_", StringComparison.OrdinalIgnoreCase) ||
                meshName.StartsWith("tree.", StringComparison.OrdinalIgnoreCase) ||
                Contains(meshName, "leaves") || Contains(meshName, "leaf") || Contains(meshName, "canopy"))
                return true;

            string objectName = renderer ? renderer.name : string.Empty;
            return Contains(objectName, "crown") || Contains(objectName, "canopy") ||
                   Contains(objectName, "leaves") || Contains(objectName, "foliage");
        }

        static bool Contains(string value, string token)
        {
            return !string.IsNullOrEmpty(value) && value.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static float Strength(UnityEngine.Object source)
        {
            int id = source ? source.GetInstanceID() : 0;
            return 0.7f + Mathf.Abs(id % 311) / 311f * 0.3f;
        }

        Vector3 TopPoint(Bounds bounds, float inset)
        {
            Vector3 towardSun = SunAzimuth();
            float reach = Mathf.Min(bounds.extents.x, bounds.extents.z) * 0.35f;
            return new Vector3(bounds.center.x + towardSun.x * reach, bounds.max.y - inset, bounds.center.z + towardSun.z * reach);
        }

        Vector3 SunAzimuth()
        {
            Vector3 flat = new Vector3(lastUp.x, 0f, lastUp.z);
            return flat.sqrMagnitude > 1e-4f ? flat.normalized : Vector3.right;
        }

        void AddAnchor(MeshRenderer source, Vector3 top, float minY, float widthScale, float strength, AnchorKind kind)
        {
            if (anchors.Count >= MaxAnchors) return;
            anchors.Add(new Anchor
            {
                sceneHandle = source.gameObject.scene.handle,
                source = source.transform,
                top = top,
                minY = minY,
                widthScale = widthScale,
                strength = strength,
                kind = kind
            });
        }

        void Reevaluate()
        {
            for (int a = anchors.Count - 1; a >= 0; a--)
                if (!anchors[a].source) anchors.RemoveAt(a);

            Camera camera = viewCamera ? viewCamera : (viewCamera = Camera.main);
            Vector3 eye = camera ? camera.transform.position : Vector3.zero;
            int wanted = Mathf.Clamp(EchoLightLookSettings.MaxShafts, 0, Mathf.Min(MaxPoolSize, anchors.Count));

            for (int i = 0; i < wanted; i++) { picked[i] = -1; pickedDistance[i] = float.MaxValue; }
            if (wanted > 0)
            {
                float maxDistanceSqr = Mathf.Max(1f, EchoLightLookSettings.MaxLightDistance);
                maxDistanceSqr *= maxDistanceSqr;
                for (int a = 0; a < anchors.Count; a++)
                {
                    Anchor anchor = anchors[a];
                    // Prefer natural tree canopies slightly over roof eaves.
                    float weight = anchor.kind == AnchorKind.Eave ? 1.35f : 1f;
                    float distance = (anchor.top - eye).sqrMagnitude * weight;
                    if (distance > maxDistanceSqr || distance >= pickedDistance[wanted - 1]) continue;
                    int k = wanted - 1;
                    while (k > 0 && pickedDistance[k - 1] > distance)
                    {
                        pickedDistance[k] = pickedDistance[k - 1];
                        picked[k] = picked[k - 1];
                        k--;
                    }
                    pickedDistance[k] = distance;
                    picked[k] = a;
                }
            }

            for (int i = 0; i < wanted; i++)
            {
                Slot slot = EnsureSlot(i);
                int index = picked[i];
                slot.anchor = index >= 0 ? anchors[index] : null;
                if (slot.anchor == null) Deactivate(slot);
            }
            for (int i = wanted; i < slots.Count; i++)
            {
                slots[i].anchor = null;
                Deactivate(slots[i]);
            }
        }

        Slot EnsureSlot(int index)
        {
            while (slots.Count <= index) slots.Add(CreateSlot(slots.Count));
            return slots[index];
        }

        Slot CreateSlot(int index)
        {
            GameObject go = new GameObject("EchoShaft " + index);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = Vector3.zero;
            go.AddComponent<MeshFilter>().sharedMesh = ribbons;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = CreateMaterial();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            go.SetActive(false);
            return new Slot { body = go.transform, material = renderer.sharedMaterial, anchor = null };
        }

        Material CreateMaterial()
        {
            Material material = shaftTemplate ? new Material(shaftTemplate) : new Material(shader);
            material.name = "EchoShaft (runtime)";
            material.SetColor(ColorId, EchoLightLookSettings.ShaftColor);
            material.SetFloat(ModeId, 0f);                                   // 0 = sun shaft streaks
            material.SetFloat(SoftId, 2.4f);                                 // wide feathered lateral & vertical falloff, zero hard edges
            material.SetVector(CellsId, new Vector4(80f, 160f, 0f, 0f));     // fine grid so beams look smooth and golden instead of blocky
            material.SetFloat(IntensityId, 0f);
            return material;
        }

        static Mesh BuildRibbonMesh()
        {
            const int ribbonsCount = 2;
            Vector3[] vertices = new Vector3[ribbonsCount * 4];
            Vector2[] uv = new Vector2[ribbonsCount * 4];
            int[] triangles = new int[ribbonsCount * 6];
            for (int i = 0; i < ribbonsCount; i++)
            {
                float angle = Mathf.PI * i / ribbonsCount;
                float dx = Mathf.Cos(angle) * 0.5f, dz = Mathf.Sin(angle) * 0.5f;
                int v = i * 4;
                vertices[v] = new Vector3(-dx, 0f, -dz);
                vertices[v + 1] = new Vector3(dx, 0f, dz);
                vertices[v + 2] = new Vector3(-dx, 1f, -dz);
                vertices[v + 3] = new Vector3(dx, 1f, dz);
                uv[v] = new Vector2(0f, 0f);
                uv[v + 1] = new Vector2(1f, 0f);
                uv[v + 2] = new Vector2(0f, 1f);
                uv[v + 3] = new Vector2(1f, 1f);
                int t = i * 6;
                triangles[t] = v; triangles[t + 1] = v + 2; triangles[t + 2] = v + 1;
                triangles[t + 3] = v + 1; triangles[t + 4] = v + 2; triangles[t + 5] = v + 3;
            }

            Mesh mesh = new Mesh { name = "EchoShaftRibbons" };
            mesh.vertices = vertices;
            mesh.uv = uv;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        void Apply()
        {
            if (EchoCamera.RoomActive && !EchoWorldState.InBattle)
            {
                for (int i = 0; i < slots.Count; i++) Deactivate(slots[i]);
                return;
            }

            Camera camera = viewCamera ? viewCamera : (viewCamera = Camera.main);
            Vector3 eye = camera ? camera.transform.position : Vector3.zero;
            float strength = EchoLightLookSettings.ShaftIntensity * DayStrength(EchoClock.Hour) * DuskFactor(beamElevation);
            float width = Mathf.Max(0.15f, EchoLightLookSettings.ShaftWidth);
            float far = Mathf.Max(FadeNear + 1f, EchoLightLookSettings.MaxLightDistance);

            for (int i = 0; i < slots.Count; i++)
            {
                Slot slot = slots[i];
                Anchor anchor = slot.anchor;
                if (anchor == null || strength <= 0.002f) { Deactivate(slot); continue; }

                float distance = Vector3.Distance(anchor.top, eye);
                float nearCamFade = Mathf.SmoothStep(3.5f, 8.5f, distance);
                float farFade = 1f - Mathf.Clamp01((distance - FadeNear) / (far - FadeNear));
                float intensity = strength * anchor.strength * nearCamFade * farFade;
                if (intensity <= 0.002f) { Deactivate(slot); continue; }

                Vector3 start = anchor.top + beamUp * SkyLift;
                float length = Mathf.Min(EchoLightLookSettings.ShaftLength, DropLength(start, anchor));
                if (length < MinBeamLength) { Deactivate(slot); continue; }

                slot.material.SetColor(ColorId, EchoLightLookSettings.ShaftColor);
                slot.material.SetFloat(IntensityId, intensity);
                slot.body.SetPositionAndRotation(start - beamUp * length, Quaternion.FromToRotation(Vector3.up, beamUp));
                float beamWidth = width * anchor.widthScale;
                slot.body.localScale = new Vector3(beamWidth, length, beamWidth);
                if (!slot.body.gameObject.activeSelf) slot.body.gameObject.SetActive(true);
            }
        }

        static void Deactivate(Slot slot)
        {
            if (slot.body && slot.body.gameObject.activeSelf) slot.body.gameObject.SetActive(false);
        }

        float DropLength(Vector3 start, Anchor anchor)
        {
            // Support both Valley terrain and off-origin stages (such as BattleStage at x = -750).
            bool offValley = Mathf.Abs(start.x - EchoTerrain.BattleStageCenter.x) < 220f;
            if (offValley)
            {
                float stageGround = Mathf.Min(anchor.minY, EchoTerrain.BattleStageCenter.y);
                return Mathf.Max(0f, (start.y - stageGround) / Mathf.Max(0.05f, beamUp.y));
            }

            float length = (start.y - EchoTerrain.Ground(start.x, start.z)) / Mathf.Max(0.05f, beamUp.y);
            for (int i = 0; i < 2; i++)
            {
                Vector3 foot = start - beamUp * length;
                float ground = EchoTerrain.Ground(foot.x, foot.z);
                length = (start.y - ground) / Mathf.Max(0.05f, beamUp.y);
            }
            return Mathf.Max(0f, length);
        }
    }
}
