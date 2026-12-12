using System.Collections.Generic;
using UnityEngine;

namespace EchoDemo.Water
{
    /// <summary>
    /// Drop-in interactor for rocks, boats, piers, or characters standing in Echo/River water.
    /// Registers with EchoWaterRegistry to feed _EchoRipples without scene-wide name scanning,
    /// and optionally applies gentle buoyancy bobbing/rocking.
    /// </summary>
    public class EchoWaterInteractor : MonoBehaviour
    {
        [Header("Ripple Source")]
        [Min(0.05f)] public float radius = 0.45f;
        [Range(0f, 2f)] public float strength = 1.0f;
        public bool autoMeasureBounds = true;

        [Header("Optional Floating Motion")]
        public bool enableBuoyancy;
        [Range(0f, 0.25f)] public float bobAmplitude = 0.035f;
        [Range(0f, 4f)] public float bobFrequency = 0.8f;
        [Range(0f, 6f)] public float rockPitchDegrees = 1.3f;
        [Range(0f, 6f)] public float rockRollDegrees = 1.6f;

        Vector3 restPos;
        Quaternion restRot;
        float phaseOffset;

        void OnEnable()
        {
            restPos = transform.position;
            restRot = transform.rotation;
            phaseOffset = Mathf.Abs(GetInstanceID() * 0.13f);

            if (autoMeasureBounds)
            {
                var r = GetComponentInChildren<Renderer>();
                if (r != null)
                {
                    var s = r.bounds.size;
                    radius = Mathf.Clamp(Mathf.Min(s.x, s.z) * 0.32f, 0.12f, 1.5f);
                }
            }

            EchoWaterRegistry.Register(this);
        }

        void OnDisable()
        {
            EchoWaterRegistry.Unregister(this);
        }

        void Update()
        {
            if (enableBuoyancy && Application.isPlaying)
            {
                float t = Time.time + phaseOffset;
                transform.position = restPos + Vector3.up * (Mathf.Sin(t * bobFrequency) * bobAmplitude);
                transform.rotation = restRot * Quaternion.Euler(
                    Mathf.Sin(t * bobFrequency * 0.7f) * rockPitchDegrees,
                    0f,
                    Mathf.Sin(t * bobFrequency + 1f) * rockRollDegrees);
            }

            EchoWaterRegistry.TickIfPrimary(this);
        }

        public Vector4 GetRippleSample()
        {
            var p = transform.position;
            return new Vector4(p.x, p.z, radius, strength);
        }
    }

    /// <summary>
    /// Lightweight lazy registry that uploads up to 12 nearest EchoWaterInteractor sources
    /// to Echo/River's global _EchoRipples array.
    /// </summary>
    public static class EchoWaterRegistry
    {
        static readonly int RipplesId = Shader.PropertyToID("_EchoRipples");
        static readonly int CountId = Shader.PropertyToID("_EchoRippleCount");
        static readonly List<EchoWaterInteractor> Interactors = new List<EchoWaterInteractor>();
        static readonly Vector4[] Buffer = new Vector4[12];
        static int lastUpdatedFrame = -1;

        public static Transform FocusTarget { get; set; }

        public static void Register(EchoWaterInteractor item)
        {
            if (item != null && !Interactors.Contains(item))
                Interactors.Add(item);
        }

        public static void Unregister(EchoWaterInteractor item)
        {
            Interactors.Remove(item);
            if (Interactors.Count == 0)
                Shader.SetGlobalFloat(CountId, 0f);
        }

        public static void TickIfPrimary(EchoWaterInteractor caller)
        {
            if (Interactors.Count == 0 || Interactors[0] != caller) return;
            if (lastUpdatedFrame == Time.frameCount) return;
            lastUpdatedFrame = Time.frameCount;

            Vector2 focus = Vector2.zero;
            if (FocusTarget != null)
            {
                focus = new Vector2(FocusTarget.position.x, FocusTarget.position.z);
            }
            else
            {
                var cam = Camera.main;
                if (cam != null)
                    focus = new Vector2(cam.transform.position.x, cam.transform.position.z);
            }

            if (Interactors.Count > 12)
            {
                Interactors.Sort((a, b) =>
                {
                    var pa = a.transform.position;
                    var pb = b.transform.position;
                    float da = (new Vector2(pa.x, pa.z) - focus).sqrMagnitude;
                    float db = (new Vector2(pb.x, pb.z) - focus).sqrMagnitude;
                    return da.CompareTo(db);
                });
            }

            int n = Mathf.Min(12, Interactors.Count);
            for (int i = 0; i < n; i++)
                Buffer[i] = Interactors[i].GetRippleSample();

            Shader.SetGlobalVectorArray(RipplesId, Buffer);
            Shader.SetGlobalFloat(CountId, n);
        }
    }
}
