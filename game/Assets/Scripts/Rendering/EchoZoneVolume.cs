using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace EchoDemo
{
    public enum EchoZoneKind
    {
        Outdoor,
        Indoor,
        Forest,
        Cave
    }

    /// <summary>
    /// Per-zone URP Volume controller (Outdoor / Indoor / Forest / Cave).
    /// Uses URP's native BoxCollider + blendDistance for smooth transitions when the camera moves between areas,
    /// and keeps Bokeh DepthOfField focusDistance synced to the active EchoCamera target.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(Volume))]
    [RequireComponent(typeof(BoxCollider))]
    public sealed class EchoZoneVolume : MonoBehaviour
    {
        public EchoZoneKind zoneKind = EchoZoneKind.Outdoor;
        [Min(0f)] public float blendDistance = 3.5f;
        public float priority = 25f;
        public bool syncDofFocusToTarget = true;

        Volume vol;
        BoxCollider box;
        DepthOfField cachedDof;
        EchoCamera cachedEchoCam;

        void OnEnable()
        {
            ApplySettings();
        }

        void OnValidate()
        {
            ApplySettings();
        }

        public void ApplySettings()
        {
            if (!vol) vol = GetComponent<Volume>();
            if (!box) box = GetComponent<BoxCollider>();

            if (box) box.isTrigger = true;
            if (vol)
            {
                vol.isGlobal = false;
                vol.blendDistance = Mathf.Max(0f, blendDistance);
                vol.priority = priority;
                cachedDof = null;
                if (vol.sharedProfile)
                    vol.sharedProfile.TryGet(out cachedDof);
                SyncDofFocusNow();
            }
        }

        void LateUpdate()
        {
            SyncDofFocusNow();
        }

        public void SyncDofFocusNow()
        {
            if (!syncDofFocusToTarget || !vol || !vol.sharedProfile) return;
            if (!cachedDof && !vol.sharedProfile.TryGet(out cachedDof)) return;

            if (!cachedEchoCam) cachedEchoCam = FindFirstObjectByType<EchoCamera>();
            if (!cachedEchoCam || !cachedEchoCam.target) return;

            var cam = cachedEchoCam.GetComponent<Camera>();
            if (!cam) return;

            Vector3 toTarget = cachedEchoCam.target.position - cam.transform.position;
            float dist = Mathf.Max(1f, Vector3.Dot(toTarget, cam.transform.forward));
            cachedDof.focusDistance.Override(dist);
        }

        void OnDrawGizmos()
        {
            if (!box) box = GetComponent<BoxCollider>();
            if (!box) return;

            Color c = GetZoneColor(zoneKind);
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(c.r, c.g, c.b, 0.14f);
            Gizmos.DrawCube(box.center, box.size);
            Gizmos.color = new Color(c.r, c.g, c.b, 0.85f);
            Gizmos.DrawWireCube(box.center, box.size);
        }

        static Color GetZoneColor(EchoZoneKind kind)
        {
            switch (kind)
            {
                case EchoZoneKind.Indoor: return new Color(1.0f, 0.72f, 0.28f);
                case EchoZoneKind.Forest: return new Color(0.28f, 0.85f, 0.45f);
                case EchoZoneKind.Cave: return new Color(0.45f, 0.55f, 1.0f);
                default: return new Color(0.35f, 0.85f, 1.0f);
            }
        }
    }
}
