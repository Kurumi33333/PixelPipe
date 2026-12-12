using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace EchoDemo
{
    /// <summary>Camera occlusion see-through (handbook §222, §463): every frame, cast from the camera to the player and open a soft
    /// see-through for whatever is in between (walls, roofs): the blocking building drops to 40% opacity as a whole (§593; the soft hole of §463 is gone). The strength is per
    /// renderer through a property block, so shared materials are never touched.</summary>
    public class EchoOcclusion : MonoBehaviour
    {
        public Transform target;
        public float speed = 9f;
        public LayerMask mask = ~0;
        /// <summary>Points on the player's own outline (height, sideways offset in metres): only what covers the player fades.
        /// The old ground fan (5×7 points up to 15 m in front) faded buildings that never touched the player (§405).</summary>
        static readonly float[] OutlineUp = { 0.2f, 1.1f, 2.0f }; static readonly float[] OutlineSide = { -0.55f, 0f, 0.55f };

        /// <summary>Renderers that must never be dithered (the interior the player is standing in: fading it as a whole
        /// would make the room disappear). EchoHouse fills this while the player is inside. EchoCanopyCutout also suspends
        /// its screen-space cutout and silhouette while this set is non-empty; keep EchoHouse's existing opt-out contract.</summary>
        public readonly HashSet<Renderer> Ignore = new HashSet<Renderer>();
        public static EchoOcclusion Instance { get; private set; }
        void Awake() { Instance = this; }

        public static void Install()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            InstallOnCamera();
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => InstallOnCamera();

        static void InstallOnCamera()
        {
            var cam = Camera.main;
            if (!cam || !cam.GetComponent<EchoCamera>()) return;
            if (!cam.GetComponent<EchoOcclusion>()) cam.gameObject.AddComponent<EchoOcclusion>();
        }

        readonly Dictionary<Renderer, float> level = new Dictionary<Renderer, float>();
        readonly HashSet<Renderer> hit = new HashSet<Renderer>();
        readonly List<Renderer> keys = new List<Renderer>();
        readonly RaycastHit[] buf = new RaycastHit[32];
        MaterialPropertyBlock mpb;
        static readonly int HoleId = Shader.PropertyToID("_EchoHole"), HolePosId = Shader.PropertyToID("_EchoHolePos"), HoleCameraId = Shader.PropertyToID("_EchoHoleCamera");

        void LateUpdate()
        {
            if (!target)
            {
                target = EchoWorldState.ResolveHero();
                if (!target) return;
            }
            if (mpb == null) mpb = new MaterialPropertyBlock();
            Shader.SetGlobalVector(HolePosId, target.position + Vector3.up * 1.05f);
            Shader.SetGlobalVector(HoleCameraId, transform.position);
            hit.Clear();
            var side = transform.right; side.y = 0f; side.Normalize();
            foreach (var up in OutlineUp) foreach (var sx in OutlineSide)
                Cast(target.position + Vector3.up * up + side * sx);
            foreach (var r in hit) if (!level.ContainsKey(r)) level[r] = 1f;

            float k = 1f - Mathf.Exp(-speed * Time.deltaTime);
            keys.Clear(); keys.AddRange(level.Keys);
            for (int i = 0; i < keys.Count; i++)
            {
                var r = keys[i];
                if (!r) { level.Remove(r); orig.Remove(r); continue; }
                float want = (hit.Contains(r) && !Ignore.Contains(r)) ? 0f : 1f;
                float v = Mathf.Lerp(level[r], want, k);
                if (Mathf.Abs(v - want) < 0.002f) v = want;
                if (v >= 0.999f) { level.Remove(r); Restore(r); continue; }   // fully back: original materials, no block, stays batched
                level[r] = v;
                Apply(r, 1f - v);
            }
        }

        // §593: a blocking building does not get a hole; it turns into a translucent twin (opacity down 60%) as a whole.
        // The twin material is a copy with the transparent blend state; the original stays on the renderer to be put back.
        readonly Dictionary<Renderer, Material[]> orig = new Dictionary<Renderer, Material[]>();
        static readonly Dictionary<Material, Material> twins = new Dictionary<Material, Material>();
        readonly List<Renderer> kids = new List<Renderer>();

        static Material Twin(Material m)
        {
            if (!m) return m;
            if (!m.HasProperty("_Surface") || !m.HasProperty("_SrcBlend")) return m;   // another shader: cannot blend, left as it is
            if (twins.TryGetValue(m, out var t) && t) return t;
            t = new Material(m) { name = m.name + " (see-through)", enableInstancing = true };
            t.SetFloat("_Surface", 1f); t.SetFloat("_Blend", 0f);
            t.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); t.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            t.SetFloat("_SrcBlendAlpha", (float)BlendMode.One); t.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
            t.SetFloat("_ZWrite", 1f);
            t.SetOverrideTag("RenderType", "Transparent"); t.renderQueue = 3000;
            twins[m] = t; return t;
        }

        void Swap(Renderer r)
        {
            if (orig.ContainsKey(r)) return;
            var mats = r.sharedMaterials; var twin = new Material[mats.Length]; bool any = false;
            for (int i = 0; i < mats.Length; i++) { twin[i] = Twin(mats[i]); any |= twin[i] != mats[i]; }
            orig[r] = mats;
            if (any) r.sharedMaterials = twin;
        }

        void Apply(Renderer root, float hole)
        {
            root.GetComponentsInChildren(true, kids);   // window boxes and the flat house details take the same fade
            foreach (var c in kids)
            {
                if (!c || c is ParticleSystemRenderer) continue;
                Swap(c);
                c.GetPropertyBlock(mpb); mpb.SetFloat(HoleId, hole); c.SetPropertyBlock(mpb);
            }
        }

        void Restore(Renderer root)
        {
            root.GetComponentsInChildren(true, kids);
            foreach (var c in kids)
            {
                if (!c) continue;
                if (orig.TryGetValue(c, out var mats)) { c.sharedMaterials = mats; orig.Remove(c); }
                c.SetPropertyBlock(null);
            }
        }

        void Cast(Vector3 world)
        {
            var origin = transform.position; var d = world - origin;
            float dist = d.magnitude; if (dist < 0.01f) return;
            int n = Physics.RaycastNonAlloc(origin, d / dist, buf, dist, mask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = buf[i].collider; if (!c) continue;
                if (c.bounds.max.y < target.position.y + 0.5f) continue;   // ground, curbs, low steps: cannot hide the player
                var r = c.GetComponent<Renderer>(); if (!r) r = c.GetComponentInParent<Renderer>();
                if (r && !Ignore.Contains(r)) hit.Add(r);
            }
        }
    }
}
