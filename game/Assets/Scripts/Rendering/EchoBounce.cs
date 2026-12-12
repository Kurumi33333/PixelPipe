using UnityEngine;

namespace EchoDemo
{
    /// <summary>One bounce of sunlight off the ground (handbook §502): every frame the global `_EchoBounce` is set to
    /// sun colour x sun intensity x how high the sun stands x the ground's average albedo x Strength. EchoKitLit (buildings)
    /// and EchoSpriteLit (characters) add it on surfaces that face sideways or down across both Edit Mode and Play Mode.</summary>
    [ExecuteAlways]
    public class EchoBounce : MonoBehaviour
    {
        public const float Strength = 0.32f;
        static readonly int Id = Shader.PropertyToID("_EchoBounce");
        static readonly Color Earth = new(0.42f, 0.36f, 0.24f);
        Light sun;

        public static void Boot()
        {
            if (FindFirstObjectByType<EchoBounce>()) return;
            var go = new GameObject("EchoBounce");
            if (Application.isPlaying) DontDestroyOnLoad(go);
            go.AddComponent<EchoBounce>();
        }

        void OnEnable() => ApplyBounce();
        void LateUpdate() => ApplyBounce();

        public void ApplyBounce()
        {
            if (!isActiveAndEnabled) { Shader.SetGlobalColor(Id, Color.clear); return; }
            if (!sun || !sun.isActiveAndEnabled) sun = RenderSettings.sun ? RenderSettings.sun : FindSun();
            if (!sun) { Shader.SetGlobalColor(Id, Color.clear); return; }
            float up = Mathf.Clamp01(-sun.transform.forward.y);
            Shader.SetGlobalColor(Id, sun.color.linear * (sun.intensity * up * Strength) * Earth);
        }

        static Light FindSun()
        {
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l && l.type == LightType.Directional && l.isActiveAndEnabled) return l;
            return null;
        }
    }
}
