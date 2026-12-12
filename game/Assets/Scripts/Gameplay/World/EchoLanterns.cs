using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace EchoDemo
{
    /// <summary>
    /// Warm environmental lighting built after scene construction (handbook §5791).
    /// <para>Lamps and windows are found by scanning the hierarchy: any transform named lamp/lantern/torch/candle,
    /// any window-named transform or window-named submesh material, and — for the village houses whose windows are
    /// baked into one atlas mesh (Quaternius kit, HouseGen GLB) — windows synthesised on the facade that faces the
    /// village centre. Each window gets a warm emissive material clone (only the matched submesh), a cheap ground
    /// pool quad and, for the nearest few, a real point light.</para>
    /// <para>Hours come from <see cref="EchoClock.Hour"/>: off in the day, fading in over the evening hours with a
    /// stable per-window hash offset, fading out again at dawn. <c>-tod dusk</c> / T (<see cref="EchoTimeOfDay.Blend"/>)
    /// forces them on for capture runs. Real point lights still go through <see cref="EchoLightBudget"/>, so the
    /// global cap stays in force. <c>-nolanterns</c> disables the whole component.</para>
    /// </summary>
    public sealed class EchoLanterns : MonoBehaviour
    {
        private const int MaxCandidatesWithLights = 24;
        private const float ReviewInterval = 1f;
        private const float GlowStrength = 3f;
        private const float DuskForceLow = 0.3f, DuskForceHigh = 0.7f;
        private const float LightRetryInterval = 0.5f;
        private const float LitEpsilon = 0.002f;
        private const float LightThreshold = 0.18f;

        private static readonly string[] BuildingTokens =
        {
            "house", "home", "exterior", "inn", "tavern", "barn", "chapel", "church", "cottage", "hut", "tower",
            "guild", "hall", "mill", "屋", "房", "舍", "民居", "农庄", "面包", "药剂", "礼拜", "谷仓", "瞭望", "公会", "旅舍", "客栈", "堂", "仓"
        };

        private static EchoLanterns instance;
        private static Texture2D glowTexture;
        private static Sprite glowSprite;
        private static Material spriteMaterial;
        private static Material additiveMaterial;
        private static Mesh poolMesh;

        private readonly List<Candidate> candidates = new List<Candidate>();
        private readonly HashSet<int> scannedScenes = new HashSet<int>();
        private readonly List<Candidate> ranked = new List<Candidate>();
        private readonly HashSet<Candidate> retained = new HashSet<Candidate>();
        private readonly List<WindowAnchor> windowAnchors = new List<WindowAnchor>();
        private readonly HashSet<int> claimedSlots = new HashSet<int>();
        private readonly List<Vector3> buildingCentres = new List<Vector3>();

        private Camera viewCamera;
        private EchoTimeOfDay duskSource;
        private float nextReviewAt;
        private int heldLights;
        private int namedWindows, meshWindows, syntheticWindows;

        private enum CandidateKind { Lamp, Window }

        private struct WindowAnchor
        {
            public Transform anchor;
            public Vector3 localCenter;
            public Renderer renderer;
            public int slot;
            public Material source;
            public bool synthetic;
        }

        private sealed class Candidate
        {
            public Transform target;
            public Transform anchor;
            public CandidateKind kind;
            public int sceneHandle;
            public float noiseSeed;
            public float staggerHours;
            public Color tint;
            public Vector3 lightOffset;
            public Vector3 spriteOffset;
            public Vector3 localCenter;
            public float distanceSqr;
            public GameObject effectRoot;
            public Light pointLight;
            public Transform billboard;
            public SpriteRenderer baseRenderer;
            public Transform pool;
            public MeshRenderer poolRenderer;
            public MaterialPropertyBlock poolBlock;
            public Renderer windowRenderer;
            public int windowSlot = -1;
            public Material windowOriginal;
            public Material windowEmissive;
            public float emissionApplied = -1f;
            public bool poolVisible;
            public float nextLightTryAt;
            public bool hasBudgetReservation;
        }

        public static void Install()
        {
            foreach (string arg in Environment.GetCommandLineArgs())
            {
                if (string.Equals(arg, "-nolanterns", StringComparison.OrdinalIgnoreCase))
                {
                    Debug.Log("[EchoLanterns] disabled by -nolanterns");
                    return;
                }
            }

            if (instance || UnityEngine.Object.FindFirstObjectByType<EchoLanterns>()) return;
            new GameObject("EchoLanterns Runtime").AddComponent<EchoLanterns>();
        }

        private void Awake()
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

        private IEnumerator Start()
        {
            Scene initialScene = SceneManager.GetActiveScene();
            yield return new WaitForSecondsRealtime(1f);
            ScanSceneOnce(initialScene);
            ReevaluateLights();
        }

        private void OnDestroy()
        {
            if (instance != this) return;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            for (int i = 0; i < candidates.Count; i++) { DestroyEffect(candidates[i]); ReleaseCandidate(candidates[i]); }
            candidates.Clear();
            instance = null;
        }

        private void Update()
        {
            if (Time.unscaledTime >= nextReviewAt)
            {
                nextReviewAt = Time.unscaledTime + ReviewInterval;
                ReevaluateLights();
            }

            UpdateVisuals();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            StartCoroutine(ScanAfterDelay(scene));
        }

        private IEnumerator ScanAfterDelay(Scene scene)
        {
            yield return new WaitForSecondsRealtime(1f);
            ScanSceneOnce(scene);
            ReevaluateLights();
        }

        private void OnSceneUnloaded(Scene scene)
        {
            scannedScenes.Remove(scene.handle);
            for (int i = candidates.Count - 1; i >= 0; i--)
            {
                if (candidates[i].sceneHandle != scene.handle) continue;
                DestroyEffect(candidates[i]);
                ReleaseCandidate(candidates[i]);
                candidates.RemoveAt(i);
            }
        }

        // ------------------------------------------------------------------ scanning
        private void ScanSceneOnce(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded || !scannedScenes.Add(scene.handle)) return;

            Transform[] transforms = UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            var matches = new Dictionary<Transform, CandidateKind>();
            for (int i = 0; i < transforms.Length; i++)
            {
                Transform t = transforms[i];
                if (!t || t.gameObject.scene.handle != scene.handle) continue;
                CandidateKind kind;
                if (TryMatch(t.name, out kind)) matches[t] = kind;
            }

            int lampCount = AddLampCandidates(scene, matches);
            int windowCount = AddWindowCandidates(scene);

            Debug.Log($"[EchoLanterns] scanned '{scene.name}': lamps={lampCount}, windows={windowCount} " +
                      $"(named={namedWindows}, mesh={meshWindows}, facade={syntheticWindows}), candidates={candidates.Count}.");
        }

        private static bool TryMatch(string name, out CandidateKind kind)
        {
            if (ContainsIgnoreCase(name, "lamp") || ContainsIgnoreCase(name, "lantern") ||
                ContainsIgnoreCase(name, "torch") || ContainsIgnoreCase(name, "candle"))
            {
                kind = CandidateKind.Lamp;
                return true;
            }

            if (IsWindowName(name))
            {
                kind = CandidateKind.Window;
                return true;
            }

            kind = CandidateKind.Lamp;
            return false;
        }

        private static bool ContainsIgnoreCase(string value, string token)
        {
            return !string.IsNullOrEmpty(value) && value.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsWindowName(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            return ContainsIgnoreCase(value, "window") || ContainsIgnoreCase(value, "glass") ||
                   value.IndexOf('窗', StringComparison.Ordinal) >= 0;
        }

        // ------------------------------------------------------------------ lamps (unchanged behaviour)
        private int AddLampCandidates(Scene scene, Dictionary<Transform, CandidateKind> matches)
        {
            int lampCount = 0;
            foreach (KeyValuePair<Transform, CandidateKind> match in matches)
            {
                Transform target = match.Key;
                CandidateKind kind = match.Value;
                if (kind != CandidateKind.Lamp) continue;
                if (HasSelectedMatchingAncestor(target, kind, matches)) continue;
                if (CountTopLevelMatchingDescendants(target, kind, matches) > 1) continue;

                candidates.Add(MakeLampCandidate(target, scene.handle));
                lampCount++;
            }

            return lampCount;
        }

        private static bool HasSelectedMatchingAncestor(Transform target, CandidateKind kind, Dictionary<Transform, CandidateKind> matches)
        {
            for (Transform parent = target.parent; parent; parent = parent.parent)
            {
                CandidateKind parentKind;
                if (matches.TryGetValue(parent, out parentKind) && parentKind == kind &&
                    CountTopLevelMatchingDescendants(parent, kind, matches) <= 1)
                    return true;
            }

            return false;
        }

        private static int CountTopLevelMatchingDescendants(Transform root, CandidateKind kind, Dictionary<Transform, CandidateKind> matches)
        {
            int count = 0;
            for (int i = 0; i < root.childCount; i++)
                count += CountMatchingBranches(root.GetChild(i), kind, matches);
            return count;
        }

        private static int CountMatchingBranches(Transform node, CandidateKind kind, Dictionary<Transform, CandidateKind> matches)
        {
            CandidateKind nodeKind;
            if (matches.TryGetValue(node, out nodeKind) && nodeKind == kind) return 1;

            int count = 0;
            for (int i = 0; i < node.childCount && count < 2; i++)
                count += CountMatchingBranches(node.GetChild(i), kind, matches);
            return count;
        }

        private static Candidate MakeLampCandidate(Transform target, int sceneHandle)
        {
            Transform anchor = target;
            Vector3 lightOffset;
            Vector3 spriteOffset;

            Transform glowAnchor = FindLampGlowAnchor(target);
            if (glowAnchor)
            {
                anchor = glowAnchor;
                lightOffset = Vector3.up * 0.12f;
                spriteOffset = Vector3.up * 0.18f;
            }
            else
            {
                string lower = target.name.ToLowerInvariant();
                float height = lower.Contains("lamp") ? 1.7f : lower.Contains("lantern") ? 0.55f : lower.Contains("torch") ? 0.45f : 0.25f;
                lightOffset = Vector3.up * height;
                spriteOffset = Vector3.up * (height + 0.12f);
            }

            var candidate = new Candidate
            {
                target = target,
                anchor = anchor,
                kind = CandidateKind.Lamp,
                sceneHandle = sceneHandle,
                noiseSeed = (target.GetInstanceID() & 0x7fffffff) * 0.000137f,
                tint = LampTint(target),
                lightOffset = lightOffset,
                spriteOffset = spriteOffset
            };
            FindLampEmission(candidate);
            return candidate;
        }

        private static void FindLampEmission(Candidate candidate)
        {
            for (Transform node = candidate.target; node; node = node.parent)
            {
                Renderer[] renderers = node.GetComponentsInChildren<Renderer>(true);
                for (int rendererIndex = 0; rendererIndex < renderers.Length; rendererIndex++)
                {
                    Renderer renderer = renderers[rendererIndex];
                    if (!renderer) continue;
                    Material[] materials = renderer.sharedMaterials;
                    for (int slot = 0; slot < materials.Length; slot++)
                    {
                        Material material = materials[slot];
                        if (!material || !ContainsIgnoreCase(material.name, "lamp_emission")) continue;
                        if (!material.HasProperty("_EmissionColor") && !material.HasProperty("_Emission")) continue;
                        candidate.windowRenderer = renderer;
                        candidate.windowSlot = slot;
                        candidate.windowEmissive = MakeEmissive(material);
                        return;
                    }
                }
            }
        }

        private static Color LampTint(Transform target)
        {
            for (Transform node = target; node; node = node.parent)
                if (ContainsIgnoreCase(node.name, "mist") || node.name.IndexOf("雾灯", StringComparison.Ordinal) >= 0)
                    return EchoLightLookSettings.MistColor;
            return EchoLightLookSettings.WarmColor;
        }

        private static Transform FindLampGlowAnchor(Transform root)
        {
            Transform[] descendants = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < descendants.Length; i++)
            {
                Transform t = descendants[i];
                if (t == root) continue;
                string lower = t.name.ToLowerInvariant();
                if (lower.Contains("lampglow") || lower.Contains("wick") || lower.Contains("flame") ||
                    lower == "glow" || lower == "light")
                    return t;
            }

            string rootName = root.name.ToLowerInvariant();
            return rootName.Contains("glow") || rootName.Contains("wick") || rootName.Contains("flame") ? root : null;
        }

        // ------------------------------------------------------------------ windows
        private int AddWindowCandidates(Scene scene)
        {
            windowAnchors.Clear();
            claimedSlots.Clear();
            buildingCentres.Clear();
            namedWindows = meshWindows = syntheticWindows = 0;

            CollectNamedWindows(scene);
            CollectMeshWindows(scene);
            CollectFacadeWindows(scene);

            int added = 0;
            for (int i = 0; i < windowAnchors.Count; i++)
            {
                WindowAnchor anchor = windowAnchors[i];
                if (!anchor.anchor) continue;
                candidates.Add(MakeWindowCandidate(anchor, scene.handle));
                added++;
            }

            return added;
        }

        /// <summary>Windows that exist as their own hierarchy node (hand-made window wall segments, HouseGen
        /// doors/windows, Quaternius prefab parts).</summary>
        private void CollectNamedWindows(Scene scene)
        {
            Transform[] transforms = UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            for (int i = 0; i < transforms.Length; i++)
            {
                Transform t = transforms[i];
                if (!t || t.gameObject.scene.handle != scene.handle) continue;
                if (!IsWindowName(t.name) || HasWindowAncestor(t)) continue;

                Renderer[] renderers = t.GetComponentsInChildren<Renderer>(true);
                for (int rendererIndex = 0; rendererIndex < renderers.Length; rendererIndex++)
                {
                    Renderer renderer = renderers[rendererIndex];
                    if (!renderer) continue;
                    int slot = WindowSlotFor(renderer);
                    Vector3 world = WindowWorldCenter(renderer, slot);
                    AddWindowAnchor(renderer.transform, world, renderer, slot, MaterialAt(renderer, slot), false);
                    namedWindows++;
                }
            }
        }

        /// <summary>Windows baked into a merged house mesh: only their submesh material name can single them out.</summary>
        private void CollectMeshWindows(Scene scene)
        {
            MeshRenderer[] renderers = UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer renderer = renderers[i];
                if (!renderer || renderer.gameObject.scene.handle != scene.handle) continue;

                Material[] materials = renderer.sharedMaterials;
                if (materials == null) continue;
                for (int slot = 0; slot < materials.Length; slot++)
                {
                    Material material = materials[slot];
                    if (!material || !IsWindowName(material.name)) continue;

                    Transform anchor = renderer.transform;
                    if (HasWindowAncestor(anchor)) continue;
                    AddWindowAnchor(anchor, WindowWorldCenter(renderer, slot), renderer, slot, material, false);
                    meshWindows++;
                }
            }
        }

        /// <summary>The village houses are single-atlas meshes: no window submesh or name to grab. Give those houses a
        /// couple of plausible lit windows on the facade that faces the village centre (ValleyMap puts every house
        /// front towards the plaza) so dusk still reads. Nothing is drawn while they are off.</summary>
        private void CollectFacadeWindows(Scene scene)
        {
            MeshRenderer[] renderers = UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);

            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer renderer = renderers[i];
                if (!renderer || renderer.gameObject.scene.handle != scene.handle) continue;
                if (!LooksLikeBuilding(renderer)) continue;
                buildingCentres.Add(renderer.bounds.center);
            }

            Vector3 villageCenter = Vector3.zero;
            if (buildingCentres.Count > 0)
            {
                for (int i = 0; i < buildingCentres.Count; i++) villageCenter += buildingCentres[i];
                villageCenter /= buildingCentres.Count;
            }

            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer renderer = renderers[i];
                if (!renderer || renderer.gameObject.scene.handle != scene.handle) continue;
                if (!LooksLikeBuilding(renderer)) continue;
                if (claimedSlots.Contains(SlotKey(renderer, 0))) continue;
                if (HasWindowAnchorOn(renderer.transform)) continue;

                Bounds bounds = renderer.bounds;
                float height = bounds.size.y;
                if (height < 2.4f) continue;

                Vector3 front = villageCenter - bounds.center;
                front.y = 0f;
                if (front.sqrMagnitude < 0.01f) front = Vector3.back; else front.Normalize();
                Vector3 right = Vector3.Cross(Vector3.up, front);

                float frontExtent = Mathf.Abs(front.x) * bounds.extents.x + Mathf.Abs(front.z) * bounds.extents.z;
                float rightExtent = Mathf.Abs(right.x) * bounds.extents.x + Mathf.Abs(right.z) * bounds.extents.z;

                int floors = height > 5.5f ? 2 : 1;
                for (int floor = 0; floor < floors; floor++)
                {
                    float hash = Hash01(renderer.GetInstanceID() + floor * 7919);
                    float yFraction = floors == 1 ? 0.44f : (floor == 0 ? 0.34f : 0.62f);
                    float side = hash < 0.5f ? -1f : 1f;
                    float lateral = side * (0.16f + hash * 0.16f) * rightExtent;

                    Vector3 point = bounds.center + front * (frontExtent * 0.99f) + right * lateral;
                    point.y = bounds.min.y + height * yFraction;

                    float ground = SafeGroundHeight(point.x, point.z);
                    if (!float.IsNaN(ground) && point.y < ground + 1.1f) point.y = ground + 1.1f;

                    AddWindowAnchor(renderer.transform, point, null, -1, null, true);
                    syntheticWindows++;
                }
            }
        }

        private static bool LooksLikeBuilding(MeshRenderer renderer)
        {
            string name = renderer.name;
            for (int i = 0; i < BuildingTokens.Length; i++)
                if (ContainsIgnoreCase(name, BuildingTokens[i])) return true;

            Transform parent = renderer.transform.parent;
            if (parent)
            {
                string parentName = parent.name;
                for (int i = 0; i < BuildingTokens.Length; i++)
                    if (ContainsIgnoreCase(parentName, BuildingTokens[i])) return true;
            }

            return false;
        }

        private static bool HasWindowAncestor(Transform target)
        {
            for (Transform parent = target.parent; parent; parent = parent.parent)
                if (IsWindowName(parent.name)) return true;
            return false;
        }

        private static int WindowSlotFor(Renderer renderer)
        {
            Material[] materials = renderer.sharedMaterials;
            if (materials == null) return -1;
            for (int slot = 0; slot < materials.Length; slot++)
                if (materials[slot] && IsWindowName(materials[slot].name)) return slot;
            return -1;
        }

        private static Material MaterialAt(Renderer renderer, int slot)
        {
            if (slot < 0) return null;
            Material[] materials = renderer.sharedMaterials;
            return materials != null && slot < materials.Length ? materials[slot] : null;
        }

        private static int SlotKey(Renderer renderer, int slot)
        {
            return renderer.GetInstanceID() * 31 + (slot + 1);
        }

        /// <summary>True when a window was already found on this building (or on one of its parts), so the facade
        /// fallback does not add a second glow in front of a real window.</summary>
        private bool HasWindowAnchorOn(Transform building)
        {
            for (int i = 0; i < windowAnchors.Count; i++)
            {
                Transform anchor = windowAnchors[i].anchor;
                if (!anchor) continue;
                if (anchor == building || anchor.IsChildOf(building) || building.IsChildOf(anchor)) return true;
            }

            return false;
        }

        /// <summary>Centre of the window submesh in world space; falls back to the renderer bounds.</summary>
        private static Vector3 WindowWorldCenter(Renderer renderer, int slot)
        {
            if (slot >= 0)
            {
                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                Mesh mesh = filter ? filter.sharedMesh : null;
                if (mesh && mesh.isReadable && mesh.vertexCount <= 20000 && slot < mesh.subMeshCount)
                {
                    int[] indices = mesh.GetIndices(slot);
                    if (indices != null && indices.Length > 0)
                    {
                        Vector3[] vertices = mesh.vertices;
                        Vector3 min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                        Vector3 max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                        for (int i = 0; i < indices.Length; i++)
                        {
                            int index = indices[i];
                            if (index < 0 || index >= vertices.Length) continue;
                            Vector3 v = vertices[index];
                            min = Vector3.Min(min, v);
                            max = Vector3.Max(max, v);
                        }

                        if (max.x >= min.x)
                            return renderer.transform.TransformPoint((min + max) * 0.5f);
                    }
                }
            }

            return renderer.bounds.center;
        }

        private void AddWindowAnchor(Transform anchor, Vector3 worldCenter, Renderer renderer, int slot, Material source, bool synthetic)
        {
            if (!anchor) return;
            if (renderer && !claimedSlots.Add(SlotKey(renderer, slot))) return;

            windowAnchors.Add(new WindowAnchor
            {
                anchor = anchor,
                localCenter = anchor.InverseTransformPoint(worldCenter),
                renderer = renderer,
                slot = slot,
                source = source,
                synthetic = synthetic
            });
        }

        private static Candidate MakeWindowCandidate(WindowAnchor anchor, int sceneHandle)
        {
            Transform target = anchor.anchor;
            Candidate candidate = new Candidate
            {
                target = target,
                anchor = target,
                kind = CandidateKind.Window,
                sceneHandle = sceneHandle,
                noiseSeed = (target.GetInstanceID() & 0x7fffffff) * 0.000137f,
                tint = EchoLightLookSettings.WarmColor,
                localCenter = anchor.localCenter,
                lightOffset = Vector3.up * 0.06f,
                spriteOffset = Vector3.up * 0.1f,
                windowRenderer = anchor.renderer,
                windowSlot = anchor.slot
            };

            // A stable per-window offset inside the transition hours, so the village lights up one house at a time.
            candidate.staggerHours = Hash01(target.GetInstanceID() * 17 + anchor.slot * 101) *
                                     Mathf.Max(0.05f, EchoLightLookSettings.WindowTransitionHours);

            if (anchor.renderer && anchor.slot >= 0 && anchor.source)
            {
                if (anchor.source.HasProperty("_EmissionColor") || anchor.source.HasProperty("_Emission"))
                    candidate.windowEmissive = MakeEmissive(anchor.source);   // no material without emission: billboard only
            }

            return candidate;
        }

        /// <summary>A private clone that only this window submesh ever uses: the shared atlas material is never edited.</summary>
        private static Material MakeEmissive(Material source)
        {
            Material clone = new Material(source)
            {
                name = source.name + " (EchoWindow Glow)"
            };

            if (clone.HasProperty("_EmissionColor")) clone.SetColor("_EmissionColor", Color.black);
            if (clone.HasProperty("_Emission")) clone.SetColor("_Emission", Color.black);
            clone.EnableKeyword("_EMISSION");
            clone.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            return clone;
        }

        /// <summary>Put the window's emissive clone into its submesh slot (the renderer keeps the original in `windowOriginal`).</summary>
        private static void AttachEmissive(Candidate candidate)
        {
            if (!candidate.windowEmissive || !candidate.windowRenderer || candidate.windowSlot < 0) return;
            Material[] materials = candidate.windowRenderer.sharedMaterials;
            if (materials == null || candidate.windowSlot >= materials.Length) return;
            if (materials[candidate.windowSlot] == candidate.windowEmissive) return;

            candidate.windowOriginal = materials[candidate.windowSlot];
            materials[candidate.windowSlot] = candidate.windowEmissive;
            candidate.windowRenderer.sharedMaterials = materials;
        }

        /// <summary>Hand the submesh back its original material and blank the clone, so the next pass starts from black.</summary>
        private static void DetachEmissive(Candidate candidate)
        {
            if (candidate.windowEmissive && candidate.windowRenderer && candidate.windowSlot >= 0)
            {
                Material[] materials = candidate.windowRenderer.sharedMaterials;
                if (materials != null && candidate.windowSlot < materials.Length &&
                    materials[candidate.windowSlot] == candidate.windowEmissive)
                {
                    materials[candidate.windowSlot] = candidate.windowOriginal;
                    candidate.windowRenderer.sharedMaterials = materials;
                }

                if (candidate.windowEmissive.HasProperty("_EmissionColor")) candidate.windowEmissive.SetColor("_EmissionColor", Color.black);
                if (candidate.windowEmissive.HasProperty("_Emission")) candidate.windowEmissive.SetColor("_Emission", Color.black);
            }

            candidate.emissionApplied = 0f;
        }

        private static float Hash01(int value)
        {
            unchecked
            {
                uint x = (uint)value;
                x ^= x >> 16;
                x *= 0x7feb352du;
                x ^= x >> 15;
                x *= 0x846ca68bu;
                x ^= x >> 16;
                return (x & 0xffffff) / 16777215f;
            }
        }

        private static float SafeGroundHeight(float x, float z)
        {
            try
            {
                return EchoTerrain.Height(x, z);
            }
            catch (Exception)
            {
                return float.NaN;
            }
        }

        // ------------------------------------------------------------------ light scheduling
        private void ReevaluateLights()
        {
            if (!viewCamera) viewCamera = Camera.main;
            if (!duskSource) duskSource = UnityEngine.Object.FindFirstObjectByType<EchoTimeOfDay>();
            Vector3 listener = FindListenerPosition();
            ranked.Clear();
            for (int i = candidates.Count - 1; i >= 0; i--)
            {
                Candidate candidate = candidates[i];
                if (!candidate.target)
                {
                    DestroyEffect(candidate);
                    ReleaseCandidate(candidate);
                    candidates.RemoveAt(i);
                    continue;
                }

                candidate.distanceSqr = (candidate.target.position - listener).sqrMagnitude;
                ranked.Add(candidate);
            }

            ranked.Sort((a, b) =>
            {
                int distance = a.distanceSqr.CompareTo(b.distanceSqr);
                return distance != 0 ? distance : a.target.GetInstanceID().CompareTo(b.target.GetInstanceID());
            });

            retained.Clear();
            int retainCount = Mathf.Min(MaxCandidatesWithLights, ranked.Count);
            for (int i = 0; i < retainCount; i++)
            {
                Candidate candidate = ranked[i];
                retained.Add(candidate);
                if (!candidate.effectRoot) CreateEffect(candidate);
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                Candidate candidate = candidates[i];
                if (retained.Contains(candidate)) continue;
                DestroyEffect(candidate);
            }

            float maxDistanceSqr = EchoLightLookSettings.MaxLightDistance * EchoLightLookSettings.MaxLightDistance;
            for (int i = 0; i < retainCount; i++)
            {
                Candidate candidate = ranked[i];
                bool inRange = candidate.distanceSqr <= maxDistanceSqr && candidate.target.gameObject.activeInHierarchy;
                if (candidate.effectRoot) candidate.effectRoot.SetActive(inRange);
                if (!inRange) SetPointLightReservation(candidate, false);
            }
        }

        private Vector3 FindListenerPosition()
        {
            EchoPlayer[] players = UnityEngine.Object.FindObjectsByType<EchoPlayer>(FindObjectsSortMode.None);
            for (int i = 0; i < players.Length; i++)
                if (players[i] && players[i].enabled && players[i].gameObject.activeInHierarchy)
                    return players[i].transform.position;

            if (!viewCamera) viewCamera = Camera.main;
            return viewCamera ? viewCamera.transform.position : Vector3.zero;
        }

        private void CreateEffect(Candidate candidate)
        {
            Scene scene = default;
            for (int si = 0; si < SceneManager.sceneCount; si++)
                if (SceneManager.GetSceneAt(si).handle == candidate.sceneHandle) { scene = SceneManager.GetSceneAt(si); break; }
            GameObject root = new GameObject(candidate.kind == CandidateKind.Lamp ? "EchoLantern Light" : "EchoWindow Light");
            if (scene.IsValid() && scene.isLoaded) SceneManager.MoveGameObjectToScene(root, scene);
            candidate.effectRoot = root;

            Light point = root.AddComponent<Light>();
            point.type = LightType.Point;
            point.color = candidate.tint;
            point.range = candidate.kind == CandidateKind.Lamp ? EchoLightLookSettings.LampRange : EchoLightLookSettings.WindowRange;
            point.shadows = LightShadows.None;
            point.renderMode = LightRenderMode.Auto;
            point.intensity = 0f;
            point.enabled = false;
            candidate.pointLight = point;

            EnsureGlowAssets();
            AttachEmissive(candidate);
            if (candidate.kind == CandidateKind.Window) CreatePool(candidate, scene);
            if (!glowSprite || !spriteMaterial) return;

            GameObject billboardObject = new GameObject("EchoLantern Billboard");
            billboardObject.transform.SetParent(root.transform, false);
            candidate.billboard = billboardObject.transform;
            candidate.baseRenderer = billboardObject.AddComponent<SpriteRenderer>();
            candidate.baseRenderer.sprite = glowSprite;
            candidate.baseRenderer.sharedMaterial = spriteMaterial;
            candidate.baseRenderer.sortingOrder = 10;
        }

        /// <summary>Cheap ground pool under a window: one unlit additive quad on the floor, no light involved.</summary>
        private void CreatePool(Candidate candidate, Scene scene)
        {
            EnsureGlowAssets();
            if (!poolMesh || !additiveMaterial || !candidate.anchor) return;

            Vector3 window = candidate.anchor.TransformPoint(candidate.localCenter);
            float ground = SafeGroundHeight(window.x, window.z);
            if (float.IsNaN(ground)) ground = window.y - 2f;

            float size = Mathf.Clamp(EchoLightLookSettings.WindowRange * 0.7f, 1.2f, 4f);
            GameObject pool = new GameObject("EchoWindow Pool");
            if (scene.IsValid() && scene.isLoaded) SceneManager.MoveGameObjectToScene(pool, scene);

            MeshFilter filter = pool.AddComponent<MeshFilter>();
            filter.sharedMesh = poolMesh;
            MeshRenderer mesh = pool.AddComponent<MeshRenderer>();
            mesh.sharedMaterial = additiveMaterial;
            mesh.shadowCastingMode = ShadowCastingMode.Off;
            mesh.receiveShadows = false;
            mesh.lightProbeUsage = LightProbeUsage.Off;
            mesh.reflectionProbeUsage = ReflectionProbeUsage.Off;
            mesh.allowOcclusionWhenDynamic = false;

            pool.transform.position = new Vector3(window.x, ground + 0.035f, window.z);
            pool.transform.rotation = Quaternion.Euler(0f, Hash01((int)(candidate.noiseSeed * 1000f)) * 360f, 0f);
            pool.transform.localScale = new Vector3(size, 1f, size);
            pool.SetActive(false);

            candidate.pool = pool.transform;
            candidate.poolRenderer = mesh;
            candidate.poolBlock = new MaterialPropertyBlock();
            candidate.poolVisible = false;
        }

        private static void EnsureGlowAssets()
        {
            if (!glowTexture)
            {
                const int size = 64;
                glowTexture = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
                {
                    name = "EchoLantern Radial Glow",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    anisoLevel = 0
                };

                Color[] pixels = new Color[size * size];
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float dx = (x + 0.5f - size * 0.5f) / (size * 0.5f);
                        float dy = (y + 0.5f - size * 0.5f) / (size * 0.5f);
                        float radius = Mathf.Sqrt(dx * dx + dy * dy);
                        float alpha = Mathf.Pow(1f - Mathf.SmoothStep(0f, 1f, radius), 1.35f);
                        pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
                    }
                }

                glowTexture.SetPixels(pixels);
                glowTexture.Apply(false, true);
                glowSprite = Sprite.Create(glowTexture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 128f, 0, SpriteMeshType.FullRect);
                glowSprite.name = "EchoLantern Radial Billboard";
            }

            if (!poolMesh)
            {
                poolMesh = new Mesh { name = "EchoLantern Ground Pool Quad" };
                poolMesh.vertices = new[]
                {
                    new Vector3(-0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f),
                    new Vector3(0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, -0.5f)
                };
                poolMesh.uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
                poolMesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
                poolMesh.RecalculateNormals();
                poolMesh.RecalculateBounds();
            }

            if (!spriteMaterial)
            {
                Shader spriteShader = Shader.Find("Sprites/Default");
                if (spriteShader)
                {
                    spriteMaterial = new Material(spriteShader) { name = "EchoLantern Sprites Default" };
                    if (spriteMaterial.HasProperty("_Color")) spriteMaterial.SetColor("_Color", new Color(3f, 3f, 3f, 1f));
                }
            }

            if (!additiveMaterial)
            {
                Shader additiveShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
                if (additiveShader)
                {
                    additiveMaterial = new Material(additiveShader) { name = "EchoLantern URP Additive" };
                    if (additiveMaterial.HasProperty("_BaseMap")) additiveMaterial.SetTexture("_BaseMap", glowTexture);
                    if (additiveMaterial.HasProperty("_MainTex")) additiveMaterial.SetTexture("_MainTex", glowTexture);
                    if (additiveMaterial.HasProperty("_BaseColor")) additiveMaterial.SetColor("_BaseColor", new Color(3f, 3f, 3f, 1f));
                    if (additiveMaterial.HasProperty("_Surface")) additiveMaterial.SetFloat("_Surface", 1f);
                    if (additiveMaterial.HasProperty("_Blend")) additiveMaterial.SetFloat("_Blend", 2f);
                    if (additiveMaterial.HasProperty("_SrcBlend")) additiveMaterial.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    if (additiveMaterial.HasProperty("_DstBlend")) additiveMaterial.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
                    if (additiveMaterial.HasProperty("_SrcBlendAlpha")) additiveMaterial.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
                    if (additiveMaterial.HasProperty("_DstBlendAlpha")) additiveMaterial.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
                    if (additiveMaterial.HasProperty("_ZWrite")) additiveMaterial.SetFloat("_ZWrite", 0f);
                    if (additiveMaterial.HasProperty("_Cull")) additiveMaterial.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
                    if (additiveMaterial.HasProperty("_BaseColorAddSubDiff")) additiveMaterial.SetColor("_BaseColorAddSubDiff", Color.clear);
                    additiveMaterial.SetOverrideTag("RenderType", "Transparent");
                    additiveMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    additiveMaterial.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                    additiveMaterial.DisableKeyword("_ALPHAMODULATE_ON");
                    additiveMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                }
                else
                {
                    Shader fallbackShader = Shader.Find("Legacy Shaders/Particles/Additive");
                    if (fallbackShader)
                    {
                        additiveMaterial = new Material(fallbackShader) { name = "EchoLantern Additive Fallback" };
                        if (additiveMaterial.HasProperty("_Color")) additiveMaterial.SetColor("_Color", new Color(3f, 3f, 3f, 1f));
                        if (additiveMaterial.HasProperty("_TintColor")) additiveMaterial.SetColor("_TintColor", new Color(3f, 3f, 3f, 1f));
                    }
                }
            }
        }

        private void SetPointLightReservation(Candidate candidate, bool shouldBeEnabled)
        {
            if (!shouldBeEnabled)
            {
                if (candidate.pointLight) candidate.pointLight.enabled = false;
                if (candidate.hasBudgetReservation)
                {
                    EchoLightBudget.Release();
                    candidate.hasBudgetReservation = false;
                    heldLights = Mathf.Max(0, heldLights - 1);
                }
                return;
            }

            if (candidate.hasBudgetReservation)
            {
                if (candidate.pointLight) candidate.pointLight.enabled = true;
                return;
            }

            if (Time.unscaledTime < candidate.nextLightTryAt) return;
            candidate.nextLightTryAt = Time.unscaledTime + LightRetryInterval;

            // Lamps and windows share the same hard cap: the budget also feeds combat flashes.
            if (heldLights >= Mathf.Max(0, EchoLightLookSettings.MaxLampWindowLights)) return;

            if (EchoLightBudget.Request(EchoLightBudget.PriorityNormalHit))
            {
                candidate.hasBudgetReservation = true;
                heldLights++;
            }

            if (candidate.pointLight) candidate.pointLight.enabled = candidate.hasBudgetReservation;
        }

        // ------------------------------------------------------------------ per-frame
        private void UpdateVisuals()
        {
            if (!viewCamera) viewCamera = Camera.main;

            Vector3 cameraPosition = viewCamera ? viewCamera.transform.position : Vector3.zero;
            Vector3 cameraUp = viewCamera ? viewCamera.transform.up : Vector3.up;
            float hour = EchoClock.Hour;
            float duskForce = Mathf.Clamp01((ReadDuskBlend() - DuskForceLow) / (DuskForceHigh - DuskForceLow));
            // Step 3 (§618): Keep street/garland lanterns gently glowing in daytime (0.22 floor) like OT2's red/amber lanterns without overexposing cobbles.
            float lampLit = Mathf.Max(0.22f, Mathf.Max(NightFactor(hour, 0f), duskForce));

            for (int i = 0; i < candidates.Count; i++)
            {
                Candidate candidate = candidates[i];
                if (!candidate.effectRoot || !candidate.target || !candidate.anchor) continue;

                if (!candidate.target.gameObject.activeInHierarchy)
                {
                    if (candidate.effectRoot.activeSelf) candidate.effectRoot.SetActive(false);
                    SetPointLightReservation(candidate, false);
                    continue;
                }
                if (!candidate.effectRoot.activeInHierarchy) continue;

                float lit = candidate.kind == CandidateKind.Lamp
                    ? lampLit
                    : Mathf.Max(NightFactor(hour, candidate.staggerHours), duskForce);

                if (lit <= LitEpsilon)
                {
                    HideCandidate(candidate);
                    SetPointLightReservation(candidate, false);
                    continue;
                }

                Vector3 lightPosition;
                Vector3 spritePosition;
                if (candidate.kind == CandidateKind.Window)
                {
                    Vector3 centre = candidate.anchor.TransformPoint(candidate.localCenter);
                    lightPosition = centre + candidate.lightOffset;
                    spritePosition = centre + candidate.spriteOffset;
                    if (viewCamera) spritePosition += (cameraPosition - spritePosition).normalized * 0.1f;
                }
                else
                {
                    lightPosition = candidate.anchor.TransformPoint(candidate.lightOffset);
                    spritePosition = candidate.anchor.TransformPoint(candidate.spriteOffset);
                }

                candidate.effectRoot.transform.position = lightPosition;
                if (candidate.pointLight) candidate.pointLight.transform.position = lightPosition;
                if (candidate.billboard)
                {
                    candidate.billboard.position = spritePosition;
                    Vector3 face = cameraPosition - spritePosition;
                    if (face.sqrMagnitude > 0.0001f)
                        candidate.billboard.rotation = Quaternion.LookRotation(face.normalized, cameraUp);
                    candidate.billboard.localScale = candidate.kind == CandidateKind.Lamp
                        ? new Vector3(1f, 1f, 1f)
                        : new Vector3(0.9f, 0.65f, 1f);
                }

                float flicker = candidate.kind == CandidateKind.Lamp
                    ? 1f + (Mathf.PerlinNoise(Time.unscaledTime * 2.4f + candidate.noiseSeed, candidate.noiseSeed * 0.37f) - 0.5f) * 0.16f
                    : 1f;
                float baseIntensity = (candidate.kind == CandidateKind.Lamp
                    ? EchoLightLookSettings.LampIntensity
                    : EchoLightLookSettings.WindowIntensity) * lit;
                if (candidate.pointLight && candidate.pointLight.enabled)
                    candidate.pointLight.intensity = baseIntensity * flicker;

                Color warm = candidate.tint;
                float glowStrength = GlowStrength * lit * flicker;
                float colorScale = glowStrength / GlowStrength;
                if (candidate.baseRenderer)
                {
                    float alpha = additiveMaterial ? 0.1f : 0.68f;
                    candidate.baseRenderer.color = new Color(warm.r * colorScale, warm.g * colorScale, warm.b * colorScale, alpha * lit);
                    candidate.baseRenderer.enabled = true;
                }
                ApplyWindowEmission(candidate, lit);
                UpdatePool(candidate, lit);
                SetPointLightReservation(candidate, lit >= LightThreshold);
            }
        }

        private void HideCandidate(Candidate candidate)
        {
            if (candidate.baseRenderer) candidate.baseRenderer.enabled = false;
            ApplyWindowEmission(candidate, 0f);
            if (candidate.pool && candidate.poolVisible)
            {
                candidate.pool.gameObject.SetActive(false);
                candidate.poolVisible = false;
            }
        }

        /// <summary>Only the cloned window material is touched; nothing is allocated per frame.</summary>
        private static void ApplyWindowEmission(Candidate candidate, float lit)
        {
            if (!candidate.windowEmissive) return;
            if (Mathf.Abs(candidate.emissionApplied - lit) < 0.01f) return;

            Color warm = candidate.tint;
            float emissionIntensity = candidate.kind == CandidateKind.Lamp
                ? EchoLightLookSettings.LampIntensity
                : EchoLightLookSettings.WindowIntensity;
            float strength = lit * emissionIntensity * 1.5f;
            Color emission = new Color(warm.r * strength, warm.g * strength, warm.b * strength, 1f);
            if (candidate.windowEmissive.HasProperty("_EmissionColor")) candidate.windowEmissive.SetColor("_EmissionColor", emission);
            if (candidate.windowEmissive.HasProperty("_Emission")) candidate.windowEmissive.SetColor("_Emission", emission);
            candidate.emissionApplied = lit;
        }

        private static void UpdatePool(Candidate candidate, float lit)
        {
            if (!candidate.pool || candidate.poolBlock == null) return;

            if (!candidate.poolVisible)
            {
                candidate.pool.gameObject.SetActive(true);
                candidate.poolVisible = true;
            }

            Color warm = EchoLightLookSettings.WarmColor;
            float strength = lit * EchoLightLookSettings.WindowIntensity * 0.5f;
            Color colour = new Color(warm.r * strength, warm.g * strength, warm.b * strength, Mathf.Clamp01(0.55f * lit));
            candidate.poolBlock.SetColor("_BaseColor", colour);
            candidate.poolBlock.SetColor("_Color", colour);
            if (candidate.poolRenderer) candidate.poolRenderer.SetPropertyBlock(candidate.poolBlock);
        }

        private float ReadDuskBlend()
        {
            return duskSource ? duskSource.Blend : 0f;
        }

        /// <summary>
        /// 0 = daylight (every light off), 1 = full night. Rises over the evening on-hours, holds through the night
        /// and falls over the dawn off-hours; `stagger` shifts the whole span per lamp/window with a stable hash.
        /// Written against the wrapped night length so any sane hour bounds (even ones past midnight) work.
        /// </summary>
        private static float NightFactor(float hour, float stagger)
        {
            float onMin = EchoLightLookSettings.WindowOnMinHour;
            float onMax = EchoLightLookSettings.WindowOnMaxHour;
            float offMin = EchoLightLookSettings.WindowOffMinHour;
            float offMax = EchoLightLookSettings.WindowOffMaxHour;

            float riseSpan = Mathf.Max(0.05f, onMax - onMin);
            float fallSpan = Mathf.Max(0.05f, offMax - offMin);
            float nightLength = Mathf.Repeat(offMax - onMin, 24f);
            if (nightLength < riseSpan + fallSpan) nightLength = riseSpan + fallSpan;

            float u = Mathf.Repeat(hour - stagger - onMin, 24f);
            if (u >= nightLength) return 0f;                                     // grey daylight: everything off
            if (u < riseSpan) return Mathf.SmoothStep(0f, 1f, u / riseSpan);      // evening: lights come on

            float fallStart = nightLength - fallSpan;
            if (u > fallStart) return Mathf.SmoothStep(0f, 1f, (nightLength - u) / fallSpan);   // dawn: they go out
            return 1f;
        }

        private void DestroyEffect(Candidate candidate)
        {
            if (candidate == null) return;
            if (candidate.pointLight) candidate.pointLight.enabled = false;
            DetachEmissive(candidate);

            if (candidate.pool)
            {
                candidate.pool.gameObject.SetActive(false);
                Destroy(candidate.pool.gameObject);
            }

            if (candidate.effectRoot)
            {
                candidate.effectRoot.SetActive(false);
                Destroy(candidate.effectRoot);
            }

            if (candidate.hasBudgetReservation)
            {
                EchoLightBudget.Release();
                candidate.hasBudgetReservation = false;
                heldLights = Mathf.Max(0, heldLights - 1);
            }

            candidate.effectRoot = null;
            candidate.pointLight = null;
            candidate.billboard = null;
            candidate.baseRenderer = null;
            candidate.pool = null;
            candidate.poolRenderer = null;
            candidate.poolBlock = null;
            candidate.poolVisible = false;
            candidate.emissionApplied = -1f;
        }

        /// <summary>Final teardown: gives back the cloned window material as well.</summary>
        private static void ReleaseCandidate(Candidate candidate)
        {
            if (candidate == null) return;
            DetachEmissive(candidate);
            if (candidate.windowEmissive) Destroy(candidate.windowEmissive);
            candidate.windowEmissive = null;
            candidate.windowOriginal = null;
            candidate.windowRenderer = null;
        }
    }
}
