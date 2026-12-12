using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace EchoDemo
{
    /// <summary>Near-camera fade (§409): a tree crown, a roof or a boulder that ends up in front of the lens is never a black
    /// slab covering the subject — big objects closer than `near` metres, or standing on the first 40% of the line to the player,
    /// disappear through `_Dither` (§463: all the way, a 15% dot pattern across the frame looked broken; the shadow stays) and, when the
    /// material has no dither, fall back to shadow-only so the frame keeps its shadow but loses the black shape. `-nonearfade` disables it.</summary>
    public class EchoNearFade : MonoBehaviour
    {
        // §507: `near` was 7 m, which is everything along the bottom edge of the frame: trees there popped out in plain view. Now only
        // what is really at the lens (2.5 m) or on the line to the player fades, and it fades over about half a second.
        public float near = 2.5f, hidden = 0f, speed = 4f, alongPath = 0.4f;
        /// <summary>Hit-test interval; the fade itself is per frame.</summary>
        public float scanEvery = 0.2f;
        static bool off;

        public static void Install()
        {
            off = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-nonearfade") >= 0;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            InstallOnCamera();
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => InstallOnCamera();

        static void InstallOnCamera()
        {
            if (off) return;
            var cam = Camera.main;
            if (!cam) return;
            if (!cam.GetComponent<EchoNearFade>()) cam.gameObject.AddComponent<EchoNearFade>();
        }

        readonly List<MeshRenderer> cached = new List<MeshRenderer>();
        readonly HashSet<Renderer> dithered = new HashSet<Renderer>();
        readonly HashSet<Renderer> hits = new HashSet<Renderer>();
        readonly HashSet<Renderer> touched = new HashSet<Renderer>();
        readonly Dictionary<Renderer, float> level = new Dictionary<Renderer, float>();
        readonly Dictionary<Renderer, ShadowCastingMode> mode = new Dictionary<Renderer, ShadowCastingMode>();
        readonly List<Renderer> keys = new List<Renderer>();
        MaterialPropertyBlock mpb;
        Transform player;
        float nextScan;
        static readonly int DitherId = Shader.PropertyToID("_Dither");

        void Start()
        {
            SceneManager.sceneLoaded += Reload;
            StartCoroutine(Later());
        }

        void OnDestroy()
        {
            SceneManager.sceneLoaded -= Reload;
            foreach (var kv in mode) if (kv.Key) kv.Key.shadowCastingMode = kv.Value;
        }

        void Reload(Scene scene, LoadSceneMode lm) { StopAllCoroutines(); StartCoroutine(Later()); }

        /// <summary>EchoGiants and the props arrive 1.8 s after the load, so the cache waits for them.</summary>
        IEnumerator Later()
        {
            cached.Clear(); dithered.Clear(); mode.Clear(); hits.Clear(); level.Clear(); touched.Clear(); nextScan = float.MaxValue;
            yield return new WaitForSeconds(2f);
            Rebuild();
            nextScan = 0f;
        }

        Transform Player()
        {
            if (EchoOcclusion.Instance && EchoOcclusion.Instance.target) return EchoOcclusion.Instance.target;
            if (!player) player = EchoWorldState.ResolveHero();
            return player;
        }

        /// <summary>Big meshes only: small props never cover the lens, and fading them would cost for nothing. Sprites, particles,
        /// terrain, UI, the player itself and ground-sized meshes are skipped (fading the ground would delete the floor).</summary>
        void Rebuild()
        {
            var own = Player();
            foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (!r || !r.enabled) continue;
                var b = r.bounds; if (b.size.magnitude <= 2f) continue;
                if (b.size.x > 40f || b.size.z > 40f) continue;
                if (own && r.transform.IsChildOf(own)) continue;
                var sm = r.sharedMaterial; if (sm && sm.shader && sm.shader.name == "Echo/Grass") continue;   // §507: a grass chunk is 24 m of meadow, not an obstacle; hiding it deleted the lawn's grass at the bottom of the screen
                if (r.GetComponentInParent<Terrain>() || r.GetComponentInParent<Canvas>() || r.GetComponentInParent<Camera>()) continue;
                cached.Add(r); mode[r] = r.shadowCastingMode;
                foreach (var m in r.sharedMaterials) if (m && m.HasProperty(DitherId)) { dithered.Add(r); break; }
            }
            Debug.Log($"[NEARFADE] {cached.Count} big meshes, {dithered.Count} with _Dither");
        }

        /// <summary>Closest point of the box to the camera, or the box meets the camera-to-player segment.</summary>
        bool IsNear(Bounds b, Vector3 eye, Vector3 target)
        {
            if ((b.ClosestPoint(eye) - eye).sqrMagnitude < near * near) return true;
            return SegBox(eye, Vector3.Lerp(eye, target, alongPath), b);
        }

        /// <summary>Slab test: does the segment cross the box?</summary>
        static bool SegBox(Vector3 a, Vector3 c, Bounds b)
        {
            var d = c - a; float t0 = 0f, t1 = 1f;
            for (int i = 0; i < 3; i++)
            {
                if (Mathf.Abs(d[i]) < 1e-5f) { if (a[i] < b.min[i] || a[i] > b.max[i]) return false; continue; }
                float ta = (b.min[i] - a[i]) / d[i], tb = (b.max[i] - a[i]) / d[i];
                if (ta > tb) { float t = ta; ta = tb; tb = t; }
                t0 = Mathf.Max(t0, ta); t1 = Mathf.Min(t1, tb);
                if (t0 > t1) return false;
            }
            return true;
        }

        void LateUpdate()
        {
            if (off || cached.Count == 0) return;
            if (Time.time >= nextScan)
            {
                nextScan = Time.time + scanEvery;
                var eye = transform.position; var t = Player();
                if (!t) { cached.Clear(); return; }
                hits.Clear();
                for (int i = 0; i < cached.Count; i++)
                {
                    var r = cached[i];
                    if (r && IsNear(r.bounds, eye, t.position)) hits.Add(r);
                }
            }
            if (mpb == null) mpb = new MaterialPropertyBlock();
            float k = 1f - Mathf.Exp(-speed * Time.deltaTime);
            foreach (var r in hits) if (!level.ContainsKey(r)) level[r] = 1f;   // enter at full opacity, then ease down
            keys.Clear(); keys.AddRange(level.Keys);
            for (int i = 0; i < keys.Count; i++)
            {
                var r = keys[i];
                if (!r) { level.Remove(r); touched.Remove(r); continue; }
                float want = hits.Contains(r) ? hidden : 1f;
                float v = Mathf.Lerp(level[r], want, k);
                if (Mathf.Abs(v - want) < 0.002f) v = want;
                if (v >= 0.999f) { level.Remove(r); Restore(r); continue; }
                level[r] = v; Apply(r, v);
            }
        }

        void Apply(Renderer r, float v)
        {
            if (dithered.Contains(r))
            {
                r.GetPropertyBlock(mpb);
                mpb.SetFloat(DitherId, v);
                r.SetPropertyBlock(mpb);
                touched.Add(r);
                ShowChildren(r, v > 0.5f);   // window boxes hang off the building's mesh and would float without it
            }
            // §509: a mesh that cannot dither stays as it is. Switching it to shadow-only made trunks and rocks vanish in one frame in plain view.
        }

        readonly List<Renderer> kids = new List<Renderer>();
        void ShowChildren(Renderer r, bool on)
        {
            r.GetComponentsInChildren(true, kids);
            foreach (var c in kids) if (c != r && c.enabled != on) c.enabled = on;
        }

        void Restore(Renderer r)
        {
            if (mode.TryGetValue(r, out var m) && r.shadowCastingMode != m) r.shadowCastingMode = m;
            if (!touched.Remove(r)) return;
            ShowChildren(r, true);
            r.GetPropertyBlock(mpb); mpb.SetFloat(DitherId, 1f); r.SetPropertyBlock(mpb);   // EchoOcclusion may still hold its hole strength in this block
        }
    }
}
